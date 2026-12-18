using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;

using UnityEngine.Rendering;
using GameNetcodeStuff;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> smallShadows, distantSkins, facilityAnimation, canvasGuard;
    void InitLoop()
    {
        ConfigEntry<bool> Flag(string key,string help)=>Config.Bind(Sections.Group("PlayerLoop",key),key,true,help);
        smallShadows=Config.Bind(Sections.Group("PlayerLoop","DisableSmallPropShadows"),"DisableSmallPropShadows",false,
            "Optional small prop and wall trim shadow removal. Can increase draw calls on HDRP.");
        distantSkins=Flag("CullDistantSkinnedMeshes","Hide offscreen exterior and occluded distant skins inside.");
        facilityAnimation=Flag("OptimizeFacilityAnimators","Sleep finished distant fixtures and doors while idle.");
        canvasGuard=Flag("OptimizeCanvasRebuilds","Limit vanilla clock and weight updates only. Refresh F10 at 5 Hz.");
    }

    bool PropShadow(Renderer r,float sizeSq,out bool trim)
    {
        trim=false;
        if(!smallShadows.Value || r.isPartOfStaticBatch || batch.Contains(r.gameObject) || r.shadowCastingMode==ShadowCastingMode.Off ||
            !r.sharedMaterial || r.GetComponentInParent<AnimatedObjectTrigger>() ||
            r.GetComponentInParent<InteractTrigger>() || r.GetComponentInParent<PlayerControllerB>()) return false;
        string n=(r.name+" "+r.sharedMaterial.name).ToLowerInvariant();
        if(n.Contains("door") || n.Contains("floor") || n.Contains("ceil") || n.Contains("pillar") ||
           n.Contains("stair") || n.Contains("catwalk") || n.Contains("trigger")) return false;
        trim=n.Contains("wall") && (n.Contains("trim") || n.Contains("decor") || n.Contains("panel"));
        return trim || (!n.Contains("wall") && Policy.SmallProp(sizeSq));
    }

    readonly HashSet<SkinnedMeshRenderer> hiddenSkins=new();
    readonly List<SkinnedMeshRenderer> wakeSkins=new();
    bool BeyondPortals(Vector3 point)
    {
        if(!traced) return false;
        bool found=false;
        foreach(var cell in cells.Values)
        {
            if(cell.Area.SqrDistance(point)>4) continue;
            if(cell.Seen || cell.Doors.Count==0) return false;
            found=true;
        }
        return found;
    }
    bool SkinOutside(SkinnedMeshRenderer r,Vector3 eye)
    {
        var p=r.transform.position;
        return Policy.Distant((eye-p).sqrMagnitude,45) && (p.y>-90 || BeyondPortals(p));
    }
    void SkinTick(Camera cam,bool inside)
    {
        if(!distantSkins.Value) return;
        var eye=cam.transform.position;
        foreach(var r in hiddenSkins)
            if(!r || !inside || !SkinOutside(r,eye) ||
                   r.GetComponentInParent<PlayerControllerB>()==GameNetworkManager.Instance.localPlayerController) wakeSkins.Add(r);
        foreach(var r in wakeSkins)
        {
            hiddenSkins.Remove(r);
            if(r) r.forceRenderingOff=false;
        }
        wakeSkins.Clear();
        if(!inside) return;
        foreach(var r in animated)
        {
            if(!r || !r.enabled || r.isVisible || r.forceRenderingOff || !SkinOutside(r,eye)) continue;
            var player=r.GetComponentInParent<PlayerControllerB>();
            if(player && player==GameNetworkManager.Instance.localPlayerController) continue;
            if(r.updateWhenOffscreen) { changedSkins.Add(r); r.updateWhenOffscreen=false; }
            r.forceRenderingOff=true;
            hiddenSkins.Add(r);
        }
    }

    sealed class Fixture
    {
        public Animator Anim;
        public int Parameter;
        public bool Sleeping, Previous, Retain, Valve, Lamp;
        public AnimatorCullingMode Mode;
        public void Wake()
        {
            if(!Sleeping || !Anim) return;
            Anim.cullingMode=Mode;
            Anim.enabled=true;
            Anim.keepAnimatorStateOnDisable=Retain;
            Sleeping=false;
        }
    }
    readonly Dictionary<Animator,Fixture> fixtures=new();
    readonly List<Fixture> sleepingFixtures=new();
    void TrackFixture(Animator a)
    {
        if(!facilityAnimation.Value || !a.runtimeAnimatorController || fixtures.ContainsKey(a) ||
           a.applyRootMotion || a.GetComponentInParent<PlayerControllerB>() || a.GetComponentInParent<EnemyAI>()) return;
        var name=a.runtimeAnimatorController.name;
        string param=name=="DoorMesh" ? "Open" : name=="BigDoor" ? "open" : name=="HangingLight" ? "on" : null;
        bool valve=name=="SteamValve" && a.GetComponentInParent<SteamValveHazard>() &&
                       !a.GetComponentInChildren<Collider>(true);
        if((!valve && param==null) || a.layerCount!=1 || a.GetBehaviours<StateMachineBehaviour>().Length!=0) return;
        if(valve)
        {
            foreach(var clip in a.runtimeAnimatorController.animationClips)
                if(clip && clip.events.Length!=0) return;
            fixtures.Add(a,new Fixture{Anim=a,Valve=true});
            return;
        }
        foreach(var p in a.parameters)
            if(p.type==AnimatorControllerParameterType.Bool && p.name==param)
                fixtures.Add(a,new Fixture{Anim=a,Parameter=p.nameHash,Lamp=name=="HangingLight"});
    }

    bool NearPlayer(Vector3 point)
    {
        foreach(var p in round.allPlayerScripts)
            if(p && p.isPlayerControlled && !p.isPlayerDead && (point-p.transform.position).sqrMagnitude<=625) return true;
        return false;
    }

    void FixtureTick(Camera cam,bool inside)
    {
        if(!facilityAnimation.Value || !inside) return;
        var eye=cam.transform.position;
        foreach(var f in fixtures.Values)
        {
            var a=f.Anim;
            if(!a || f.Sleeping || !a.isActiveAndEnabled || !a.isInitialized || !a.runtimeAnimatorController) continue;
            var point=a.transform.position;
            if(!Policy.Distant((eye-point).sqrMagnitude,25) || NearPlayer(point) || a.IsInTransition(0)) continue;
            var state=a.GetCurrentAnimatorStateInfo(0);
            if(!Policy.Settled(state.loop,state.normalizedTime)) continue;
            f.Previous=!f.Valve && a.GetBool(f.Parameter);
            f.Mode=a.cullingMode;
            f.Retain=a.keepAnimatorStateOnDisable;
            a.keepAnimatorStateOnDisable=true;
            a.cullingMode=AnimatorCullingMode.CullCompletely;
            a.enabled=false;
            f.Sleeping=true;
            sleepingFixtures.Add(f);
        }
    }
    float nextProximity;
    void WakeChanged()
    {
        if(sleepingFixtures.Count==0) return;
        var cam=round ? round.activeCamera : null;
        bool inside=cam && Inside(cam);
        bool check=Time.unscaledTime>=nextProximity;
        if(inside && !check && idleChecks.Value) return;
        if(check) nextProximity=Time.unscaledTime+.08f;
        for(int i=sleepingFixtures.Count-1;i>=0;i--)
        {
            var f=sleepingFixtures[i];
            if(inside && quickChecks.Value && f.Lamp && !check && ((i+Time.frameCount)&3)!=0) continue;
            var a=f.Anim;
            if(inside && a && !a.enabled && a.gameObject.activeInHierarchy && a.isInitialized &&
               (f.Valve || a.GetBool(f.Parameter)==f.Previous) && (!check || !NearPlayer(a.transform.position))) continue;
            f.Wake();
            sleepingFixtures.RemoveAt(i);
        }
    }

    sealed class Status
    {
        TMP_Text field;
        string queued;
        float next;
        public bool Set(TMP_Text t,string value)
        {
            if(field!=t || Time.unscaledTime>=next || string.IsNullOrEmpty(value))
            {
                field=t;
                queued=null;
                next=Time.unscaledTime+.1f;
                return field.text!=value;
            }
            queued=t.text==value ? null : value;
            return false;
        }
        public void Flush(TMP_Text target,bool reset=false)
        {
            if(queued!=null && field && ReferenceEquals(field,target) && (reset || Time.unscaledTime>=next))
            {
                string text=queued;
                queued=null;
                next=0;
                field.text=text;
            }
            if(reset) { field=null; queued=null; next=0; }
        }
    }
    readonly Status clockText=new(),weightText=new();
    void FlushStatus(bool reset=false)
    {
        FlushRadar(reset);
        var hud=HUDManager.Instance;
        clockText.Flush(hud ? hud.clockNumber : null,reset);
        weightText.Flush(hud ? hud.weightCounter : null,reset);
    }

    bool AllowText(TMP_Text field,string value)
    {
        if(!flushingRadar && guardRadar.Value && master.Value && round && field && ReferenceEquals(field,round.mapScreenPlayerName))
        {
            if(landed && round.activeCamera && Inside(round.activeCamera) && Idle()) return radarText.Set(field,value);
            radarText.Flush(null,true);
            return field.text!=value;
        }
        var hud=HUDManager.Instance;
        if(!hud || !master.Value || !Policy.VanillaStatus(field,hud.clockNumber,hud.weightCounter)) return true;
        if(!canvasGuard.Value) return !Use(ui) || field.text!=value;
        return (ReferenceEquals(field,hud.clockNumber) ? clockText : weightText).Set(field,value);
    }

    void RestoreLoop()
    {
        foreach(var f in sleepingFixtures) f.Wake();
        sleepingFixtures.Clear();
        fixtures.Clear();
        foreach(var r in hiddenSkins) if(r) r.forceRenderingOff=false;
        hiddenSkins.Clear();
        FlushStatus(true);
    }
}
