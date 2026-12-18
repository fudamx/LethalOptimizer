using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    // ImmersiveEntrance draws the linked camera manually. The visible door
    // and the camera it activates are on opposite sides of the teleport.
    static bool OptimizeDoors=>current && current.Active(current.entranceGuard);
    static Camera DoorEye()
    {
        var local=GameNetworkManager.Instance?.localPlayerController;
        return local && !local.isPlayerDead ? local.gameplayCamera :
            current.round ? current.round.spectateCamera : null;
    }
    static bool WithinDoorRange(Transform pivot)
    {
        var cam=DoorEye();
        return !cam || !pivot || Policy.PortalRange((cam.transform.position-pivot.position).sqrMagnitude);
    }
    static bool PortalNearby(bool ____isLocalPlayerInRange,Transform ____pivot)
    {
        // Let the owner handle a transition out of range once (weather, screen and linked camera).
        return ____isLocalPlayerInRange || !OptimizeDoors || WithinDoorRange(____pivot);
    }
    static void PortalDistance(ref bool __result,Transform ____pivot)
    {
        if(__result && OptimizeDoors) __result=WithinDoorRange(____pivot);
    }

    readonly Plane[] doorPlanes=new Plane[6];
    static bool PortalVisible(Renderer __0,Camera __1,ref bool __result)
    {
        if(!OptimizeDoors) return true;
        __result=false;
        if(__0 && __1)
        {
            GeometryUtility.CalculateFrustumPlanes(__1,current.doorPlanes);
            __result=GeometryUtility.TestPlanesAABB(current.doorPlanes,__0.bounds);
        }
        return false;
    }

    static IEnumerable<CodeInstruction> WrapPortalRender(IEnumerable<CodeInstruction> code)
    {
        var render=AccessTools.Method(typeof(Camera),nameof(Camera.Render),System.Type.EmptyTypes);
        var wrapper=AccessTools.Method(typeof(Plugin),nameof(RenderDoorView));
        foreach(var instruction in code)
        {
            if(instruction.Calls(render))
            {
                if(current) current.portalWrapped=true;
                instruction.opcode=System.Reflection.Emit.OpCodes.Call;
                instruction.operand=wrapper;
            }
            yield return instruction;
        }
    }

    // Only undo culling owned by this plugin. The original code brackets this
    // call with its own sun/blackSkyVolume changes. Never touch colliders.
    readonly List<Renderer> temporarilyShown=new();
    static void RenderDoorView(Camera camera)
    {
        var p=current;
        // This wrapper runs even when the frame-rate limiter is disabled.
        if(p && p.outsideCull.Value)
        {
            p.portalUntil=Time.unscaledTime+.25f;
            p.RestoreOutsideLights();
        }
        if(!OptimizeDoors || !p.doorViews.TryGetValue(camera,out var state) || !state.exterior ||
            p.temporarilyShown.Count!=0)
        {
            camera.Render();
            return;
        }
        try
        {
            if(p.ownsTerrain) p.ShowForPortal(p.terrainMesh);
            foreach(var renderer in p.hidden) p.ShowForPortal(renderer);
            camera.Render();
        }
        finally
        {
            foreach(var renderer in p.temporarilyShown) if(renderer) renderer.forceRenderingOff=true;
            p.temporarilyShown.Clear();
        }
    }
    void ShowForPortal(Renderer renderer)
    {
        if(!renderer || !renderer.forceRenderingOff) return;
        temporarilyShown.Add(renderer);
        renderer.forceRenderingOff=false;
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
        readonly Plane[] planes=new Plane[6];
        Vector3 anchor;
        Quaternion orientation;
        float fov;
        double lastMotion;
        bool slow;
        internal float clip;

        // Test a cumulative pose delta so even a slow pan wakes the camera.
        internal bool Due(Camera portal,bool adaptive)
        {
            double now=Time.unscaledTimeAsDouble;
            bool quiet=false;
            var eye=adaptive ? DoorEye() : null;
            if(eye && eye.isActiveAndEnabled && now-next<.25 && next>0)
            {
                var t=eye.transform;
                float delta=(t.position-anchor).sqrMagnitude;
                float dot=Mathf.Abs(Quaternion.Dot(t.rotation,orientation));
                if(fov!=eye.fieldOfView || !Policy.StillPose(delta,dot))
                    ResetPose(eye,now);
                else if(Policy.PortalQuiet(now,lastMotion,delta,dot))
                    quiet=!Activity(portal);
            }
            else if(eye) ResetPose(eye,now);
            if(slow && !quiet) next=0;
            slow=quiet;
            return Policy.PortalDue(now,ref next,quiet);
        }

        void ResetPose(Camera eye,double now)
        {
            anchor=eye.transform.position;
            orientation=eye.transform.rotation;
            fov=eye.fieldOfView;
            lastMotion=now;
        }

        bool Activity(Camera portal)
        {
            var game=current.round;
            var manager=RoundManager.Instance;
            if(!game || !manager || game.allPlayerScripts==null || manager.SpawnedEnemies==null ||
               (exterior && (!game.currentLevel || game.currentLevel.currentWeather!=LevelWeatherType.None))) return true;
            GeometryUtility.CalculateFrustumPlanes(portal,planes);
            bool InView(Vector3 position)
            {
                // Expand around the root to include limbs, jumps and tall enemies.
                return GeometryUtility.TestPlanesAABB(planes,new Bounds(position,Vector3.one*12f));
            }
            foreach(var p in game.allPlayerScripts)
                if(p && p.isPlayerControlled && !p.isPlayerDead && !p.IsLocalPlayer && InView(p.transform.position)) return true;
            foreach(var enemy in manager.SpawnedEnemies)
                if(enemy && !enemy.isEnemyDead && InView(enemy.transform.position)) return true;
            return false;
        }
        internal readonly bool exterior;
        readonly HDAdditionalCameraData data;
        readonly bool custom;
        readonly FrameSettings previous;
        readonly FrameSettingsOverrideMask mask;
        internal PortalState(Camera camera,bool outside)
        {
            exterior=outside;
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
    static bool PortalFrame(Component __instance,Camera ____portalCamera,GameObject ____renderingContainer)
    {
        if(!OptimizeDoors || !____portalCamera || !____renderingContainer) return true;
        // UpdateScreenVisibility already tests the source screen against the
        // player's frustum each Update. Preserve its enter/exit side effects.
        if(!____renderingContainer.activeSelf) return false;
        if(!current.doorViews.TryGetValue(____portalCamera,out var state))
        {
            // Resolve once on activation. IsOutside refers to the destination.
            var outside=AccessTools.Property(__instance.GetType(),"IsOutside")?.GetValue(__instance) is true;
            current.doorViews.Add(____portalCamera,state=new PortalState(____portalCamera,outside));
        }
        return state.Due(____portalCamera,current.adaptivePortal.Value);
    }

    // The original method recalculates the far plane on every render.
    // Clamp before SetNearClipPlane creates the oblique projection.
    static void PortalDepth(Camera ____portalCamera)
    {
        if(!OptimizeDoors || !____portalCamera || !current.doorViews.TryGetValue(____portalCamera,out var state)) return;
        state.clip=____portalCamera.farClipPlane;
        float clip=Policy.PortalClip(state.exterior,state.clip);
        if(clip!=state.clip) ____portalCamera.farClipPlane=clip;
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
