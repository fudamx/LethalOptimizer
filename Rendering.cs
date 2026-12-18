using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;
public sealed partial class Plugin
{
    ConfigEntry<string> scalePreset;
    ConfigEntry<float> customScale;
    ConfigEntry<int> shadowLimit;
    ConfigEntry<bool> budgetLights, motion, halfRate;

    void InitRendering()
    {
        budgetLights=Config.Bind(Sections.Group("Graphics","EnableShadowBudget"),"EnableShadowBudget",true,"Limit realtime shadow lights while landed.");
        shadowLimit=Config.Bind(Sections.Group("Graphics","MaxActiveShadowLights"),"MaxActiveShadowLights",6,
            new ConfigDescription("Balanced/Custom limit. Performance uses 4 and UltraFPS 2.",new AcceptableValueRange<int>(0,64)));
        motion=Config.Bind(Sections.Group("Camera","DisableMotionVectors"),"DisableMotionVectors",false,"Explicit opt-in only. Keep vectors for motion blur, temporal AA and fog reprojection.");
        halfRate=Config.Bind(Sections.Group("CPU","ThrottleDistantEnemyAnimators"),"ThrottleDistantEnemyAnimators",true,"Half rate only for event-free cosmetic enemy loops behind closed doors beyond 30m.");
    }

    Camera scaledCamera;
    RenderTexture screen;
    int baseWidth,baseHeight,scaledWidth,scaledHeight;
    bool scaleFailed;
    static bool Resize(Camera cam,RenderTexture rt,int w,int h)
    {
        // Keep the texture identity shared by PlayerScreen, HUD and custom passes.
        var old=rt.descriptor;
        var next=old;
        next.width=w; next.height=h;
        bool bound=cam && cam.targetTexture==rt;
        if(bound) cam.targetTexture=null;
        try
        {
            rt.Release();
            rt.descriptor=next;
            if(rt.Create()) return true;
        }
        catch(System.Exception e){ Debug.LogWarning(e.Message); }
        finally
        {
            if(!rt.IsCreated())
            {
                rt.descriptor=old;
                rt.Create();
            }
            if(bound) cam.targetTexture=rt;
        }
        return false;
    }
    void RestoreScale()
    {
        if(screen && screen.width==scaledWidth && screen.height==scaledHeight)
            Resize(scaledCamera,screen,baseWidth,baseHeight);
        screen=null; scaledCamera=null;
        scaledWidth=scaledHeight=0;
    }
    void ScaleView(Camera cam)
    {
        var local=GameNetworkManager.Instance?.localPlayerController;
        var target=cam && local && !local.isPlayerDead && local.gameplayCamera==cam ? cam.targetTexture : null;
        var mode=scalePreset.Value;
        var fixedSize=Sections.Target(mode,Screen.width,Screen.height);
        bool absolute=fixedSize.width>0 && fixedSize.height>0;
        float scale=mode=="Custom"?Presets.Scale(ResolutionScalePreset.Custom,customScale.Value):1f;
        if(screen && (target!=screen || scaledCamera!=cam || screen.width!=scaledWidth || screen.height!=scaledHeight))
            RestoreScale();
        if(target && hdInstalled && hdGuard.Value && !absolute)
            scale=Presets.SharedScale(screen ? baseWidth : target.width,scale);
        if(UseFsr(cam,target,scale)) return;
        if(!target || target.name!="PlayerScreen" || (!absolute && scale==1f) || scaleFailed)
        {
            if(screen) RestoreScale();
            return;
        }
        if(!screen)
        {
            baseWidth=target.width;
            baseHeight=target.height;
        }
        int limit=SystemInfo.maxTextureSize;
        int w=absolute ? fixedSize.width : Presets.Pixels(baseWidth,scale,limit);
        int h=absolute ? fixedSize.height : Presets.Pixels(baseHeight,scale,limit);
        if(w>limit || h>limit)
        {
            RestoreScale();
            scaleFailed=true;
            Logger.LogWarning("Requested resolution exceeds the GPU texture limit.");
            return;
        }
        if(target.width==w && target.height==h) return;
        if(!Resize(cam,target,w,h))
        {
            scaleFailed=true;
            Logger.LogWarning("Cannot resize PlayerScreen. Restoring native size.");
            RestoreScale();
            return;
        }
        screen=target; scaledCamera=cam; scaledWidth=w; scaledHeight=h;
    }

    readonly List<(float score,Light light)> ranked=new();
    readonly Dictionary<Light,LightShadows> limited=new();
    readonly Plane[] shadowPlanes=new Plane[6];
    float nextBudget,nextScale;
    void ClearBudget()
    {
        foreach(var p in limited)
            if(p.Key && p.Key.shadows==LightShadows.None) p.Key.shadows=p.Value;
        limited.Clear();
        ranked.Clear();
    }
    void BudgetShadows(Camera cam,bool inside)
    {
        if(!inside || !budgetLights.Value)
        {
            if(limited.Count!=0) ClearBudget();
            return;
        }
        var eye=cam.transform.position;
        GeometryUtility.CalculateFrustumPlanes(cam,shadowPlanes);
        ranked.Clear();
        foreach(var l in allLights)
        {
            if(!l || wallMaps.ContainsKey(l) || !l.isActiveAndEnabled || (l.shadows==LightShadows.None && !limited.ContainsKey(l))) continue;
            var point=l.transform.position;
            float sq=(point-eye).sqrMagnitude;
            bool sun=l.type==LightType.Directional;
            bool visible=sun || GeometryUtility.TestPlanesAABB(shadowPlanes,new Bounds(point,Vector3.one*(2*l.range)));
            ranked.Add((entranceSpots.ContainsKey(l) && sq<=45*45 ? -2 : sun ? -1 : visible ? sq : sq+10000,l));
        }
        ranked.Sort((a,b)=>a.score.CompareTo(b.score));
        int max=Presets.ShadowLimit(preset.Value,shadowLimit.Value);
        if(idleChecks.Value)
        {
            shadowNow=Mathf.Min(max,ranked.Count);
            peakShadows=Mathf.Max(peakShadows,shadowNow);
            nextLightAudit=Time.unscaledTime+.21f;
        }
        // Remove outgoing casters before admitting replacements.
        for(int i=ranked.Count-1;i>=0;i--)
        {
            var l=ranked[i].light;
            if(i>=max)
            {
                if(l.shadows==LightShadows.None) continue;
                limited[l]=l.shadows;
                l.shadows=LightShadows.None;
            }
            else if(limited.TryGetValue(l,out var old))
            {
                if(l.shadows==LightShadows.None) l.shadows=old;
                limited.Remove(l);
            }
        }
    }

    bool motionOff;
    void MotionPass(Camera cam)
    {
        if(!view) return;
        var hd=HDCamera.GetOrCreate(cam);
        var blur=hd.volumeStack?.GetComponent<MotionBlur>();
        bool temporal=view.antialiasing==HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing ||
            hd.frameSettings.IsEnabled(FrameSettingsField.ReprojectionForVolumetrics);
        bool off=Presets.SkipMotion(motion.Value,blur==null || blur.IsActive(),temporal);
        if(off==motionOff) return;
        SetMotion(FrameSettingsField.ObjectMotionVectors,off);
        SetMotion(FrameSettingsField.MotionVectors,off);
        motionOff=off;
    }
    void SetMotion(FrameSettingsField field,bool off)
    {
        view.renderingPathCustomFrameSettings.SetEnabled(field,!off && previous.IsEnabled(field));
        view.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field]=off || previousMask.mask[(uint)field];
    }
    void RenderTick(Camera cam)
    {
        if(Time.unscaledTime<nextBudget) return;
        nextBudget=Time.unscaledTime+.2f;
        // Scale is also maintained while the ship is in orbit.
        bool inside=cam && Inside(cam);
        BudgetShadows(cam,cam && landed);
        UpdateFrameCost(cam,inside);
        if(inside && cameraOverrides.Value) MotionPass(cam);
    }
}
