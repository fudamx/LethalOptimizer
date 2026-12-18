using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Unity.Netcode;
using Tile=DunGen.Tile;

namespace LethalOptimizer.V1110;
public sealed partial class Plugin
{
    ConfigEntry<Preset> preset;
    ConfigEntry<bool> batching, sleepMonitors, fullLights, exterior, ceiling, reverb, ui, throttle, ssao, fog, sync, bones;
    bool Use(ConfigEntry<bool> x)=>Presets.Resolve(preset.Value,x.Definition.Key,x.Value);
    void InitEngine()
    {
        ConfigEntry<bool> Flag(string key,bool value=true)=>Config.Bind(Sections.Group("Engine",key),key,value,"Custom preset only.");
        batching=Flag("EnableStaticBatching");
        sleepMonitors=Flag("DisableIdleShipCameras");
        fullLights=Flag("FullDistantLightCulling");
        exterior=Flag("ExteriorCullingInsideFactory");
        ceiling=Flag("CeilingMeshColliderCleanup");
        reverb=Flag("DistantAudioReverbCulling");
        ui=Flag("UiRebuildGuard");
        throttle=Flag("LogSpamThrottle");
        ssao=Flag("DisableSSAO",false);
        fog=Flag("ReduceVolumetricFog",false);
        sync=Flag("DisableAutoSyncTransforms");
        bones=Flag("CacheTraumaBones");
    }
    readonly List<GameObject> batch=new();
    readonly List<MeshCollider> colliders=new();
    readonly HashSet<MeshCollider> disabledColliders=new();
    readonly HashSet<Light> dark=new();
    readonly Dictionary<Camera,bool> sleeping=new();
    readonly List<AudioReverbFilter> filters=new();
    readonly HashSet<AudioReverbFilter> bypassed=new();
    readonly List<Renderer> outside=new();
    readonly HashSet<Renderer> hidden=new();
    ManualCameraRenderer[] monitors;
    Volume fogVolume;
    VolumeProfile fogProfile;
    bool changedSync;
    int combined, lightCursor, audioCursor, exteriorCursor;

    void Candidate(MeshRenderer r)
    {
        if(!Use(batching) || !r.enabled || !r.gameObject.activeInHierarchy || r.isPartOfStaticBatch ||
           r.GetComponentInParent<NetworkObject>() || r.GetComponentInParent<AnimatedObjectTrigger>() ||
           !r.TryGetComponent<MeshFilter>(out var f) || !f.sharedMesh || !f.sharedMesh.isReadable ||
           f.sharedMesh.vertexCount==0 || !r.sharedMaterial || r.sharedMaterial.renderQueue>2500) return;
        var name=r.name.ToLowerInvariant();
        if(name.Contains("door") || name.Contains("trap") || name.Contains("moving") || name.Contains("collider") || r.GetComponentInParent<SteamValveHazard>()) return;
        if(name.Contains("wall") || name.Contains("floor") || name.Contains("ceil") ||
           name.Contains("pillar") || name.Contains("stair") ||
           name.StartsWith("pipe.") || name.StartsWith("barsoptimized")) batch.Add(r.gameObject);
    }
    IEnumerable<int> FinishTile(Tile tile)
    {
        foreach(var step in JoinRoom(tile)) yield return step;
        if(wholeDungeon.Value && tile) dungeonBatch.AddRange(batch);
        else if(batch.Count>1 && tile)
        {
            yield return 0;
            if(tile)
            {
                try
                {
                    batch.RemoveAll(go=>!go || !go.TryGetComponent<MeshRenderer>(out var r) ||
                        !r.enabled || r.isPartOfStaticBatch || r.forceRenderingOff || !BatchSurface(r));
                    if(batch.Count>1) StaticBatchingUtility.Combine(batch.ToArray(),tile.gameObject);
                    foreach(var go in batch) if(go && go.TryGetComponent<MeshRenderer>(out var combinedMesh) && combinedMesh.isPartOfStaticBatch) combined++;
                }
                catch(System.Exception e) { Logger.LogWarning(e.Message); }
            }
        }
        batch.Clear();
        if(!tile || !Use(ceiling)) yield break;
        tile.GetComponentsInChildren(false,colliders);
        foreach(var c in colliders)
        {
            yield return 0;
            if(!c || !tile || !c.enabled || c.isTrigger || c.attachedRigidbody || c.gameObject.layer!=0 ||
               c.bounds.min.y<=tile.transform.position.y+Policy.TrimHeight(lowerTrim.Value) || c.GetComponentInParent<NetworkObject>() ||
               c.GetComponentInParent<Animator>() || c.GetComponentInParent<DoorLock>() ||
               c.GetComponentInParent<AnimatedObjectTrigger>() || c.GetComponentInParent<GrabbableObject>() ||
               c.GetComponentInParent<EnemyAI>() || c.GetComponentInParent<UnityEngine.AI.NavMeshObstacle>() ||
               c.GetComponentInChildren<UnityEngine.AI.NavMeshObstacle>(true) || c.GetComponentInParent<InteractTrigger>()) continue;
            bool interactive=false;
            for(var parent=c.transform.parent;parent && parent!=tile.transform;parent=parent.parent)
            {
                string path=parent.name.ToLowerInvariant();
                if(path.Contains("door") || path.Contains("ladder") || path.Contains("vent") || path.Contains("item"))
                { interactive=true; break; }
            }
            if(interactive) continue;
            var n=c.name.ToLowerInvariant();
            if(!(n.Contains("decor") || n.Contains("trim")) || !(n.Contains("ceil") || (lowerTrim.Value && n.Contains("wall"))) ||
               n.Contains("vent") || n.Contains("floor") || n.Contains("ladder") || n.Contains("door")) continue;
            disabledColliders.Add(c); c.enabled=false;
        }
    }

    bool Idle()
    {
        var map=round.mapScreen;
        if(!map || !map.mesh) return false;
        foreach(var p in round.allPlayerScripts)
            if(p && p.isPlayerControlled && !p.isPlayerDead && (p.transform.position-map.mesh.transform.position).sqrMagnitude<=64f)
                return false;
        return true;
    }
    void LateUpdate()
    {
        ShipTick();
        TickPipeline();
        ApplyRate();
        PackTick();
        if(!landed || !idleChecks.Value || indexedLights.Count!=allLights.Length || Time.unscaledTime>=nextLightAudit)
        {
            if(!landed || idleChecks.Value || !generic.Value || Time.frameCount%4==0) CapLights();
        }
        TickOutsideLights();
        TickMoonProps();
        // Catch external edits (including destroyed outputs) without an all-grid sweep.
        if(landed && incremental.Value && grids.Count!=0)
        {
            if(nextGrid>=grids.Count) nextGrid=0;
            grids[nextGrid++].Sync();
        }
        CheckCollision();
        WakeChanged();
        FlushStatus();
        if(landed && round && master.Value && !HoldIndex() && (structure.Value || NeedRoutes)) TraceRooms(round.activeCamera);
        if(monitors==null) return;
        foreach(var m in monitors)
            if(m && m.cam && sleeping.ContainsKey(m.cam) && m.cam.enabled) m.cam.enabled=false;
    }
    void MonitorSleep(bool idle)
    {
        if((shipGroup.Value && shipCameras.Value) || !Use(sleepMonitors)) return;
        monitors??=Find<ManualCameraRenderer>();
        foreach(var m in monitors)
        {
            if(!m || !m.cam || m.cam==round.activeCamera ||
               (m!=round.mapScreen && m.cam.name!="SecurityCamera" && m.cam.name!="ShipCamera")) continue;
            var cam=m.cam;
            if(idle) sleeping.TryAdd(cam,cam.enabled);
            else if(sleeping.TryGetValue(cam,out bool on))
            {
                cam.enabled=on;
                sleeping.Remove(cam);
            }
        }
    }
    void FogBudget(Camera cam,bool inside)
    {
        if(Visual(qualityFog) || !cameraOverrides.Value || !inside || !Use(fog))
        {
            if(fogVolume) fogVolume.enabled=false;
            return;
        }
        if(!fogVolume)
        {
            var obj=new GameObject("LethalOptimizer fog budget");
            if(view)
            {
                int mask=view.volumeLayerMask.value;
                for(int i=0;i<32;i++) if((mask&(1<<i))!=0) {obj.layer=i;break;}
            }
            fogVolume=obj.AddComponent<Volume>();
            fogVolume.isGlobal=true;
            fogVolume.priority=10000;
            fogProfile=ScriptableObject.CreateInstance<VolumeProfile>();
            fogVolume.sharedProfile=fogProfile;
            var f=fogProfile.Add<Fog>(false);
            f.quality.Override(3); // HDRP custom quality, independent of global quality tiers
            var budget=HarmonyLib.AccessTools.Field(typeof(Fog),"m_VolumetricFogBudget")?.GetValue(f) as ClampedFloatParameter;
            budget?.Override(Presets.Fog(preset.Value));
            f.screenResolutionPercentage.Override(preset.Value==Preset.UltraFPS?4f:8f);
            f.volumeSliceCount.Override(preset.Value==Preset.UltraFPS?24:48);
        }
        fogVolume.enabled=true;
    }
    void EngineTick(Camera cam)
    {
        if(!cam) return;
        bool inside=Inside(cam),idle=Idle();
        FogBudget(cam,inside);
        SkinTick(cam,inside && idle);
        FixtureTick(cam,inside);
        if(Use(sync) && Physics.autoSyncTransforms) { changedSync=true; Physics.autoSyncTransforms=false; }
        if(slices.Value) return;
        MonitorSleep(idle);
        CheckDark(cam.transform.position);
        CheckFilters();
        CheckExterior(inside,idle,cam.transform.position);
    }
    void CheckDark(Vector3 eye)
    {
        if(Use(fullLights)) for(int i=0;i<Mathf.Min(48,indoor.Count);i++)
        {
            var l=indoor[lightCursor++%indoor.Count];
            if(!l || l.type!=LightType.Point || l.range>12) continue;
            if(budgetLights.Value && (limited.ContainsKey(l) || l.shadows!=LightShadows.None)) continue;
            bool off=Presets.Far((l.transform.position-eye).sqrMagnitude,dark.Contains(l)) && !LightsVisibleRoom(l);
            if(off && l.enabled) { dark.Add(l); l.enabled=false; }
            else if(!off && dark.Remove(l)) l.enabled=true;
        }
    }
    void CheckFilters()
    {
        if(Use(reverb)) for(int i=0;i<Mathf.Min(12,filters.Count);i++)
        {
            var f=filters[audioCursor++%filters.Count];
            if(!f) continue;
            if((f.transform.position-listener).sqrMagnitude>900)
            {
                if(f.enabled) { bypassed.Add(f); f.enabled=false; }
            }
            else if(bypassed.Remove(f)) f.enabled=true;
        }
    }
    void CheckExterior(bool inside,bool idle,Vector3 eye)
    {
        if(Use(exterior))
        {
            if(!inside || !idle)
            {
                foreach(var r in hidden) if(r) r.forceRenderingOff=false;
                hidden.Clear();
            }
            else for(int i=0;i<Mathf.Min(96,outside.Count);i++)
            {
                var r=outside[exteriorCursor++%outside.Count];
                if(r && !r.forceRenderingOff && r.bounds.SqrDistance(eye)>3600)
                { hidden.Add(r); r.forceRenderingOff=true; }
            }
        }
    }
    void RestoreEngine()
    {
        if(changedSync) Physics.autoSyncTransforms=true;
        changedSync=false;
        ResetFog();
        RestoreEngineObjects();
    }
    void ResetFog()
    {
        if(fogVolume) fogVolume.enabled=false;
        if(fogVolume) Destroy(fogVolume.gameObject);
        if(fogProfile) Destroy(fogProfile);
        fogVolume=null; fogProfile=null;
    }
    void RestoreEngineObjects()
    {
        foreach(var p in sleeping) if(p.Key) p.Key.enabled=p.Value;
        foreach(var c in disabledColliders) if(c) c.enabled=true;
        foreach(var l in dark) if(l) l.enabled=true;
        foreach(var f in bypassed) if(f) f.enabled=true;
        foreach(var r in hidden) if(r) r.forceRenderingOff=false;
        combined=lightCursor=audioCursor=exteriorCursor=0;
        batch.Clear(); colliders.Clear(); disabledColliders.Clear(); sleeping.Clear(); monitors=null;
        dark.Clear(); bypassed.Clear(); filters.Clear(); outside.Clear(); hidden.Clear();
        boneCache.Clear();
    }
}
