using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> settledBodies,deadContacts,quietSources,navDiagnostics;
    readonly RestingEnemies corpses=new();
    readonly Dictionary<int,float> navReport=new();

    void ClearCrowd()
    {
        corpses.Clear();
        navReport.Clear();
    }

    void CrowdTick()
    {
        bool active=master.Value && landed;
        corpses.Configure(active && settledBodies.Value,active && deadContacts.Value);
        if(active) corpses.Tick();
    }

    void InstallCrowdHooks()
    {
        if(hasMirage)
        {
            try
            {
                var t=AccessTools.TypeByName("Mirage.Unity.MimicVoice+MimicVoice");
                var m=t?.GetMethod("LateUpdate",AccessTools.all);
                // Only replace the known one-assignment implementation.
                if(m!=null && t.GetField("voicePlayback",AccessTools.all)?.FieldType==typeof(GameObject))
                {
                    // HarmonyX exposes a framework ILGenerator parameter absent from Unity's netstandard facade.
                    var read=typeof(PatchProcessor).GetMethods().First(x=>x.Name=="GetOriginalInstructions" &&
                        x.IsStatic && x.GetParameters().Length==2 && x.GetParameters()[1].IsOptional);
                    var original=(IEnumerable<CodeInstruction>)read.Invoke(null,new object[]{m,null});
                    var ops=original.Where(i=>i.opcode!=OpCodes.Nop).ToArray();
                    if(ops.Length==8 && ops[0].opcode==OpCodes.Ldarg_0 && ops[1].LoadsField(AccessTools.Field(t,"voicePlayback")) &&
                        ops[2].Calls(AccessTools.PropertyGetter(typeof(GameObject),"transform")) && ops[3].opcode==OpCodes.Ldarg_0 &&
                        ops[4].Calls(AccessTools.PropertyGetter(typeof(Component),"transform")) &&
                        ops[5].Calls(AccessTools.PropertyGetter(typeof(Transform),"position")) &&
                        ops[6].Calls(AccessTools.PropertySetter(typeof(Transform),"position")) && ops[7].opcode==OpCodes.Ret)
                        hooks.Patch(m,prefix:new HarmonyMethod(typeof(Plugin),nameof(VoicePosition)));
                }
            }
            catch(System.Exception e) { Logger.LogWarning("Mirage position guard: "+e.Message); }
        }
        try
        {
            hooks.Patch(AccessTools.Method(typeof(EnemyAI),"DoAIInterval"),
                transpiler:new HarmonyMethod(typeof(Plugin),nameof(NavigationDiagnostics)));
        }
        catch(System.Exception e) { Logger.LogWarning("Navigation diagnostics: "+e.Message); }
    }

    static bool VoicePosition(Component __instance,GameObject ___voicePlayback)
    {
        if(!current || !current.isActiveAndEnabled || !current.master.Value || !current.mirage.Value || !___voicePlayback) return true;
        var child=___voicePlayback.transform;
        return child.parent!=__instance.transform || child.localPosition.sqrMagnitude>0.00000001f;
    }

    // Leave the game's destination checks, SyncPositionToClients and AI timers untouched.
    static IEnumerable<CodeInstruction> NavigationDiagnostics(IEnumerable<CodeInstruction> source)
    {
        var ops=source.ToList();
        var error=AccessTools.Method(typeof(Debug),"LogError",new[]{typeof(object),typeof(Object)});
        if(ops.Count(i=>i.Calls(error))!=1 || !ops.Any(i=>i.operand is string s && s.Contains("Agent not on nav mesh when trying to set destination"))) return ops;
        var call=ops.First(i=>i.Calls(error));
        call.operand=AccessTools.Method(typeof(Plugin),nameof(NavigationError));
        return ops;
    }

    static void NavigationError(object message,Object context)
    {
        if(current && current.isActiveAndEnabled && current.master.Value && current.navDiagnostics.Value && context &&
           message is string text && text.Contains("Agent not on nav mesh when trying to set destination"))
        {
            int id=context.GetInstanceID();
            float now=Time.unscaledTime;
            if(current.navReport.TryGetValue(id,out var until) && now<until) return;
            current.navReport[id]=now+10;
        }
        Debug.LogError(message,context);
    }
}
