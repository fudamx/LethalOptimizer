using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace LethalOptimizer.V160;
public sealed partial class Plugin
{
    readonly Dictionary<(Transform,string),Transform> boneCache=new();
    static Transform CachedFind(Transform root,string path)
    {
        if(!current || !current.ready || !current.Use(current.bones)) return root.Find(path);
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
    static bool TextChanged(TMPro.TMP_Text __instance,string value) =>
        !current || !current.ready || current.AllowText(__instance,value);
    static readonly object gate=new();
    static string last;
    static int stamp;
    static bool LogOnce(object __0)
    {
        if(!( __0 is string text) || ReferenceEquals(current,null) || !current.ready || !current.Use(current.throttle)) return true;
        lock(gate)
        {
            int now=System.Environment.TickCount;
            if(last==text && unchecked((uint)(now-stamp))<1000) return false;
            last=text; stamp=now; return true;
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
        var visor=AccessTools.TypeByName("LethalTrauma.Visor");
        if(visor!=null && AccessTools.Method(visor,"Show")?.GetParameters().Length==4)
            Hook(visor,"Show",nameof(VitalsRefresh));
        var rig=AccessTools.TypeByName("LethalTrauma.Rig");
        if(rig==null) return;
        foreach(var name in new[]{"Prone","LockMissing","CrawlPose","TrailLeg"})
        {
            try
            {
                var m=AccessTools.Method(rig,name);
                if(m!=null) hooks.Patch(m,transpiler:new HarmonyMethod(typeof(Plugin),nameof(CachePaths)));
            }
            catch(System.Exception e){Logger.LogWarning(e.Message);}
        }
    }
}
