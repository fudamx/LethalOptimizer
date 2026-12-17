using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.UI;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> cacheMaps,stripUi,joinMeshes,cullLayers,boneLimit,quietAudio;
    void InitFrameCost()
    {
        ConfigEntry<bool> Flag(string key,string description)=>Config.Bind(Sections.Group("FrameCost",key),key,true,description);
        chunkMeshes=Config.Bind(Sections.Group("FrameCost","CombineAdjacentStructures"),"CombineAdjacentStructures",false,"Merge matching floor and wall surfaces across tiles in 16m cells.");
        expandMeshes=Config.Bind(Sections.Group("FrameCost","ExpandRoomMaterials"),"ExpandRoomMaterials",false,"Combine compatible opaque multi-material structures and props within each room.");
        manualRate=Flag("ThrottleDistantAnimatorRate","Drive safe invisible looping animations beyond 28m at 18 Hz.");
        quickChecks=Flag("CacheVanillaChecks","Reuse player input lookups, stagger distant light checks and skip idle occlusion.");
        cacheMaps=Flag("EnableOnDemandShadows","Cache stationary facility lights. Refresh near actors and moving bodies.");
        stripUi=Flag("OptimizeUICamera","Skip world effects and postprocessing on UI-only UICamera.");
        joinMeshes=Flag("CombineRoomStaticMeshes","Combine compatible structural meshes per tile.");
        cullLayers=Flag("CullInvisibleOverlays","Sleep transparent noninteractive visor graphics before canvas rebuild.");
        boneLimit=Flag("ReduceDistantSkinWeights","Two bone weights on distant invisible meshes.");
        quietAudio=Flag("ThrottleDistantAudio","Throttle inaudible 3D sources beyond their range.");
    }

    bool PlayingAudio(OccludeAudio c,AudioSource source,bool blocked,ref float interval)
    {
        if(!quietAudio.Value || source.spatialBlend<.99f || c.overridingLowPass) return true;
        float range=Mathf.Max(far.Value,source.maxDistance);
        float sq=(listener-source.transform.position).sqrMagnitude;
        if(blocked && occludedChecks.Value && sq>625 && landed && sq<=range*range)
        {
            float now=Time.unscaledTime;
            if(audioUntil.TryGetValue(c,out float until) && now<until)
            {
                interval+=Time.deltaTime;
                audioHits++;
                return false;
            }
            audioUntil[c]=now+(MaskedAudio(source,sq) ? .20f : .08f);
        }
        if(sq<=range*range) return true;
        return Tick(c);
    }

    readonly Dictionary<SkinnedMeshRenderer,SkinQuality> reducedBones=new();
    readonly List<Graphic> layers=new();
    readonly HashSet<Graphic> hiddenLayers=new();
    bool watching;
    void WatchLayer(Graphic g)
    {
        if(!cullLayers.Value || g.raycastTarget || !g.transform.parent) return;
        string parent=g.transform.parent.name;
        if(!(parent=="LT helmet glass" && g.name is "Upper lid" or "Lower lid" or "Peripheral vision") &&
           !(parent=="LT dome" && g.name=="Condensation")) return;
        if(!layers.Contains(g)) layers.Add(g);
        if(!watching) Canvas.preWillRenderCanvases+=CheckLayers;
        watching=true;
    }
    void CheckLayers()
    {
        foreach(var g in layers)
        {
            if(!g || !g.gameObject.activeInHierarchy) continue;
            // Do not infer opacity from the disabled CanvasRenderer, which is cleared on disable.
            if(Presets.Invisible(g.color.a,g.raycastTarget))
            {
                if(g.enabled) { hiddenLayers.Add(g); g.enabled=false; }
            }
            else if(hiddenLayers.Remove(g)) g.enabled=true;
        }
    }

    HDAdditionalCameraData uiData;
    FrameSettings uiBefore;
    FrameSettingsOverrideMask uiMask;
    bool uiCustom;
    static readonly FrameSettingsField[] uiFields={
        FrameSettingsField.ShadowMaps,FrameSettingsField.ContactShadows,FrameSettingsField.SSAO,
        FrameSettingsField.SSR,FrameSettingsField.TransparentSSR,FrameSettingsField.Volumetrics,
        FrameSettingsField.VolumetricClouds,FrameSettingsField.Decals,FrameSettingsField.Postprocess,
        FrameSettingsField.CustomPostProcess,FrameSettingsField.MotionVectors,FrameSettingsField.ObjectMotionVectors,
        FrameSettingsField.SubsurfaceScattering,FrameSettingsField.Transmission,FrameSettingsField.Distortion,
        FrameSettingsField.LowResTransparent,FrameSettingsField.OpaqueObjects,FrameSettingsField.LitShaderMode
    };
    void SetUi(Camera cam)
    {
        if(cam==hudCamera || !stripUi.Value || uiData || cam.cullingMask!=32 || cam.name!="UICamera" ||
           !cam.TryGetComponent(out uiData)) return;
        uiCustom=uiData.customRenderingSettings;
        uiBefore=uiData.renderingPathCustomFrameSettings;
        uiMask=uiData.renderingPathCustomFrameSettingsOverrideMask;
        uiData.customRenderingSettings=true;
        foreach(var field in uiFields)
        {
            uiData.renderingPathCustomFrameSettings.SetEnabled(field,false);
            uiData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field]=true;
        }
    }
    void RestoreUi()
    {
        if(uiData)
        {
            foreach(var field in uiFields)
            {
                uiData.renderingPathCustomFrameSettings.SetEnabled(field,uiBefore.IsEnabled(field));
                uiData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field]=uiMask.mask[(uint)field];
            }
            uiData.customRenderingSettings=uiCustom;
        }
        uiData=null;
    }

    sealed class ShadowCache
    {
        public HDAdditionalLightData Data;
        public ShadowUpdateMode Original;
        public Vector3 Position;
        public Quaternion Rotation;
        public float Intensity,Range,Angle;
        public bool Busy,Animated;
    }
    readonly Dictionary<Light,ShadowCache> cachedLights=new();
    readonly List<Light> staleMaps=new();
    readonly Collider[] nearBodies=new Collider[64];
    float nextMaps;
    bool MovingNear(Vector3 pos)
    {
        foreach(var p in round.allPlayerScripts)
            if(p && p.isPlayerControlled && !p.isPlayerDead && (p.transform.position-pos).sqrMagnitude<=144) return true;
        if(RoundManager.Instance)
            foreach(var e in RoundManager.Instance.SpawnedEnemies)
                if(e && !e.isEnemyDead && (e.transform.position-pos).sqrMagnitude<=144) return true;
        int n=Physics.OverlapSphereNonAlloc(pos,12,nearBodies,~0,QueryTriggerInteraction.Ignore);
        if(n==nearBodies.Length) return true;
        for(int i=0;i<n;i++)
        {
            var body=nearBodies[i].attachedRigidbody;
            if(body && !body.IsSleeping() && (body.velocity.sqrMagnitude+body.angularVelocity.sqrMagnitude)>.0001f) return true;
        }
        return false;
    }
    void RefreshMaps()
    {
        if(Time.unscaledTime<nextMaps) return;
        nextMaps=Time.unscaledTime+1f/6;
        foreach(var pair in cachedLights)
        {
            var l=pair.Key; var s=pair.Value;
            if(!l || !s.Data || !l.isActiveAndEnabled || l.shadows==LightShadows.None ||
               s.Data.shadowUpdateMode!=ShadowUpdateMode.OnDemand) continue;
            var t=l.transform;
            bool busy=s.Animated || l.intensity!=s.Intensity || l.range!=s.Range || l.spotAngle!=s.Angle ||
                      t.position!=s.Position || t.rotation!=s.Rotation || MovingNear(t.position);
            if(busy || s.Busy) s.Data.RequestShadowMapRendering();
            s.Busy=busy; s.Intensity=l.intensity; s.Range=l.range; s.Angle=l.spotAngle;
            s.Position=t.position; s.Rotation=t.rotation;
        }
    }
    void UpdateFrameCost(Camera cam,bool inside)
    {
        if(uiData && uiData.GetComponent<Camera>().cullingMask!=32) RestoreUi();
        if(boneLimit.Value && cam)
        {
            var eye=cam.transform.position;
            foreach(var r in animated)
            {
                if(!r) continue;
                if(Presets.LowBones(r.isVisible,(r.transform.position-eye).sqrMagnitude))
                {
                    if(r.quality is SkinQuality.Bone4 || (r.quality==SkinQuality.Auto && (int)QualitySettings.skinWeights>=4))
                    { reducedBones.TryAdd(r,r.quality); r.quality=SkinQuality.Bone2; }
                }
                else if(reducedBones.Remove(r,out var old) && r.quality==SkinQuality.Bone2) r.quality=old;
            }
        }
        bool active=inside && cacheMaps.Value && budgetLights.Value;
        foreach(var pair in cachedLights)
            if(!active || !pair.Key || !pair.Key.isActiveAndEnabled || pair.Key.shadows==LightShadows.None)
                staleMaps.Add(pair.Key);
        foreach(var l in staleMaps) ReleaseMap(cachedLights[l]);
        foreach(var l in staleMaps) cachedLights.Remove(l);
        staleMaps.Clear();
        if(!active) return;
        int count=Mathf.Min(ranked.Count,Presets.ShadowLimit(preset.Value,shadowLimit.Value));
        for(int i=0;i<count;i++)
        {
            var l=ranked[i].light;
            if(!l || cachedLights.ContainsKey(l) || l.shadows==LightShadows.None ||
               l.type is not (LightType.Point or LightType.Spot) || !indoor.Contains(l) ||
               l.GetComponentInParent<Rigidbody>() || l.GetComponentInParent<Unity.Netcode.NetworkObject>() ||
               !l.TryGetComponent<HDAdditionalLightData>(out var hd) || hd.shadowUpdateMode==ShadowUpdateMode.OnDemand) continue;
            var s=new ShadowCache{Data=hd,Original=hd.shadowUpdateMode,Animated=l.GetComponentInParent<Animator>(),Busy=true};
            cachedLights.Add(l,s);
            hd.shadowUpdateMode=ShadowUpdateMode.OnDemand;
            hd.RequestShadowMapRendering();
        }
    }
    static void ReleaseMap(ShadowCache s)
    {
        if(s.Data && s.Data.shadowUpdateMode==ShadowUpdateMode.OnDemand) s.Data.shadowUpdateMode=s.Original;
    }
    void RestoreFrameCost()
    {
        if(watching) Canvas.preWillRenderCanvases-=CheckLayers;
        watching=false;
        foreach(var g in hiddenLayers) if(g) g.enabled=true;
        hiddenLayers.Clear(); layers.Clear();
        RestoreUi();
        foreach(var s in cachedLights.Values) ReleaseMap(s);
        cachedLights.Clear(); staleMaps.Clear(); nextMaps=0;
        System.Array.Clear(nearBodies,0,nearBodies.Length);
        foreach(var p in reducedBones) if(p.Key && p.Key.quality==SkinQuality.Bone2) p.Key.quality=p.Value;
        reducedBones.Clear();
        ClearManual();
        RestoreJoins();
    }
}
