using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> cameraOverrides, wholeDungeon, stripPasses, exclusive, ultraStrip, ultraScreen, ghostRate, slicePlots;
    readonly List<GameObject> dungeonBatch=new();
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
        wholeDungeon=Flag("WholeDungeonStaticBatching",true,"Batch remaining readable structural meshes together instead of per tile. Requires static batching. Next dungeon.");
        stripPasses=Flag("StripHeavyHDRPPasses",false,"Disable bloom, motion blur, and DOF. Limit decals to 20 m.");
        ultraStrip=Flag("AutoUltraStrip",false,"Enable StripHeavyHDRPPasses automatically in UltraFPS.");
        exclusive=Flag("PreferExclusiveFullscreen",false,"Request Windows exclusive fullscreen. Actual mode depends on driver support.");
        ultraScreen=Flag("AutoUltraExclusive",false,"Request exclusive fullscreen automatically in UltraFPS.");
        ghostRate=Config.Bind(Sections.Pack,"ThrottleFacilityGhost",true,"Space out crazy ghost actions by at least 0.5 seconds.");
        slicePlots=Flag("TimeSliceEnemyPlanning",true,"Schedule at most one successful vent assignment per frame on the host.");
    }

    void FlushDungeon()
    {
        if(dungeonBatch.Count<2) { dungeonBatch.Clear(); return; }
        // Grid outputs sleep during landing. Only our own outputs may be
        // enabled transiently, without crossing a frame or exposing sources.
        var sleepingOutputs=new List<MeshRenderer>();
        try
        {
            foreach(var group in grids)
            {
                var output=group.Output;
                if(output && !output.enabled && dungeonBatch.Contains(output.gameObject))
                {
                    sleepingOutputs.Add(output);
                    output.enabled=true;
                }
            }
            dungeonBatch.RemoveAll(go=>!go || !go.activeInHierarchy ||
                !go.TryGetComponent<MeshRenderer>(out var r) || !r.enabled || r.isPartOfStaticBatch ||
                r.forceRenderingOff || gridSources.Contains(r) || go.GetComponentInParent<Animator>() ||
                go.GetComponentInParent<Rigidbody>() || go.GetComponentInParent<DoorLock>() ||
                go.GetComponentInParent<GrabbableObject>() || !go.TryGetComponent<MeshFilter>(out var filter) ||
                !filter.sharedMesh || !filter.sharedMesh.isReadable || !BatchSurface(r));
            if(dungeonBatch.Count<2) return;
            StaticBatchingUtility.Combine(dungeonBatch.ToArray(),null);
            int count=0;
            foreach(var go in dungeonBatch)
                if(go && go.TryGetComponent<MeshRenderer>(out var r) && r.isPartOfStaticBatch) count++;
            combined+=count;
            Logger.LogInfo($"Dungeon static batch: {count}/{dungeonBatch.Count}");
        }
        catch(System.Exception e) { Logger.LogWarning(e.Message); }
        finally
        {
            foreach(var output in sleepingOutputs) if(output) output.enabled=false;
            dungeonBatch.Clear();
        }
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
