using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using DunGen;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Unity.AI.Navigation;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> paceGeneration,asyncNav,sliceGeneration;
    int physicsSlices,postYields,navReused,navBuilt;
    NavMeshSurface requestedNav,preparedSurface;
    NavMeshData preparedData;
    int preparedFrame,preparedMask;
    bool allowAdapter,consumeBake;

    void InitGeneration()
    {
        ConfigEntry<bool> Flag(string name,string help)=>Config.Bind(Sections.Group("Generation",name),name,true,help);
        paceGeneration=Flag("OptimizeDungeonGenerationPacing","Use DunGen asynchronous generation with a 3.5 ms budget and split post-processing.");
        asyncNav=Flag("OptimizeNavMeshGeneration","Prepare navigation asynchronously before vanilla completion and scope the physics pause to tile construction.");
        sliceGeneration=Flag("TimeSlicePostGeneration","Target 1.2 ms per frame for room and graph registration and mesh combining.");
        preserveFan=Flag("PreserveEntranceFanAtmosphere","Keep the entrance fan and its spot shadows at native frame rate.");
        pauseDoors=Flag("PauseBackgroundWorkOnDoorOpen","Suspend indexing for four seconds from the landing door animation.");
        hostOnly=Config.Bind(Sections.Group("Generation","HostOnlyNavMeshGeneration"),"HostOnlyNavMeshGeneration",false,"Experimental. Skip client baking only on servers with host-authoritative navigation. Vanilla enemies can transfer ownership.");
        void Post(Type type,string method,string callback)=>
            hooks.Patch(AccessTools.Method(type,method),postfix:new HarmonyMethod(typeof(Plugin),callback));
        try
        {
            foreach(var name in new[]{"OpenOrCloseDoor","SetDoorAsOpen","OpenDoorAsEnemy"})
                Post(typeof(DoorLock),name,nameof(DoorEvent));
            watchDoors=true;
            foreach(var name in new[]{"TriggerAnimation","TriggerAnimationNonPlayer","UpdateAnimClientRpc","SetBoolOnClientOnly"})
                Post(typeof(AnimatedObjectTrigger),name,nameof(AnimatedDoorEvent));
        }
        catch(Exception ex) { Logger.LogWarning(ex.Message); }
        try { Post(typeof(RoundManager),"FinishGeneratingLevel",nameof(StartIndex)); }
        catch(Exception ex) { Logger.LogWarning(ex.Message); }
        try
        {
            Post(typeof(StartOfRound),"openingDoorsSequence",nameof(WatchOpening));
            Post(typeof(RoundManager),"LoadNewLevelWait",nameof(SplitServer));
            Hook(typeof(RoundManager),"SpawnMapObjects",nameof(QueueMap));
            Hook(typeof(Dungeon),"SpawnDoorPrefab",nameof(QueueDoor));
            if(Harmony.GetPatchInfo(AccessTools.Method(typeof(RoundManager),"SpawnSyncedProps"))==null)
            {
                hooks.Patch(AccessTools.Method(typeof(RoundManager),"GeneratedFloorPostProcessing"),
                    prefix:new HarmonyMethod(typeof(Plugin),nameof(QueueFloor)));
                hooks.Patch(AccessTools.Method(typeof(RoundManager),"SpawnSyncedProps"),
                    prefix:new HarmonyMethod(typeof(Plugin),nameof(QueueSynced)));
            }
        }
        catch(Exception ex) { Logger.LogWarning(ex.Message); }
        try
        {
            hooks.Patch(AccessTools.Method(typeof(RoundManager),"PredictAllOutsideEnemies"),
                transpiler:new HarmonyMethod(typeof(Plugin),nameof(GenerationLogs)));
        }
        catch(Exception ex) { Logger.LogWarning(ex.Message); }
        Hook(typeof(DungeonGenerator),"Generate",nameof(PaceDungeon));
        try
        {
            Post(typeof(Dungeon),"FromProxy",nameof(WrapTiles));
            Post(typeof(DungeonGenerator),"PostProcess",nameof(WrapPost));
            foreach(var method in new[]{"ProcessLocalProps","ProcessGlobalProps","PlaceLocksAndKeys"})
                hooks.Patch(AccessTools.Method(typeof(DungeonGenerator),method),prefix:new HarmonyMethod(typeof(Plugin),nameof(DeferProps)));
            splitProps=true;
        }
        catch(Exception ex) { Logger.LogWarning(ex.Message); }
        try
        {
            hooks.Patch(AccessTools.Method(typeof(NavMeshSurface),"BuildNavMesh"),prefix:new HarmonyMethod(typeof(Plugin),nameof(ConsumeNav)));
            hooks.Patch(AccessTools.Method(typeof(RoundManager),"BakeDunGenNavMesh"),
                prefix:new HarmonyMethod(typeof(Plugin),nameof(BeginBake)),
                finalizer:new HarmonyMethod(typeof(Plugin),nameof(EndBake)));
        }
        catch(Exception ex) { Logger.LogWarning(ex.Message); }
        try
        {
            hooks.Patch(AccessTools.Method(typeof(RoundManager),"SetToCurrentLevelWeather"),prefix:new HarmonyMethod(typeof(Plugin),nameof(WeatherOnce)));
            hooks.Patch(AccessTools.Method(typeof(RoundManager),"SpawnOutsideHazards"),prefix:new HarmonyMethod(typeof(Plugin),nameof(HazardsOnce)));
            Post(typeof(NavMeshSurface),"GetBuildSettings",nameof(LimitWorkers));
            canStageOutside=true;
        }
        catch(Exception ex) { Logger.LogWarning(ex.Message); }
    }

    Dungeon preIndex;
    static void StartIndex(RoundManager __instance)
    {
        var p=current;
        if(p) { p.RestoreVisibility(); p.stagedWeather=p.stagedHazards=null; }
        if(!p || !p.master.Value || !p.sliceGeneration.Value || p.landed || !p.round ||
           !__instance.dungeonCompletedGenerating || !__instance.dungeonGenerator) return;
        var d=__instance.dungeonGenerator.Generator.CurrentDungeon;
        if(d && d!=p.preIndex && d.AllTiles.Count>0)
        {
            p.ResetCache();
            p.firstIndexFrame=Time.frameCount+1;
            p.preIndex=d;
            p.rooms=d.AllTiles;
        }
    }

    static bool ActiveGenerator(DungeonGenerator g)=>current && current.isActiveAndEnabled && current.master.Value &&
        RoundManager.Instance && RoundManager.Instance.dungeonGenerator &&
        RoundManager.Instance.dungeonGenerator.Generator==g;

    DungeonGenerator paced;
    bool previousAsync;
    float previousBudget;
    int generation;
    void RestoreGenerator()
    {
        generation++;
        if(paced==null) return;
        if(paced.GenerateAsynchronously) paced.GenerateAsynchronously=previousAsync;
        if(paced.MaxAsyncFrameMilliseconds==Policy.DungeonMs) paced.MaxAsyncFrameMilliseconds=previousBudget;
        paced=null;
    }
    static void PaceDungeon(DungeonGenerator __instance)
    {
        if(!ActiveGenerator(__instance)) return;
        current.RestoreGenerator();
        if(!current.paceGeneration.Value) return;
        current.paced=__instance;
        current.previousAsync=__instance.GenerateAsynchronously;
        current.previousBudget=__instance.MaxAsyncFrameMilliseconds;
        current.RestoreVisibility();
        __instance.GenerateAsynchronously=true;
        __instance.MaxAsyncFrameMilliseconds=Policy.DungeonMs;
    }

    static void WrapTiles(DungeonGenerator generator,ref IEnumerator __result)
    {
        if(ActiveGenerator(generator) && (current.asyncNav.Value || current.paceGeneration.Value) && generator.GenerateAsynchronously)
            __result=current.TileSteps(generator,__result);
    }
    IEnumerator TileSteps(DungeonGenerator generator,IEnumerator source)
    {
        var timer=Timer(generator);
        var queue=paceGeneration.Value ? new List<object[]>() : null;
        var spawn=AccessTools.Method(typeof(Dungeon),"SpawnDoorPrefab");
        bool completed=false;
        var gcSlice=UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds;
        bool limitGc=paceGeneration.Value && UnityEngine.Scripting.GarbageCollector.isIncremental && gcSlice>1000000;
        if(limitGc) UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds=1000000;
        Dungeon.TileInstantiated+=HideConstruction;
        try
        {
            while(true)
            {
                timer?.Restart();
                var old=Physics.simulationMode;
                bool pause=asyncNav.Value && old!=SimulationMode.Script;
                doorOwner=generator.CurrentDungeon;
                doorQueue=queue;
                bool more;
                try
                {
                    if(pause) Physics.simulationMode=SimulationMode.Script;
                    physicsSlices++;
                    more=source.MoveNext();
                }
                finally
                {
                    doorOwner=null;
                    doorQueue=null;
                    if(pause) Physics.simulationMode=old;
                }
                if(queue!=null && queue.Count>0)
                {
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    foreach(var args in queue)
                    {
                        if(clock.Elapsed.TotalMilliseconds>=Policy.DungeonMs || timer?.Elapsed.TotalMilliseconds>=Policy.DungeonMs)
                        {
                            yield return null;
                            clock.Restart();
                            timer?.Restart();
                        }
                        spawn.Invoke(generator.CurrentDungeon,args);
                    }
                    queue.Clear();
                }
                if(!more) { completed=true; yield break; }
                yield return source.Current;
            }
        }
        finally
        {
            Dungeon.TileInstantiated-=HideConstruction;
            if(limitGc && UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds==1000000)
                UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds=gcSlice;
            if(!completed) RestoreVisibility();
            (source as IDisposable)?.Dispose();
        }
    }

    // Drain queued built-ins at DunGen's own yield before AfterBuiltIn callbacks.
    bool splitProps;
    DungeonGenerator collecting;
    List<System.Reflection.MethodInfo> pendingProps;
    static bool DeferProps(DungeonGenerator __instance,System.Reflection.MethodBase __originalMethod)
    {
        if(!current || !current.splitProps || !current.paceGeneration.Value || current.collecting!=__instance) return true;
        current.pendingProps.Add((System.Reflection.MethodInfo)__originalMethod);
        return false;
    }
    static void WrapPost(DungeonGenerator __instance,ref IEnumerator __result)
    {
        if(ActiveGenerator(__instance) && (current.asyncNav.Value || current.paceGeneration.Value) && __instance.GenerateAsynchronously)
            __result=current.PostSteps(__instance,__result);
    }
    IEnumerator PostSteps(DungeonGenerator generator,IEnumerator source)
    {
        stagedWeather=stagedHazards=null;
        exteriorTarget=null;
        deferredOutside=false;
        preparedSurface=requestedNav=null;
        preparedData=null;
        var adapter=RoundManager.Instance.dungeonGenerator.GetComponent<DunGen.Adapters.UnityNavMeshAdapter>();
        var callbacks=AccessTools.Field(typeof(DungeonGenerator),"postProcessSteps")?.GetValue(generator) as IList;
        allowAdapter=adapter && adapter.enabled && adapter.AutoGenerateFullRebakeSurfaces &&
            adapter.BakeMode==DunGen.Adapters.UnityNavMeshAdapter.RuntimeNavMeshBakeMode.FullDungeonBake &&
            callbacks?.Count==1 && NavMesh.GetSettingsCount()==1;
        var timer=Timer(generator);
        var queue=new List<System.Reflection.MethodInfo>(3);
        try
        {
            while(true)
            {
                bool more;
                timer?.Restart();
                collecting=generator;
                pendingProps=queue;
                try { more=source.MoveNext(); }
                finally { collecting=null; pendingProps=null; }
                foreach(var op in queue)
                {
                    postYields++;
                    yield return null;
                    op.Invoke(generator,null);
                }
                if(queue.Count>0) yield return RevealSteps();
                queue.Clear();
                if(requestedNav)
                {
                    var surface=requestedNav;
                    requestedNav=null;
                    yield return null;
                    yield return BakeAsync(surface,generator);
                    yield return PrepareOutside(generator);
                    preparedFrame=Time.frameCount;
                }
                if(!more) yield break;
                yield return source.Current;
            }
        }
        finally { RestoreVisibility(); (source as IDisposable)?.Dispose(); }
    }

    // Keep the original finish callback and RPC
    // intact, waiting in DunGen until the exterior data has been installed.
    NavMeshSurface scheduling;
    int workerLimit;
    static void LimitWorkers(NavMeshSurface __instance,ref NavMeshBuildSettings __result)
    {
        if(!current || current.scheduling!=__instance) return;
        current.workerLimit=Policy.NavWorkers(Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount);
        __result.maxJobWorkers=(uint)current.workerLimit;
    }
    AsyncOperation Schedule(NavMeshSurface surface,NavMeshData data)
    {
        scheduling=surface;
        try { return surface.UpdateNavMesh(data); }
        finally { scheduling=null; }
    }

    bool canStageOutside,buildingOutside;
    Dungeon stagedWeather,stagedHazards;
    NavMeshSurface exteriorTarget;
    int outsideBuilt;
    static bool WeatherOnce(RoundManager __instance)=>!current || !current.stagedWeather ||
        !__instance.dungeonGenerator || __instance.dungeonGenerator.Generator.CurrentDungeon!=current.stagedWeather;
    static bool HazardsOnce(RoundManager __instance)=>!current || !current.stagedHazards ||
        !__instance.dungeonGenerator || __instance.dungeonGenerator.Generator.CurrentDungeon!=current.stagedHazards;

    IEnumerator PrepareOutside(DungeonGenerator generator)
    {
        var rm=RoundManager.Instance;
        if(!canStageOutside || !ActiveGenerator(generator) || !asyncNav.Value || !rm.IsServer ||
           !StartOfRound.Instance || !Unity.Netcode.NetworkManager.Singleton || !Unity.Netcode.NetworkManager.Singleton.IsServer ||
           !rm.dungeonIsGenerating || !preparedSurface || !generator.CurrentDungeon) yield break;
        var go=GameObject.FindGameObjectWithTag("OutsideLevelNavMesh");
        if(!go || !go.TryGetComponent<NavMeshSurface>(out var s) || !s.isActiveAndEnabled) yield break;
        var dungeon=generator.CurrentDungeon;
        int epoch=generation;
        var prior=s.navMeshData;
        int mask=s.layerMask.value, agent=s.agentTypeID;
        AccessTools.Method(typeof(RoundManager),"SetToCurrentLevelWeather").Invoke(rm,null);
        stagedWeather=dungeon;
        exteriorTarget=s;
        buildingOutside=true;
        try { AccessTools.Method(typeof(RoundManager),"SpawnOutsideHazards").Invoke(rm,null); }
        finally { buildingOutside=false; }
        stagedHazards=dungeon;
        if(!deferredOutside) yield break;
        deferredOutside=false;
        rm.bakedNavMesh=false;
        NavMeshData data=null;
        AsyncOperation op=null;
        try
        {
            try
            {
                data=new NavMeshData(s.agentTypeID){name=s.name,position=s.transform.position,rotation=s.transform.rotation};
                op=Schedule(s,data);
            }
            catch(Exception e) { Logger.LogWarning("Outside NavMesh fallback: "+e.Message); }
            if(op!=null) yield return op;
            if(!rm || !s || !dungeon || !ActiveGenerator(generator) || !asyncNav.Value ||
               generator.CurrentDungeon!=dungeon || epoch!=generation) yield break;
            if(!Policy.OwnsBake(epoch,generation,prior,s.navMeshData))
            {
                if(s.navMeshData) rm.bakedNavMesh=true;
                yield break;
            }
            if(op==null || !data || data.sourceBounds.size.sqrMagnitude<=0 ||
               s.layerMask.value!=mask || s.agentTypeID!=agent || s.transform.position!=data.position || s.transform.rotation!=data.rotation)
                s.BuildNavMesh();
            else
            {
                s.RemoveData();
                s.navMeshData=data;
                if(s.isActiveAndEnabled) s.AddData();
                outsideBuilt++;
            }
            rm.bakedNavMesh=true;
        }
        finally
        {
            if(data && (!s || s.navMeshData!=data))
            {
                NavMeshBuilder.Cancel(data);
                Destroy(data);
            }
        }
    }
    bool deferredOutside;

    static void BeginBake(RoundManager __instance)
    {
        if(current) current.consumeBake=__instance==RoundManager.Instance && __instance.dungeonGenerator &&
            current.preparedSurface && __instance.dungeonGenerator.Generator.CurrentDungeon &&
            current.preparedSurface.gameObject==__instance.dungeonGenerator.Generator.CurrentDungeon.gameObject;
    }
    static void EndBake()
    {
        if(!current) return;
        current.consumeBake=false;
        current.preparedSurface=null;
        current.preparedData=null;
    }

    static bool ConsumeNav(NavMeshSurface __instance)
    {
        var p=current;
        if(!p || !p.master.Value) return true;
        var rm=RoundManager.Instance;
        if(p.SkipClient() && rm && rm.dungeonGenerator &&
           (__instance.gameObject.CompareTag("OutsideLevelNavMesh") ||
            (rm.dungeonGenerator.Generator.CurrentDungeon &&
             __instance.gameObject==rm.dungeonGenerator.Generator.CurrentDungeon.gameObject))) return false;
        if(!p.asyncNav.Value) return true;
        if(p.buildingOutside && __instance==p.exteriorTarget)
        {
            p.deferredOutside=true;
            return false;
        }
        if(p.consumeBake && p.preparedSurface==__instance && p.preparedData &&
           __instance.navMeshData==p.preparedData && __instance.isActiveAndEnabled &&
           __instance.transform.position==p.preparedData.position && __instance.transform.rotation==p.preparedData.rotation &&
           __instance.layerMask.value==p.preparedMask && __instance.collectObjects==CollectObjects.Children &&
           __instance.agentTypeID==NavMesh.GetSettingsByIndex(0).agentTypeID && Time.frameCount-p.preparedFrame<=4)
        {
            p.navReused++;
            return false;
        }
        if(p.collecting!=null && p.allowAdapter && p.collecting.CurrentDungeon &&
           __instance.gameObject==p.collecting.CurrentDungeon.gameObject &&
           __instance.collectObjects==CollectObjects.Children && __instance.isActiveAndEnabled &&
           !__instance.navMeshData && __instance.agentTypeID==NavMesh.GetSettingsByIndex(0).agentTypeID)
        {
            p.requestedNav=__instance;
            return false;
        }
        return true;
    }

    IEnumerator BakeAsync(NavMeshSurface surface,DungeonGenerator generator)
    {
        if(!surface || !ActiveGenerator(generator) || surface.navMeshData) yield break;
        var dungeon=generator.CurrentDungeon;
        var prior=surface.navMeshData;
        int epoch=generation, mask=surface.layerMask.value, agent=surface.agentTypeID;
        NavMeshData data=null;
        AsyncOperation op=null;
        try
        {
            try
            {
                data=new NavMeshData(surface.agentTypeID){name=surface.name,position=surface.transform.position,rotation=surface.transform.rotation};
                op=Schedule(surface,data);
            }
            catch(Exception e) { Logger.LogWarning("NavMesh fallback: "+e.Message); }
            if(op!=null) yield return op;
            if(!surface || !dungeon || !ActiveGenerator(generator) || !asyncNav.Value ||
               generator.CurrentDungeon!=dungeon || !Policy.OwnsBake(epoch,generation,prior,surface.navMeshData)) yield break;
            if(op==null || !data || data.sourceBounds.size.sqrMagnitude<=0 ||
               surface.transform.position!=data.position || surface.transform.rotation!=data.rotation ||
               surface.layerMask.value!=mask || surface.agentTypeID!=agent)
            {
                surface.BuildNavMesh();
                yield break;
            }
            surface.RemoveData();
            surface.navMeshData=data;
            if(surface.isActiveAndEnabled) surface.AddData();
            preparedMask=mask;
            preparedSurface=surface;
            preparedData=data;
            preparedFrame=Time.frameCount;
            navBuilt++;
        }
        finally
        {
            if(data && (!surface || surface.navMeshData!=data))
            {
                NavMeshBuilder.Cancel(data);
                Destroy(data);
            }
        }
    }
}
