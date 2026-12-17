using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using GameNetcodeStuff;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> chunkMeshes,expandMeshes,manualRate,quickChecks;
    InputActionAsset controls;
    readonly Dictionary<string,InputAction> actions=new();
    static InputAction ResolveInput(InputActionAsset asset,string path,bool required)
    {
        var p=current;
        if(!p || !p.master.Value || !p.quickChecks.Value || !asset ||
           path is not ("Sprint" or "Move" or "Interact")) return asset.FindAction(path,required);
        if(p.controls!=asset) { p.actions.Clear(); p.controls=asset; }
        if(p.actions.TryGetValue(path,out var hit) && hit.actionMap?.asset==asset && hit.name==path && hit.enabled) return hit;
        var action=asset.FindAction(path,required);
        if(action!=null) p.actions[path]=action;
        return action;
    }
    static IEnumerable<CodeInstruction> FastActions(IEnumerable<CodeInstruction> code)
    {
        var find=AccessTools.Method(typeof(InputActionAsset),"FindAction",new[]{typeof(string),typeof(bool)});
        foreach(var c in code)
        {
            if(find!=null && c.Calls(find))
            {
                c.opcode=OpCodes.Call;
                c.operand=AccessTools.Method(typeof(Plugin),nameof(ResolveInput));
            }
            yield return c;
        }
    }
    void InstallCheckCache()
    {
        foreach(string name in new[]{"Update","LateUpdate"})
            try { hooks.Patch(AccessTools.Method(typeof(PlayerControllerB),name),transpiler:new HarmonyMethod(typeof(Plugin),nameof(FastActions))); }
            catch(System.Exception e){ Logger.LogWarning("Action cache: "+e.Message); }
    }

    sealed class ManualClock
    {
        public Animator Anim;
        public EnemyAI Enemy;
        public RuntimeAnimatorController Controller;
        public Renderer[] Parts;
        public bool IsEnemy,Owned,Retain,Failed;
        public AnimatorCullingMode Original;
        public float Elapsed,Phase;
        public void Wake()
        {
            if(!Owned) return;
            Owned=false;
            if(Anim)
            {
                Anim.enabled=true;
                Anim.keepAnimatorStateOnDisable=Retain;
                Anim.cullingMode=Original;
            }
            Elapsed=Phase=0;
        }
    }
    readonly List<ManualClock> manualClocks=new();
    readonly HashSet<Animator> assessed=new();
    int ticksDriven;
    void ClearManual()
    {
        foreach(var c in manualClocks) c.Wake();
        manualClocks.Clear(); assessed.Clear();
        controls=null; actions.Clear();
    }
    bool TrackManual(Animator a,EnemyAI owner=null)
    {
        if(!manualRate.Value || !a || ProtectedFan(a) || !a.runtimeAnimatorController || !assessed.Add(a) ||
           !a.isActiveAndEnabled || a.applyRootMotion || a.updateMode!=AnimatorUpdateMode.Normal ||
           a.layerCount!=1 || a.GetComponentInParent<PlayerControllerB>() ||
           a.GetComponentInParent<DeadBodyInfo>() || a.GetBehaviours<StateMachineBehaviour>().Length!=0 ||
           !Presets.DungeonAsset(a.runtimeAnimatorController.name)) return false;
        foreach(var clip in a.runtimeAnimatorController.animationClips)
            if(clip && clip.events.Length!=0) return false;
        var parts=a.GetComponentsInChildren<Renderer>(true);
        if(parts.Length==0) return false;
        manualClocks.Add(new ManualClock{Anim=a,Controller=a.runtimeAnimatorController,Enemy=owner,IsEnemy=owner,Parts=parts});
        return true;
    }
    static bool Seen(ManualClock clock,Plane[] planes)
    {
        foreach(var r in clock.Parts)
        {
            if(!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            if(r.isVisible || GeometryUtility.TestPlanesAABB(planes,r.bounds)) return true;
        }
        return false;
    }
    readonly Plane[] posePlanes=new Plane[6];
    void DriveManual(Camera cam)
    {
        if(!cam || !Inside(cam))
        {
            foreach(var c in manualClocks) c.Wake();
            return;
        }
        if(Time.unscaledTime>=nextEnemies && RoundManager.Instance)
        {
            nextEnemies=Time.unscaledTime+2;
            foreach(var e in RoundManager.Instance.SpawnedEnemies)
                if(e && !e.isEnemyDead && !e.isOutside) TrackManual(e.creatureAnimator,e);
        }
        if(manualClocks.Count==0) return;
        Vector3 eye=cam.transform.position;
        bool prepared=false;
        foreach(var c in manualClocks)
        {
            var a=c.Anim;
            if(c.Failed || !a || !a.gameObject.activeInHierarchy || !a.isInitialized ||
               a.enabled==c.Owned || a.applyRootMotion || a.runtimeAnimatorController!=c.Controller ||
               a.speed<=0 || (c.IsEnemy && (!c.Enemy || c.Enemy.isEnemyDead || c.Enemy.isOutside ||
                c.Enemy.inSpecialAnimation || c.Enemy.creatureAnimator!=a)))
            { c.Wake(); continue; }
            float sq=(a.transform.position-eye).sqrMagnitude;
            if(!Policy.DistantPose(sq,c.Owned)) { c.Wake(); continue; }
            if(!prepared) { GeometryUtility.CalculateFrustumPlanes(cam,posePlanes); prepared=true; }
            if(!Presets.ManualPose(sq,Seen(c,posePlanes),a.GetCurrentAnimatorStateInfo(0).loop,a.IsInTransition(0)))
            { c.Wake(); continue; }
            if(!c.Owned)
            {
                c.Retain=a.keepAnimatorStateOnDisable;
                c.Original=a.cullingMode;
                c.Owned=true;
                a.keepAnimatorStateOnDisable=true;
                a.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                a.enabled=false;
            }
            c.Elapsed+=Time.deltaTime;
            c.Phase+=Time.deltaTime;
            if(c.Phase<1f/18) continue;
            c.Phase%=1f/18;
            try
            {
                a.Update(c.Elapsed);
                c.Elapsed=0;
                ticksDriven++;
            }
            catch(System.Exception e)
            {
                c.Failed=true;
                c.Wake();
                Logger.LogWarning("Manual pose skipped: "+e.Message);
            }
        }
    }
}
