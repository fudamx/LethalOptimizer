using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Tile=DunGen.Tile;

namespace LethalOptimizer.V1100;

public sealed partial class Plugin
{
    readonly Dictionary<(Material,int,uint,ShadowCastingMode,bool,LightProbeUsage,ReflectionProbeUsage,MotionVectorGenerationMode),List<MeshRenderer>> meshGroups=new();
    readonly List<(GameObject node,Mesh mesh,MeshRenderer[] sources)> joins=new();
    bool QueueJoin(MeshRenderer r)
    {
        if(!joinMeshes.Value || !r.enabled || r.isPartOfStaticBatch || r.forceRenderingOff ||
           !r.gameObject.activeInHierarchy || materials.Count!=1 || !materials[0] ||
           !Presets.JoinMaterial(materials[0].name) || !materials[0].shader || materials[0].shader.name!="HDRP/Lit" ||
           materials[0].renderQueue>2500 || r.HasPropertyBlock() || r.lightmapIndex>=0 || r.realtimeLightmapIndex>=0 ||
           r.probeAnchor || r.additionalVertexStreams || r.GetComponentInParent<LODGroup>() ||
           r.GetComponentInParent<AnimatedObjectTrigger>() || r.GetComponentInParent<SteamValveHazard>() ||
           r.GetComponentInParent<InteractTrigger>() || r.transform.localToWorldMatrix.determinant<=0 ||
           !r.TryGetComponent<MeshFilter>(out var f) || !f.sharedMesh || !f.sharedMesh.isReadable ||
           f.sharedMesh.subMeshCount!=1 || f.sharedMesh.GetTopology(0)!=MeshTopology.Triangles) return false;
        var key=(materials[0],r.gameObject.layer,r.renderingLayerMask,r.shadowCastingMode,r.receiveShadows,
                 r.lightProbeUsage,r.reflectionProbeUsage,r.motionVectorGenerationMode);
        if(!meshGroups.TryGetValue(key,out var list)) meshGroups.Add(key,list=new());
        list.Add(r);
        return true;
    }
    IEnumerable<int> JoinRoom(Tile tile)
    {
        foreach(var list in meshGroups.Values)
        {
            yield return 0;
            if(!tile || list.Count<2) continue;
            CombineGroup(tile,list);
        }
        meshGroups.Clear();
    }
    void CombineGroup(Tile tile,List<MeshRenderer> list)
    {
        var first=list[0];
        if(!first || !first.sharedMaterial) return;
        var parts=new CombineInstance[list.Count];
        var root=tile.transform.worldToLocalMatrix;
        int vertices=0;
        for(int i=0;i<list.Count;i++)
        {
            var r=list[i];
            if(!r || !r.enabled || !r.gameObject.activeInHierarchy || r.sharedMaterial!=first.sharedMaterial ||
               r.shadowCastingMode!=first.shadowCastingMode || !r.TryGetComponent<MeshFilter>(out var f) || !f.sharedMesh) return;
            vertices+=f.sharedMesh.vertexCount;
            if(vertices>65534) return;
            parts[i]=new CombineInstance{mesh=f.sharedMesh,transform=root*r.localToWorldMatrix};
        }
        var mesh=new Mesh{name="LO "+first.sharedMaterial.name};
        GameObject node=null;
        try
        {
            mesh.CombineMeshes(parts,true,true,false);
            if(mesh.vertexCount!=vertices || mesh.subMeshCount!=1 || mesh.GetIndexCount(0)==0) { Destroy(mesh); return; }
            node=new GameObject(mesh.name){layer=first.gameObject.layer};
            node.transform.SetParent(tile.transform,false);
            node.AddComponent<MeshFilter>().sharedMesh=mesh;
            var dest=node.AddComponent<MeshRenderer>();
            dest.sharedMaterial=first.sharedMaterial;
            dest.shadowCastingMode=first.shadowCastingMode;
            dest.receiveShadows=first.receiveShadows;
            dest.lightProbeUsage=first.lightProbeUsage;
            dest.reflectionProbeUsage=first.reflectionProbeUsage;
            dest.motionVectorGenerationMode=first.motionVectorGenerationMode;
            dest.renderingLayerMask=first.renderingLayerMask;
            if(cells.TryGetValue(tile,out var cell))
            {
                cell.Parts.Add(dest);
                cell.Area.Encapsulate(dest.bounds);
            }
            if(clutter.Value && first.sharedMaterial.name=="Pipe1" && node.layer==0)
                details.Add(new Detail{Mesh=dest,Bounds=dest.bounds,Hide=true});
            joins.Add((node,mesh,list.ToArray()));
            foreach(var r in list) r.enabled=false;
        }
        catch(System.Exception ex)
        {
            if(node) Destroy(node);
            Destroy(mesh);
            Logger.LogWarning("Room combine skipped: "+ex.Message);
        }
    }
    void RestoreJoins()
    {
        meshGroups.Clear();
        foreach(var item in joins)
        {
            if(item.node) { item.node.SetActive(false); Destroy(item.node); }
            foreach(var r in item.sources) if(r) r.enabled=true;
            if(item.mesh) Destroy(item.mesh);
        }
        joins.Clear();
    }
}
