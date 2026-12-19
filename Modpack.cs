using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    const string Pack="ModpackOptimizers";
    ConfigEntry<bool> hdGuard, cold, adaptivePortal, entranceGuard, bodyGuard, brutal, generic, loader, cosmetics, mirage, scanGuard;
    ConfigEntry<bool> warnConflicts;
    string conflicts="";
    bool conflictDismissed;
    bool ShowConflict=>warnConflicts.Value && !conflictDismissed && conflicts.Length!=0;
    bool hdInstalled, hasLoader, hasMirage, hasSuits;
    Type accessory;
    void InitPack()
    {
        ConfigEntry<bool> Flag(string name,string help)=>Config.Bind(Sections.Group(Pack,name),name,true,help);
        reuseLandingPaths=Flag("ReuseOldBirdLandingPaths","Reuse identical reachability checks within a single Old Bird landing search.");
        settledBodies=Flag("SleepFinishedDeathAnimations","Pause completed non-looping death poses on known enemies. Restore on revival.");
        deadContacts=Flag("SleepDeadGroundTriggers","Sleep redundant ground-only triggers on settled corpses. Keep hit and interaction colliders.");
        quietSources=Flag("StaggerIdleOcclusion","Check idle audio sources once per 16 frames. Playing sources keep normal checks.");
        navDiagnostics=Flag("CoalesceNavMeshErrors","Report repeated off-mesh destination errors per agent at most once per 10 seconds.");
        hdGuard=Flag("PreventHDLCDoubleScaling","Use the larger supersampling width instead of multiplying HDLC and optimizer scales.");
        cold=Flag("OptimizeCameraOverhaul","Cache the nearby heat light test for up to 80 ms.");
        entranceGuard=Flag("OptimizeImmersiveEntrance","Visible entrances within 14 m at up to 30 Hz. Preserve portal resolution, exterior terrain and horizon.");
        adaptivePortal=Config.Bind(Sections.Advanced,"EnableAdaptivePortalRefresh",true,
            "ImmersiveEntrance: 15 Hz for a stationary view, 30 Hz on movement or actor activity. Full texture resolution at both rates.");
        bodyGuard=Flag("OptimizeOpenBodyCams","Limit monitor cameras to 18 Hz unless explicitly kept on.");
        ghostSearch=Flag("OptimizeFacilityGhostSearches","Use live spawned network fixtures for BrutalCompanyMinus ghost actions. Disable for custom non-networked fixtures.");
        brutal=Flag("OptimizeBrutalCompanyMinus","Guard uninitialized UI input and player references.");
        generic=Flag("OptimizeThirdPartyModOverhead","Limit duplicate informational disk logs and reuse identical static tile materials.");
        loader=Flag("OptimizeLethalLevelLoader","Wait for the runtime dungeon before starting host generation.");
        cosmetics=Flag("OptimizeMoreCompany","Sleep offscreen cosmetic skins and unobserved suit rack meshes.");
        mirage=Flag("OptimizeMirage","Skip redundant Mirage playback position writes and reduce distant masked audio checks.");
        scanGuard=Flag("OptimizeBetterItemScan","Avoid repeated deactivation of hidden vanilla scan totals.");
    }
    void Start()
    {
        RegisterMenu();
        var plugins=Chainloader.PluginInfos;
        hdInstalled=plugins.ContainsKey("HDLCPatch");
        conflicts=Presets.ConflictNames(hdInstalled,plugins.ContainsKey("butterystancakes.lethalcompany.chameleon"));
        if(ShowConflict) Logger.LogWarning($"Possible graphics conflict: {conflicts}. Disable these mods if you see trails or halos.");
        hasLoader=plugins.ContainsKey("imabatby.lethallevelloader");
        hasMirage=plugins.ContainsKey("qwbarch.Mirage");
        hasSuits=plugins.ContainsKey("me.swipez.melonloader.morecompany") || plugins.ContainsKey("x753.More_Suits");
        Type Target(string id,string name)=>plugins.TryGetValue(id,out var info) && info.Instance ?
            info.Instance.GetType().Assembly.GetType(name,false) : null;
        accessory=Target("me.swipez.melonloader.morecompany","MoreCompany.Cosmetics.CosmeticInstance");
        void Add(Type type,string method,string before,string after=null,string rewrite=null,string final=null)
        {
            if(type==null) return;
            try
            {
                var m=AccessTools.DeclaredMethod(type,method);
                HarmonyMethod H(string n)=>n==null ? null : new HarmonyMethod(typeof(Plugin),n);
                if(m!=null) hooks.Patch(m,H(before),H(after),H(rewrite),H(final),null);
            }
            catch(Exception e) { Logger.LogWarning($"Skipped {type.Name}.{method}: {e.Message}"); }
        }
        InstallCrowdHooks();
        PatchLandingPaths();
        Add(Target("com.seeya.cameraoverhaul","CameraOverhaul.PlayerControllerBPatch"),"HasNearbyLightSource",nameof(HeatRead),nameof(HeatWrite));
        var doors=Target("com.github.zehsteam.ImmersiveEntrance","com.github.zehsteam.ImmersiveEntrance.MonoBehaviours.DoorPortal");
        Add(doors,"IsLocalPlayerCameraInRange",null,nameof(PortalDistance));
        Add(doors,"UpdateScreenVisibility",nameof(PortalNearby));
        Add(Target("com.github.zehsteam.ImmersiveEntrance","com.github.zehsteam.ImmersiveEntrance.Helpers.CameraHelper"),
            "IsVisibleFromCamera",nameof(PortalVisible));
        Add(doors,"UpdatePortalCamera",nameof(PortalFrame),null,nameof(WrapPortalRender));
        Add(doors,"SetFarClipPlane",null,nameof(PortalDepth));
        Add(doors,"SetRendering",null,nameof(PortalSleep));
        Add(doors,"OnDisable",null,nameof(PortalRemoved));
        Add(Target("Zaggy1024.OpenBodyCams","OpenBodyCams.BodyCamComponent"),"LateUpdate",nameof(CameraLimit),final:nameof(CameraReturn));
        var ghost=Target("Drinkable.BrutalCompanyMinus","BrutalCompanyMinus.Minus.Handlers.FacilityGhost");
        if(ghost!=null)
        {
            Add(Target("Drinkable.BrutalCompanyMinus","BrutalCompanyMinus.Log"),"LogInfo",nameof(GhostInfo));
            try
            {
                var iterator=AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(RoundManager),"FlickerPoweredLights"));
                if(iterator!=null) hooks.Patch(iterator,transpiler:new HarmonyMethod(typeof(Plugin),nameof(GhostSearches)));
            }
            catch(Exception e) { Logger.LogWarning("Skipped flashlights: "+e.Message); }
            var net=Target("Drinkable.BrutalCompanyMinus","BrutalCompanyMinus.Net");
            Add(ghost,"OnUpdate",null,rewrite:nameof(GhostSearches));
            Add(net,"MessWithDoorsClientRpc",null,rewrite:nameof(GhostSearches));
            Add(net,"MessWithBreakerClientRpc",null,rewrite:nameof(GhostSearches));
        }
        var ui=Target("Drinkable.BrutalCompanyMinus","BrutalCompanyMinus.UI");
        Add(ui,"OnUpdate",nameof(TypingReady));
        Add(ui,"OnPlayerControllerBUpdate",nameof(MenuReady));
        Add(ui,"Start",null,null,nameof(KeyboardGuard));
        Add(Target("PopleZoo.BetterItemScan","BetterItemScan.Patches.PlayerControllerBPatch_C"),"Update_patch",nameof(ScanVisible));
        Add(typeof(DiskLogListener),nameof(DiskLogListener.LogEvent),nameof(PackLog));
        Logger.LogInfo($"Modpack adapters ready. Plugins={plugins.Count}, HDLC={hdInstalled}, LLL={hasLoader}, Mirage={hasMirage}, cosmetics={accessory!=null}");
    }
    bool Active(ConfigEntry<bool> option)=>master.Value && option.Value;
    static bool TypingReady(PlayerControllerB __0)=>!current || !current.Active(current.brutal) || __0;
    static bool MenuReady(QuickMenuManager __0)=>!current || !current.Active(current.brutal) || __0;
    static KeyControl SafeLayout(Keyboard board,string key)
    {
        try { return board.FindKeyOnCurrentKeyboardLayout(key); }
        catch(NullReferenceException) when(current && current.Active(current.brutal)) { return null; }
    }
    static IEnumerable<CodeInstruction> KeyboardGuard(IEnumerable<CodeInstruction> code)
    {
        var method=AccessTools.Method(typeof(Keyboard),"FindKeyOnCurrentKeyboardLayout",new[]{typeof(string)});
        foreach(var c in code)
        {
            if(c.Calls(method)) { c.opcode=OpCodes.Call; c.operand=AccessTools.Method(typeof(Plugin),nameof(SafeLayout)); }
            yield return c;
        }
    }
    static bool ScanVisible(HUDManager __0)
    {
        if(!current || !current.Active(current.scanGuard) || !__0 || !__0.totalValueText) return true;
        var parent=__0.totalValueText.transform.parent;
        return !parent || parent.gameObject.activeSelf;
    }
    float heatUntil;
    bool heat;
    Vector3 heatPosition;
    PlayerControllerB heatOwner;
    static bool HeatRead(PlayerControllerB __0,ref bool __result,out bool __state)
    {
        __state=false;
        if(!current || !current.Active(current.cold) || !__0) return true;
        if(current.heatOwner==__0 && Time.unscaledTime<current.heatUntil &&
           (__0.transform.position-current.heatPosition).sqrMagnitude<.0625f)
        {
            __result=current.heat;
            return false;
        }
        __state=true;
        return true;
    }
    static void HeatWrite(PlayerControllerB __0,bool __result,bool __state)
    {
        if(!__state || !current || !__0) return;
        current.heatOwner=__0;
        current.heatPosition=__0.transform.position;
        current.heat=__result;
        current.heatUntil=Time.unscaledTime+.08f;
    }
    static void CameraLimit(bool ___keepCameraOn,ref float ___timePerFrame,out float? __state)
    {
        __state=null;
        if(!___keepCameraOn && current && current.Active(current.bodyGuard) && ___timePerFrame>=0 && ___timePerFrame<1f/18)
        {
            __state=___timePerFrame;
            ___timePerFrame=1f/18;
        }
    }
    static void CameraReturn(ref float ___timePerFrame,float? __state)
    {
        if(__state.HasValue) ___timePerFrame=__state.Value;
    }

    readonly Dictionary<(ILogSource,string),int> recentLogs=new();
    static bool PackLog(LogEventArgs __1)
    {
        var p=current;
        if(ReferenceEquals(p,null) || !p.landed || !p.Active(p.generic) ||
           __1.Data is not string text || text.Length>512) return true;
        if(__1.Level==LogLevel.Warning)
        {
            if(!Policy.SpamWarning(__1.Source.SourceName,text)) return true;
        }
        else if(__1.Level is not (LogLevel.Info or LogLevel.Debug or LogLevel.Message) ||
                __1.Source is not ManualLogSource) return true;
        lock(p.recentLogs)
        {
            var key=(__1.Source,text);
            int now=Environment.TickCount;
            if(p.recentLogs.TryGetValue(key,out int last) && Presets.RepeatedLog(now,last)) return false;
            if(p.recentLogs.Count>=128) p.recentLogs.Clear();
            p.recentLogs[key]=now;
            return true;
        }
    }
    readonly List<Renderer> racks=new();
    readonly HashSet<Renderer> hiddenRacks=new();
    readonly HashSet<SkinnedMeshRenderer> skinsOff=new();
    void PackObject(Component c)
    {
        if(!hasSuits || !cosmetics.Value) return;
        if(c is UnlockableSuit suit && !suit.GetComponentInParent<PlayerControllerB>())
        {
            foreach(var r in suit.GetComponentsInChildren<MeshRenderer>(true))
                if(!racks.Contains(r) && Presets.DungeonAsset(r.name)) racks.Add(r);
        }
        else if(c.GetType()==accessory)
        {
            foreach(var r in c.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(r.updateWhenOffscreen && Presets.DungeonAsset(r.name))
                {
                    r.updateWhenOffscreen=false;
                    skinsOff.Add(r);
                }
        }
    }
    void PackTick()
    {
        if(racks.Count==0) return;
        if(landed && round && round.activeCamera && Inside(round.activeCamera) && Idle() && Active(cosmetics))
        {
            if(Time.frameCount%6==0)
                foreach(var r in racks)
                    if(r && !r.forceRenderingOff && !r.isVisible)
                    { r.forceRenderingOff=true; hiddenRacks.Add(r); }
        }
        else WakeRacks();
    }
    void WakeRacks()
    {
        foreach(var r in hiddenRacks) if(r) r.forceRenderingOff=false;
        hiddenRacks.Clear();
    }
    void ClearPack()
    {
        RestorePortals();
        WakeRacks();
        foreach(var r in skinsOff) if(r) r.updateWhenOffscreen=true;
        skinsOff.Clear(); racks.Clear(); heatOwner=null;
        lock(recentLogs) recentLogs.Clear();
    }
    bool MaskedAudio(AudioSource src,float sq)
    {
        if(!hasMirage || !mirage.Value || !mapped || !traced || sq<=1225 ||
           !src.GetComponentInParent<MaskedPlayerEnemy>()) return false;
        var pos=src.transform.position;
        bool found=false;
        foreach(var cell in cells.Values)
            if(cell.Bounds.SqrDistance(pos)<=1)
            {
                if(!Policy.Sealed(cell.Closed)) return false;
                found=true;
            }
        return found;
    }
}
