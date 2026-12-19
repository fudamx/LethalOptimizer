using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    delegate bool AssignVent(RoundManager round,EnemyVent vent,float time);
    AssignVent assign;
    RoundManager planner;
    List<EnemyVent> vents;
    int remaining, plannedFrame;
    float hourStart;
    RoundManager pendingHour;
    int pendingSeed;

    static IEnumerable<CodeInstruction> SeparateHour(IEnumerable<CodeInstruction> instructions)
    {
        var code=new List<CodeInstruction>(instructions);
        var plot=AccessTools.Method(typeof(RoundManager),"PlotOutEnemiesForNextHour");
        int i=code.FindIndex(x=>x.Calls(plot));
        var spawn=AccessTools.Method(typeof(RoundManager),"SpawnEnemiesOutside");
        int outside=code.FindIndex(x=>x.Calls(spawn));
        if(i>0 && i==code.FindLastIndex(x=>x.Calls(plot)) &&
           outside>=0 && outside<i)
        {
            code[i].opcode=OpCodes.Call;
            code[i].operand=AccessTools.Method(typeof(Plugin),nameof(QueueHour));
        }
        return code;
    }

    static void QueueHour(RoundManager r)
    {
        var p=current;
        var s=StartOfRound.Instance;
        if(!p || !p.isActiveAndEnabled || !p.Active(p.slicePlots) || !s || !s.shipHasLanded ||
           !r.IsServer || !r.dungeonFinishedGeneratingForAllPlayers || p.pendingHour || p.planner)
        {
            r.PlotOutEnemiesForNextHour();
            return;
        }
        p.pendingHour=r;
        p.pendingSeed=s.randomMapSeed;
    }

    void FlushHour()
    {
        var r=pendingHour;
        pendingHour=null;
        var s=StartOfRound.Instance;
        if(r && r.IsServer && r.dungeonFinishedGeneratingForAllPlayers && s && s.shipHasLanded && s.randomMapSeed==pendingSeed)
            r.PlotOutEnemiesForNextHour();
    }

    void PatchPlanner()
    {
        try
        {
            assign=AccessTools.MethodDelegate<AssignVent>(AccessTools.Method(typeof(RoundManager),"AssignRandomEnemyToVent"));
            hooks.Patch(AccessTools.Method(typeof(RoundManager),"Update"),prefix:new HarmonyMethod(typeof(Plugin),nameof(ContinuePlot)));
            hooks.Patch(AccessTools.Method(typeof(RoundManager),"PlotOutEnemiesForNextHour"),
                prefix:new HarmonyMethod(typeof(Plugin),nameof(NewPlot)),
                transpiler:new HarmonyMethod(typeof(Plugin),nameof(SplitPlot)));
        }
        catch(Exception e) { Logger.LogWarning("Vent scheduling unavailable: "+e.Message); return; }
        try
        {
            hooks.Patch(AccessTools.Method(typeof(RoundManager),"AdvanceHourAndSpawnNewBatchOfEnemies"),
                transpiler:new HarmonyMethod(typeof(Plugin),nameof(SeparateHour)));
        }
        catch(Exception e) { Logger.LogWarning("Hourly scheduling unavailable: "+e.Message); }
    }

    // Only split the known vanilla loop after it has committed a successful assignment.
    static IEnumerable<CodeInstruction> SplitPlot(IEnumerable<CodeInstruction> instructions,MethodBase __originalMethod)
    {
        var code=new List<CodeInstruction>(instructions);
        var locals=__originalMethod.GetMethodBody().LocalVariables;
        int i=code.FindLastIndex(op=>op.Calls(AccessTools.Method(typeof(List<int>),"Add")));
        if(i<2 || i+8>=code.Count || locals.Count<7 || locals[0].LocalType!=typeof(List<EnemyVent>) ||
            locals[2].LocalType!=typeof(int) || locals[3].LocalType!=typeof(float) || locals[6].LocalType!=typeof(int) ||
            !code[i-2].LoadsField(AccessTools.Field(typeof(RoundManager),"enemySpawnTimes")) ||
            code[i+1].opcode!=OpCodes.Ldloc_S || !(code[i+1].operand is LocalBuilder load) || load.LocalIndex!=6 || code[i+2].opcode!=OpCodes.Ldc_I4_1 ||
            code[i+3].opcode!=OpCodes.Add || code[i+4].opcode!=OpCodes.Stloc_S || !(code[i+4].operand is LocalBuilder store) || store.LocalIndex!=6 ||
            code[i+6].opcode!=OpCodes.Ldloc_2 || code[i+7].opcode!=OpCodes.Blt ||
            !code.Exists(op=>op.Calls(AccessTools.Method(typeof(RoundManager),"AssignRandomEnemyToVent"))))
            return code;
        code.InsertRange(i+1,new[]{
            new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Ldloc_0),
            new CodeInstruction(OpCodes.Ldloc_3),new CodeInstruction(OpCodes.Ldloc_2),
            new CodeInstruction(OpCodes.Ldloc_S,code[i+1].operand),
            CodeInstruction.Call(typeof(Plugin),nameof(DeferPlot)),
            new CodeInstruction(OpCodes.Stloc_2)
        });
        return code;
    }

    static void NewPlot(RoundManager __instance)
    {
        if(current && current.pendingHour==__instance) current.pendingHour=null;
        if(current && current.planner==__instance) current.EndPlanning();
    }

    static int DeferPlot(RoundManager r,List<EnemyVent> free,float start,int count,int index)
    {
        var p=current;
        if(index!=0 || count<=1 || !p || !p.isActiveAndEnabled || !p.Active(p.slicePlots) || !r.IsServer ||
            !r.dungeonFinishedGeneratingForAllPlayers || !StartOfRound.Instance.shipHasLanded) return count;
        p.planner=r;
        p.vents=free;
        p.remaining=count-1;
        p.hourStart=start;
        p.plannedFrame=Time.frameCount;
        return 0;
    }

    static bool ContinuePlot(RoundManager __instance)
    {
        var p=current;
        if(!p) return true;
        if(p.pendingHour==__instance) p.FlushHour();
        if(p.planner!=__instance) return true;
        var r=__instance;
        if(!r.IsServer || !r.dungeonFinishedGeneratingForAllPlayers || !StartOfRound.Instance || !StartOfRound.Instance.shipHasLanded)
        {
            p.EndPlanning();
            return true;
        }
        if(p.plannedFrame==Time.frameCount) return false;
        p.plannedFrame=Time.frameCount;
        try
        {
            int time=r.EnemySpawnRandom.Next((int)(10f+p.hourStart),(int)(r.timeScript.lengthOfHours*r.hourTimeBetweenEnemySpawnBatches+p.hourStart));
            int index=r.EnemySpawnRandom.Next(p.vents.Count);
            var vent=p.vents[index];
            if(vent && !vent.occupied && p.assign(r,vent,time))
            {
                p.vents.RemoveAt(index);
                r.enemySpawnTimes.Add(time);
                if(--p.remaining>0) return false;
            }
        }
        catch(Exception e) { p.Logger.LogWarning("Vent assignment interrupted: "+e.Message); }
        p.EndPlanning();
        return true;
    }

    void EndPlanning()
    {
        if(planner) planner.enemySpawnTimes.Sort();
        planner=null;
        vents=null;
        remaining=0;
    }
}
