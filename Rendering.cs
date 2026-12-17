using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;
public sealed partial class Plugin
{
    ConfigEntry<ResolutionScalePreset> scalePreset;
    ConfigEntry<float> customScale;
    ConfigEntry<int> shadowLimit;
    ConfigEntry<bool> budgetLights, motion, halfRate;

    void InitRendering()
    {
        scalePreset=Config.Bind("Resolution","ResolutionScalePreset",ResolutionScalePreset.Native,
            "Scale the original PlayerScreen texture. Native leaves its size unchanged. UI resolution is independent.");
        customScale=Config.Bind("Resolution","CustomRenderScale",1f,
            new ConfigDescription("Custom 3D scale. 0.5 halves each dimension; 2 doubles both.",new AcceptableValueRange<float>(.5f,2f)));
        budgetLights=Config.Bind("Graphics","EnableShadowBudget",true,"Limit realtime shadow lights while landed.");
        shadowLimit=Config.Bind("Graphics","MaxActiveShadowLights",6,
            new ConfigDescription("Balanced/Custom limit. Performance uses 4 and UltraFPS 2.",new AcceptableValueRange<int>(0,64)));
        motion=Config.Bind("Camera","DisableMotionVectors",false,"Skip motion vectors without motion blur. Automatic in Performance and UltraFPS.");
        halfRate=Config.Bind("CPU","ThrottleDistantEnemyAnimators",true,"Half rate only for event-free cosmetic enemy loops behind closed doors beyond 30m.");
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
        float scale=Presets.Scale(scalePreset.Value,customScale.Value);
        if(target && hdInstalled && hdGuard.Value)
            scale=Presets.SharedScale(screen && screen==target ? baseWidth : target.width,scale);
        if(UseFsr(cam,target,scale)) return;
        if(screen && (target!=screen || scaledCamera!=cam || scale==1f ||
            screen.width!=scaledWidth || screen.height!=scaledHeight)) RestoreScale();
        if(!target || target.name!="PlayerScreen" || scale==1f || scaleFailed) return;
        if(!screen)
        {
            baseWidth=target.width;
            baseHeight=target.height;
        }
        int w=Presets.Pixels(baseWidth,scale,SystemInfo.maxTextureSize);
        int h=Presets.Pixels(baseHeight,scale,SystemInfo.maxTextureSize);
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
            if(!l || !l.isActiveAndEnabled || (l.shadows==LightShadows.None && !limited.ContainsKey(l))) continue;
            var point=l.transform.position;
            float sq=(point-eye).sqrMagnitude;
            bool sun=l.type==LightType.Directional;
            bool visible=sun || GeometryUtility.TestPlanesAABB(shadowPlanes,new Bounds(point,Vector3.one*(2*l.range)));
            ranked.Add((entranceSpots.ContainsKey(l) && sq<=45*45 ? -2 : sun ? -1 : visible ? sq : sq+10000,l));
        }
        ranked.Sort((a,b)=>a.score.CompareTo(b.score));
        int max=Presets.ShadowLimit(preset.Value,shadowLimit.Value);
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
        bool off=Presets.SkipMotion(preset.Value,motion.Value,blur==null || blur.IsActive());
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
        if(inside) MotionPass(cam);
    }
}
