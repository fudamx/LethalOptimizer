using System.Collections.Generic;
using UnityEngine;

namespace LethalOptimizer.V1110;

internal sealed class RestingEnemies
{
    sealed class Entry
    {
        public Animator Anim;
        public bool Keep,Paused;
        public readonly List<Collider> Ground=new List<Collider>();
        public void Wake()
        {
            foreach(var c in Ground) if(c) c.enabled=true;
            if(Anim && Paused)
            {
                if(!Anim.enabled) Anim.enabled=true;
                Anim.keepAnimatorStateOnDisable=Keep;
            }
        }
    }

    readonly Dictionary<EnemyAI,Entry> resting=new Dictionary<EnemyAI,Entry>();
    readonly List<EnemyAI> wake=new List<EnemyAI>();
    readonly List<AnimatorClipInfo> clips=new(2);
    readonly List<EnemyAICollisionDetect> hits=new(8);
    readonly List<MonoBehaviour> scripts=new(4);
    int cursor;
    public int Count=>resting.Count;
    public int Triggers;
    bool Physics,Animation;
    public void Configure(bool animation,bool physics)
    {
        if(Physics==physics && Animation==animation) return;
        Clear();
        Animation=animation;
        Physics=physics;
    }
    public void Clear()
    {
        foreach(var item in resting.Values) item.Wake();
        resting.Clear();
        hits.Clear(); scripts.Clear(); clips.Clear();
        Triggers=cursor=0;
    }

    public static bool Finished(Animator a)
    {
        if(!a || !a.isActiveAndEnabled || !a.isInitialized || a.applyRootMotion ||
            a.writeDefaultValuesOnDisable || a.layerCount==0 || a.IsInTransition(0)) return false;
        var state=a.GetCurrentAnimatorStateInfo(0);
        if(state.loop || state.normalizedTime<1.05f) return false;
        for(int i=1;i<a.layerCount;i++)
            if(a.GetLayerWeight(i)>.001f && (a.IsInTransition(i) || a.GetCurrentAnimatorStateInfo(i).loop || a.GetCurrentAnimatorStateInfo(i).normalizedTime<1)) return false;
        return true;
    }

    public void Tick()
    {
        var rm=RoundManager.Instance;
        var list=rm?rm.SpawnedEnemies:null;
        if(list==null || list.Count==0 || (!Physics && !Animation))
        {
            if(resting.Count>0) Clear();
            return;
        }
        foreach(var pair in resting)
        {
            var e=pair.Key;
            var state=pair.Value;
            if(!e || !e.isEnemyDead || e.inSpecialAnimation || !e.isActiveAndEnabled ||
               e.creatureAnimator!=state.Anim || !state.Anim || (Animation && state.Anim.enabled))
                wake.Add(e);
        }
        foreach(var e in wake)
        {
            var state=resting[e];
            Triggers-=state.Ground.Count;
            state.Wake();
            resting.Remove(e);
        }
        wake.Clear();
        int n=System.Math.Min(6,list.Count);
        for(int i=0;i<n;i++)
        {
            if(cursor>=list.Count) cursor=0;
            var e=list[cursor++];
            if(!e || !e.isEnemyDead || e.inSpecialAnimation || !e.isActiveAndEnabled || resting.ContainsKey(e)) continue;
            var a=e.creatureAnimator;
            if(!Finished(a)) continue;
            // Only confirmed, final, non-looping death clips. Never sleep a living AI.
            a.GetCurrentAnimatorClipInfo(0,clips);
            if(clips.Count!=1 || !clips[0].clip || !Policy.DeathClip(e.GetType().Name,clips[0].clip.name)) continue;
            var state=new Entry{Anim=a,Keep=a.keepAnimatorStateOnDisable};
            if(Physics)
            {
                e.GetComponentsInChildren(false,hits);
                foreach(var hit in hits)
                {
                    if(hit.mainScript!=e || !hit.onlyCollideWhenGrounded || hit.alwaysAllowHitting ||
                       hit.canCollideWithEnemies || hit.transform==e.transform) continue;
                    if(!hit.TryGetComponent<Collider>(out var c) || !c.enabled || !c.isTrigger) continue;
                    hit.GetComponents(scripts);
                    if(scripts.Count!=1) continue;
                    state.Ground.Add(c);
                    c.enabled=false;
                    Triggers++;
                }
            }
            if(Animation)
            {
                state.Paused=true;
                a.keepAnimatorStateOnDisable=true;
                a.enabled=false;
            }
            resting.Add(e,state);
            break; // Bound first-time discovery to one settled body per frame.
        }
    }
}
