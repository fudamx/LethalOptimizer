using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> reflectiveWater;
    bool waterPass;
    readonly Dictionary<Material,(int id,float old,bool keyword)> waterFlags=new();

    bool ApplyWater(Material m)
    {
        if(!m.shader || !Policy.Water(m.shader.name,m.name)) return false;
        // The shipped Shader Graph serializes Smoothness under a generated Vector1 GUID.
        if(m.shader.name=="Shader Graphs/WaterShaderHDRP")
        {
            for(int i=0;i<m.shader.GetPropertyCount();i++)
                if(m.shader.GetPropertyDescription(i)=="Smoothness" &&
                   m.shader.GetPropertyType(i) is UnityEngine.Rendering.ShaderPropertyType.Float or UnityEngine.Rendering.ShaderPropertyType.Range)
                    WaterGloss(m,m.shader.GetPropertyNameId(i));
        }
        else foreach(int property in glossIds) WaterGloss(m,property);
        bool transparent=m.HasProperty("_SurfaceType") && m.GetFloat("_SurfaceType")==1;
        string flag=transparent?"_ReceivesSSRTransparent":"_ReceivesSSR";
        string keyword=transparent?"_DISABLE_SSR_TRANSPARENT":"_DISABLE_SSR";
        if(m.HasProperty(flag) && !waterFlags.ContainsKey(m) && (m.GetFloat(flag)!=1 || m.IsKeywordEnabled(keyword)))
        {
            waterFlags.Add(m,(Shader.PropertyToID(flag),m.GetFloat(flag),m.IsKeywordEnabled(keyword)));
            m.SetFloat(flag,1);
            HDMaterial.ValidateMaterial(m);
            m.DisableKeyword(keyword);
        }
        return true;
    }

    void WaterGloss(Material m,int id)
    {
        if(!m.HasProperty(id) || gloss.ContainsKey((m,id))) return;
        float old=m.GetFloat(id);
        if(old>=.92f) return;
        gloss.Add((m,id),(old,.92f));
        m.SetFloat(id,.92f);
    }

    void RestoreWater()
    {
        waterPass=false;
        foreach(var pair in waterFlags)
        {
            var m=pair.Key;
            var (id,old,keyword)=pair.Value;
            if(!m || !m.HasProperty(id) || m.GetFloat(id)!=1) continue;
            m.SetFloat(id,old);
            HDMaterial.ValidateMaterial(m);
            string key=id==Shader.PropertyToID("_ReceivesSSRTransparent")?"_DISABLE_SSR_TRANSPARENT":"_DISABLE_SSR";
            if(keyword) m.EnableKeyword(key); else m.DisableKeyword(key);
        }
        waterFlags.Clear();
    }
}
