using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace LethalOptimizer.V1110;
public sealed partial class Plugin
{
    readonly Dictionary<(Transform,string),Transform> boneCache=new();
    static void NewRigPose()
    {
        // A rig can be rebound without destroying its old bones, even in one frame.
        if(current) current.boneCache.Clear();
    }
    static Transform CachedFind(Transform root,string path)
    {
        if(!current || !current.ready || !current.Use(current.bones)) return root.Find(path);
        // Only memoize repeated lookups during the current pose evaluation.
        var key=(root,path);
        if(current.boneCache.TryGetValue(key,out var t) && t && t.IsChildOf(root)) return t;
        t=root.Find(path);
        if(t) current.boneCache[key]=t;
        return t;
    }
    static IEnumerable<CodeInstruction> CachePaths(IEnumerable<CodeInstruction> code)
    {
        var find=AccessTools.Method(typeof(Transform),"Find",new[]{typeof(string)});
        foreach(var c in code)
        {
            if(c.Calls(find)) { c.opcode=OpCodes.Call; c.operand=AccessTools.Method(typeof(Plugin),nameof(CachedFind)); }
            yield return c;
        }
    }
    // Scope filtering to vanilla generation sites. Avoid changing the global logger,
    // error/warning calls, or the random draws and other arguments evaluated at the site.
    static IEnumerable<CodeInstruction> GenerationLogs(IEnumerable<CodeInstruction> code)
    {
        var log=AccessTools.Method(typeof(Debug),nameof(Debug.Log),new[]{typeof(object)});
        var filter=AccessTools.Method(typeof(Plugin),nameof(GenerationTrace));
        foreach(var c in code)
        {
            if(c.Calls(log)) c.operand=filter;
            yield return c;
        }
    }
    static void GenerationTrace(object message)
    {
        var p=current;
        if(!p || !p.master.Value || !p.paceGeneration.Value || !p.Use(p.throttle) ||
           message is not string text || !Policy.NoisyPrediction(text))
            Debug.Log(message);
    }

    static bool TextChanged(TMPro.TMP_Text __instance,string value) =>
        !current || !current.ready || current.AllowText(__instance,value);
    static readonly object gate=new();
    static string last;
    static int stamp;
    static bool LogOnce(object __0)
    {
        if(__0 is string line && (line=="Flickering lights" || line=="Flickering flashlights")) return GhostInfo(line);
        if(!( __0 is string text) || ReferenceEquals(current,null) || !current.ready || !current.Use(current.throttle)) return true;
        lock(gate)
        {
            int now=System.Environment.TickCount;
            if(last==text && unchecked((uint)(now-stamp))<1000) return false;
            last=text; stamp=now; return true;
        }
    }
    // TraumaWorld.Extract copies the current suit, including the temporary stain
    // overlay. SuitAlbedo.Close destroys that overlay and its composite texture.
    // Hand only the detached suit slots back to the original before that happens.
    static void ReleaseSuit(Material ___surface, Material ___original)
    {
        if(!___surface || !___original || ___surface==___original) return;
        foreach(var part in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include,FindObjectsSortMode.None))
        {
            if(!part || !Presets.DetachedSuit(part.name)) continue;
            var slots=part.sharedMaterials;
            bool changed=false;
            for(int i=0;i<slots.Length;i++)
                if(slots[i]==___surface)
                {
                    slots[i]=___original;
                    changed=true;
                }
            if(changed) part.sharedMaterials=slots;
        }
    }

    void EngineHooks()
    {
        try
        {
            hooks.Patch(AccessTools.Method(typeof(Debug),"Log",new[]{typeof(object)}),prefix:new HarmonyMethod(typeof(Plugin),nameof(LogOnce)));
            hooks.Patch(AccessTools.PropertySetter(typeof(TMPro.TMP_Text),"text"),prefix:new HarmonyMethod(typeof(Plugin),nameof(TextChanged)));
        }
        catch(System.Exception e){ Logger.LogWarning(e.Message); }
        try
        {
            var suit=AccessTools.TypeByName("LethalTrauma.SuitAlbedo");
            if(suit!=null && AccessTools.Field(suit,"surface")?.FieldType==typeof(Material) &&
               AccessTools.Field(suit,"original")?.FieldType==typeof(Material) &&
               AccessTools.Method(suit,"Close",System.Type.EmptyTypes) is { } close)
                hooks.Patch(close,prefix:new HarmonyMethod(typeof(Plugin),nameof(ReleaseSuit)));
        }
        catch(System.Exception e){ Logger.LogWarning(e.Message); }
        InstallCheckCache();
        InstallPacingHooks();
        InstallFsrHooks();
        var rig=AccessTools.TypeByName("LethalTrauma.Rig");
        if(rig==null) return;
        foreach(var name in new[]{"Prone","LockMissing","CrawlPose","TrailLeg"})
        {
            try
            {
                var m=AccessTools.Method(rig,name);
                if(m!=null) hooks.Patch(m,prefix:new HarmonyMethod(typeof(Plugin),nameof(NewRigPose)),transpiler:new HarmonyMethod(typeof(Plugin),nameof(CachePaths)));
            }
            catch(System.Exception e){Logger.LogWarning(e.Message);}
        }
    }
}
