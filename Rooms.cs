using System.Collections.Generic;

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Tile = DunGen.Tile;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    struct Detail
    {
        public Renderer Mesh;
        public Bounds Bounds;
        public bool Hide, Shadow, Hidden, ShadowOff, Trim;
    }
    readonly List<Detail> details = new();
    readonly List<Material> materials = new();
    readonly HashSet<Material> instanced = new();
    readonly HashSet<Material> examined = new();
    readonly List<(HDAdditionalLightData light, bool useOverride, int size)> resized = new();
    IReadOnlyList<Tile> rooms;
    IEnumerator<int> indexing;
    int roomIndex, detailIndex, hiddenCount;
    Vector3 lastEye;
    bool lastInside, sweeping;
    int detailCutoff, shadowCutoff;
    readonly List<Light> roomLights = new();
    readonly List<DecalProjector> roomMarks = new();

    IEnumerator<int> IndexRoom(Tile tile)
    {
        if(!tile) yield break;
        IndexCell(tile);
        yield return 0;
        if(!tile) yield break;
        IndexFx(tile);
        yield return 0;
        if(!tile) yield break;
        if(animations.Value || cullProps.Value || KeepFan && tile.name.StartsWith("StartRoom",System.StringComparison.Ordinal))
            tile.GetComponentsInChildren(true,roomAnimators);
        else roomAnimators.Clear();
        bool hall=EntranceHall(tile);
        bool original=Presets.Entrance(tile.name,tile.Placement.IsOnMainPath,tile.Placement.PathDepth);
        tile.GetComponentsInChildren(true,roomLights);
        yield return 0;
        foreach(var light in roomLights)
        {
            yield return 0;
            if(!tile) yield break;
            if(!light || light.type==LightType.Directional || light.GetComponentInParent<GrabbableObject>() ||
               light.GetComponentInParent<EnemyAI>() || light.bakingOutput.lightmapBakeType==LightmapBakeType.Baked) continue;
            if(hall && ProtectSpot(light)) continue;
            RegisterWallLamp(light);
            if(portalFx.Value && light.type==LightType.Point && light.range<=12 && FixedEffect(light,tile) &&
               cells.TryGetValue(tile,out var owner)) owner.Lamps.Add(light);
            if(interior.Value || Use(fullLights)) indoor.Add(light);
            if(!minor.Value || light.type!=LightType.Point || light.range>12f ||
               light.shadows==LightShadows.None || !light.TryGetComponent<HDAdditionalLightData>(out var hd)) continue;
            var size=hd.shadowResolution;
            if(!(GraphicsSettings.currentRenderPipeline is HDRenderPipelineAsset pipeline)) continue;
            var settings=pipeline.currentPlatformRenderPipelineSettings.hdShadowInitParams;
            if(size.Value(settings.shadowResolutionPunctual)<=resolution.Value) continue;
            resized.Add((hd,size.useOverride,size.@override));
            hd.SetShadowResolution(resolution.Value);
            hd.SetShadowResolutionOverride(true);
        }
        yield return 0;
        if(!tile) yield break;
        if(simplifyDecals.Value || Strip)
        {
            tile.GetComponentsInChildren(true,roomMarks);
            foreach(var d in roomMarks) { yield return 0; LimitDecal(d,cutoff.Value); }
        }
        yield return 0;
        if(!tile) yield break;
        tile.GetComponentsInChildren(true,scratch);
        foreach(var r in scratch)
        {
            yield return 0;
            if(!tile) { meshGroups.Clear(); batch.Clear(); yield break; }
            if(!(r is MeshRenderer mr) || !mr || r.GetComponentInParent<GrabbableObject>() ||
               r.GetComponentInParent<EnemyAI>()) continue;
            // RegisterShell fills materials even when the mesh is not a shadow caster.
            bool shell=RegisterShell(mr);
            if(original || shell)
            {
                foreach(var material in materials) ProtectGrain(material);
                continue;
            }
            if(r.GetComponentInParent<DoorLock>()) continue;
            if(!DungeonMesh(tile,(MeshRenderer)r)) continue;
            r.GetSharedMaterials(materials);
            if(!SafeSurface((MeshRenderer)r,materials)) continue;
            bool protectedAsset=false;
            foreach(var material in materials)
                if(material && !Presets.DungeonAsset(material.name)) { protectedAsset=true; break; }
            if(protectedAsset) continue;
            if(!Presets.Brick(r.name)) foreach(var m in materials) RegisterFlat(m);
            AuditBlocks((MeshRenderer)r);
            // One atomic renderer visit. Parentage, material slots and tile membership are valid until the next yield.
            bool pipe=false;
            foreach(var m in materials)
            {
                if(!m) continue;
                if(m.name.StartsWith("Pipe",System.StringComparison.Ordinal)) pipe=true;
                if(!r.isPartOfStaticBatch && instancing.Value && SystemInfo.supportsInstancing && examined.Add(m) &&
                   !m.enableInstancing && m.shader && m.shader.isSupported && m.shader.name=="HDRP/Lit" &&
                   m.renderQueue<=(int)RenderQueue.GeometryLast)
                {
                    m.enableInstancing=true;
                    instanced.Add(m);
                }
            }
            PreparePart(tile,(MeshRenderer)r);
            if(!expandMeshes.Value && !QueueJoin(tile,(MeshRenderer)r)) Candidate((MeshRenderer)r);
            var b=r.bounds;
            float sq=b.size.sqrMagnitude;
            if(sq<=0) continue;
            bool small=sq<=2.25f;
            bool hide=clutter.Value && r.gameObject.layer==0 && (small || (pipe && sq<=81f));
            bool trim;
            bool prop=PropShadow(r,sq,out trim);
            if(prop && !trim) Shadow(r,true);
            if(expandMeshes.Value && !QueueJoin(tile,(MeshRenderer)r)) Candidate((MeshRenderer)r);
            bool shadow=trim || interior.Value && small && r.shadowCastingMode!=ShadowCastingMode.Off;
            if(hide || shadow) details.Add(new Detail{Mesh=r,Bounds=b,Hide=hide,Shadow=shadow,Trim=trim});
        }
        scratch.Clear(); materials.Clear();
        foreach(var step in FinishTile(tile)) yield return step;
        foreach(var step in RegisterDecorations(tile)) yield return step;
        if(sliceGeneration.Value && NeedRoutes && !mapped && roomIndex+1==rooms.Count)
            foreach(var step in MapDoors()) yield return step;
    }

    void LimitDecal(DecalProjector d,int meters)
    {
        if(Strip) meters=Mathf.Min(20,meters);
        if(!d || d.drawDistance<=meters) return;
        marks.TryAdd(d,(d.drawDistance,d.fadeScale));
        d.drawDistance=meters;
        d.fadeScale=Mathf.Min(.8f,d.fadeScale);
    }

    void ProcessRooms(Camera cam)
    {
        if(!cam) { RestoreCamera(); return; }
        bool inside=Inside(cam);
        AdjustCamera(cam,inside);
        var eye=cam.transform.position;
        if(!sweeping && (inside!=lastInside || (eye-lastEye).sqrMagnitude>.5625f))
        {
            detailIndex=0;
            sweeping=true;
        }
        if(!sweeping) return;
        if(detailIndex==0)
        {
            lastInside=inside;
            lastEye=eye;
            detailCutoff=cutoff.Value;
            shadowCutoff=distance.Value;
        }
        long stop=sliceWake.Value ? System.Diagnostics.Stopwatch.GetTimestamp()+Policy.Ticks(.4f,System.Diagnostics.Stopwatch.Frequency) : long.MaxValue;
        int end=Policy.End(detailIndex,details.Count,192);
        for(;detailIndex<end;detailIndex++)
        {
            if(System.Diagnostics.Stopwatch.GetTimestamp()>=stop) { wakeOverruns++; break; }
            var d=details[detailIndex];
            float sq=d.Bounds.SqrDistance(lastEye);
            bool hide=d.Hide && lastInside && Policy.Hide(sq,detailCutoff,d.Hidden);
            bool noShadow=d.Shadow && Policy.Cull(sq,d.Trim?28:shadowCutoff,d.ShadowOff);
            if((d.Hidden==hide && d.ShadowOff==noShadow) || !d.Mesh || (d.Mesh is MeshRenderer source && gridSources.Contains(source))) continue;
            if(hide!=d.Hidden && (!hide || !d.Mesh.forceRenderingOff))
            {
                d.Mesh.forceRenderingOff=hide;
                hiddenCount+=hide?1:-1;
                d.Hidden=hide;
            }
            if(noShadow!=d.ShadowOff)
            {
                Shadow(d.Mesh,noShadow);
                d.ShadowOff=noShadow;
            }
            details[detailIndex]=d;
        }
        if(detailIndex>=details.Count) { detailIndex=0; sweeping=false; }
    }

    void RestoreRooms()
    {
        StopRegistration();
        RestoreCamera();
        foreach(var d in details) if(d.Hidden && d.Mesh) d.Mesh.forceRenderingOff=false;
        foreach(var m in instanced) if(m) m.enableInstancing=false;
        foreach(var p in resized) if(p.light)
        {
            p.light.SetShadowResolution(p.size);
            p.light.SetShadowResolutionOverride(p.useOverride);
        }
        rooms=null; roomIndex=detailIndex=hiddenCount=0; sweeping=lastInside=false;
        lastEye=Vector3.zero;
        details.Clear(); resized.Clear(); instanced.Clear(); examined.Clear();
        roomLights.Clear(); roomMarks.Clear(); scratch.Clear(); materials.Clear();
    }
}
