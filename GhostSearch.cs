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
    static readonly Func<NetworkObject,List<NetworkBehaviour>> spawnedBehaviours=FixtureGetter();

    static Func<NetworkObject,List<NetworkBehaviour>> FixtureGetter()
    {
        try
        {
            var getter=AccessTools.PropertyGetter(typeof(NetworkObject),"ChildNetworkBehaviours");
            return getter==null ? null : AccessTools.MethodDelegate<Func<NetworkObject,List<NetworkBehaviour>>>(getter);
        }
        catch(Exception) { return null; }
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
                   t==typeof(FlashlightItem) || t==typeof(Turret) || t==typeof(Landmine) || t==typeof(SpikeRoofTrap) ||
                    t.FullName=="BrutalCompanyMinus.Minus.MonoBehaviours.GrabbableLandmine"))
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
        var network=NetworkManager.Singleton;
        if(spawnedBehaviours==null || !network || !network.IsListening || network.SpawnManager==null ||
            !typeof(NetworkBehaviour).IsAssignableFrom(typeof(T))) return Object.FindObjectsOfType<T>();

        // Only network fixtures participate. Read NGO's live list on every query:
        // no stale empty arrays, no per-spawn invalidation or scene-wide searches.
        List<T> matches=null;
        foreach(var net in network.SpawnManager.SpawnedObjectsList)
        {
            if(!net || !net.IsSpawned) continue;
            var children=spawnedBehaviours(net);
            if(children==null) return Object.FindObjectsOfType<T>();
            foreach(var child in children)
                if(child is T item && item && item.gameObject.activeInHierarchy)
                    (matches??=new List<T>()).Add(item);
        }
        if(matches==null) return Array.Empty<T>();
        matches.Sort((a,b)=>a.GetInstanceID().CompareTo(b.GetInstanceID()));
        return matches.ToArray();
    }
}
