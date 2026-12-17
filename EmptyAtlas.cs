using System.Collections;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> trimAtlas;
    RenderTexture emptyAtlas;
    RenderTextureDescriptor originalAtlas;
    bool atlasGuarded, atlasUnavailable;

    // Never evict reflections. Only shrink the backing storage of an unused
    // cache, keeping HDRP's RTHandle, logical dimensions and allocator intact.
    void TryTrimAtlas()
    {
        if(!trimAtlas.Value || !master.Value || emptyAtlas || atlasUnavailable ||
           !(RenderPipelineManager.currentPipeline is HDRenderPipeline pipeline)) return;
        try
        {
            var caches=Traverse.Create(pipeline).Field("m_TextureCaches").GetValue();
            if(caches==null) return;
            var cache=Traverse.Create(caches).Property("reflectionProbeTextureCache").GetValue();
            if(cache==null) return;
            var state=Traverse.Create(cache);
            var history=state.Field("m_TextureLRUAndHash").GetValue() as IDictionary;
            var rt=state.Method("GetAtlasTexture").GetValue() as RenderTexture;
            if(history==null || !rt || !rt.IsCreated() ||
               !Policy.EmptyAtlas(rt.width,rt.height,history.Count) ||
               rt.dimension!=TextureDimension.Tex2DArray || rt.volumeDepth!=1 ||
               !rt.name.StartsWith("ReflectionProbeCacheTextureAtlas_") ||
               FindObjectOfType<ReflectionProbe>() || FindObjectOfType<HDProbe>()) return;
            if(!atlasGuarded)
            {
                var restore=new HarmonyMethod(typeof(Plugin),nameof(BeforeAtlasUse));
                foreach(var name in new[]{"ReserveReflectionProbeSlot","FetchCubeReflectionProbe",
                                           "FetchPlanarReflectionProbe","Clear"})
                {
                    var method=AccessTools.DeclaredMethod(cache.GetType(),name);
                    if(method==null || hooks.Patch(method,prefix:restore)==null)
                        throw new System.NotSupportedException(name);
                }
                atlasGuarded=true;
            }
            originalAtlas=rt.descriptor;
            var small=originalAtlas;
            small.width=512;
            small.height=256;
            small.mipCount=10;
            emptyAtlas=rt;
            rt.Release();
            rt.descriptor=small;
            if(!rt.Create()) throw new System.InvalidOperationException("Empty HDRP atlas");
            Logger.LogInfo("Empty reflection atlas compacted until first use.");
        }
        catch(System.Exception ex)
        {
            atlasUnavailable=true;
            RestoreAtlas();
            Logger.LogWarning("Reflection atlas optimization unavailable: "+ex.Message);
        }
    }

    static void BeforeAtlasUse()
    {
        if(current && current.emptyAtlas) current.RestoreAtlas();
    }

    void RestoreAtlas()
    {
        if(!emptyAtlas) return;
        var rt=emptyAtlas;
        rt.Release();
        rt.descriptor=originalAtlas;
        if(!rt.Create())
        {
            Logger.LogError("HDRP failed to restore its reflection atlas.");
            return;
        }
        emptyAtlas=null;
        Logger.LogInfo("Restored full HDRP reflection atlas.");
    }
}
