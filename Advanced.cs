using BepInEx.Configuration;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Netcode;
using Tile=DunGen.Tile;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> gpuMeshes,portalFx,srpClean,portalAI;
    bool NeedRoutes=>portals.Value || portalFx.Value || portalAI.Value;
    void InitAdvanced()
    {
        ConfigEntry<bool> Bind(string key,string help)=>Config.Bind(Sections.Group("AdvancedRender",key),key,true,help);
        gpuMeshes=Config.Bind(Sections.Group("AdvancedRender","CombineNonReadableMeshes"),"CombineNonReadableMeshes",false,"Allow asynchronous buffer copies of non-readable structures in 24 m chunks.");
        portalFx=Bind("EnablePortalLightAndParticleCulling","Suspend local point lights and ambient particles behind two closed doors.");
        srpClean=Bind("EnableSRPBatcherUnblocking","Clear empty property blocks and share identical static HDRP materials.");
        portalAI=Bind("ThrottleOccludedEnemyAI","Limit redundant patrol checks behind two closed doors to 15 Hz. Never increase AI frequency.");
    }

    MaterialPropertyBlock block;
    int audited,emptyBlocks;
    void AuditBlocks(MeshRenderer r)
    {
        if(!srpClean.Value || !GraphicsSettings.useScriptableRenderPipelineBatching || r.isPartOfStaticBatch ||
           r.GetComponentInParent<NetworkObject>() || r.GetComponentInParent<AnimatedObjectTrigger>() ||
           r.GetComponentInParent<InteractTrigger>() || materials.Count!=1 || !materials[0] ||
           !materials[0].shader || materials[0].shader.name!="HDRP/Lit" ||
           !Presets.FixedPart(r.name) || !Presets.FixedPart(materials[0].name)) return;
        audited++;
        if(!r.HasPropertyBlock()) return;
        block??=new MaterialPropertyBlock();
        r.GetPropertyBlock(block);
        if(!block.isEmpty) return;
        r.GetPropertyBlock(block,0);
        if(!block.isEmpty) return;
        r.SetPropertyBlock(null,0);
        r.SetPropertyBlock(null);
        emptyBlocks++;
    }

    readonly List<ParticleSystem> tileFx=new();
    readonly HashSet<Light> portalDark=new();
    readonly HashSet<ParticleSystem> portalPaused=new();
    static bool FixedEffect(Component part,Tile tile)
    {
        if(part.GetComponentInParent<NetworkObject>() || part.GetComponentInParent<Animator>() ||
           part.GetComponentInParent<Rigidbody>() || part.GetComponentInParent<DoorLock>() ||
           part.GetComponentInParent<AnimatedObjectTrigger>() || part.GetComponentInParent<SteamValveHazard>() ||
           part.GetComponentInParent<InteractTrigger>() || part.GetComponentInParent<GrabbableObject>() ||
           part.GetComponentInParent<EnemyAI>() || part.GetComponentInParent<Tile>()!=tile) return false;
        for(var t=part.transform;t && t!=tile.transform;t=t.parent)
            if(!Presets.DungeonAsset(t.name)) return false;
        return tile.Bounds.Contains(part.transform.position);
    }
    void IndexFx(Tile tile)
    {
        if(!portalFx.Value || !cells.TryGetValue(tile,out var c)) return;
        tile.GetComponentsInChildren(true,tileFx);
        foreach(var p in tileFx)
        {
            if(!p || !p.main.loop || p.collision.enabled || p.trigger.enabled || p.subEmitters.enabled ||
               !FixedEffect(p,tile)) continue;
            var n=p.name.ToLowerInvariant();
            if(n.Contains("dust") || n.Contains("mist") || n.Contains("steam") || n.Contains("spark"))
                c.Fx.Add(p);
        }
        tileFx.Clear();
    }
    Cell effectsOrigin;
    bool doorsDirty=true,watchDoors;
    static void DoorEvent(DoorLock __instance)
    {
        if(current) { current.doorsDirty=true; current.DoorMoved(__instance); }
    }
    void RefreshEffects(Vector3 eye,bool changed)
    {
        if(!portalFx.Value) return;
        if(!changed && effectsOrigin!=null && effectsOrigin.Bounds.Contains(eye)) return;
        effectsOrigin=null;
        foreach(var c in cells.Values)
            if(c.Bounds.Contains(eye)) { effectsOrigin=c; break; }
        foreach(var c in cells.Values)
            Effects(c,!c.Border && effectsOrigin!=null && Policy.Sealed(c.Closed) && c.Bounds.SqrDistance(eye)>225f);
    }
    void Effects(Cell c,bool hide)
    {
        if(c.EffectsHidden==hide) return;
        c.EffectsHidden=hide;
        foreach(var l in c.Lamps)
        {
            if(!l) continue;
            if(hide)
            {
                if(!NearShell(l,portalEye) && l.isActiveAndEnabled && !LightsVisibleRoom(l) && (l.transform.position-portalEye).sqrMagnitude>(l.range+3)*(l.range+3))
                { portalDark.Add(l); l.enabled=false; }
            }
            else if(portalDark.Remove(l) && !l.enabled) l.enabled=true;
        }
        foreach(var p in c.Fx)
        {
            if(!p) continue;
            if(hide)
            {
                if(p.isPlaying) { portalPaused.Add(p); p.Pause(false); }
            }
            else if(portalPaused.Remove(p) && p.isPaused) p.Play(false);
        }
    }
}
