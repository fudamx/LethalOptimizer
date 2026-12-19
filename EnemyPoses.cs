using System.Collections.Generic;
using UnityEngine;

namespace LethalOptimizer.V1110;
public sealed partial class Plugin
{
    sealed class Pose
    {
        public EnemyAI Owner;
        public Animator Anim;
        public bool Saved,Skipped,Fast;
        public float Speed,Check;
        public void Resume()
        {
            if(Anim && Skipped)
            {
                Anim.enabled=true;
                Anim.keepAnimatorStateOnDisable=Saved;
            }
            if(Anim && Fast && Mathf.Approximately(Anim.speed,Speed)) Anim.speed=Speed*.5f;
            Fast=Skipped=false;
        }
    }
    readonly List<Pose> poses=new();
    float nextEnemies;
    int poseScan=-1;
    readonly Dictionary<RuntimeAnimatorController,bool> knownClips=new();
    void ClearPoses()
    {
        foreach(var p in poses) p.Resume();
        poses.Clear();
        poseScan=-1;
    }
    void FindPoses()
    {
        var rm=RoundManager.Instance;
        if(!rm || rm.SpawnedEnemies==null) { poseScan=-1; return; }
        for(int i=0;i<3;i++)
        {
            if(poseScan>=rm.SpawnedEnemies.Count) { poseScan=-1; return; }
            var enemy=rm.SpawnedEnemies[poseScan++];
            if(!enemy || enemy.isEnemyDead || enemy.isOutside) continue;
            var a=enemy.creatureAnimator;
            if(!a || !a.isActiveAndEnabled || !a.runtimeAnimatorController || a.applyRootMotion ||
                a.updateMode!=AnimatorUpdateMode.Normal || a.layerCount!=1 ||
                a.GetBehaviours<StateMachineBehaviour>().Length!=0) continue;
            var controller=a.runtimeAnimatorController;
            if(!knownClips.TryGetValue(controller,out bool safe))
            {
                safe=true;
                foreach(var clip in controller.animationClips)
                    if(clip && clip.events.Length>0) { safe=false; break; }
                if(!(controller is AnimatorOverrideController)) knownClips[controller]=safe;
            }
            if(safe) poses.Add(new Pose{Anim=a,Owner=enemy});
        }
    }
    static readonly System.Reflection.FieldInfo doorOpen=HarmonyLib.AccessTools.Field(typeof(DoorLock),"isDoorOpened");
    static bool Blocked(Vector3 eye,Vector3 pos)
    {
        if(!Physics.Linecast(eye,pos,out var hit,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) return false;
        var door=hit.collider.GetComponentInParent<DoorLock>();
        return door && doorOpen?.GetValue(door) is bool open && !open;
    }
    void AnimatePoses(Camera cam)
    {
        if(!halfRate.Value || !cam || !Inside(cam))
        {
            if(poses.Count!=0 || poseScan>=0) ClearPoses();
            return;
        }
        if(Time.unscaledTime>=nextEnemies)
        {
            nextEnemies=Time.unscaledTime+3f;
            ClearPoses();
            poseScan=0;
        }
        if(poseScan>=0) FindPoses();
        foreach(var p in poses)
        {
            bool resume=p.Skipped;
            p.Resume();
            var a=p.Anim;
            if(!a || !p.Owner || p.Owner.isEnemyDead || p.Owner.isOutside || a.applyRootMotion || !a.isActiveAndEnabled || !a.isInitialized ||
               p.Owner.inSpecialAnimation || a.speed<=0 || a.IsInTransition(0) ||
               !a.GetCurrentAnimatorStateInfo(0).loop) continue;
            var eye=cam.transform.position;
            var pos=p.Owner.transform.position;
            float sq=(pos-eye).sqrMagnitude;
            if(!Policy.Distant(sq,30) || Time.unscaledTime<p.Check) continue;
            if(!resume && sq>1225 && ((p.Owner.thisEnemyIndex^Time.frameCount)&1)!=0) continue;
            if(!Blocked(eye,pos+Vector3.up*.35f) || !Blocked(eye,pos+Vector3.up) || !Blocked(eye,pos+Vector3.up*1.7f))
            {
                p.Check=Time.unscaledTime+.15f;
                continue;
            }
            if(resume)
            {
                p.Speed=a.speed*2f;
                a.speed=p.Speed; p.Fast=true;
            }
            else
            {
                p.Saved=a.keepAnimatorStateOnDisable;
                a.keepAnimatorStateOnDisable=true;
                a.enabled=false; p.Skipped=true;
            }
        }
    }
}
