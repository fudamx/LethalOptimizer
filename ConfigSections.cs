namespace LethalOptimizer;

internal static class Sections
{
    internal const string Quick="01. Quick Setup", Rate="02. Frame Rate & Latency",
        Lights="03. Shadows & Lighting", World="04. World & Room Culling",
        Generation="05. Generation & Loading", Pack="06. Modpack Optimizers",
        Diagnostics="07. Diagnostics Overlay", Advanced="08. Advanced Rendering & CPU";
    internal static string Group(string old,string key)=>key switch
    {
        "EnableAmbientOcclusionGTAO" or "EnableScreenSpaceReflections" or "HighQualityVolumetricFog" or "EnableFilmicLightBloom" or
        "PatchyVolumetricSmoke" or "AtmosphericDustMotes" or "SwayingCeilingLamps" or "ReflectiveShipWalls" or "ReflectiveWaterSurfaces" or "ReflectiveBloodDecals" or "FacilityFloorStyle" or
        "GraphicsPreset" or "EnableContactShadows" or "AntiAliasingMode" or "EnhanceFlatMaterialsWithDetailMap"
            or "ForceAnisotropic16x"=>"Graphics",
        "Preset" or "Enabled" or "ResolutionPreset" or "ResolutionScalePreset" or "CustomRenderScale"
            or "EnableFSR1" or "FSRSharpness" or "AutoFSR1"=>Quick,
        "DisableVSync" or "MaxFPS" or "LowLatencyMode" or "AutoUltraLatency"=>Rate,
        "FullDistantLightCulling" or "PreserveEntranceFanAtmosphere" or "EnableOnDemandShadows"
            or "ShadowMeters" or "Interior" or "Scrap" or "DisableSmallPropShadows" or "PreserveShadowBudget"
            or "MinorShadows" or "ShadowPixels" or "EnableShadowBudget" or "MaxActiveShadowLights"=>Lights,
        "ShowBoundVerdict" or "RecordHitches" or "Key" or "ShowOverlayHotkey" or "OverlayFontSize" or "OverlayPosition"=>Diagnostics,
        "CombineRoomStaticMeshes" or "EnableStaticBatching" or "ExteriorCullingInsideFactory"
            or "CombineAdjacentStructures" or "ExpandRoomMaterials" or "EnableSpatialChunkCombining"
            or "EnablePortalRoomCulling" or "EnablePortalLightAndParticleCulling" or "CullExteriorTerrain"=>World,
        _=>old switch
        {
            "Generation"=>Generation, "ModpackOptimizers"=>Pack,
            "Graphics" or "Structure" or "Optimization" or "AdvancedRender"=>World,
            "Camera" or "Distance" or "CPU" or "Engine" or "FrameCost" or "Pacing" or "PlayerLoop" or "RenderPacing" or "Run"=>Advanced,
            _=>old
        }
    };
    internal static readonly string[] Choices={"Default","Native","720p","900p","1080p","1440p","2160p_4K","Custom"};
    internal static (int width,int height) Target(string mode,int width,int height)=>mode switch
    {
        "Native"=>(width,height),"720p"=>(1280,720),"900p"=>(1600,900),
        "1080p"=>(1920,1080),"1440p"=>(2560,1440),"2160p_4K"=>(3840,2160),
        _=>(0,0)
    };
    internal static (string mode,string factor) Legacy(string value)=>value switch
    {
        "Low_60"=>("Custom","0.6"), "Medium_75"=>("Custom","0.75"),
        "High_125"=>("Custom","1.25"),"Ultra_150"=>("Custom","1.5"),
        "Custom"=>("Custom",null), _=>("Default",null)
    };
}
