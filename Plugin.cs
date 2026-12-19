using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Tile = DunGen.Tile;

namespace LethalOptimizer.V1110;

[BepInPlugin("fudamx.lethaloptimizer", "LethalOptimizer", "2.15.3")]
public sealed partial class Plugin : BaseUnityPlugin
{
    ConfigEntry<bool> master, interior, scrap, sleep, decals;
    ConfigEntry<int> distance, fade;
    ConfigEntry<Key> key;
    readonly Dictionary<Light,LightShadows> lights = new();
    readonly Dictionary<Renderer,ShadowCastingMode> meshes = new();
    readonly Dictionary<DecalProjector,(float distance,float fade)> marks = new();
    readonly Dictionary<Rigidbody,float> resting = new();
    readonly List<Light> indoor = new();

    readonly List<(Renderer mesh,GrabbableObject item)> loot = new();
    readonly List<(Rigidbody body,GrabbableObject item,DeadBodyInfo corpse)> bodies = new();
    Light[] allLights = {};
    DecalProjector[] projectors = {};
    Renderer[] renderers = {};
    EnemyAI[] enemies = {};
    float next, refresh;
    bool landed, applied;
    StartOfRound round;

    partial void BeginLayout();
    partial void FinishLayout();
    private void Awake()
    {
        BeginLayout();
        preset=Config.Bind(Sections.Quick,"Preset",Preset.Balanced,
            "Balanced preserves game rendering. Performance and UltraFPS reduce shadow budgets. Custom uses manual switches.");
        scalePreset=Config.Bind(Sections.Quick,"ResolutionPreset","Default",new ConfigDescription(
            "3D only. Default keeps the game texture. Native matches window pixels. 720p 1280x720, 900p 1600x900, 1080p 1920x1080, 1440p 2560x1440, 2160p_4K 3840x2160.",
            new AcceptableValueList<string>(Sections.Choices)));
        enableFsr=Config.Bind(Sections.Quick,"EnableFSR1",false,"Upscale a Custom render scale below 1.0 using HDRP FSR 1.");
        sharpness=Config.Bind(Sections.Quick,"FSRSharpness",.75f,new ConfigDescription("FSR edge sharpening strength.",new AcceptableValueRange<float>(0,1)));
        customScale=Config.Bind(Sections.Quick,"CustomRenderScale",1f,new ConfigDescription("Custom only. Multiplier of original 3D dimensions.",new AcceptableValueRange<float>(.5f,2f)));
        autoFsr=Config.Bind(Sections.Quick,"AutoFSR1",true,"Also enable FSR at Custom 0.60 and 0.75. Disable both switches for plain scaling.");
        ConfigEntry<bool> Flag(string name,string help) => Config.Bind(Sections.Group("Optimization",name),name,true,help);
        master = Flag("Enabled","Enable optimizations independently of the overlay.");
        interior = Flag("Interior","Cull distant facility shadows.");
        scrap = Flag("Scrap","Suppress small dropped scrap shadows.");
        sleep = Flag("Sleep","Sleep settled dynamic bodies.");
        decals = Flag("Decals","Limit decal draw distance.");
        distance = Config.Bind(Sections.Group("Optimization","ShadowMeters"),"ShadowMeters",40,new ConfigDescription("Outer cutoff",new AcceptableValueRange<int>(Policy.MinDistance,Policy.MaxDistance)));
        fade = Config.Bind(Sections.Group("Optimization","DecalMeters"),"DecalMeters",25,new ConfigDescription("Maximum draw distance",new AcceptableValueRange<int>(Policy.MinDecal,Policy.MaxDecal)));
        key = Config.Bind(Sections.Diagnostics,"ShowOverlayHotkey",Key.F10,"Toggle the performance overlay.");
        overlayCorner=Config.Bind(Sections.Diagnostics,"OverlayPosition",Corner.TopLeft,"Screen corner for the performance overlay.");
        overlaySize=Config.Bind(Sections.Diagnostics,"OverlayFontSize",16,new ConfigDescription("Overlay font size in pixels.",new AcceptableValueRange<int>(10,28)));
        warnConflicts=Config.Bind(Sections.Quick,"WarnConflictingMods",true,"Log possible graphics conflicts and show a dismissible warning in the diagnostics overlay.");
        InitPack();
        InitRegistration();
        InitEngine(); InitStructure(); InitLoop();
        InitGraphics();
        InitRendering(); InitPacing(); InitDisplay(); InitFrameCost();
        InitializeBudget();
        InitShip();
        InitMoonProps();
        InitRun();
        InitMenu();
        PinPrimary();
        InitAdvanced();
        InitGeneration();
        InitRenderPacing();
        InitPipeline();
        InitThroughput();
        PatchPlanner();
        trimAtlas=Config.Bind(Sections.Advanced,"CompactUnusedReflectionAtlas",false,
            "Release unused HDRP reflection storage until the first probe. Only applies to empty 16384x8192 caches.");

        sealDoorGaps=Config.Bind(Sections.Lights,"SealClosedDoorGaps",true,"Block direct light under closed facility doors with shadow-only geometry. Requires WallAndDoorShadowOcclusion.");
        wallOcclusion=Config.Bind(Sections.Lights,"WallAndDoorShadowOcclusion",true,"Two-sided facility walls and cached soft shadows near the player.");
        InitVisuals();
        InitWatchdog();
        FinishLayout();
        Config.SettingChanged += Changed;
    }
    void Changed(object sender, SettingChangedEventArgs args)
    {
        menuUI?.Refresh();
        if(args.ChangedSetting.Definition.Section==Sections.Pack)
        {
            nextScale=0; scaleFailed=false;
            if(args.ChangedSetting==entranceGuard && !entranceGuard.Value) RestorePortals();
            if(args.ChangedSetting==cosmetics && !cosmetics.Value) ClearPack();
            return;
        }
        var entry=args.ChangedSetting;
        if(entry==sealDoorGaps) { SyncSills(); return; }
        if(entry.Definition.Section=="Graphics" || entry==master)
        {
            ResetVisuals(false);
            if(entry!=graphicsPreset && entry!=master) return;
        }
        if(entry==darkDoorGlass || entry==master || entry==graphicsPreset)
        {
            RefreshGlass(master.Value && landed);
            if(entry==darkDoorGlass) return;
        }
        if(entry.Definition.Section=="Exterior") { ResetMoonProps(); refresh=0; return; }
        if(entry.Definition.Section=="Ship") { RestoreShip(); return; }
        if(!master.Value || !paceGeneration.Value) RestoreGenerator();
        if(!master.Value || !paceGeneration.Value) RestoreVisibility();
        // Both paths share the same room index. Never rebuild dungeon meshes
        // just to switch traversal or portal scheduling.
        if(entry==warnConflicts) return;
        if(entry==exclusive || entry==ultraScreen || entry==slicePlots || entry==wholeDungeon) return;
        if(entry==directHud || entry==leanGraph) { ReleaseHud(); nextUiProbe=0; rejectedUi=false; return; }
        if(entry==trimAtlas)
        {
            if(!trimAtlas.Value) RestoreAtlas();
            else if(landed) TryTrimAtlas();
            return;
        }
        if(entry==outsideCull) { RestoreOutsideLights(); ShowAll(); return; }
        if(entry==incremental || entry==portalFacing) { ShowAll(); return; }
        if(entry==fastRoutes || entry==adaptivePortal) return;
        if(entry==master && !master.Value)
        {
            RestorePortals();
            menuUI?.Remove();
            menuUI=null;
        }
        if(entry==key && key.Value==Key.None && panel && panel.activeSelf) Toggle();
        if(entry==overlayCorner || entry==overlaySize){LayoutOverlay();return;}
        if(entry.Definition.Section is Sections.Rate or Sections.Diagnostics) return;
        if(entry==scalePreset || entry==customScale || entry==enableFsr || entry==sharpness || entry==autoFsr)
        {
            scaleFailed=false;
            nextScale=0;
        }
        else ApplySetting(args.ChangedSetting);
    }

    static T[] Find<T>() where T: Object => Object.FindObjectsByType<T>(FindObjectsSortMode.None);
    int phase;
    float tick, lightRefresh;
    Vector3 lastLightEye;
    int lastLightIndex;
    readonly List<Rigidbody> itemBodies = new();
    readonly List<Renderer> scratch = new();
    static bool Dropped(GrabbableObject g) => g && !g.isHeld && !g.isHeldByEnemy && g.hasHitGround;
    void Shadow(Renderer r,bool off)
    {
        if(off)
        {
            var mode = r.shadowCastingMode;
            if(mode == ShadowCastingMode.On || mode == ShadowCastingMode.TwoSided)
            {
                meshes[r] = mode;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
        }
        else if(meshes.TryGetValue(r,out var old))
        {
            if(r.shadowCastingMode == ShadowCastingMode.Off) r.shadowCastingMode = old;
            meshes.Remove(r);
        }
    }

    void Optimize(Camera cam)
    {
        applied = true;
        if(phase==0) { ApplyEffects(cam); EngineTick(cam); return; }
        if(phase==1 && interior.Value && cam && !budgetLights.Value)
        {
            var eye = cam.transform.position;
            int range = distance.Value;
            if(roomIndex==lastLightIndex && (eye-lastLightEye).sqrMagnitude<.5625f && Time.unscaledTime<lightRefresh) return;
            lastLightEye=eye;
            lightRefresh=Time.unscaledTime+1.5f;
            lastLightIndex=roomIndex;
            foreach(var l in indoor)
            {
                if(!l || wallMaps.ContainsKey(l)) continue;
                bool off = Policy.Cull((eye-l.transform.position).sqrMagnitude,range,lights.ContainsKey(l));
                if(off && l.shadows != LightShadows.None)
                {
                    lights[l] = l.shadows;
                    l.shadows = LightShadows.None;
                }
                else if(!off && lights.TryGetValue(l,out var old))
                {
                    if(l.shadows == LightShadows.None) l.shadows = old;
                    lights.Remove(l);
                }
            }
        }
        if(phase!=2) return;
        if(scrap.Value) foreach(var pair in loot)
            if(pair.mesh) Shadow(pair.mesh,Dropped(pair.item));
        if(sleep.Value) foreach(var pair in bodies)
        {
            var b = pair.body;
            if(!b) continue;
            if(b.isKinematic || b.IsSleeping() || (pair.item && !Dropped(pair.item)) ||
               (!pair.item && !pair.corpse) || b.velocity.sqrMagnitude > .0001f || b.angularVelocity.sqrMagnitude > .0004f)
                resting.Remove(b);
            else if(!resting.TryGetValue(b,out var since)) resting.Add(b,Time.time);
            else if(Time.time-since >= 2) { b.Sleep(); resting.Remove(b); }
        }
    }

    void ResetCache() => ResetScene(false);
    void ResetScene(bool keepLights)
    {
        ClearCrowd();
        ResetMoonProps();
        ClearWallShadows();
        RestoreGenerationCulledObjects();
        ClearPack();
        preIndex=null;
        RestoreEntrance();
        ClearPortals();
        ResetRun(keepLights);
        RestoreFrameCost();
        RestoreCollision();
        slotFrames.Clear();
        cosmetic.Clear();
        foreach(var p in lights) if(p.Key && p.Key.shadows == LightShadows.None) p.Key.shadows = p.Value;
        foreach(var p in meshes) if(p.Key && p.Key.shadowCastingMode == ShadowCastingMode.Off) p.Key.shadowCastingMode = p.Value;
        foreach(var p in marks) if(p.Key) { p.Key.drawDistance = p.Value.distance; p.Key.fadeScale = p.Value.fade; }
        if(!keepLights) ClearBudget();
        ClearPoses();
        knownClips.Clear();
        StopFsr();
        RestoreScale();
        nextScale=nextBudget=nextEnemies=0;
        scaleFailed=false;
        RestoreLoop();
        ClearStructure();
        RestoreEngine();
        RestoreRooms();
        RestoreEffects();
        lights.Clear(); meshes.Clear(); marks.Clear(); resting.Clear();
        indoor.Clear(); loot.Clear(); bodies.Clear();
        renderers = System.Array.Empty<Renderer>(); enemies = System.Array.Empty<EnemyAI>();
        if(!keepLights) allLights = System.Array.Empty<Light>();
        projectors = System.Array.Empty<DecalProjector>();
        lastLightIndex=-1;
        refresh=tick=0; phase=0; applied=false;
    }

    void Update()
    {
        PulseWatchdog();
        TickWallShadows();
        if(!master.Value && emptyAtlas) RestoreAtlas();
        ApplyReuse();
        UpdateDisplayMode();
        UpdateLatency();
        RecordFrame();
        if(Keyboard.current != null && key.Value != Key.None && Keyboard.current[key.Value].wasPressedThisFrame)
        {
            if(Keyboard.current.shiftKey.isPressed && recordHitches.Value) DumpHitches();
            else Toggle();
        }
        if(panel && panel.activeSelf)
        {
            if(ShowConflict && Keyboard.current!=null && Keyboard.current.f9Key.wasPressedThisFrame) conflictDismissed=true;
            Sample();
        }
        if(Time.unscaledTime>=nextScale)
        {
            nextScale=Time.unscaledTime+.2f;
            ApplyVisuals(master.Value && round && round.localPlayerController ? round.localPlayerController.gameplayCamera : null);
            ScaleView(master.Value && round ? round.activeCamera : null);
        }
        if(landed && round && master.Value)
        {
            var cam=round.activeCamera;
            RenderTick(cam);
            if(slices.Value && cam) SliceWork(cam);
            if(cachedLights.Count!=0) RefreshMaps();
            if(manualRate.Value) DriveManual(cam);
            else AnimatePoses(cam);
            if(sweeping || Time.unscaledTime>=tick)
                ProcessRooms(cam);
            if(Time.unscaledTime>=tick)
            {
                tick=Time.unscaledTime+.08f;
                if(phase==0) CullAnimation(cam);
                Optimize(cam);
                phase=(phase+1)%3;
            }
        }
        if(master.Value && !HoldIndex() && (landed || (preIndex && rooms!=null && roomIndex<rooms.Count))) Register();
        if(Time.unscaledTime < next && (!round || landed==round.shipHasLanded || departed)) return;
        next = Time.unscaledTime + .25f;
        GameplayGc(master.Value && landed && round && round.shipHasLanded && !round.shipIsLeaving && paceGc.Value);
        var s = StartOfRound.Instance;
        if(!s || round != s)
        {
            if(round != s) ResetVisuals(true);
            if(round != s || applied) ResetCache();
            round = s; landed = departed = false;
            if(!s) return;
        }
        if(!s.shipHasLanded || s.inShipPhase) departed=false;
        if(!departed && s.shipHasLanded && !s.inShipPhase)
        {
            if(!landed)
            {
                var runtime=RoundManager.Instance?.dungeonGenerator;
                if(!preIndex || !runtime || preIndex!=runtime.Generator.CurrentDungeon) ResetCache();
                preIndex=null;
                refreshTextures=true;
                IndexLights();
                RefreshGlass(master.Value);
                TryTrimAtlas();
            }
            landed = true;
        }
        else if(landed)
        {
            ResetVisuals(true);
            RefreshGlass(false);
            ResetCache(); landed = false;
        }
        if(!master.Value && (applied || preIndex)) ResetCache();
    }
    ulong savedSlice;
    void GameplayGc(bool active)
    {
        if(!UnityEngine.Scripting.GarbageCollector.isIncremental) return;
        var slice=UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds;
        if(active)
        {
            if(savedSlice!=0 || slice<=Policy.GameplaySlice(slice)) return;
            savedSlice=slice;
            UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds=Policy.GameplaySlice(slice);
        }
        else if(savedSlice!=0)
        {
            if(slice==Policy.GameplaySlice(savedSlice))
                UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds=savedSlice;
            savedSlice=0;
        }
    }

    void OnDisable()
    {
        ClearCrowd();
        StopWatchdog();
        ClearWallShadows();
        ResetVisuals(true);
        RefreshGlass(false);
        ResetMoonProps();
        RestoreShip();
        GameplayGc(false);
        StopLatency();
        RestoreRate();
        RestoreDisplayMode();
        FlushHour();
        EndPlanning();
        RestoreOutsideLights();
        RestoreGenerator();
        RestoreVisibility();
    }

    void OnDestroy()
    {
        foreach(var mask in finishMasks.Values) if(mask) Destroy(mask);
        foreach(var map in furniturePatterns.Values) if(map) Destroy(map);
        foreach(var set in wearMaps.Values) foreach(var tex in set) if(tex) Destroy(tex);
        foreach(var set in floorMaps.Values) foreach(var tex in set) if(tex) Destroy(tex);
        StopWatchdog();
        RestoreGenerator();
        RestoreVisibility();
        StopLatency();
        StopRun();
        RestoreReuse();
        StopSampling();
        ReleaseHud();
        RestoreAtlas();
        menuUI?.Remove();
        hooks?.UnpatchSelf();
        current = null;
        Config.SettingChanged -= Changed;
        if(language!=null) language.SettingChanged-=LanguageChanged;
        SettingsView.ReleaseImages();
        ResetCache();
        if(panel) Destroy(panel);
    }
}
