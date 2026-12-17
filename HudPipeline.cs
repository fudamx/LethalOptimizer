using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> directHud, leanGraph;
    Camera hudCamera;
    QuickMenuManager hudMenu;
    HDAdditionalCameraData hudData;
    Canvas hudRoot;
    int hudLayers;
    bool pendingUi, rejectedUi;
    float nextUiProbe;
    HDAdditionalCameraData.ClearColorMode savedClear;
    FrameSettings savedHud;
    FrameSettingsOverrideMask savedOverrides;
    bool savedCustom;
    CommandBuffer hudCommands;
    static readonly ShaderTagId UnlitUi=new("SRPDefaultUnlit");

    void InitPipeline()
    {
        directHud=Config.Bind("RenderPipeline","OptimizeUICameraPipeline",true,
            "Draw the stock screen camera canvas directly after the world, retaining its projection. Disable for custom HDRP HUD shaders.");
        leanGraph=Config.Bind("RenderPipeline","OptimizeCameraCullingAndGraph",true,
            "Skip scene lights, shadows, probes and occlusion queries during UI culling. Cache camera overrides until the camera or configuration changes.");
    }

    void TickPipeline()
    {
        if(!master.Value || (!directHud.Value && !leanGraph.Value) || !StartOfRound.Instance)
        {
            if(hudCommands!=null) ReleaseHud();
            rejectedUi=false;
            return;
        }
        var player=GameNetworkManager.Instance?.localPlayerController;
        if(!player || player.inTerminalMenu || (hudMenu && hudMenu.isMenuOpen))
        {
            if(hudCommands!=null) { ReleaseHud(); nextUiProbe=0; }
            return;
        }
        if(hudCommands!=null)
        {
            if(hudCamera && hudData && hudRoot && hudRoot.worldCamera==hudCamera &&
               hudRoot.renderMode==RenderMode.ScreenSpaceCamera && hudCamera.cullingMask==(directHud.Value?32:hudLayers) &&
               !hudCamera.targetTexture && hudCamera.isActiveAndEnabled) return;
            ReleaseHud();
        }
        if(rejectedUi || Time.unscaledTime<nextUiProbe) return;
        nextUiProbe=Time.unscaledTime+2;
        if(!hudMenu) hudMenu=FindObjectOfType<QuickMenuManager>(true);
        if(hudMenu && hudMenu.isMenuOpen) return;
        foreach(var c in Camera.allCameras)
        {
            if(!Policy.HudPipeline(c.name,c.cullingMask,c.targetTexture!=null) ||
               c.stereoEnabled || c.targetDisplay!=0 || c.farClipPlane>5.1f ||
               !c.TryGetComponent<HDAdditionalCameraData>(out var data) ||
               data.hasCustomRender || data.fullscreenPassthrough) continue;
            Canvas root=null;
            foreach(var canvas in FindObjectsOfType<Canvas>(true))
            {
                if(canvas.renderMode!=RenderMode.ScreenSpaceCamera || canvas.worldCamera!=c) continue;
                if(canvas.gameObject.layer!=5) return;
                if(canvas.isRootCanvas) root=canvas;
            }
            if(!root || !root.isActiveAndEnabled) continue;
            if(directHud.Value && LayerMask.LayerToName(5)!="UI") continue;
            if(c.cullingMask==1056 && LayerMask.LayerToName(10)!="Foliage") continue;
            foreach(var g in root.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
                if(g.gameObject.layer!=5) return;
            if(uiData==data) RestoreUi();
            hudCamera=c;
            hudRoot=root;
            hudData=data;
            hudLayers=c.cullingMask;
            savedClear=data.clearColorMode;
            savedCustom=data.customRenderingSettings;
            savedHud=data.renderingPathCustomFrameSettings;
            savedOverrides=data.renderingPathCustomFrameSettingsOverrideMask;
            hudCommands=new CommandBuffer {name="LethalOptimizer HUD"};
            if(directHud.Value)
            {
                c.cullingMask=32;
                data.clearColorMode=HDAdditionalCameraData.ClearColorMode.None;
            }
            data.customRenderingSettings=true;
            foreach(var f in uiFields)
            {
                if(!directHud.Value && (f==FrameSettingsField.OpaqueObjects || f==FrameSettingsField.Postprocess ||
                    f==FrameSettingsField.CustomPostProcess)) continue;
                data.renderingPathCustomFrameSettings.SetEnabled(f,false);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)f]=true;
            }
            if(!directHud.Value) return;
            data.customRender+=QueueHud;
            RenderPipelineManager.endContextRendering+=DrawHud;
            return;
        }
    }

    // HDRP calls customRender while preparing cameras, before PlayerScreen has
    // been drawn. Defer composition to avoid displaying the previous world frame.
    void QueueHud(ScriptableRenderContext context,HDCamera camera)=>pendingUi=true;

    void DrawHud(ScriptableRenderContext context,List<Camera> cameras)
    {
        if(!pendingUi || !hudCamera || !cameras.Contains(hudCamera)) return;
        pendingUi=false;
        try
        {
            var cam=hudCamera;
            if(!cam.TryGetCullingParameters(out var cp))
            {
                rejectedUi=true;
                ReleaseHud();
                return;
            }
            cp.cullingMask=32;
            if(leanGraph.Value)
            {
                cp.cullingOptions=CullingOptions.None;
                cp.maximumVisibleLights=0;
            }
            var visible=context.Cull(ref cp);
            context.SetupCameraProperties(cam);
            hudCommands.Clear();
            hudCommands.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            hudCommands.ClearRenderTarget(true,false,Color.clear);
            context.ExecuteCommandBuffer(hudCommands);
            var order=new SortingSettings(cam){criteria=SortingCriteria.CommonTransparent};
            var draw=new DrawingSettings(UnlitUi,order){perObjectData=PerObjectData.None};
            var filter=new FilteringSettings(RenderQueueRange.all,32);
            context.DrawRenderers(visible,ref draw,ref filter);
            context.DrawUIOverlay(cam);
            context.Submit();
        }
        catch(System.Exception ex)
        {
            rejectedUi=true;
            ReleaseHud();
            Logger.LogWarning("Restored HDRP UI rendering: "+ex.Message);
        }
    }

    void ReleaseHud()
    {
        pendingUi=false;
        RenderPipelineManager.endContextRendering-=DrawHud;
        if(hudData)
        {
            hudData.customRender-=QueueHud;
            if(hudData.clearColorMode==HDAdditionalCameraData.ClearColorMode.None) hudData.clearColorMode=savedClear;
            foreach(var f in uiFields)
            {
                if(!hudData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)f] ||
                   hudData.renderingPathCustomFrameSettings.IsEnabled(f)) continue;
                hudData.renderingPathCustomFrameSettings.SetEnabled(f,savedHud.IsEnabled(f));
                hudData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)f]=savedOverrides.mask[(uint)f];
            }
            hudData.customRenderingSettings=savedCustom;
        }
        if(hudCamera && hudCamera.cullingMask==32) hudCamera.cullingMask=hudLayers;
        hudCommands?.Release();
        hudCommands=null;
        hudCamera=null;
        hudData=null;
        hudRoot=null;
    }
}
