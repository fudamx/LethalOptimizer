using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> instancing, clutter, minor, simplifyDecals;
    ConfigEntry<int> cutoff, resolution;
    readonly FrameSettingsField[] passes = {
        FrameSettingsField.SubsurfaceScattering, FrameSettingsField.Transmission,
        FrameSettingsField.Distortion, FrameSettingsField.SSR,
        FrameSettingsField.TransparentSSR, FrameSettingsField.Volumetrics, FrameSettingsField.SSAO
    };
    ConfigEntry<bool>[] disable;
    HDAdditionalCameraData view;
    bool custom;
    FrameSettings previous;
    FrameSettingsOverrideMask previousMask;
    bool[] changedPass;

    void InitGraphics()
    {
        darkDoorGlass=Config.Bind(Sections.Lights,"DarkDoorGlass",true,
            "Reduce the additive blue tint on stock facility doors only. Turn off to keep the original RGB.");
        instancing = Config.Bind(Sections.Group("Graphics","Instancing"),"Instancing",true,"Enable instancing on shared opaque HDRP/Lit room materials.");
        clutter = Config.Bind(Sections.Group("Graphics","SmallProps"),"SmallProps",true,"Hide distant static room clutter while inside.");
        simplifyDecals = Config.Bind(Sections.Group("Graphics","RoomDecals"),"RoomDecals",true,"Limit interior projector draw distance.");
        minor = Config.Bind(Sections.Group("Graphics","MinorShadows"),"MinorShadows",true,"Limit short range room point-light shadows.");
        cutoff = Config.Bind(Sections.Group("Graphics","PropMeters"),"PropMeters",33,new ConfigDescription("Clutter cutoff",new AcceptableValueRange<int>(30,35)));
        resolution = Config.Bind(Sections.Group("Graphics","ShadowPixels"),"ShadowPixels",256,new ConfigDescription("Minor light shadow cap",new AcceptableValueList<int>(128,256,512)));
        disable = new ConfigEntry<bool>[passes.Length];
        changedPass = new bool[passes.Length];
        for(int i=0;i<passes.Length;i++)
            disable[i] = passes[i]==FrameSettingsField.SSAO ? ssao : Config.Bind(Sections.Advanced,"Disable"+passes[i],passes[i]!=FrameSettingsField.Volumetrics,
                "Disable this HDRP pass on the local interior gameplay camera.");
    }

    bool Inside(Camera cam)
    {
        var local=GameNetworkManager.Instance?.localPlayerController;
        return local && !local.isPlayerDead && local.isInsideFactory && local.gameplayCamera==cam;
    }

    bool contactOverride;
    void AdjustCamera(Camera cam,bool inside)
    {
        bool strip=Strip && GameNetworkManager.Instance?.localPlayerController?.gameplayCamera==cam;
        bool contact=Visual(contactShadows) && GameNetworkManager.Instance?.localPlayerController?.gameplayCamera==cam;
        inside &= cameraOverrides.Value;
        if(view && (inside!=viewInside || strip!=viewStrip || view.gameObject!=cam.gameObject)) RestoreCamera();
        if((!inside && !strip && !contact) || view || !cam.TryGetComponent(out view)) return;
        viewInside=inside;
        viewStrip=strip;
        custom=view.customRenderingSettings;
        previous=view.renderingPathCustomFrameSettings;
        previousMask=view.renderingPathCustomFrameSettingsOverrideMask;
        bool any=false;
        for(int i=0;i<passes.Length;i++)
        {
            changedPass[i]=passes[i]==FrameSettingsField.SSAO || (preset.Value==Preset.Custom ? disable[i].Value : preset.Value==Preset.UltraFPS && passes[i]!=FrameSettingsField.Volumetrics);
            // HDRP frame settings are camera-wide. Keep the game's glass passes even on UltraFPS.
            if(!inside || passes[i] is FrameSettingsField.Transmission or FrameSettingsField.Distortion
                or FrameSettingsField.SSR or FrameSettingsField.TransparentSSR) changedPass[i]=false;
            if(!changedPass[i]) continue;
            any=true;
            view.renderingPathCustomFrameSettings.SetEnabled(passes[i],passes[i]==FrameSettingsField.SSAO && !Use(ssao));
            view.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)passes[i]]=true;
        }
        if(strip) foreach(var field in heavyPasses)
        {
            view.renderingPathCustomFrameSettings.SetEnabled(field,false);
            view.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field]=true;
        }
        contactOverride=contact;
        if(contact)
        {
            view.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.ContactShadows,true);
            view.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.ContactShadows]=true;
        }
        if(any || strip || contact) view.customRenderingSettings=true;
    }
    void RestoreCamera()
    {
        if(!view) { motionOff=false; return; }
        if(motionOff)
        {
            SetMotion(FrameSettingsField.ObjectMotionVectors,false);
            SetMotion(FrameSettingsField.MotionVectors,false);
            motionOff=false;
        }
        for(int i=0;i<passes.Length;i++)
        {
            if(!changedPass[i]) continue;
            var field=passes[i];
            view.renderingPathCustomFrameSettings.SetEnabled(field,previous.IsEnabled(field));
            view.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field]=previousMask.mask[(uint)field];
        }
        if(viewStrip) foreach(var field in heavyPasses)
        {
            view.renderingPathCustomFrameSettings.SetEnabled(field,previous.IsEnabled(field));
            view.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field]=previousMask.mask[(uint)field];
        }
        if(contactOverride)
        {
            var contact=FrameSettingsField.ContactShadows;
            view.renderingPathCustomFrameSettings.SetEnabled(contact,previous.IsEnabled(contact));
            view.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)contact]=previousMask.mask[(uint)contact];
        }
        view.customRenderingSettings=custom;
        view=null;
    }
}
