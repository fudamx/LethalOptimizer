using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Netcode;
using Tile = DunGen.Tile;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> structure, dedup, lowerTrim, verdict, fastRoutes, portalFacing;
    ConfigEntry<bool> incremental, outsideCull, idleChecks;
    Cell traceOrigin;
    int traversals;
    void InitStructure()
    {
        ConfigEntry<bool> Flag(string key,string help)=>Config.Bind(Sections.Group("Structure",key),key,true,help);
        incremental=Flag("IncrementalRoomTraversal","Reuse conservative visibility within the same tile until a door changes. Synchronize changed mesh batches.");
        outsideCull=Flag("OptimizeExteriorLightsAndCull","Suspend isolated moon lights inside and skip safely hidden LOD groups. Restore for exit portals.");
        idleChecks=Flag("ReduceIdleChecks","Coalesce dormant fixture checks and redundant shadow audits.");
        portalFacing=Config.Bind(Sections.World,"DirectionalDoorways",false,
            "Reject reverse crossings of aligned factory doorways during line-of-sight traversal.");
        fastRoutes=Config.Bind(Sections.Advanced,"OptimizeRoomTraversal",false,
            "Reuse doorway bounds within each visibility calculation and update changed mesh groups immediately.");
        structure=Flag("EnableRoomStructureCulling","Cull distant fixed geometry behind bends in DunGen rooms.");
        dedup=Flag("DeduplicateSharedMaterials","Share identical HDRP/Lit instance materials before combining.");
        lowerTrim=Flag("LowerDecorativeColliderThreshold","Include decorative ceiling and upper wall trim above 3.2m.");
        verdict=Flag("ShowBoundVerdict","Display CPU/GPU timing verdict on F10.");
    }

    sealed class Cell
    {
        public Bounds Area,Bounds;
        public int Hops,Closed;
        public bool Hidden,EffectsHidden,Border;
        public readonly List<(LODGroup group,LOD[] levels)> Lods=new();
        public readonly List<Light> Lamps=new();
        public readonly List<ParticleSystem> Fx=new();
        public readonly List<MeshRenderer> Parts=new();
        public readonly List<MeshRenderer> Disabled=new();
        public readonly List<Opening> Doors=new();
        public bool Seen;
        public void Show()
        {
            foreach(var r in Disabled) if(r) r.enabled=true;
            Disabled.Clear();
        }
    }

    sealed class Opening
    {
        public Tile Target;
        public Cell Next;
        public DoorLock Lock;
        public Vector3 Base, Outward;
        public bool Shut,Normal;
        public Vector3 Center,Extent;
        public float Radius;
        public bool Passed;
        public Vector3 Low,High;
        public bool Prepared;
        public Vector3 Min,Max;

        public void Prepare(Vector3 eye,Cell origin)
        {
            var delta=Center-eye;
            float distance=delta.magnitude;
            Min=-Vector3.one;
            Max=Vector3.one;
            if(origin!=null && !float.IsInfinity(Radius))
            {
                // All rays from any point in the source tile to any point of the
                // aperture lie inside this difference box. Bound each normalized
                // component separately instead of inflating by the tile diagonal.
                var extent=origin.Bounds.extents+Extent;
                var near=Vector3.Max(Vector3.zero,new Vector3(Mathf.Abs(delta.x),Mathf.Abs(delta.y),Mathf.Abs(delta.z))-extent);
                var far=near;
                for(int i=0;i<3;i++) far[i]=Mathf.Abs(delta[i])+extent[i];
                for(int i=0;i<3;i++)
                {
                    int j=(i+1)%3,k=(i+2)%3;
                    float a=near[j]*near[j]+near[k]*near[k],b=far[j]*far[j]+far[k]*far[k];
                    Min[i]=-Policy.RayMax(extent[i]-delta[i],a,b);
                    Max[i]=Policy.RayMax(extent[i]+delta[i],a,b);
                }
            }
            else if(distance>Radius)
            {
                var center=delta/distance;
                var margin=Vector3.one*Policy.Span(Radius/distance);
                Min=center-margin;
                Max=center+margin;
            }
            Prepared=true;
        }
    }

    readonly Dictionary<Tile,Cell> cells=new();
    readonly Queue<Opening> route=new();
    Vector3 portalEye;
    bool traced,reuseTrace,useFacing;
    int culledParts;

    void IndexCell(Tile tile)
    {
        if(!structure.Value && !NeedRoutes) return;
        var cell=new Cell{ Area=tile.Bounds,Bounds=tile.Bounds };
        foreach(var d in tile.UsedDoorways)
        {
            if(!d || !d.ConnectedDoorway || !d.ConnectedDoorway.Tile) continue;
            var t=d.transform;
            var size=d.Socket ? d.Socket.Size : Vector2.zero;
            bool known=d.Socket && Policy.KnownSocket(d.Socket.name);
            var facing=t.forward;
            var peer=d.ConnectedDoorway.transform;
            bool aligned=d.Socket && (d.Socket.name is "NormalDoor" or "HallwayConnector") &&
                Vector3.Dot(facing,peer.forward)<-.999f && (peer.position-t.position).sqrMagnitude<.04f &&
                Vector3.Dot(facing,t.position-tile.Bounds.center)>1f &&
                Vector3.Dot(facing,d.ConnectedDoorway.Tile.Bounds.center-t.position)>1f;
            float radius=known && size.x>0 && size.y>0 && t.lossyScale.sqrMagnitude<=3.01f
                ? Mathf.Max(4f,size.magnitude*.5f+1f) : float.PositiveInfinity;
            var extent=Vector3.one*radius;
            if(aligned && !float.IsInfinity(radius))
            {
                // A fixed socket is planar. Enclose its transformed width and
                // height with extra clearance for trims and offset door frames.
                var right=t.TransformVector(Vector3.right*(size.x*.5f));
                var up=t.TransformVector(Vector3.up*(size.y*.5f));
                for(int axis=0;axis<3;axis++)
                    extent[axis]=Mathf.Abs(right[axis])+Mathf.Abs(up[axis])+1.25f;
            }
            cell.Doors.Add(new Opening{Base=t.position,Outward=aligned?facing:Vector3.zero,Normal=d.Socket && Policy.LockSocket(d.Socket.name),Target=d.ConnectedDoorway.Tile,Center=t.TransformPoint(Vector3.up*(size.y*.5f)),
                Radius=radius,Extent=extent});
        }
        IndexLods(tile,cell);
        cells[tile]=cell;
    }

    // Carry a conservative range of possible unit ray directions through the whole route.
    // Merge alternative sight cones by union before applying door state.
    void Expand(Cell cell,Opening from)
    {
        cell.Seen=true;
        foreach(var door in cell.Doors)
        {
            // From the far side a straight sightline cannot cross this plane
            // in the outbound direction. Keep a margin for the eye refresh step.
            if(useFacing && traceOrigin==null && Policy.BackFacing(Vector3.Dot(door.Outward,portalEye-door.Base))) continue;
            Vector3 low=from==null ? -Vector3.one : from.Low;
            Vector3 high=from==null ? Vector3.one : from.High;
            // A loop may revisit this opening with a wider cone. Only the
            // intersection depends on the route, not the aperture itself.
            if(!door.Prepared || !reuseTrace) door.Prepare(traceOrigin?.Bounds.center ?? portalEye,traceOrigin);
            if(traceOrigin!=null && from!=null)
            {
                // A straight ray must also connect consecutive openings in order.
                var step=door.Center-from.Center;
                float length=step.magnitude, radius=door.Radius+from.Radius;
                if(length>radius)
                {
                    var axis=step/length;
                    var margin=Vector3.one*Policy.Span(radius/length);
                    low=Vector3.Max(low,axis-margin);
                    high=Vector3.Min(high,axis+margin);
                }
            }
            low=Vector3.Max(low,door.Min);
            high=Vector3.Min(high,door.Max);
            if(low.x>high.x || low.y>high.y || low.z>high.z) continue;
            if(door.Passed)
            {
                low=Vector3.Min(low,door.Low);
                high=Vector3.Max(high,door.High);
                if(low.Equals(door.Low) && high.Equals(door.High)) continue;
            }
            door.Low=low;
            door.High=high;
            door.Passed=true;
            route.Enqueue(door);
        }
    }

    void ShowAll()
    {
        seams.Clear();
        RestorePortalCulledRooms();
        foreach(var cell in cells.Values) cell.Show();
        foreach(var group in sharedChunks) if(group.mesh) group.mesh.enabled=true;
        culledParts=0;
        traced=false;
    }

    // DunGen neighbours can share a wall without a connected doorway.
    readonly List<Bounds> seams=new();
    void GuardSeams(Vector3 eye)
    {
        seams.Clear();
        foreach(var c in cells.Values)
        {
            if(c.Bounds.SqrDistance(eye)>1f) continue;
            var bounds=c.Bounds;
            bounds.Expand(.5f);
            seams.Add(bounds);
        }
        foreach(var c in cells.Values)
        {
            c.Border=false;
            foreach(var bounds in seams)
                if(bounds.Intersects(c.Bounds)) { c.Border=true; break; }
            if(c.Border) c.Seen=true;
        }
    }

    bool LightsVisibleRoom(Light light)
    {
        float reach=light.range+.25f;
        foreach(var bounds in seams)
            if(bounds.SqrDistance(light.transform.position)<=reach*reach) return true;
        return false;
    }

    void TraceRooms(Camera cam)
    {
        if(cells.Count==0 || rooms==null || roomIndex<rooms.Count) return;
        if(!cam || !Inside(cam) || !Idle())
        {
            if(traced) ShowAll();
            return;
        }
        var eye=cam.transform.position;
        if(NeedRoutes && !mapped) BindDoors();
        bool changed=NeedRoutes && (doorsDirty || !watchDoors) && DoorsChanged();
        // The last cell and exact per-edge Shut bits form a one-entry cache.
        // No hash collisions or limit on the number of lockable doors.
        bool cache=incremental.Value && portals.Value;
        if(cache && traced && traceOrigin!=null && !changed && traceOrigin.Bounds.Contains(eye)) return;
        bool crossed=effectsOrigin!=null && !effectsOrigin.Bounds.Contains(eye);
        if(!cache && traced && !crossed && !changed && (eye-portalEye).sqrMagnitude<(NeedRoutes?.04f:.25f)) return;
        traceOrigin=null;
        if(cache)
            foreach(var c in cells.Values)
                if(c.Bounds.Contains(eye)) { traceOrigin=c; break; }
        traversals++;
        useFacing=portals.Value && portalFacing.Value;
        reuseTrace=cache || fastRoutes.Value;
        portalEye=eye;
        traced=true;
        route.Clear();
        foreach(var c in cells.Values)
        {
            c.Seen=false;
            foreach(var d in c.Doors) d.Passed=d.Prepared=false;
        }
        foreach(var c in cells.Values) if(c.Area.SqrDistance(eye)<1f) Expand(c,null);
        if(route.Count==0) { ShowAll(); return; }
        while(route.Count>0)
        {
            var d=route.Dequeue();
            if(!cells.TryGetValue(d.Target,out var c)) { ShowAll(); return; }
            Expand(c,d);
        }
        GuardSeams(eye);
        if(NeedRoutes)
        {
            RouteCounts();
            RefreshEffects(eye,changed || cache);
            if(portals.Value) { ApplyPortals(); return; }
            if(!structure.Value) return;
        }
        culledParts=0;
        foreach(var c in cells.Values)
        {
            if(c.Seen || c.Doors.Count==0 || c.Area.SqrDistance(eye)<=43*43) c.Show();
            else if(c.Disabled.Count==0)
            {
                foreach(var r in c.Parts)
                    if(r && r.enabled && !gridSources.Contains(r) && r.bounds.SqrDistance(eye)>43*43)
                    {
                        r.enabled=false;
                        c.Disabled.Add(r);
                    }
            }
            culledParts+=c.Disabled.Count;
        }
        foreach(var group in sharedChunks)
        {
            if(!group.mesh || group.owners.Count==0) continue;
            bool show=group.mesh.bounds.SqrDistance(eye)<=43*43;
            foreach(var owner in group.owners)
                if(owner.Seen || owner.Doors.Count==0 || owner.Area.SqrDistance(eye)<=43*43) { show=true; break; }
            if(group.mesh.enabled!=show) group.mesh.enabled=show;
        }
    }

    readonly Dictionary<string,List<Material>> originals=new();
    readonly List<(Tile tile,MeshRenderer renderer,Material old,Material shared)> replacements=new();
    static bool SameMaterial(Material a,Material b)
    {
        if(a.shader!=b.shader || a.renderQueue!=b.renderQueue || a.enableInstancing!=b.enableInstancing ||
           a.doubleSidedGI!=b.doubleSidedGI || a.globalIlluminationFlags!=b.globalIlluminationFlags ||
           !System.Linq.Enumerable.SequenceEqual(a.shaderKeywords,b.shaderKeywords)) return false;
        for(int p=0;p<a.passCount;p++)
        {
            var pass=a.GetPassName(p);
            if(a.GetShaderPassEnabled(pass)!=b.GetShaderPassEnabled(pass)) return false;
        }
        var shader=a.shader;
        for(int p=0;p<shader.GetPropertyCount();p++)
        {
            int id=shader.GetPropertyNameId(p);
            switch(shader.GetPropertyType(p))
            {
                case ShaderPropertyType.Texture:
                    if(a.GetTexture(id)!=b.GetTexture(id) || !a.GetTextureOffset(id).Equals(b.GetTextureOffset(id)) ||
                       !a.GetTextureScale(id).Equals(b.GetTextureScale(id))) return false;
                    break;
                case ShaderPropertyType.Color:
                case ShaderPropertyType.Vector:
                    if(!a.GetVector(id).Equals(b.GetVector(id))) return false;
                    break;
                case ShaderPropertyType.Range:
                case ShaderPropertyType.Float:
                    if(a.GetFloat(id)!=b.GetFloat(id)) return false;
                    break;
                default: return false;
            }
        }
        return true;
    }

    static bool DungeonMesh(Tile tile, MeshRenderer r)
    {
        if(!tile || !r || r.GetComponentInParent<Tile>(true)!=tile ||
           r.GetComponentInParent<GameNetcodeStuff.PlayerControllerB>(true) ||
           r.GetComponentInParent<DeadBodyInfo>(true) ||
           r.GetComponentInParent<SkinnedMeshRenderer>(true) ||
           r.GetComponentInParent<Animator>(true) || r.GetComponentInParent<Rigidbody>(true) ||
           r.GetComponentInParent<NetworkObject>(true)) return false;
        for(var t=r.transform;t && t!=tile.transform.parent;t=t.parent)
            if(!Presets.DungeonAsset(t.name)) return false;
        return true;
    }

    void PreparePart(Tile tile,MeshRenderer r)
    {
        if((!r.enabled && !(portals.Value && ManagedPart(tile,r))) ||
           r.GetComponentInParent<AnimatedObjectTrigger>() || r.GetComponentInParent<SteamValveHazard>() ||
           materials.Count==0 || !materials[0]) return;
        string name=materials[0].name;
        if(!name.Contains("Wall") && !name.Contains("Floor") && !name.Contains("Ceiling") &&
           !name.StartsWith("Pipe") && !name.Contains("SteelBar") && !name.Contains("Catwalk") &&
           !((name is "CaveRocks1" or "WarehouseConcrete") && r.name.Contains("Tile")))
        {
            if(!hasLoader || !generic.Value || !Presets.DungeonAsset(name)) return;
        }
        else if((structure.Value || portals.Value) && cells.TryGetValue(tile,out var c))
        {
            c.Parts.Add(r);
            c.Area.Encapsulate(r.bounds);
        }
        if((!dedup.Value && !srpClean.Value) || !r.gameObject.isStatic || r.isPartOfStaticBatch || materials.Count!=1 || r.HasPropertyBlock()) return;
        var m=materials[0];
        if(!m.shader || m.shader.name!="HDRP/Lit" || m.renderQueue>2500) return;
        const string suffix=" (Instance)";
        if(!name.EndsWith(suffix,System.StringComparison.Ordinal))
        {
            if(!originals.TryGetValue(name,out var list)) originals.Add(name,list=new());
            if(!list.Contains(m)) list.Add(m);
            return;
        }
        string key=name.Substring(0,name.Length-suffix.Length);
        if(!originals.TryGetValue(key,out var candidates)) originals.Add(key,candidates=new());
        foreach(var original in candidates)
            if(original==m) return;
            else if(original && SameMaterial(m,original))
            {
                r.sharedMaterial=original;
                materials[0]=original;
                replacements.Add((tile,r,m,original));
                return;
            }
        candidates.Add(m);
    }

    void ClearStructure()
    {
        ShowAll();
        foreach(var p in replacements)
            if(DungeonMesh(p.tile,p.renderer) && p.old && p.shared && Presets.DungeonAsset(p.old.name) && Presets.DungeonAsset(p.shared.name) && p.renderer.sharedMaterial==p.shared) p.renderer.sharedMaterial=p.old;
        replacements.Clear();
        originals.Clear();
        cells.Clear();
        route.Clear();
    }
}
