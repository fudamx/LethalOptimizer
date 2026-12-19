using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> cameraOverrides, wholeDungeon, stripPasses, exclusive, ultraStrip, ultraScreen, ghostRate, slicePlots;
    static readonly FrameSettingsField[] heavyPasses={
        FrameSettingsField.DepthOfField, FrameSettingsField.MotionBlur,
        FrameSettingsField.Bloom
    };
    bool viewInside, viewStrip, requestedExclusive;
    FullScreenMode oldMode;
    bool Strip=>master.Value && Policy.UltraOption(preset.Value==Preset.UltraFPS,ultraStrip.Value,stripPasses.Value);

    void InitThroughput()
    {
        ConfigEntry<bool> Flag(string key,bool value,string hint)=>Config.Bind("RenderPipeline",key,value,hint);
        cameraOverrides=Flag("OverrideGameplayHDRP",false,"Opt into preset-specific camera passes and reduced fog budgets. Off preserves the game camera settings.");
        wholeDungeon=Flag("WholeDungeonStaticBatching",true,"Include eligible small fixtures in tile-local batches. Requires static batching. Next dungeon.");
        stripPasses=Flag("StripHeavyHDRPPasses",false,"Disable bloom, motion blur, and DOF. Limit decals to 20 m.");
        ultraStrip=Flag("AutoUltraStrip",false,"Enable StripHeavyHDRPPasses automatically in UltraFPS.");
        exclusive=Flag("PreferExclusiveFullscreen",false,"Request Windows exclusive fullscreen. Actual mode depends on driver support.");
        ultraScreen=Flag("AutoUltraExclusive",false,"Request exclusive fullscreen automatically in UltraFPS.");
        ghostRate=Config.Bind(Sections.Pack,"ThrottleFacilityGhost",true,"Space out crazy ghost actions by at least 0.5 seconds.");
        slicePlots=Flag("TimeSliceEnemyPlanning",true,"Separate hourly outdoor and vent planning by one frame, then schedule one successful vent assignment per frame.");
    }

    void UpdateDisplayMode()
    {
        if(!master.Value || !Policy.UltraOption(preset.Value==Preset.UltraFPS,ultraScreen.Value,exclusive.Value))
        {
            RestoreDisplayMode();
            return;
        }
        if(requestedExclusive || Application.platform!=RuntimePlatform.WindowsPlayer || !Application.isFocused) return;
        oldMode=Screen.fullScreenMode;
        requestedExclusive=true;
        PinPrimary();
        if(oldMode!=FullScreenMode.ExclusiveFullScreen) Screen.fullScreenMode=FullScreenMode.ExclusiveFullScreen;
    }

    void RestoreDisplayMode()
    {
        if(requestedExclusive && oldMode!=FullScreenMode.ExclusiveFullScreen && Screen.fullScreenMode==FullScreenMode.ExclusiveFullScreen)
        {
            Screen.fullScreenMode=oldMode;
            PinPrimary();
        }
        requestedExclusive=false;
    }
}
