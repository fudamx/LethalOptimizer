using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using DunGen;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Clock=System.Diagnostics.Stopwatch;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> preserveFan,hostOnly,pauseDoors;
    readonly Dictionary<Light,ShadowUpdateMode> entranceSpots=new();
    bool ProtectedFan(Animator a)=>preserveFan.Value && Policy.Fan(a.name);
    bool EntranceHall(Tile tile)
    {
        if(!preserveFan.Value || !tile.name.StartsWith("StartRoom",StringComparison.Ordinal)) return false;
        foreach(var a in roomAnimators)
            if(a && ProtectedFan(a)) return true;
        return false;
    }
    bool ProtectSpot(Light light)
    {
        if((light.type!=LightType.Spot && light.type!=LightType.Point) || !light.TryGetComponent<HDAdditionalLightData>(out var hd) ||
            (light.shadows==LightShadows.None && !limited.ContainsKey(light))) return false;
        entranceSpots.TryAdd(light,hd.shadowUpdateMode);
        if(hd.shadowUpdateMode!=ShadowUpdateMode.EveryFrame) hd.shadowUpdateMode=ShadowUpdateMode.EveryFrame;
        return true;
    }
    void RestoreEntrance()
    {
        foreach(var pair in entranceSpots)
            if(pair.Key && pair.Key.TryGetComponent<HDAdditionalLightData>(out var hd) &&
               hd.shadowUpdateMode==ShadowUpdateMode.EveryFrame && pair.Value!=hd.shadowUpdateMode)
                hd.shadowUpdateMode=pair.Value;
        entranceSpots.Clear();
    }

    double pauseUntil;
    int firstIndexFrame;
    bool HoldIndex()
    {
        if(Policy.Pause(pauseDoors.Value,Time.realtimeSinceStartupAsDouble,pauseUntil)) return true;
        var rm=RoundManager.Instance;
        if(!rm) return true;
        if(rm.dungeonIsGenerating || (rm.dungeonGenerator && rm.dungeonGenerator.Generator.IsGenerating)) return true;
        return preIndex && (Time.frameCount<firstIndexFrame || (rm.IsServer && !rm.dungeonFinishedGeneratingForAllPlayers));
    }

    static void WatchOpening(StartOfRound __instance,ref IEnumerator __result)
    {
        if(current) __result=current.LandingDoors(__instance,__result);
    }
    IEnumerator LandingDoors(StartOfRound ship,IEnumerator source)
    {
        bool signalled=false;
        try
        {
            while(true)
            {
                bool closed=!signalled && ship && ship.shipDoorsAnimator && ship.shipDoorsAnimator.GetBool("Closed");
                bool more=source.MoveNext();
                if(closed && ship && ship.shipDoorsAnimator && !ship.shipDoorsAnimator.GetBool("Closed"))
                {
                    signalled=true;
                    if(master.Value && pauseDoors.Value) pauseUntil=Time.realtimeSinceStartupAsDouble+4;
                }
                if(!more) yield break;
                yield return source.Current;
            }
        }
        finally { (source as IDisposable)?.Dispose(); }
    }

    bool SkipClient()
    {
        var net=NetworkManager.Singleton;
        return net && master.Value && Policy.ClientSkip(hostOnly.Value,net.IsListening,net.IsServer,net.IsClient);
    }
    // Only defer calls from this server coroutine. Preserve the final yield before the RPC.
    RoundManager loading;
    bool pendingPropsSpawn, pendingFloor;
    static bool QueueSynced(RoundManager __instance)
    {
        if(!current || current.loading!=__instance || !__instance.IsServer || !__instance.currentLevel.spawnEnemiesAndScrap) return true;
        current.pendingPropsSpawn=true;
        return false;
    }
    static bool QueueFloor(RoundManager __instance)
    {
        if(!current || current.loading!=__instance || !current.pendingPropsSpawn) return true;
        current.pendingFloor=true;
        return false;
    }

    static bool Spawnable(GameObject prefab)=>prefab && prefab.TryGetComponent<NetworkObject>(out _);

    // Same InstanceID order as vanilla. Leave individual NetworkObject.Spawn calls intact.
    IEnumerator SpawnGroups(RoundManager rm)
    {
        rm.spawnedSyncedObjects.Clear();
        var markers=UnityEngine.Object.FindObjectsByType<SpawnSyncedObject>(FindObjectsSortMode.InstanceID);
        rm.mapPropsContainer=GameObject.FindGameObjectWithTag("MapPropsContainer");
        var bounds=GameObject.FindGameObjectWithTag("SpecialStartRoomBounds");
        if(bounds) rm.startRoomSpecialBounds=bounds.GetComponent<Collider>();
        yield return null;
        var clock=Clock.StartNew();
        int placed=0;
        foreach(var marker in markers)
        {
            if(!rm || !rm.IsServer || !rm.mapPropsContainer) yield break;
            if(!marker || !marker.spawnPrefab) continue;
            GameObject go=null;
            NetworkObject net=null;
            try
            {
                if(!Spawnable(marker.spawnPrefab))
                    Logger.LogWarning($"Skipped non-network prefab {marker.spawnPrefab.name}");
                else
                {
                    var t=marker.transform;
                    go=Instantiate(marker.spawnPrefab,t.position,t.rotation,rm.mapPropsContainer.transform);
                    if(!go || !go.TryGetComponent(out net)) throw new InvalidOperationException("Missing NetworkObject on clone");
                    net.Spawn(true);
                    if(!net || !net.IsSpawned) throw new InvalidOperationException("Spawn was cancelled");
                    rm.spawnedSyncedObjects.Add(go);
                }
            }
            catch(Exception e)
            {
                Logger.LogWarning("Skipping failed map object: "+e.Message);
                if(net && net.IsSpawned)
                {
                    try { net.Despawn(true); }
                    catch(Exception rollback) { Logger.LogError(rollback); throw; }
                }
                else if(go) Destroy(go);
            }
            if(++placed>=4 || clock.Elapsed.TotalMilliseconds>=Policy.DungeonMs)
            {
                yield return null;
                placed=0;
                clock.Restart();
            }
        }
    }
    bool pendingMap;
    static void SplitServer(RoundManager __instance,ref IEnumerator __result)
    {
        if(current && current.master.Value && current.paceGeneration.Value && __instance.IsServer)
            __result=current.ServerSteps(__instance,__result);
    }
    static bool QueueMap(RoundManager __instance)
    {
        if(!current || current.loading!=__instance || !__instance.IsServer) return true;
        current.pendingMap=true;
        return false;
    }
    IEnumerator ServerSteps(RoundManager rm,IEnumerator source)
    {
        if(hasLoader && loader.Value && rm.currentLevel && rm.currentLevel.spawnEnemiesAndScrap)
        {
            float deadline=Time.realtimeSinceStartup+15;
            while(rm && rm.IsServer && Time.realtimeSinceStartup<deadline &&
                  !UnityEngine.Object.FindFirstObjectByType<DunGen.RuntimeDungeon>())
                yield return new WaitForSecondsRealtime(.1f);
            if(!rm || !rm.IsServer) yield break;
        }
        try
        {
            while(true)
            {
                loading=rm;
                pendingPropsSpawn=pendingFloor=pendingMap=false;
                bool more;
                try { more=source.MoveNext(); }
                finally { loading=null; }
                if(pendingPropsSpawn)
                {
                    pendingPropsSpawn=false;
                    yield return SpawnGroups(rm);
                    yield return null;
                    if(!rm || !rm.IsServer) yield break;
                    if(pendingFloor)
                    {
                        loading=rm;
                        try { rm.GeneratedFloorPostProcessing(); }
                        finally { loading=null; }
                    }
                }
                if(pendingMap)
                {
                    pendingMap=false;
                    yield return null;
                    if(!rm || !rm.IsServer) yield break;
                    rm.SpawnMapObjects();
                }
                if(!more) yield break;
                yield return source.Current;
            }
        }
        finally { (source as IDisposable)?.Dispose(); }
    }

    // DunGen's stopwatch normally includes the entire frame spent suspended.
    static readonly System.Reflection.FieldInfo timerField=AccessTools.Field(typeof(DungeonGenerator),"yieldTimer");
    Clock Timer(DungeonGenerator generator)=>paceGeneration.Value ? timerField?.GetValue(generator) as Clock : null;
    // Do not submit every variant of an unfinished room before DunGen selects props.
    // Bind only during FromProxy, never while gameplay or another generator runs.
    readonly List<Renderer> construction=new(8192);
    readonly List<Renderer> tileRenderers=new(128);
    readonly List<Light> tileLamps=new(16);
    readonly List<Behaviour> constructionLights=new(2048);
    readonly List<DecalProjector> tileDecals=new(32);
    void HideConstruction(Dungeon dungeon,Tile tile,int count,int total)
    {
        if(!isActiveAndEnabled || !tile || dungeon!=doorOwner || !master.Value || !paceGeneration.Value) return;
        tile.GetComponentsInChildren(false,tileRenderers);
        foreach(var r in tileRenderers)
        {
            if(!r || r.forceRenderingOff || !r.enabled) continue;
            construction.Add(r);
            r.forceRenderingOff=true;
        }
        tileRenderers.Clear();
        tile.GetComponentsInChildren(false,tileLamps);
        foreach(var light in tileLamps)
        {
            if(!light || !light.enabled) continue;
            constructionLights.Add(light);
            light.enabled=false;
        }
        tileLamps.Clear();
        tile.GetComponentsInChildren(false,tileDecals);
        foreach(var decal in tileDecals)
        {
            if(!decal || !decal.enabled) continue;
            constructionLights.Add(decal);
            decal.enabled=false;
        }
        tileDecals.Clear();
    }
    void RestoreVisibility()
    {
        RestoreGenerationCulledObjects();
        RestorePortalCulledRooms();
    }
    void RestoreGenerationCulledObjects(int limit=int.MaxValue)
    {
        while(construction.Count!=0 && limit-- > 0)
        {
            int i=construction.Count-1;
            var r=construction[i];
            construction.RemoveAt(i);
            if(r && r.forceRenderingOff) r.forceRenderingOff=false;
        }
        while(constructionLights.Count!=0 && limit-- > 0)
        {
            int i=constructionLights.Count-1;
            var light=constructionLights[i];
            constructionLights.RemoveAt(i);
            if(light && !light.enabled) light.enabled=true;
        }
    }
    IEnumerator RevealSteps()
    {
        var clock=Clock.StartNew();
        while(construction.Count!=0 || constructionLights.Count!=0)
        {
            RestoreGenerationCulledObjects(128);
            if(clock.Elapsed.TotalMilliseconds>=1)
            {
                yield return null;
                clock.Restart();
            }
        }
    }
    Dungeon doorOwner;
    List<object[]> doorQueue;
    static bool QueueDoor(Dungeon __instance,object[] __args)
    {
        if(!current || current.doorQueue==null || current.doorOwner!=__instance) return true;
        current.doorQueue.Add(__args);
        return false;
    }
}
