using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1100;

public sealed partial class Plugin
{
    ConfigEntry<bool> enableFsr,autoFsr;
    ConfigEntry<float> sharpness;
    ConfigEntry<LowLatencyMode> latency;
    ConfigEntry<bool> autoLatency;
    void InitDisplay()
    {
        enableFsr=Config.Bind("Upscaling","EnableFSR1",false,"Request HDRP FSR 1 for a reduced PlayerScreen scale, including Custom.");
        autoFsr=Config.Bind("Upscaling","AutoFSR1",true,"Use FSR 1 at Low_60 and Medium_75. Turn both FSR flags off for ordinary scaling.");
        sharpness=Config.Bind("Upscaling","FSRSharpness",.75f,new ConfigDescription("RCAS strength, 0 disables sharpening.",new AcceptableValueRange<float>(0,1)));
        latency=Config.Bind("Latency","LowLatencyMode",LowLatencyMode.Off,"On requests a one-frame queue. OnPlusBoost additionally requests NVIDIA GPU boost.");
        autoLatency=Config.Bind("Latency","AutoUltraLatency",false,"Use On for UltraFPS when the manual setting is Off. Disable for manual Off.");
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
           !Presets.Fsr(scalePreset.Value,scale,enableFsr.Value,autoFsr.Value))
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
