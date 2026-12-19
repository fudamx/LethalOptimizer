using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> gtao,reflections,qualityFog,filmic;
    bool HasAtmosphere=>Visual(gtao) || Visual(reflections) || Visual(qualityFog) || Visual(filmic);
    bool allowAo,allowSsr,allowFog,allowBloom;
    ComputeShader bundledSSR,stockSSR;
    FieldInfo shaderSlot;
    object shaderOwner;
    bool shaderAttempted;
    Fog activeMist;

    void InitAtmosphere()
    {
        ConfigEntry<bool> Effect(string key,string hint)=>Config.Bind("Graphics",key,false,"Custom only. "+hint);
        gtao=Effect("EnableAmbientOcclusionGTAO","Subtle ambient shading at surface intersections.");
        reflections=Effect("EnableScreenSpaceReflections","40-step reflections of visible objects on smooth surfaces.");
        qualityFog=Effect("HighQualityVolumetricFog","Finer fog grid and directional light scattering.");
        filmic=Effect("EnableFilmicLightBloom","High-threshold bloom with Neutral tonemapping.");
        var method=AccessTools.Method(typeof(FrameSettings),"Sanitize",
            new[]{typeof(FrameSettings).MakeByRefType(),typeof(Camera),typeof(RenderPipelineSettings)});
        if(method!=null) hooks.Patch(method,prefix:new HarmonyMethod(typeof(Plugin),nameof(EnableVisualPasses)));
    }

    // Only alter the camera-local copies, before HDRP applies its own compatibility checks.
    static void EnableVisualPasses(ref FrameSettings __0,Camera __1,ref RenderPipelineSettings __2)
    {
        var p=current;
        if(!p || !p.visualCamera || !__1 || __1.gameObject!=p.visualCamera.gameObject) return;
        if(p.allowAo) { __2.supportSSAO=true; __0.SetEnabled(FrameSettingsField.SSAO,true); }
        if(p.allowSsr) { __2.supportSSR=true; __0.SetEnabled(FrameSettingsField.SSR,true); }
        if(p.allowSsr && p.waterPass)
        {
            __2.supportSSRTransparent=true;
            __0.SetEnabled(FrameSettingsField.TransparentSSR,true);
            __0.SetEnabled(FrameSettingsField.TransparentPrepass,true);
        }
        if(p.allowFog)
        {
            __0.SetEnabled(FrameSettingsField.AtmosphericScattering,true);
            __0.SetEnabled(FrameSettingsField.Volumetrics,true);
        }
        if(p.allowBloom)
        {
            __0.SetEnabled(FrameSettingsField.Postprocess,true);
            __0.SetEnabled(FrameSettingsField.Bloom,true);
            __0.SetEnabled(FrameSettingsField.Tonemapping,true);
        }
    }

    static void OverrideField(VolumeComponent component,string field)
    {
        if(AccessTools.Field(component.GetType(),field)?.GetValue(component) is VolumeParameter parameter)
            parameter.overrideState=true;
    }

    void ConfigureAtmosphere(VolumeProfile profile)
    {
        if(Visual(gtao) && SystemInfo.supportsComputeShaders)
        {
            var ao=profile.Add<ScreenSpaceAmbientOcclusion>();
            ao.intensity.Override(.45f);
            ao.radius.Override(.50f);
            ao.temporalAccumulation.Override(false);
            allowAo=true;
        }
        if(Visual(reflections) && EnableReflectionShader())
        {
            var ssr=profile.Add<ScreenSpaceReflection>();
            ssr.enabled.Override(true);
            waterPass=Visual(reflectiveWater);
            if(waterPass) ssr.enabledTransparent.Override(true);
            ssr.quality.Override(3);
            ssr.rayMaxIterations=40;
            ssr.minSmoothness=.16f;
            ssr.smoothnessFadeStart=.22f;
            OverrideField(ssr,"m_RayMaxIterations");
            OverrideField(ssr,"m_MinSmoothness");
            OverrideField(ssr,"m_SmoothnessFadeStart");
            allowSsr=true;
        }
        if(Visual(qualityFog))
        {
            var f=profile.Add<Fog>();
            f.enabled.Override(true);
            f.enableVolumetricFog.Override(true);
            f.quality.Override(3);
            f.fogControlMode=FogControl.Manual;
            OverrideField(f,"m_FogControlMode");
            f.screenResolutionPercentage.Override(10f);
            f.volumeSliceCount.Override(64);
            activeMist=f;
            f.anisotropy.Override(.15f);
            allowFog=true;
        }
        if(Visual(filmic))
        {
            var bloom=profile.Add<Bloom>();
            bloom.threshold.Override(1.35f);
            bloom.intensity.Override(.25f);
            profile.Add<Tonemapping>().mode.Override(TonemappingMode.Neutral);
            allowBloom=true;
        }
    }

    static bool Usable(ComputeShader shader)=>shader && shader.IsSupported(0) && shader.IsSupported(1);
    bool EnableReflectionShader()
    {
        if(!SystemInfo.supportsComputeShaders || !(RenderPipelineManager.currentPipeline is HDRenderPipeline pipe)) return false;
        try
        {
            var res=AccessTools.Property(typeof(HDRenderPipeline),"defaultResources").GetValue(pipe);
            shaderOwner=AccessTools.Field(res.GetType(),"shaders").GetValue(res);
            shaderSlot=AccessTools.Field(shaderOwner.GetType(),"screenSpaceReflectionsCS");
            stockSSR=(ComputeShader)shaderSlot.GetValue(shaderOwner);
            // Probing the stripped player variant with IsSupported itself logs SSR_APPROX.
            bool knownPlayer=Application.unityVersion=="2022.3.62f2" && SystemInfo.graphicsDeviceType==GraphicsDeviceType.Direct3D11;
            if(!knownPlayer) return stockSSR && stockSSR.keywordSpace.FindKeyword("SSR_APPROX").isValid && Usable(stockSSR);
            if(!shaderAttempted)
            {
                shaderAttempted=true;
                {
                    using var stream=typeof(Plugin).Assembly.GetManifestResourceStream("LO.SSR");
                    var bundle=AssetBundle.LoadFromStream(stream);
                    if(bundle)
                    {
                        try { bundledSSR=bundle.LoadAsset<ComputeShader>("ScreenSpaceReflections"); }
                        finally { bundle.Unload(false); }
                    }
                }
                if(!Usable(bundledSSR)) Logger.LogWarning("SSR unavailable on this Unity version or graphics device.");
            }
            if(!Usable(bundledSSR)) return false;
            shaderSlot.SetValue(shaderOwner,bundledSSR);
            return true;
        }
        catch(Exception ex)
        {
            Logger.LogWarning("SSR skipped: "+ex.Message);
            return false;
        }
    }

    void ReleaseAtmosphere(bool unload)
    {
        activeMist=null;
        RestoreWater();
        RestoreGloss();
        Shader.SetGlobalFloat(IndoorSSR,0);
        allowAo=allowSsr=allowFog=allowBloom=false;
        if(shaderOwner!=null && bundledSSR && shaderSlot?.GetValue(shaderOwner)==(object)bundledSSR)
            shaderSlot.SetValue(shaderOwner,stockSSR);
        shaderOwner=null;
        if(unload && bundledSSR) { Destroy(bundledSSR); bundledSSR=null; shaderAttempted=false; }
    }
}
