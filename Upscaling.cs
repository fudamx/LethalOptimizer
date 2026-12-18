using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> enableFsr,autoFsr;
    ConfigEntry<float> sharpness;
    ConfigEntry<LowLatencyMode> latency;
    ConfigEntry<bool> autoLatency, smoothPacing, paceGc;
    void InitDisplay()
    {
        paceGc=Config.Bind(Sections.Rate,"PaceGameplayGC",true,"Limit incremental GC slices to 0.75 ms after landing. Does not disable garbage collection.");
        smoothPacing=Config.Bind(Sections.Rate,"SmoothFramePacing",true,"Request a two-frame queue when LowLatencyMode is Off. MaxFPS controls the optional cap with DisableVSync.");
        latency=Config.Bind(Sections.Group("Latency","LowLatencyMode"),"LowLatencyMode",LowLatencyMode.Off,"On requests a one-frame queue. OnPlusBoost additionally requests NVIDIA GPU boost.");
        autoLatency=Config.Bind(Sections.Group("Latency","AutoUltraLatency"),"AutoUltraLatency",false,"Use On for UltraFPS when the manual setting is Off. Disable for manual Off.");
    }
    HDAdditionalCameraData fsrData;
    bool previousDrs,previousOverride,previousDlss,fsrHooks;
    int fsrCamera;
    float previousSharp,fsrScale;
    static bool finalSettingsFound;

    void InstallFsrHooks()
    {
        try
        {
            finalSettingsFound=false;
            hooks.Patch(AccessTools.Method(typeof(HDRenderPipeline),"FinalPass"),
                transpiler:new HarmonyMethod(typeof(Plugin),nameof(PerCameraFinal)));
            if(!finalSettingsFound) throw new System.NotSupportedException("HDRP FinalPass settings unavailable");
            hooks.Patch(AccessTools.Method(typeof(DynamicResolutionHandler),"Update"),
                prefix:new HarmonyMethod(typeof(Plugin),nameof(PerCameraScale)));
            fsrHooks=true;
        }
        catch(System.Exception e){ fsrHooks=false; Logger.LogWarning("FSR unavailable: "+e.Message); }
    }

    // FinalPass reads RCAS settings separately from the asset. Only change the
    // value copied into this camera's pass, never the global pipeline asset.
    static IEnumerable<CodeInstruction> PerCameraFinal(IEnumerable<CodeInstruction> instructions)
    {
        var settings=AccessTools.Field(typeof(RenderPipelineSettings),"dynamicResolutionSettings");
        foreach(var instruction in instructions)
        {
            yield return instruction;
            if(instruction.opcode!=OpCodes.Ldfld || !Equals(instruction.operand,settings)) continue;
            finalSettingsFound=true;
            yield return new CodeInstruction(OpCodes.Ldarg_2);
            yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Plugin),nameof(WithSharpness)));
        }
    }
    static GlobalDynamicResolutionSettings WithSharpness(GlobalDynamicResolutionSettings settings,HDCamera camera)
    {
        var p=current;
        if(p && p.fsrData && p.fsrCamera!=0 && camera.camera && camera.camera.GetInstanceID()==p.fsrCamera)
        {
            settings.fsrOverrideSharpness=true;
            settings.fsrSharpness=p.fsrData.fsrSharpness;
        }
        return settings;
    }
    static void PerCameraScale(ref GlobalDynamicResolutionSettings __0,int ___s_ActiveCameraId)
    {
        var p=current;
        if(!p || p.fsrCamera==0 || p.fsrCamera!=___s_ActiveCameraId) return;
        __0.enabled=true;
        __0.enableDLSS=false;
        __0.dynResType=DynamicResolutionType.Software;
        __0.upsampleFilter=DynamicResUpscaleFilter.EdgeAdaptiveScalingUpres;
        __0.forceResolution=true;
        __0.minPercentage=__0.maxPercentage=__0.forcedPercentage=p.fsrScale*100f;
    }
    bool UseFsr(Camera cam,RenderTexture target,float scale)
    {
        if(!target || target.name!="PlayerScreen" || !fsrHooks || !SystemInfo.supportsComputeShaders ||
           !Presets.Fsr(ResolutionScalePreset.Custom,scale,enableFsr.Value || (autoFsr.Value && (scale==.60f || scale==.75f)),false))
        {
            StopFsr();
            return false;
        }
        if(!fsrData || fsrCamera!=cam.GetInstanceID())
        {
            StopFsr();
            if(!cam.TryGetComponent(out fsrData)) return false;
            RestoreScale();
            fsrCamera=cam.GetInstanceID();
            previousDrs=fsrData.allowDynamicResolution;
            previousDlss=fsrData.allowDeepLearningSuperSampling;
            previousOverride=fsrData.fsrOverrideSharpness;
            previousSharp=fsrData.fsrSharpness;
        }
        fsrScale=scale;
        fsrData.allowDynamicResolution=true;
        fsrData.allowDeepLearningSuperSampling=false;
        fsrData.fsrOverrideSharpness=true;
        fsrData.fsrSharpness=float.IsNaN(sharpness.Value) ? .75f : Mathf.Clamp01(sharpness.Value);
        return true;
    }
    void StopFsr()
    {
        fsrCamera=0;
        if(fsrData)
        {
            fsrData.allowDynamicResolution=previousDrs;
            fsrData.allowDeepLearningSuperSampling=previousDlss;
            fsrData.fsrOverrideSharpness=previousOverride;
            fsrData.fsrSharpness=previousSharp;
        }
        fsrData=null;
    }
}
