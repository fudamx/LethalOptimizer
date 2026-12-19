namespace LethalOptimizer;
public enum VisualPreset { Vanilla, Crisp, Atmospheric, Custom }
public enum FloorStyle { Vanilla, OldConcrete }
public enum SpatialAA { Vanilla, Off, SMAA }
public enum LowLatencyMode { Off, On, OnPlusBoost }
public enum Preset { Balanced, Performance, UltraFPS, Custom }
public enum ResolutionScalePreset { Native, Low_60, Medium_75, High_125, Ultra_150, Custom }
internal static class Presets
{
    // Restrict spill correction to the original monitor bank and terminal.
    internal static bool MonitorSpill(string root,string parent,string light) =>
        (root,parent,light) is ("MonitorWall","Cube.001" or "SingleScreen","Point Light")
            or ("HangarShip","Terminal","terminalLight");

    internal static bool DustVisible(bool enabled,bool alive,bool ship,bool factory) =>
        enabled && alive && (ship || factory);

    internal static float BootWear(float u,float v,float noise)
    {
        // Two offset, broken tread marks per repeat. Fade before the UV boundary.
        bool left=v<.5f;
        float y=v-(left?.25f:.75f);
        float x=u-(left?.39f:.61f)+y*(left?.19f:-.17f);
        float edge=System.Math.Max(System.Math.Abs(x)*15f,System.Math.Abs(y)*6.8f);
        if(edge>=1) return 0;
        float tread=(y+System.Math.Abs(x)*.52f)*36f;
        return System.Math.Clamp((1-edge)*5,0,1)*System.Math.Clamp(2*noise-.45f,0,1)*
            (tread-System.MathF.Floor(tread)<.62f?1f:.22f);
    }


    internal static string UpgradeFloor(string style)=>style switch
    {
        "IndustrialConcrete" or "MetalPlate" or "FacilityTile"=>"OldConcrete",
        _=>style
    };
    internal static FloorStyle Floor(VisualPreset preset,FloorStyle manual)=>preset switch
    {
        VisualPreset.Atmospheric=>FloorStyle.OldConcrete,
        VisualPreset.Custom=>manual,
        _=>FloorStyle.Vanilla
    };
    internal static string Furniture(string parent,string name,string material,string atlas)=> (parent,name,material,atlas) switch
    {
        ("HangarShip","Terminal","TerminalTex","ComputerTerminalTexture") or
        ("MonitorWall","Cube" or "Cube.001" or "SingleScreen","TerminalTex","ComputerTerminalTexture")=>"Housing",
        ("HangarShip","ControlPanelWTexture","ControlPanel","ControlPanelB")=>"Panel",
        ("HangarShip","ControlDesk" or "ControlDesk.001","HangarDeskBottom",null)=>"Desk",
        ("HangarShip","FileCabinet","BunkbedsTex","BunkBedsTex")=>"Cabinet",
        ("HangarShip","Bunkbeds","BunkbedsTex","BunkBedsTex")=>"Frame",
        ("FileCabinet","LO Service fittings","LO Service enamel","")=>"Tools",
        _=>null
    };

    // Coordinates in a 384-unit reference atlas, from the top left.
    internal static bool MetalPixel(string kind,int x,int y)=>kind switch
    {
        "Panel"=>(x<180 && y>=66) || (x<186 && y>=224) || (x>=187 && x<238 && y>=201),
        "Frame"=>y>=142 && y<258 && x<280 || y>=264 && x>=97 && x<239 ||
                 y>=48 && y<142 && (x>=40 && x<70 || x>=101 && x<134 || x>=142 && x<172 || x>=247 && x<278),
        "Housing"=>y>=22 && y<380 && !(x<78 && y<222) && !(x>=309 && y<86),
        "Desk" or "Tools"=>true,
        _=>false
    };

    internal static float Gloss(string name,float metal)
    {
        if(!DungeonAsset(name)) return 0;
        string n=name.ToLowerInvariant();
        foreach(var word in matteNames) if(n.Contains(word)) return 0;
        if(n.Contains("wet") || n.Contains("puddle") || n.Contains("glass")) return .72f;
        if(metal>.2f) return .65f;
        foreach(var word in hardNames) if(n.Contains(word)) return .58f;
        return 0;
    }
    static readonly string[] matteNames={"blood","helmet","visor","condensation","particle","hair","body","head","button","screen","leaf","cement","wool","cotton","bush","tree","boulder","masonry","brick","stone","wood","plank","cloth","fabric","grass","dirt","soil","terrain","sand","mud","rock","concrete","carpet","leather","suit","skin","player","foliage","bark","paper","leaves","gravel","moss","denim","rubber","asphalt"};
    static readonly string[] hardNames={"metal","steel","iron","floor","catwalk","grate","pipe","vent","alumin","duct"};
    internal static bool Visual(VisualPreset preset,bool manual,bool crisp)=>
        preset==VisualPreset.Custom?manual:preset==VisualPreset.Atmospheric || preset==VisualPreset.Crisp && crisp;
    internal static SpatialAA Edges(VisualPreset preset,SpatialAA manual)=>
        preset==VisualPreset.Custom?manual:preset==VisualPreset.Vanilla?SpatialAA.Vanilla:SpatialAA.SMAA;

    internal static bool Brick(string name)=>name!=null && name.IndexOf("brick",System.StringComparison.OrdinalIgnoreCase)>=0;
    internal const float ContactLength=.05f;
    internal static bool BlocksSegment(float distance,float lengthSq)=>distance>0 && distance*distance<lengthSq;
    internal static bool SealDoor(bool enabled,bool open)=>enabled && !open;
    internal static bool Entrance(string name,bool main,int depth) =>
        (main && depth==0) || name.StartsWith("StartRoom",System.StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("Entrance",System.StringComparison.OrdinalIgnoreCase);
    internal static bool Pendant(string name)
    {
        string n=name.ToLowerInvariant();
        if(n.Contains("wall") || n.Contains("floor") || n.Contains("fan") || n.Contains("recess")) return false;
        return n.StartsWith("hanginglight") || n.StartsWith("hanginglamp") || n.StartsWith("ceilinglight") ||
            n.StartsWith("industriallight") || n.StartsWith("pendant") || n.StartsWith("chandelier") || n.StartsWith("ceilinglamp");
    }
    internal static bool LampReach(float height,float distanceSq)=>height>0 && height<6 && distanceSq<=16;
    internal static bool Shell(string name)
    {
        string n=name.ToLowerInvariant();
        return n.Contains("wall") || n.Contains("ceil") || n.Contains("floor") || n.Contains("door") ||
            n.Contains("blocker") || n.Contains("corner") || n.Contains("brick") || n.Contains("panel") ||
            n.Contains("catwalk") || n.Contains("corrugat") || n.Contains("trim") || n.Contains("beam") || n.Contains("roof") || n.Contains("pillar") || n.Contains("stair");
    }
    internal static bool TileProp(string name,string slot,float sizeSq)
    {
        if(sizeSq>16 || Shell(name) || Shell(slot) || !FixedPart(name) || !FixedPart(slot)) return false;
        string n=name.ToLowerInvariant();
        return n.Contains("pipe") || n.Contains("bolt") || n.Contains("bracket") || n.Contains("clamp") ||
            n.Contains("conduit") || n.Contains("cable") || n.Contains("screw");
    }
    internal static bool StructuralSlot(string name) =>
        FixedPart(name) && (name.Contains("Wall") || name.Contains("Floor") || name.Contains("Ceiling") ||
        name.Contains("Catwalk") || name=="RailBase");
    internal static bool FixedPart(string name)
    {
        if(!DungeonAsset(name)) return false;
        string n=name.ToLowerInvariant();
        return !n.Contains("door") && !n.Contains("trigger") && !n.Contains("button") && !n.Contains("switch") &&
               !n.Contains("lever") && !n.Contains("ladder") && !n.Contains("vententrance") && !n.Contains("hazard") &&
               !n.Contains("interact") && !n.Contains("animated") && !n.Contains("moving") && !n.Contains("trap");
    }
    internal static bool ManualPose(float distanceSq,bool visible,bool loop,bool transition) =>
        distanceSq>28*28 && !visible && loop && !transition;
    internal static bool LowBones(bool visible,float distanceSq) => !visible && distanceSq>400;
    internal static bool Invisible(float alpha,bool clickable) => !clickable && alpha>=0 && alpha<=.005f;
    internal static bool JoinMaterial(string name) => name is "Pipe1" or "BrickWall" or "DarkSteel" or "MetalWall";
    internal static bool Fsr(ResolutionScalePreset mode,float scale,bool manual,bool auto) =>
        scale>0 && scale<1 && (manual || (auto && (mode==ResolutionScalePreset.Low_60 || mode==ResolutionScalePreset.Medium_75)));
    internal static LowLatencyMode QueueMode(Preset preset,LowLatencyMode requested,bool auto) =>
        auto && preset==Preset.UltraFPS && requested==LowLatencyMode.Off ? LowLatencyMode.On : requested;

    internal static bool IdleBorder(bool selected,bool empty,bool looping,bool busy,float now,float next) =>
        !selected && empty && looping && !busy && now<next;
    internal static bool Cosmetic(string controller) => controller=="IndustrialFan";
    internal static bool RetainIndex(Preset before,Preset after) =>
        before!=Preset.Custom && after!=Preset.Custom;
    internal static bool LocalPhysics(bool server,bool inside,bool occupied,bool teleporting) =>
        !server && inside && !occupied && !teleporting;
    internal static bool TrimCollision(string name) =>
        (name.StartsWith("ceilingtrim",System.StringComparison.Ordinal) ||
         name.StartsWith("decorativetrim",System.StringComparison.Ordinal)) &&
        !name.Contains("door") && !name.Contains("vent") && !name.Contains("ladder") && !name.Contains("floor");
    internal static bool DetachedSuit(string name) =>
        name is "LT_LeftLeg" or "LT_RightLeg" or "LT_LeftArm" or "LT_RightArm" or "LT_Head";

    internal static bool DungeonAsset(string name) =>
        !string.IsNullOrEmpty(name) && name.IndexOf("LT_",System.StringComparison.OrdinalIgnoreCase)<0 &&
        name.IndexOf("LethalTrauma",System.StringComparison.OrdinalIgnoreCase)<0;

    internal static float Scale(ResolutionScalePreset mode,float custom) => mode switch
    {
        ResolutionScalePreset.Low_60 => .60f,
        ResolutionScalePreset.Medium_75 => .75f,
        ResolutionScalePreset.High_125 => 1.25f,
        ResolutionScalePreset.Ultra_150 => 1.50f,
        ResolutionScalePreset.Custom => float.IsNaN(custom)?1f:System.Math.Clamp(custom,.5f,2f),
        _ => 1f
    };
    internal static bool RepeatedLog(int now,int last)=>unchecked((uint)(now-last))<1000;
    internal static float SharedScale(int width,float scale) =>
        width>860 && scale>1 ? System.Math.Max(1f,860f*scale/width) : scale;
    internal static int Pixels(int native,float scale,int limit) =>
        System.Math.Clamp((int)System.Math.Round(native*(double)scale,System.MidpointRounding.AwayFromZero),1,limit);
    internal static int ShadowLimit(Preset preset,int custom) => preset switch
    {
        Preset.Performance => 4,
        Preset.UltraFPS => 2,
        _ => System.Math.Clamp(custom,0,64)
    };
    internal static bool SkipMotion(bool manual,bool blur,bool temporal) => manual && !blur && !temporal;
    internal static string ConflictNames(bool hd,bool chameleon) =>
        hd ? (chameleon ? "HDLCPatch + Chameleon" : "HDLCPatch") : chameleon ? "Chameleon" : "";
    internal static bool Resolve(Preset p,string key,bool manual) => p==Preset.Custom ? manual :
        key=="DisableSSAO" ? p==Preset.UltraFPS :
        key=="ReduceVolumetricFog" ? p!=Preset.Balanced : true;
    internal static float Fog(Preset p) => p==Preset.UltraFPS ? .04f : .10f;
    internal static bool Far(float sq,bool sleeping) => sq>(sleeping?33*33:38*38);
}
