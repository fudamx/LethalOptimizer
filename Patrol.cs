using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    const float PatrolStep=1f/15;
    readonly Dictionary<EnemyAI,float> patrols=new();
    int skippedIntervals,blockedRays;
    // Explicit allow-list. A modded subclass may use state zero for an attack.
    bool SafePatrol(EnemyAI e)
    {
        if(!traced || !mapped || !round || !e || e.currentBehaviourStateIndex!=0 ||
           e.isEnemyDead || e.isOutside || e.targetPlayer || e.movingTowardsTargetPlayer ||
           e.stunNormalizedTimer>0 || e.inSpecialAnimation) return false;
        if(e.GetType()==typeof(HoarderBugAI))
        {
            var h=(HoarderBugAI)e;
            if(h.angryTimer>0 || h.angryAtPlayer || h.targetItem || h.heldItem!=null ||
               h.watchingPlayer || h.watchingPlayerNearPosition || h.lookingAtPositionOfInterest ||
               h.searchForPlayer.inProgress || !h.searchForItems.inProgress) return false;
        }
        else if(e.GetType()==typeof(CrawlerAI))
        {
            var a=(CrawlerAI)e;
            if(a.noticePlayerTimer>0 || a.currentlyHeldBody || !a.searchForPlayers.inProgress) return false;
        }
        else return false;
        var pos=e.transform.position;
        var local=GameNetworkManager.Instance.localPlayerController;
        if(!local || !local.isPlayerControlled || local.isPlayerDead || !local.isInsideFactory ||
           round.activeCamera!=local.gameplayCamera ||
           (local.gameplayCamera.transform.position-portalEye).sqrMagnitude>.04f) return false;
        // The visibility graph has one source. Fail open for other active players.
        foreach(var player in round.allPlayerScripts)
            if(player && player!=local && player.isPlayerControlled && !player.isPlayerDead) return false;
        float sq=(local.transform.position-pos).sqrMagnitude;
        if(sq<=784f) return false;
        bool found=false;
        foreach(var c in cells.Values)
        {
            if(c.Bounds.SqrDistance(pos)>1) continue;
            if(!Policy.Patrol(e.currentBehaviourStateIndex,sq,c.Closed)) return false;
            foreach(var d in c.Doors) if((d.Base-pos).sqrMagnitude<25) return false;
            found=true;
        }
        if(!found) return false;
        foreach(var edge in locks)
            if(edge.Shut && (!edge.Lock || !edge.Lock.isActiveAndEnabled || opened(edge.Lock))) return false;
        return true;
    }

    // Shift the first crowded patrol tick by at most one frame. Do not skip a query,
    // modify the destination, or delay any synchronous CalculatePath caller.
    readonly HashSet<EnemyAI> phased=new();
    int intervalFrame=-1;
    static void PhasePatrol(EnemyAI __instance,ref float ___updateDestinationInterval)
    {
        if(___updateDestinationInterval>=0) return;
        var p=current;
        if(!p || !p.landed || !p.master.Value || !p.portalAI.Value || !__instance.IsOwner ||
           __instance.isEnemyDead || __instance.currentBehaviourStateIndex!=0 ||
           !(__instance is HoarderBugAI || __instance is CrawlerAI)) return;
        int frame=Time.frameCount;
        bool crowded=p.intervalFrame==frame;
        p.intervalFrame=frame;
        if(!crowded || ((__instance.thisEnemyIndex^frame)&1)==0 || p.phased.Contains(__instance) ||
           !p.SafePatrol(__instance)) return;
        var eye=p.round.activeCamera.transform.position;
        if(!Physics.Linecast(eye,__instance.transform.position+Vector3.up,256,QueryTriggerInteraction.Ignore)) return;
        p.phased.Add(__instance);
        ___updateDestinationInterval=0f;
    }

    static IEnumerable<CodeInstruction> PatrolCalls(IEnumerable<CodeInstruction> code)
    {
        var tick=AccessTools.Method(typeof(EnemyAI),"DoAIInterval");
        var limited=AccessTools.Method(typeof(Plugin),nameof(PatrolTick));
        foreach(var op in code)
        {
            if(op.Calls(tick)) { op.opcode=OpCodes.Call; op.operand=limited; }
            yield return op;
        }
    }
    static void PatrolTick(EnemyAI e)
    {
        var p=current;
        // Vanilla uses up to 15 ms random jitter. Do not touch slower intervals.
        if(p && p.master.Value && p.landed && p.portalAI.Value && e.AIIntervalTime<PatrolStep+.015f)
        {
            if(p.SafePatrol(e))
            {
                if(p.patrols.TryGetValue(e,out float next) && Time.time<next)
                { p.skippedIntervals++; return; }
                p.patrols[e]=Time.time+PatrolStep;
            }
            else p.patrols.Remove(e);
        }
        e.DoAIInterval();
    }
}
