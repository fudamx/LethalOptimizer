using System.Collections.Generic;
using UnityEngine;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    static readonly int metalId=Shader.PropertyToID("_Metallic");
    static readonly int[] glossIds={Shader.PropertyToID("_Smoothness"),Shader.PropertyToID("_SmoothnessRemapMax")};
    readonly Dictionary<(Material material,int id),(float original,float written)> gloss=new();

    void ApplyGloss()
    {
        // Only visit scene geometry on camera setup/landing. Skip unloaded assets,
        // character skins, particle systems and duplicate slots on batched meshes.
        var seen=new HashSet<Material>();
        var slots=new List<Material>();
        foreach(var renderer in FindObjectsOfType<MeshRenderer>(true))
        {
            if(!renderer) continue;
            if(renderer.name=="StartRoomElevator") AlignEntrance(renderer);
            bool world=Presets.DungeonAsset(renderer.name);
            renderer.GetSharedMaterials(slots);
            foreach(var material in slots)
                if(material && (world || waterPass) && seen.Add(material))
                {
                    if(material.shader && material.shader.name=="HDRP/Decal" && material.name.StartsWith("Puddle1"))
                    {
                        LimitFinish(material,"_SmoothnessRemapMax",.69f);
                        LimitFinish(material,"_Smoothness",.69f);
                        LimitFinish(material,"_DecalBlend",.67f);
                        FilterFinish(material,"_BaseColorMap");
                        continue;
                    }
                    if(material.name=="MetalWall" && material.shader && material.shader.name=="HDRP/Lit")
                    {
                        FilterFinish(material,"_NormalMap");
                        LimitFinish(material,"_Smoothness",.32f);
                        LimitFinish(material,"_SmoothnessRemapMax",.38f);
                        continue;
                    }
                    if(waterPass && ApplyWater(material)) continue;
                    if(world) ApplySurfaceGloss(material);
                    else seen.Remove(material);
                }
        }
    }

    void ApplySurfaceGloss(Material m)
    {
        if(!m.shader || m.shader.name!="HDRP/Lit" || m==polishedPanel || finishes.ContainsKey(m) || m.name.StartsWith("LO worn ",System.StringComparison.Ordinal)) return;
        float target=Presets.Gloss(m.name,m.HasProperty(metalId)?m.GetFloat(metalId):0);
        if(target==0) return;
        foreach(int id in glossIds)
        {
            if(!m.HasProperty(id) || gloss.ContainsKey((m,id))) continue;
            float old=m.GetFloat(id);
            if(old>=target) continue;
            gloss.Add((m,id),(old,target));
            m.SetFloat(id,target);
        }
    }

    readonly Dictionary<MeshFilter,(Mesh source,Mesh copy)> aligned=new();
    readonly Dictionary<Texture,(FilterMode mode,int level)> surfaceFilters=new();
    void AlignEntrance(MeshRenderer r)
    {
        if(!r.TryGetComponent<MeshFilter>(out var filter) || aligned.ContainsKey(filter) || r.isPartOfStaticBatch ||
           !r.sharedMaterial || r.sharedMaterial.name!="MetalWall" || !r.GetComponentInParent<DunGen.Tile>(true)) return;
        var m=filter.sharedMesh;
        if(!m || !m.isReadable || m.vertexCount!=3436 || m.subMeshCount!=9 || m.name!="StartRoomElevator") return;
        var v=m.vertices; var uv=m.uv; var norm=m.normals; var tang=m.tangents;
        if(uv.Length!=v.Length || norm.Length!=v.Length || tang.Length!=v.Length) return;
        // Match the source panel's texel density, with the same vertical origin on all faces.
        var reserved=new HashSet<int>();
        for(int j=1;j<m.subMeshCount;j++) reserved.UnionWith(m.GetTriangles(j));
        foreach(int i in m.GetTriangles(0))
        {
            if(reserved.Contains(i) || Mathf.Abs(norm[i].y)>=.05f) continue;
            var u=Vector3.Cross(Vector3.up,norm[i]).normalized;
            uv[i]=new Vector2(Vector3.Dot(u,v[i])*.548f,-2.55f+v[i].y*.38f);
            tang[i]=new Vector4(u.x,u.y,u.z,-1);
        }
        var copy=Instantiate(m);
        copy.uv=uv;
        copy.tangents=tang;
        aligned.Add(filter,(m,copy));
        filter.sharedMesh=copy;
    }

    void FilterFinish(Material m,string key)
    {
        if(!m.HasProperty(key) || !m.GetTexture(key)) return;
        var t=m.GetTexture(key);
        if(surfaceFilters.ContainsKey(t)) return;
        surfaceFilters[t]=(t.filterMode,t.anisoLevel);
        t.filterMode=FilterMode.Trilinear;
        t.anisoLevel=Mathf.Max(t.anisoLevel,12);
    }

    void LimitFinish(Material m,string key,float cap)
    {
        int id=Shader.PropertyToID(key);
        if(!m.HasProperty(id) || gloss.ContainsKey((m,id))) return;
        float old=m.GetFloat(id);
        if(old<=cap) return;
        gloss[(m,id)]=(old,cap);
        m.SetFloat(id,cap);
    }

    void RestoreGloss()
    {
        foreach(var pair in aligned)
        {
            if(pair.Key && pair.Key.sharedMesh==pair.Value.copy) pair.Key.sharedMesh=pair.Value.source;
            if(pair.Value.copy) Destroy(pair.Value.copy);
        }
        aligned.Clear();
        foreach(var pair in surfaceFilters)
        {
            var t=pair.Key;
            if(!t) continue;
            if(t.filterMode==FilterMode.Trilinear) t.filterMode=pair.Value.mode;
            if(t.anisoLevel==12) t.anisoLevel=pair.Value.level;
        }
        surfaceFilters.Clear();
        foreach(var pair in gloss)
        {
            var (m,id)=pair.Key;
            if(m && m.HasProperty(id) && m.GetFloat(id)==pair.Value.written)
                m.SetFloat(id,pair.Value.original);
        }
        gloss.Clear();
    }
}
