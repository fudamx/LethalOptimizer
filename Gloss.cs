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
            bool world=Presets.DungeonAsset(renderer.name);
            renderer.GetSharedMaterials(slots);
            foreach(var material in slots)
                if(material && (world || waterPass) && seen.Add(material))
                {
                    if(waterPass && ApplyWater(material)) continue;
                    if(world) ApplySurfaceGloss(material);
                    else seen.Remove(material);
                }
        }
    }

    void ApplySurfaceGloss(Material m)
    {
        if(!m.shader || m.shader.name!="HDRP/Lit" || m==polishedPanel || finishes.ContainsKey(m)) return;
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

    void RestoreGloss()
    {
        foreach(var pair in gloss)
        {
            var (m,id)=pair.Key;
            if(m && m.HasProperty(id) && m.GetFloat(id)==pair.Value.written)
                m.SetFloat(id,pair.Value.original);
        }
        gloss.Clear();
    }
}
