using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    static Plugin current;
    Harmony hooks;
    ConfigEntry<bool> audioBudget, hazardBudget, animationBudget, skins, particles, volume;
    ConfigEntry<int> hz, far, effects;
    readonly Dictionary<Component,float> deadlines = new();
    readonly HashSet<SkinnedMeshRenderer> enemySkins=new();
    readonly List<SkinnedMeshRenderer> spawnSkins=new();
    static void RegisterSpawnSkins(EnemyAI __instance)
    {
        var p=current;
        if(!p || !p.master.Value || !p.skins.Value || !__instance) return;
        __instance.GetComponentsInChildren(true,p.spawnSkins);
        foreach(var skin in p.spawnSkins) if(skin && skin.updateWhenOffscreen) p.enemySkins.Add(skin);
        p.spawnSkins.Clear();
    }

    readonly HashSet<SkinnedMeshRenderer> changedSkins = new();
    readonly HashSet<ParticleSystem> paused = new();
    readonly HashSet<HDAdditionalLightData> muted = new();
    readonly List<ParticleSystem> ambient = new();
    SkinnedMeshRenderer[] animated = {};
    HDAdditionalLightData[] hdr = {};
    Vector3 listener;
    bool ready;

    void InitializeBudget()
    {
        current = this;
        ConfigEntry<bool> Flag(string name,string help) => Config.Bind(Sections.Group("Distance",name),name,true,help);
        audioBudget = Flag("Audio","Reduce distant inaudible occlusion updates.");
        hazardBudget = Flag("Hazards","Reduce idle hazard refreshes only.");
        animationBudget = Flag("EnemyVisibility","Limit cosmetic animator visibility checks.");
        skins = Flag("Skinning","Stop distant invisible mesh skinning.");
        particles = Flag("Particles","Pause distant invisible ambient loops.");
        volume = Flag("Volumetrics","Skip distant point light scattering.");
        hz = Config.Bind(Sections.Group("Distance","Hz"),"Hz",12,new ConfigDescription("Distant update frequency",new AcceptableValueRange<int>(10,15)));
        far = Config.Bind(Sections.Group("Distance","Meters"),"Meters",45,new ConfigDescription("Update range",new AcceptableValueRange<int>(40,50)));
        effects = Config.Bind(Sections.Group("Distance","EffectsMeters"),"EffectsMeters",38,new ConfigDescription("Visual range",new AcceptableValueRange<int>(35,40)));
        hooks = new Harmony("fudamx.lo1110.distance");
        EngineHooks();
        foliage=Flag("SharedLeaves","Compare shared foliage assets without cloning materials.");
        try
        {
            var update = AccessTools.Method(typeof(FoliageDetailDistance),"Update");
            if(update!=null) hooks.Patch(update,transpiler:new HarmonyMethod(typeof(Plugin),nameof(ShareLeaves)));
        }
        catch(System.Exception e) { Logger.LogWarning("Foliage: "+e.Message); }
        Hook(typeof(OccludeAudio),"Update",nameof(AudioTick));
        try { hooks.Patch(AccessTools.Method(typeof(EnemyAI),"Start"),postfix:new HarmonyMethod(typeof(Plugin),nameof(RegisterSpawnSkins))); }
        catch(System.Exception e) { Logger.LogWarning("Skin tracking: "+e.Message); }
        Hook(typeof(EnemyAI),"DisableAnimatorWhenNotVisible",nameof(EnemyTick));
        Hook(typeof(SteamValveHazard),"Update",nameof(SteamTick));
        Hook(typeof(Turret),"Update",nameof(TurretTick));
        Hook(typeof(Landmine),"SpawnExplosion",nameof(LampExplosion));
        Hook(typeof(Landmine),"Update",nameof(MineTick));
    }
    void Hook(System.Type type,string method,string prefix)
    {
        try
        {
            var target = AccessTools.Method(type,method);
            if(target != null) hooks.Patch(target,prefix:new HarmonyMethod(typeof(Plugin),prefix));
        }
        catch(System.Exception e) { Logger.LogWarning(type.Name+" "+e.Message); }
    }

    bool Tick(Component c)
    {
        if(!ready) return true;
        float now = Time.unscaledTime;
        if(deadlines.TryGetValue(c,out var nextTime) && now<nextTime) return false;
        if(!Policy.Distant((listener-c.transform.position).sqrMagnitude,far.Value)) return true;
        deadlines[c] = now + Policy.Interval(hz.Value);
        return true;
    }
    static bool AudioTick(OccludeAudio __instance,AudioSource ___thisAudio,bool ___occluded,ref float ___checkInterval)
    {
        var p=current;
        if(!p || !p.ready || !p.audioBudget.Value || !___thisAudio) return true;
        if(___thisAudio.isVirtual) return false;
        if(___thisAudio.isPlaying) return p.PlayingAudio(__instance,___thisAudio,___occluded,ref ___checkInterval);
        if(!__instance.overridingLowPass && (p.quietSources.Value || p.quickChecks.Value))
        {
            // Unity instance IDs are often even. Mix low bits to use all frame slots.
            if(!Policy.AudioSlot(__instance.GetInstanceID(),Time.frameCount,p.quietSources.Value)) return false;
        }
        return p.Tick(__instance);
    }
    static bool EnemyTick(EnemyAI __instance) =>
        !current || !current.animationBudget.Value || current.Tick(__instance);
    static bool SteamTick(SteamValveHazard __instance,bool ___valveHasBeenRepaired) =>
        !current || !current.hazardBudget.Value || !___valveHasBeenRepaired ||
        __instance.currentFogSize > .01f || current.Tick(__instance);
    static bool TurretTick(Turret __instance) =>
        !current || !current.hazardBudget.Value || __instance.turretActive || current.Tick(__instance);
    static bool MineTick(Landmine __instance,bool ___localPlayerOnMine,float ___pressMineDebounceTimer,bool ___mineActivated) =>
        !current || !current.hazardBudget.Value || ___localPlayerOnMine || ___pressMineDebounceTimer>0 ||
        ___mineActivated || current.Tick(__instance);

    static bool Ambient(ParticleSystem p)
    {
        if(!p.main.loop || p.collision.enabled || p.trigger.enabled || p.subEmitters.enabled) return false;
        var name=p.name.ToLowerInvariant();
        return (name.Contains("steam") || name.Contains("dust") || name.Contains("spark")) &&
            !p.GetComponentInParent<EnemyAI>() && !p.GetComponentInParent<GrabbableObject>();
    }

    void ApplyEffects(Camera camera)
    {
        ready = camera != null;
        if(!ready) return;
        listener = round.audioListener ? round.audioListener.transform.position : camera.transform.position;
        var eye = camera.transform.position;
        int range = effects.Value;
        if(skins.Value)
        {
            foreach(var r in animated)
                if(r && !enemySkins.Contains(r)) ApplySkin(r,range);
            foreach(var r in enemySkins)
                if(r) ApplySkin(r,35);
        }
        void ApplySkin(SkinnedMeshRenderer r,int limit)
        {
            if(!r.isVisible && Policy.Cull((eye-r.transform.position).sqrMagnitude,limit,changedSkins.Contains(r)))
            {
                if(r.updateWhenOffscreen) { changedSkins.Add(r); r.updateWhenOffscreen=false; }
            }
            else if(changedSkins.Remove(r)) r.updateWhenOffscreen=true;
        }
        if(slices.Value) return;
        CheckParticles(eye,range);
        CheckVolumeLights(eye,range);
    }
    void CheckParticles(Vector3 eye,int range)
    {
        foreach(var p in ambient)
        {
            if(!p) continue;
            if(Policy.Cull((eye-p.transform.position).sqrMagnitude,range,paused.Contains(p)) &&
               p.TryGetComponent<ParticleSystemRenderer>(out var r) && !r.isVisible)
            {
                if(p.isPlaying) { paused.Add(p); p.Pause(false); }
            }
            else if(paused.Remove(p) && p.isPaused) p.Play(false);
        }
    }
    void CheckVolumeLights(Vector3 eye,int range)
    {
        foreach(var l in hdr)
        {
            if(!l || l.type!=HDLightType.Point) continue;
            if(Policy.Cull((eye-l.transform.position).sqrMagnitude,range,muted.Contains(l)))
            {
                if(l.affectsVolumetric) { muted.Add(l); l.affectsVolumetric=false; }
            }
            else if(muted.Remove(l)) l.affectsVolumetric=true;
        }
    }
    void RestoreEffects()
    {
        ready = false;
        foreach(var r in changedSkins) if(r) r.updateWhenOffscreen=true;
        foreach(var p in paused) if(p && p.isPaused && p.gameObject.activeInHierarchy) p.Play(false);
        foreach(var l in muted) if(l) l.affectsVolumetric=true;
        enemySkins.Clear();
        muted.Clear(); paused.Clear(); changedSkins.Clear(); deadlines.Clear(); ambient.Clear();
        animated=System.Array.Empty<SkinnedMeshRenderer>();
        hdr=System.Array.Empty<HDAdditionalLightData>();
    }
}
