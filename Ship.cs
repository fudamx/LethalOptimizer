using System.Collections.Generic;
using BepInEx.Configuration;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> shipCameras,shipBatch,shipClutter,orbitShip;
    StartOfRound shipSession;
    Transform batchedShip;
    ManualCameraRenderer[] feeds;
    readonly Dictionary<Camera,double> feedDeadlines=new();
    readonly HashSet<Camera> heldFeeds=new();
    readonly List<HiddenProp> shipProps=new();
    bool away;
    int shipBatchCount;

    void InitShip()
    {
        cabinDetails=Config.Bind("Ship","IndustrialShipDetails",true,"Decorative breaker box, pipes and maintenance tools inside the stock ship.");
        orbitShip=Config.Bind("Ship","OptimizeOrbitShip",true,
            "Sleep the stock helmet feed on orbit while its own display is inactive. Disable if another mod mirrors that texture.");
        shipCameras=Config.Bind("Ship","OptimizeShipMonitorCameras",true,"Limit ship monitor feeds to 24 Hz and sleep when nobody is aboard.");
        shipBatch=Config.Bind("Ship","BatchShipStaticMeshes",true,"Batch fixed hull fixtures once per ship. Disable before hosting or joining to opt out.");
        shipClutter=Config.Bind("Ship","CullShipClutterWhenAway",true,"Hide stored scrap and displayed suits inside the factory or over 18 m from a closed ship.");
        Hook(typeof(ManualCameraRenderer),"Update",nameof(BeforeMonitor));
    }

    // Give ownership back before the game decides whether this frame needs a feed.
    static void BeforeMonitor(ManualCameraRenderer __instance)
    {
        var p=current;
        if(!p || p.heldFeeds.Count==0) return;
        p.ResumeFeed(__instance.cam);
        p.ResumeFeed(__instance.headMountedCam);
    }
    void ResumeFeed(Camera c)
    {
        if(c && heldFeeds.Remove(c)) c.enabled=true;
    }
    void PaceFeed(Camera c,bool sleep)
    {
        if(!c || !c.targetTexture || !c.enabled || c==shipSession.activeCamera) return;
        if(!sleep)
        {
            feedDeadlines.TryGetValue(c,out var next);
            bool due=Policy.MonitorDue(Time.unscaledTimeAsDouble,ref next);
            feedDeadlines[c]=next;
            if(due) return;
        }
        else feedDeadlines.Remove(c);
        heldFeeds.Add(c);
        c.enabled=false;
    }

    void ShipTick()
    {
        var s=StartOfRound.Instance;
        if(!s || !shipGroup.Value || !master.Value || !s.localPlayerController || !s.elevatorTransform || !s.shipBounds ||
           s.localPlayerController.isPlayerDead)
        {
            if(shipSession!=null || away || heldFeeds.Count!=0) RestoreShip();
            return;
        }
        if(s!=shipSession) { RestoreShip(); shipSession=s; DecorateCabin(s.elevatorTransform); }
        var p=s.localPlayerController;
        if(shipBatch.Value && batchedShip!=s.elevatorTransform && s.mapScreen)
            BatchHull(s.elevatorTransform);
        // The orbit map override can leave both cameras enabled even though
        // the helmet RawImage is inactive. Never suppress the radar itself here.
        var map=s.mapScreen;
        if(orbitShip.Value && s.inShipPhase && map && map.isActiveAndEnabled && map.overrideCameraForOtherUse)
        {
            var head=map.headMountedCam;
            var display=map.headMountedCamUI;
            if(head && head.enabled && display && head.targetTexture &&
               Policy.SleepOrbitFeed(display.isActiveAndEnabled,display.texture==head.targetTexture,
                   head==map.cam || head==p.gameplayCamera || head==s.activeCamera))
                PaceFeed(head,true);
        }
        if(shipCameras.Value)
        {
            feeds??=s.elevatorTransform.GetComponentsInChildren<ManualCameraRenderer>(true);
            bool sleep=!p.isInHangarShipRoom || p.isInsideFactory;
            if(sleep)
                foreach(var other in s.allPlayerScripts)
                    if(other && other!=p && other.isPlayerControlled && !other.isPlayerDead &&
                       other.isInHangarShipRoom && !other.isInsideFactory) { sleep=false; break; }
            if(s.mapScreen && s.mapScreen.isActiveAndEnabled)
            {
                PaceFeed(s.mapScreen.cam,sleep);
                PaceFeed(s.mapScreen.headMountedCam,sleep);
            }
            foreach(var feed in feeds)
                if(feed && feed!=s.mapScreen && feed.isActiveAndEnabled && feed.cam &&
                   (feed.cam.name=="SecurityCamera" || feed.cam.name=="ShipCamera"))
                    PaceFeed(feed.cam,sleep);
        }
        var bounds=s.shipBounds.bounds;
        bool hide=shipClutter.Value && Policy.ShipAway(p.isInsideFactory,p.isInHangarShipRoom,
            s.hangarDoorsClosed,bounds.SqrDistance(p.transform.position));
        if(!hide) { if(away) WakeProps(); return; }
        if(!away)
        {
            away=true;
            IndexProps(bounds);
        }
        for(int i=shipProps.Count-1;i>=0;i--)
        {
            var prop=shipProps[i];
            if(prop.Valid(bounds)) continue;
            prop.Restore();
            shipProps.RemoveAt(i);
        }
    }

    void RestoreShip()
    {
        foreach(var c in heldFeeds) if(c) c.enabled=true;
        heldFeeds.Clear();
        feedDeadlines.Clear();
        feeds=null;
        ClearCabin();
        shipSession=null;
        WakeProps();
        foreach(var pair in sleeping) if(pair.Key) pair.Key.enabled=pair.Value;
        sleeping.Clear();
    }

    // Only direct, rigid hull children. The ship root itself travels during landing.
    static bool FixedHull(string name)=>name is "ShipHull" or "ShipInside" or "ShipInside.001" or
        "ShipSupportBeams" or "ShipSupportBeams.001" or "CatwalkRailLining" or "CatwalkRailLiningB" or
        "CatwalkUnderneathSupports" or "ShipRails" or "SideMachineryLeft" or "SideMachineryRight" or
        "UnderbellyMachineParts" or "NurbsPath" or "NurbsPath.001" or "NurbsPath.002" or "Pipework2.002" or
        "Cube.005" or "Cube.006" or "Cube.007" or "Cube.008";

    void BatchHull(Transform root)
    {
        batchedShip=root;
        shipBatchCount=0;
        var groups=new Dictionary<Material,List<GameObject>>();
        foreach(Transform t in root)
        {
            if(!FixedHull(t.name) || t.GetComponent<MonoBehaviour>() || t.GetComponent<Animator>() ||
               t.GetComponent("Animation") || t.GetComponent<Rigidbody>() ||
               !t.TryGetComponent<MeshRenderer>(out var r) || !r.enabled || !t.gameObject.activeInHierarchy ||
               r.isPartOfStaticBatch || r.HasPropertyBlock() || r.forceRenderingOff ||
               !t.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh ||
               !filter.sharedMesh.isReadable || filter.sharedMesh.subMeshCount!=1 || r.sharedMaterials.Length!=1) continue;
            var mat=r.sharedMaterial;
            if(!mat || !BatchSurface(r,false) || mat.name.StartsWith("LT_") || (t.name.StartsWith("Cube.") && mat.name!="HangarShipRoomMetal")) continue;
            if(!groups.TryGetValue(mat,out var list)) groups[mat]=list=new List<GameObject>();
            list.Add(t.gameObject);
        }
        var objects=new List<GameObject>();
        foreach(var list in groups.Values) if(list.Count>1) objects.AddRange(list);
        if(objects.Count<2) return;
        try
        {
            StaticBatchingUtility.Combine(objects.ToArray(),root.gameObject);
            foreach(var obj in objects) if(obj.GetComponent<MeshRenderer>().isPartOfStaticBatch) shipBatchCount++;
        }
        catch(System.Exception e) { Logger.LogWarning("Hull batching skipped: "+e.Message); }
    }

    struct HiddenProp
    {
        public Renderer R;
        public Component Owner;
        public ShadowCastingMode Mode;
        public bool Valid(Bounds bounds)=>R && Owner && bounds.Contains(Owner.transform.position) &&
            (Owner is not GrabbableObject loot || (loot.isInShipRoom && !loot.isHeld && !loot.isHeldByEnemy));
        public void Restore()
        {
            if(!R) return;
            if(Mode==ShadowCastingMode.Off) R.forceRenderingOff=false;
            else if(R.shadowCastingMode==ShadowCastingMode.ShadowsOnly) R.shadowCastingMode=Mode;
        }
    }
    void IndexProps(Bounds bounds)
    {
        var nm=NetworkManager.Singleton;
        if(!nm || nm.SpawnManager==null || spawnedBehaviours==null) return;
        foreach(var net in nm.SpawnManager.SpawnedObjectsList)
        {
            if(!net || !net.IsSpawned) continue;
            var children=spawnedBehaviours(net);
            if(children==null) continue;
            foreach(var b in children)
            {
                if(!b || !bounds.Contains(b.transform.position)) continue;
                if(b is not UnlockableSuit && (b is not GrabbableObject item || !item.itemProperties ||
                   !item.itemProperties.isScrap || !item.isInShipRoom || item.isHeld || item.isHeldByEnemy ||
                   item.GetType().Assembly!=typeof(GrabbableObject).Assembly || item.name.StartsWith("LT"))) continue;
                foreach(var r in b.GetComponentsInChildren<Renderer>())
                {
                    if(!r.enabled || r.forceRenderingOff || r.shadowCastingMode==ShadowCastingMode.ShadowsOnly ||
                       (r is not MeshRenderer && r is not SkinnedMeshRenderer) ||
                       r.GetComponentInParent<NetworkObject>()!=net || r.name.StartsWith("LT") ||
                       (b is UnlockableSuit && r.name!="SuitRenderer" && r.name!="SuitHook")) continue;
                    var mode=r.shadowCastingMode;
                    if(mode==ShadowCastingMode.TwoSided) continue;
                    shipProps.Add(new HiddenProp{R=r,Owner=b,Mode=mode});
                    if(mode==ShadowCastingMode.Off) r.forceRenderingOff=true;
                    else r.shadowCastingMode=ShadowCastingMode.ShadowsOnly;
                }
            }
        }
    }
    void WakeProps()
    {
        foreach(var prop in shipProps) prop.Restore();
        shipProps.Clear();
        away=false;
    }
}
