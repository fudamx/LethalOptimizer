using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using AA=UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData.AntialiasingMode;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<VisualPreset> graphicsPreset;
    ConfigEntry<SpatialAA> spatialAA;
    ConfigEntry<bool> anisotropic,detailMap,contactShadows;
    bool KeepFan=>Visual(preserveFan);
    bool Visual(ConfigEntry<bool> e)=>Presets.Visual(graphicsPreset.Value,e.Value,e==anisotropic || e==darkDoorGlass);

    void InitVisuals()
    {
        InitAtmosphere();
        sway=Config.Bind("Graphics","SwayingCeilingLamps",true,"Move hanging lamps and their lights together in Custom.");
        smoke=Config.Bind("Graphics","PatchyVolumetricSmoke",true,"Drifting local fog inside ships and facilities. Requires HighQualityVolumetricFog in Custom.");
        dustMotes=Config.Bind("Graphics","AtmosphericDustMotes",true,"Floating Dust Motes in ship and facility lights. Enabled in Atmospheric, adjustable in Custom.");
        panels=Config.Bind("Graphics","ReflectiveShipWalls",true,"Polished ship panels with SSR.");
        reflectiveWater=Config.Bind("Graphics","ReflectiveWaterSurfaces",true,"Receive screen-space reflections on compatible water surfaces with SSR enabled.");
        wetBlood=Config.Bind("Graphics","ReflectiveBloodDecals",true,"Wet HDRP blood decals with SSR.");
        paving=Config.Bind("Graphics","FacilityFloorStyle",FloorStyle.Vanilla,"Factory floor material for Custom.");
        graphicsPreset=Config.Bind("Graphics","GraphicsPreset",VisualPreset.Custom,"Custom keeps your individual values including glass and fan settings.");
        spatialAA=Config.Bind("Graphics","AntiAliasingMode",SpatialAA.Vanilla,"Custom only. Spatial SMAA, original camera settings or no AA.");
        anisotropic=Config.Bind("Graphics","ForceAnisotropic16x",false,"Custom only. Increase oblique world texture clarity.");
        detailMap=Config.Bind("Graphics","EnhanceFlatMaterialsWithDetailMap",false,"Custom only. Add fine grain on bare opaque dungeon surfaces.");
        contactShadows=Config.Bind("Graphics","EnableContactShadows",false,"Custom only. Short screen-space shadows on supported HDRP lights.");
    }

    HDAdditionalCameraData visualCamera;
    AA savedAA;
    AA? selectedAA;
    readonly Dictionary<HDAdditionalLightData,(bool use,bool value)> contactLights=new();
    void ApplyContacts()
    {
        foreach(var light in FindObjectsOfType<Light>(true))
        {
            if(!light || light.type is not (LightType.Point or LightType.Spot) ||
               light.bakingOutput.lightmapBakeType==LightmapBakeType.Baked ||
               !light.TryGetComponent<HDAdditionalLightData>(out var data) || contactLights.ContainsKey(data)) continue;
            if(!light.GetComponentInParent<FlashlightItem>(true) &&
               (light.shadows==LightShadows.None || !light.GetComponentInParent<DunGen.Tile>(true))) continue;
            var option=data.useContactShadow;
            contactLights.Add(data,(option.useOverride,option.@override));
            option.@override=true;
            option.useOverride=true;
        }
    }

    Volume contactVolume;
    VolumeProfile contactProfile;
    readonly Dictionary<Texture2D,int> worldFilters=new();
    AnisotropicFiltering? oldFilter;
    bool refreshTextures;
    static readonly int[] maps={BaseMapId,Shader.PropertyToID("_NormalMap"),Shader.PropertyToID("_MaskMap")};

    static readonly int IndoorSSR=Shader.PropertyToID("_LOIndoorSSR");
    void ApplyVisuals(Camera cam)
    {
        if(!cam || visualCamera && visualCamera.gameObject!=cam.gameObject)
        {
            if(visualCamera || oldFilter.HasValue || contactProfile) ResetVisuals(false);
            if(!cam) return;
        }
        if(!visualCamera)
        {
            if(!cam.TryGetComponent(out visualCamera)) return;
            savedAA=visualCamera.antialiasing;
            var mode=Presets.Edges(graphicsPreset.Value,spatialAA.Value);
            if(mode!=SpatialAA.Vanilla)
            {
                selectedAA=mode==SpatialAA.Off?AA.None:AA.SubpixelMorphologicalAntiAliasing;
                visualCamera.antialiasing=selectedAA.Value;
            }
            if(Visual(contactShadows) || HasAtmosphere)
            {
                contactVolume=visualCamera.gameObject.AddComponent<Volume>();
                contactVolume.isGlobal=true;
                contactVolume.priority=11000;
                contactProfile=ScriptableObject.CreateInstance<VolumeProfile>();
                contactVolume.sharedProfile=contactProfile;
                ConfigureAtmosphere(contactProfile);
                if(Visual(contactShadows)) AddContacts(contactProfile);
            }
            if(Visual(detailMap)) foreach(var m in flats) ApplyGrain(m);
            refreshTextures=true;
        }
        UpdateDust(cam);
        UpdateAir(cam);
        if(graphicsPreset.Value==VisualPreset.Atmospheric && contactProfile) UpdateInteriorLight();
        if(activeMist) activeMist.anisotropy.value=round && round.localPlayerController && round.localPlayerController.isInsideFactory ? .35f : .15f;
        if(allowSsr && round && round.localPlayerController)
        {
            var viewer=round.localPlayerController;
            Shader.SetGlobalFloat(IndoorSSR,viewer.isInsideFactory || viewer.isInHangarShipRoom ? 1f : 0f);
        }
        RefreshWorldTextures();
        WetFilms();
    }

    static void AddContacts(VolumeProfile profile)
    {
        var effect=profile.Add<ContactShadows>();
        effect.enable.Override(true);
        effect.length.Override(Presets.ContactLength);
        effect.opacity.Override(.42f);
        effect.maxDistance.Override(25);
    }

    void RefreshWorldTextures()
    {
        if(!refreshTextures) return;
        refreshTextures=false;
        if(Visual(contactShadows)) ApplyContacts();
        if(allowSsr) ApplyGloss();
        DiscoverAmbience();
        if(!Visual(anisotropic)) return;
        oldFilter??=QualitySettings.anisotropicFiltering;
        QualitySettings.anisotropicFiltering=AnisotropicFiltering.ForceEnable;
        foreach(var m in Resources.FindObjectsOfTypeAll<Material>())
        {
            if(!m || !m.shader || m.shader.name!="HDRP/Lit" || m.renderQueue>2500 || !Presets.DungeonAsset(m.name)) continue;
            foreach(var id in maps)
                if(m.HasProperty(id) && m.GetTexture(id) is Texture2D t && t && t.mipmapCount>1 && t.anisoLevel!=16 && !worldFilters.ContainsKey(t))
                {
                    worldFilters.Add(t,t.anisoLevel);
                    t.anisoLevel=16;
                }
        }
    }

    const string GrainMap="_DetailMap";
    readonly HashSet<Material> flats=new();
    readonly Dictionary<Material,(Vector2 scale,float albedo,float normal,float smooth)> grainState=new();
    Texture2D grain;
    // A material can also be used by a prop indexed before the entrance.
    readonly HashSet<Material> protectedGrain=new();
    void ProtectGrain(Material m)
    {
        if(!m || !protectedGrain.Add(m)) return;
        flats.Remove(m);
        if(!grainState.TryGetValue(m,out var saved)) return;
        RestoreGrain(m,saved);
        grainState.Remove(m);
    }

    void RegisterFlat(Material m)
    {
        // The power switch can swap in the illuminated insert after room indexing.
        if(!m || protectedGrain.Contains(m) || m.name.StartsWith("LEDLight",System.StringComparison.OrdinalIgnoreCase)) return;
        if(Presets.Brick(m.name) || m.GetTexture(BaseMapId) || !m.HasProperty(GrainMap) || m.GetTexture(GrainMap) || m.IsKeywordEnabled("_DETAIL_MAP")) return;
        if(flats.Add(m) && master.Value && Visual(detailMap)) ApplyGrain(m);
    }

    static Texture2D MakeGrain()
    {
        var tex=new Texture2D(256,256,TextureFormat.RGBA32,true,true){name="LO micrograin",anisoLevel=16};
        var pixels=new Color32[256*256];
        var random=new System.Random(210);
        // HDRP packs albedo, normal Y, smoothness and normal X into RGBA.
        for(int i=0;i<pixels.Length;i++)
            pixels[i]=new Color32((byte)random.Next(99,157),(byte)random.Next(92,164),(byte)random.Next(96,160),(byte)random.Next(92,164));
        for(int i=0;i<92;i++)
        {
            int start=random.Next(256*256),length=random.Next(4,44);
            for(int j=0;j<length;j++) pixels[(start+j+256*(j/8))&65535]=new Color32(86,187,78,109);
        }
        tex.SetPixels32(pixels);
        tex.Apply(true,true);
        return tex;
    }

    void ApplyGrain(Material m)
    {
        if(!m || m.GetTexture(GrainMap) || m.GetTexture(BaseMapId) || m.IsKeywordEnabled("_DETAIL_MAP")) return;
        if(!grain) grain=MakeGrain();
        grainState[m]=(m.GetTextureScale(GrainMap),m.GetFloat("_DetailAlbedoScale"),m.GetFloat("_DetailNormalScale"),m.GetFloat("_DetailSmoothnessScale"));
        m.SetTexture(GrainMap,grain);
        m.SetTextureScale(GrainMap,Vector2.one*4);
        m.SetFloat("_DetailAlbedoScale",.18f);
        m.SetFloat("_DetailNormalScale",.35f);
        m.SetFloat("_DetailSmoothnessScale",.24f);
        m.EnableKeyword("_DETAIL_MAP");
    }

    void RestoreGrain(Material m,(Vector2 scale,float albedo,float normal,float smooth) saved)
    {
        if(!m || m.GetTexture(GrainMap)!=grain) return;
        m.DisableKeyword("_DETAIL_MAP");
        m.SetTexture(GrainMap,null);
        m.SetTextureScale(GrainMap,saved.scale);
        m.SetFloat("_DetailAlbedoScale",saved.albedo);
        m.SetFloat("_DetailNormalScale",saved.normal);
        m.SetFloat("_DetailSmoothnessScale",saved.smooth);
    }

    void ResetVisuals(bool unload)
    {
        ReleaseAir();
        ReleaseDust();
        RestoreAmbience();
        RestoreCamera();
        ReleaseAtmosphere(unload);
        if(visualCamera && visualCamera.antialiasing==selectedAA) visualCamera.antialiasing=savedAA;
        selectedAA=null;
        visualCamera=null;
        foreach(var pair in contactLights)
        {
            if(!pair.Key) continue;
            var option=pair.Key.useContactShadow;
            if(!option.useOverride || !option.@override) continue;
            option.@override=pair.Value.value;
            option.useOverride=pair.Value.use;
        }
        contactLights.Clear();
        if(contactVolume) { contactVolume.enabled=false; Destroy(contactVolume); }
        if(contactProfile) { foreach(var effect in contactProfile.components) Destroy(effect); Destroy(contactProfile); }
        contactProfile=null;
        foreach(var pair in worldFilters) if(pair.Key && pair.Key.anisoLevel==16) pair.Key.anisoLevel=pair.Value;
        worldFilters.Clear();
        if(oldFilter.HasValue) QualitySettings.anisotropicFiltering=oldFilter.Value;
        oldFilter=null;
        foreach(var pair in grainState) RestoreGrain(pair.Key,pair.Value);
        grainState.Clear();
        if(unload) { protectedGrain.Clear(); flats.Clear(); if(grain) Destroy(grain); }
    }
}
