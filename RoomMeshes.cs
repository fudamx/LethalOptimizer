using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Tile=DunGen.Tile;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    readonly Dictionary<(Material,int,int,uint,ShadowCastingMode,bool,LightProbeUsage,ReflectionProbeUsage,MotionVectorGenerationMode),List<MeshRenderer>> meshGroups=new();
    readonly List<(GameObject node,Mesh mesh,MeshRenderer[] sources)> joins=new();
    readonly Dictionary<(Transform,Vector3Int,Material,int,uint,ShadowCastingMode,bool,LightProbeUsage,ReflectionProbeUsage,MotionVectorGenerationMode),List<MeshRenderer>> chunks=new();
    readonly List<(MeshRenderer mesh,List<Cell> owners)> sharedChunks=new();
    bool QueueJoin(Tile tile,MeshRenderer r)
    {
        if((!joinMeshes.Value && !spatial.Value) || r.isPartOfStaticBatch || r.forceRenderingOff ||
           !r.gameObject.activeInHierarchy || materials.Count==0 || r.HasPropertyBlock() || r.lightmapIndex>=0 || r.realtimeLightmapIndex>=0 ||
           r.probeAnchor || r.additionalVertexStreams || r.GetComponentInParent<LODGroup>() ||
           r.GetComponentInParent<AnimatedObjectTrigger>() || r.GetComponentInParent<SteamValveHazard>() ||
           r.GetComponentInParent<InteractTrigger>() || r.transform.localToWorldMatrix.determinant<=0 ||
           !r.TryGetComponent<MeshFilter>(out var f) || !f.sharedMesh || (!f.sharedMesh.isReadable && !gpuMeshes.Value) ||
           f.sharedMesh.subMeshCount!=materials.Count) return false;
        int layer=r.gameObject.layer;
        if(layer is not (0 or 8 or 24) || r.GetComponentInParent<Animation>() ||
           r.GetComponentInParent<AudioSource>() || r.GetComponentInParent<Light>() ||
           r.GetComponentInParent<Turret>() || r.GetComponentInParent<Landmine>()) return false;
        for(var t=r.transform;t && t!=tile.transform;t=t.parent)
            if(!Presets.FixedPart(t.name)) return false;
        for(int i=0;i<materials.Count;i++)
        {
            var m=materials[i];
            if(!m || !m.shader || m.shader.name!="HDRP/Lit" || m.renderQueue>2500 ||
               !Presets.FixedPart(m.name) || f.sharedMesh.GetTopology(i)!=MeshTopology.Triangles) return false;
        }
        bool legacy=materials.Count==1 && Presets.JoinMaterial(materials[0].name);
        bool grid=spatial.Value && materials.Count==1 && (Presets.StructuralSlot(materials[0].name) ||
            (!f.sharedMesh.isReadable && Policy.BufferPart(materials[0].name))) &&
            ManagedPart(tile,r) &&
            !r.name.ToLowerInvariant().Contains("collider") && r.bounds.size.sqrMagnitude>2.25f;
        if(!f.sharedMesh.isReadable && !grid) return false;
        if(!grid && ((!r.enabled && !(preIndex && spatial.Value && legacy && ManagedPart(tile,r))) || !joinMeshes.Value || (!expandMeshes.Value && !legacy))) return false;
        // Keep small clutter and structural bounds independent for distance culling.
        int bucket=expandMeshes.Value ? (layer==0 && (r.bounds.size.sqrMagnitude<=2.25f ||
            (materials[0].name.StartsWith("Pipe") && r.bounds.size.sqrMagnitude<=81)) ? 1 : 0) : materials[0].GetInstanceID();
        if(grid || (!spatial.Value && expandMeshes.Value && chunkMeshes.Value && layer==8 && Presets.StructuralSlot(materials[0].name)))
        {
            if(tile && tile.transform.parent)
            {
                var pos=r.bounds.center;
                var cell=grid ? new Vector3Int(Policy.Chunk(pos.x),0,Policy.Chunk(pos.z)) : Vector3Int.RoundToInt(pos/16f);
                var chunk=(tile.transform.parent,cell,materials[0],layer,
                    r.renderingLayerMask,r.shadowCastingMode,r.receiveShadows,r.lightProbeUsage,r.reflectionProbeUsage,r.motionVectorGenerationMode);
                if(!chunks.TryGetValue(chunk,out var entries)) chunks.Add(chunk,entries=new());
                entries.Add(r);
                if(!f.sharedMesh.isReadable && entries.Count>1) RequestCopy(f.sharedMesh);
                if(entries.Count==2 && entries[0] && entries[0].TryGetComponent<MeshFilter>(out var prev) &&
                   prev.sharedMesh && !prev.sharedMesh.isReadable) RequestCopy(prev.sharedMesh);
                return true;
            }
        }
        if(!joinMeshes.Value || !f.sharedMesh.isReadable) return false;
        var key=(materials[0],bucket,r.gameObject.layer,r.renderingLayerMask,r.shadowCastingMode,r.receiveShadows,
                 r.lightProbeUsage,r.reflectionProbeUsage,r.motionVectorGenerationMode);
        if(!meshGroups.TryGetValue(key,out var list)) meshGroups.Add(key,list=new());
        list.Add(r);
        return true;
    }
    IEnumerable<int> JoinRoom(Tile tile)
    {
        foreach(var pair in meshGroups)
        {
            yield return 0;
            if(!tile) continue;
            var list=pair.Value;
            if(list.Count>=2) CombineGroup(tile,list,pair.Key.Item2==1);
            else if(wholeDungeon.Value && list.Count==1 && list[0]) Candidate(list[0]);
        }
        meshGroups.Clear();
        if(roomIndex+1!=rooms.Count) yield break;
        FinishCopies();
        foreach(var group in chunks)
        {
            yield return 0;
            if(group.Key.Item1 && group.Value.Count>1)
                CombineGroup(null,group.Value,false,group.Key.Item1);
            else if(wholeDungeon.Value && group.Value.Count==1 && group.Value[0]) Candidate(group.Value[0]);
        }
        chunks.Clear();
        ReleaseCopies();
    }
    bool CombineGroup(Tile tile,List<MeshRenderer> list,bool small,Transform chunkRoot=null)
    {
        var first=list[0];
        if(!first || !first.sharedMaterial) return false;
        var parts=new List<CombineInstance>();
        var slots=new List<Material>();
        var map=new List<int>();
        var parent=chunkRoot ? chunkRoot : tile.transform;
        var root=parent.worldToLocalMatrix;
        var owners=chunkRoot ? new List<Cell>() : null;
        bool managed=tile && preIndex && spatial.Value && !first.enabled;
        int vertices=0,unread=0;
        foreach(var r in list)
        {
            if(!r || (!managed && !r.enabled && !(chunkRoot && spatial.Value)) || (managed && !ManagedPart(tile,r)) || !r.gameObject.activeInHierarchy || r.HasPropertyBlock() ||
               r.shadowCastingMode!=first.shadowCastingMode || !r.TryGetComponent<MeshFilter>(out var f) || !f.sharedMesh) return false;
            if(chunkRoot)
            {
                var owner=r.GetComponentInParent<Tile>();
                if(!owner || owner.transform.parent!=parent) return false;
                if(cells.TryGetValue(owner,out var area) && !owners.Contains(area)) owners.Add(area);
            }
            r.GetSharedMaterials(materials);
            if(!SafeSurface(r,materials) || r.isPartOfStaticBatch || r.additionalVertexStreams ||
               f.sharedMesh.subMeshCount!=materials.Count || materials[0]!=first.sharedMaterial ||
               (chunkRoot && spatial.Value && materials.Count!=1)) return false;
            for(int i=0;i<materials.Count;i++)
            {
                var m=materials[i];
                if(!m || !Presets.FixedPart(m.name) || m.renderQueue>2500) return false;
                vertices+=f.sharedMesh.vertexCount;
                if(vertices>65534) return false;
                var source=f.sharedMesh;
                if(!source.isReadable)
                {
                    if(!copies.TryGetValue(source,out var copy) || copy.Failed || !copy.Mesh) return false;
                    source=copy.Mesh;
                    unread++;
                }
                parts.Add(new CombineInstance{mesh=source,subMeshIndex=i,transform=root*r.localToWorldMatrix});
                int slot=slots.IndexOf(m);
                if(slot<0) { slot=slots.Count; slots.Add(m); }
                map.Add(slot);
            }
        }
        if(slots.Count>=parts.Count) return false;
        var mesh=new Mesh{name="LO "+first.sharedMaterial.name};
        GameObject node=null;
        try
        {
            mesh.CombineMeshes(parts.ToArray(),slots.Count==1,true,false);
            if(mesh.vertexCount==0 || mesh.subMeshCount!=(slots.Count==1?1:parts.Count)) { Destroy(mesh); return false; }
            if(slots.Count>1)
            {
                // Keep the vertex streams intact. Coalesce only triangles sharing the exact same asset.
                var indices=new List<int>[slots.Count];
                for(int i=0;i<indices.Length;i++) indices[i]=new List<int>();
                for(int i=0;i<parts.Count;i++) indices[map[i]].AddRange(mesh.GetTriangles(i));
                mesh.subMeshCount=slots.Count;
                for(int i=0;i<indices.Length;i++) mesh.SetTriangles(indices[i],i,false);
                mesh.RecalculateBounds();
            }
            node=new GameObject(mesh.name){layer=first.gameObject.layer};
            node.transform.SetParent(parent,false);
            node.AddComponent<MeshFilter>().sharedMesh=mesh;
            var dest=node.AddComponent<MeshRenderer>();
            dest.sharedMaterials=slots.ToArray();
            dest.shadowCastingMode=first.shadowCastingMode;
            dest.receiveShadows=first.receiveShadows;
            dest.lightProbeUsage=first.lightProbeUsage;
            dest.reflectionProbeUsage=first.reflectionProbeUsage;
            dest.motionVectorGenerationMode=first.motionVectorGenerationMode;
            dest.renderingLayerMask=first.renderingLayerMask;
            if(chunkRoot && !spatial.Value) sharedChunks.Add((dest,owners));
            else if(!managed && tile && cells.TryGetValue(tile,out var cell))
            {
                cell.Parts.Add(dest);
                cell.Area.Encapsulate(dest.bounds);
            }
            if(clutter.Value && (expandMeshes.Value ? small : first.sharedMaterial.name=="Pipe1" && node.layer==0))
                details.Add(new Detail{Mesh=dest,Bounds=dest.bounds,Hide=true});
            var sources=list.ToArray();
            joins.Add((node,mesh,sources));
            if(wholeDungeon.Value && Use(batching) && !small) dungeonBatch.Add(node);
            joinedUnread+=unread;
            if(managed || (chunkRoot && spatial.Value)) TrackGrid(dest,sources);
            else foreach(var r in list) r.enabled=false;
            return true;
        }
        catch(System.Exception ex)
        {
            if(node) Destroy(node);
            Destroy(mesh);
            Logger.LogWarning("Room combine skipped: "+ex.Message);
            return false;
        }
    }
    void RestoreJoins()
    {
        chunks.Clear(); sharedChunks.Clear();
        meshGroups.Clear();
        foreach(var item in joins)
        {
            if(item.node) { item.node.SetActive(false); Destroy(item.node); }
            foreach(var r in item.sources) if(r && !gridSources.Contains(r)) r.enabled=true;
            if(item.mesh) Destroy(item.mesh);
        }
        ClearGrid();
        joins.Clear();
    }
}
