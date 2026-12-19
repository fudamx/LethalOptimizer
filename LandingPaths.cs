using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> reuseLandingPaths;
    // ChooseLandingPosition is synchronous. Never reuse paths between calls, even in one frame.
    [System.ThreadStatic] static EnemyAI landingOwner;
    [System.ThreadStatic] static Dictionary<Vector3,bool> landingResults;
    long savedLandingQueries;

    void PatchLandingPaths()
    {
        try
        {
            var choose=AccessTools.Method(typeof(RadMechAI),"ChooseLandingPosition");
            var farthest=AccessTools.Method(typeof(EnemyAI),"ChooseFarthestNodeFromPosition");
            if(choose==null || farthest==null) return;
            hooks.Patch(farthest,transpiler:new HarmonyMethod(typeof(Plugin),nameof(LandingChecks)));
            hooks.Patch(choose,prefix:new HarmonyMethod(typeof(Plugin),nameof(BeginLandingCheck)),
                finalizer:new HarmonyMethod(typeof(Plugin),nameof(EndLandingCheck)));
        }
        catch(System.Exception e) { Logger.LogWarning("Old Bird path reuse unavailable: "+e.Message); }
    }

    static void BeginLandingCheck(RadMechAI __instance,out EnemyAI __state)
    {
        __state=landingOwner;
        landingOwner=null;
        if(!current || !current.isActiveAndEnabled || !current.Active(current.reuseLandingPaths) ||
           !__instance || !__instance.agent || !__instance.agent.isOnNavMesh) return;
        landingResults??=new Dictionary<Vector3,bool>(128);
        landingResults.Clear();
        landingOwner=__instance;
    }

    static void EndLandingCheck(EnemyAI __state)
    {
        landingResults?.Clear();
        landingOwner=__state;
    }

    static IEnumerable<CodeInstruction> LandingChecks(IEnumerable<CodeInstruction> instructions)
    {
        var original=AccessTools.Method(typeof(EnemyAI),"PathIsIntersectedByLineOfSight",
            new[]{typeof(Vector3),typeof(bool),typeof(bool),typeof(bool)});
        var code=new List<CodeInstruction>(instructions);
        if(original==null) return code;
        int i=code.FindIndex(x=>x.Calls(original));
        if(i>=0 && code.FindLastIndex(x=>x.Calls(original))==i)
        {
            code[i].opcode=OpCodes.Call;
            code[i].operand=AccessTools.Method(typeof(Plugin),nameof(LandingPath));
        }
        return code;
    }

    static bool LandingPath(EnemyAI e,Vector3 position,bool distance,bool avoid,bool los)
    {
        if(!ReferenceEquals(landingOwner,e) || distance || avoid || los)
            return e.PathIsIntersectedByLineOfSight(position,distance,avoid,los);
        if(landingResults.TryGetValue(position,out var blocked))
        {
            current.savedLandingQueries++;
            return blocked;
        }
        return landingResults[position]=e.PathIsIntersectedByLineOfSight(position,false,false,false);
    }
}
