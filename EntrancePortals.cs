using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    // ImmersiveEntrance draws the linked camera manually. The visible door
    // and the camera it activates are on opposite sides of the teleport.
    static bool OptimizeDoors=>current && current.Active(current.entranceGuard);
    static void PortalDistance(ref bool __result,Transform ____pivot)
    {
        if(!__result || !OptimizeDoors || !____pivot) return;
        var local=GameNetworkManager.Instance?.localPlayerController;
        var cam=current.round ? current.round.activeCamera : null;
        if(!cam && local) cam=local.gameplayCamera;
        if(cam) __result=Policy.PortalRange((cam.transform.position-____pivot.position).sqrMagnitude);
    }

    // Constrain the size *before* the owner's texture reuse check. It still
    // allocates, binds both screens and releases its own render textures.
    static void PortalResolution(ref System.Drawing.Size __result)
    {
        if(!OptimizeDoors) return;
        var size=Policy.PortalSize(__result.Width,__result.Height);
        __result=new System.Drawing.Size(size.width,size.height);
    }

    static readonly FrameSettingsField[] portalPasses={
        FrameSettingsField.ShadowMaps, FrameSettingsField.ContactShadows,
        FrameSettingsField.ScreenSpaceShadows, FrameSettingsField.Volumetrics,
        FrameSettingsField.MotionVectors, FrameSettingsField.ObjectMotionVectors,
        FrameSettingsField.Postprocess
    };
    sealed class PortalState
    {
        internal double next;
        internal float clip;
        readonly HDAdditionalCameraData data;
        readonly bool custom;
        readonly FrameSettings previous;
        readonly FrameSettingsOverrideMask mask;
        internal PortalState(Camera camera)
        {
            clip=camera.farClipPlane;
            data=camera.GetComponent<HDAdditionalCameraData>();
            if(!data) return;
            custom=data.customRenderingSettings;
            previous=data.renderingPathCustomFrameSettings;
            mask=data.renderingPathCustomFrameSettingsOverrideMask;
            data.customRenderingSettings=true;
            foreach(var field in portalPasses)
            {
                data.renderingPathCustomFrameSettings.SetEnabled(field,false);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field]=true;
            }
        }
        internal void Restore(Camera camera)
        {
            if(camera) camera.farClipPlane=clip;
            if(!data) return;
            foreach(var field in portalPasses)
            {
                data.renderingPathCustomFrameSettings.SetEnabled(field,previous.IsEnabled(field));
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field]=mask.mask[(uint)field];
            }
            data.customRenderingSettings=custom;
        }
    }

    readonly Dictionary<Camera,PortalState> doorViews=new();
    static bool PortalFrame(Camera ____portalCamera,GameObject ____renderingContainer)
    {
        if(!OptimizeDoors || !____portalCamera || !____renderingContainer) return true;
        // UpdateScreenVisibility already tests the source screen against the
        // player's frustum each Update. Preserve its enter/exit side effects.
        if(!____renderingContainer.activeSelf) return false;
        if(!current.doorViews.TryGetValue(____portalCamera,out var state))
            current.doorViews.Add(____portalCamera,state=new PortalState(____portalCamera));
        return Policy.PortalDue(Time.unscaledTimeAsDouble,ref state.next);
    }

    // The original method recalculates the far plane on every render.
    // Clamp before SetNearClipPlane creates the oblique projection.
    static void PortalDepth(Camera ____portalCamera)
    {
        if(!OptimizeDoors || !____portalCamera || !current.doorViews.TryGetValue(____portalCamera,out var state)) return;
        state.clip=____portalCamera.farClipPlane;
        if(state.clip>28f) ____portalCamera.farClipPlane=28f;
    }
    static void PortalSleep(Camera ____portalCamera,GameObject ____renderingContainer)
    {
        if(____renderingContainer && !____renderingContainer.activeSelf) PortalRemoved(____portalCamera);
    }
    static void PortalRemoved(Camera ____portalCamera)
    {
        if(current && ____portalCamera && current.doorViews.TryGetValue(____portalCamera,out var state))
        {
            state.Restore(____portalCamera);
            current.doorViews.Remove(____portalCamera);
        }
    }
    void RestorePortals()
    {
        foreach(var pair in doorViews) pair.Value.Restore(pair.Key);
        doorViews.Clear();
    }
}
