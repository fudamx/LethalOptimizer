using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using Object=UnityEngine.Object;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> ghostSearch;
    readonly Dictionary<string,int> ghostMessages=new();
    static bool GhostInfo(object __0)
    {
        var p=current;
        if(ReferenceEquals(p,null) || !p.landed || !p.Active(p.ghostSearch) ||
           __0 is not string text || !Policy.GhostMessage(text)) return true;
        lock(p.ghostMessages)
        {
            int now=Environment.TickCount;
            if(p.ghostMessages.TryGetValue(text,out int stamp) && unchecked((uint)(now-stamp))<3500) return false;
            p.ghostMessages[text]=now;
            return true;
        }
    }
    readonly Dictionary<Type,(float until,Array items)> fixtureLookups=new();
    int lookupHits, lookupMisses;

    static void InvalidateFixtures()
    {
        if(current && current.fixtureLookups.Count!=0) current.fixtureLookups.Clear();
    }

    // Only inspected BCM and flickering-light call sites, never Unity's global find API.
    // Keep InstanceID order: the ghost consumes RNG per fixture on each peer.
    static float GhostInterval(float delay)=>current && current.Active(current.ghostRate) ? Policy.GhostDelay(delay) : delay;

    static IEnumerable<CodeInstruction> GhostSearches(IEnumerable<CodeInstruction> code)
    {
        foreach(var op in code)
        {
            if(op.opcode==OpCodes.Call && op.operand is MethodInfo m && m.DeclaringType==typeof(Object) &&
               m.IsGenericMethod && m.GetParameters().Length==0)
            {
                var t=m.GetGenericArguments()[0];
                if(m.Name=="FindObjectsOfType" && (t==typeof(DoorLock) || t==typeof(TerminalAccessibleObject) ||
                   t==typeof(FlashlightItem) || t==typeof(Turret) || t==typeof(Landmine) || t==typeof(SpikeRoofTrap)))
                    op.operand=AccessTools.Method(typeof(Plugin),nameof(GhostTargets)).MakeGenericMethod(t);
                else if(m.Name=="FindObjectOfType" && t==typeof(BreakerBox))
                    op.operand=AccessTools.Method(typeof(Plugin),nameof(GhostBreaker));
            }
            yield return op;
            if(op.opcode==OpCodes.Ldsfld && op.operand is FieldInfo field &&
                field.Name=="ghostCrazyActionInterval" && field.FieldType==typeof(float))
                yield return CodeInstruction.Call(typeof(Plugin),nameof(GhostInterval));
        }
    }

    static BreakerBox GhostBreaker()
    {
        var p=current;
        if(!p || !p.landed || !p.Active(p.ghostSearch)) return Object.FindObjectOfType<BreakerBox>();
        var boxes=GhostTargets<BreakerBox>();
        return boxes.Length>0 ? boxes[0] : null;
    }

    static T[] GhostTargets<T>() where T:Component
    {
        var p=current;
        if(!p || !p.landed || !p.Active(p.ghostSearch)) return Object.FindObjectsOfType<T>();
        float now=Time.unscaledTime;
        if(p.fixtureLookups.TryGetValue(typeof(T),out var cached) && now<cached.until)
        {
            var items=(T[])cached.items;
            bool valid=true;
            foreach(var item in items)
                if(!item || !item.gameObject.activeInHierarchy) { valid=false; break; }
            if(valid)
            {
                p.lookupHits++;
                return (T[])items.Clone();
            }
        }
        p.lookupMisses++;
        p.fixtureLookups.Remove(typeof(T));
        var found=Object.FindObjectsOfType<T>(true);
        foreach(var item in found)
        {
            var net=item ? item.GetComponentInParent<NetworkObject>() : null;
            if(!net || !net.IsSpawned || !item.gameObject.activeInHierarchy)
                return Array.FindAll(found,x=>x && x.gameObject.activeInHierarchy);
        }
        if(found.Length!=0) p.fixtureLookups[typeof(T)]=(now+3.5f,found);
        return (T[])found.Clone();
    }
}
