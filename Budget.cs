using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.Release110;

public sealed partial class Plugin
{
    static Plugin current;
    Harmony hooks;
    ConfigEntry<bool> audioBudget, hazardBudget, animationBudget, skins, particles, volume;
    ConfigEntry<int> hz, far, effects;
    readonly Dictionary<Component,float> deadlines = new();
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
        ConfigEntry<bool> Flag(string name,string help) => Config.Bind("Distance",name,true,help);
        audioBudget = Flag("Audio","Reduce distant inaudible occlusion updates.");
        hazardBudget = Flag("Hazards","Reduce idle hazard refreshes only.");
        animationBudget = Flag("EnemyVisibility","Limit cosmetic animator visibility checks.");
        skins = Flag("Skinning","Stop distant invisible mesh skinning.");
        particles = Flag("Particles","Pause distant invisible ambient loops.");
        volume = Flag("Volumetrics","Skip distant point light scattering.");
        hz = Config.Bind("Distance","Hz",12,new ConfigDescription("Distant update frequency",new AcceptableValueRange<int>(10,15)));
        far = Config.Bind("Distance","Meters",45,new ConfigDescription("Update range",new AcceptableValueRange<int>(40,50)));
        effects = Config.Bind("Distance","EffectsMeters",38,new ConfigDescription("Visual range",new AcceptableValueRange<int>(35,40)));
        hooks = new Harmony("fudamx.lo.distance");
        foliage=Flag("SharedLeaves","Compare shared foliage assets without cloning materials.");
        try
        {
            var update = AccessTools.Method(typeof(FoliageDetailDistance),"Update");
            if(update!=null) hooks.Patch(update,transpiler:new HarmonyMethod(typeof(Plugin),nameof(ShareLeaves)));
        }
        catch(System.Exception e) { Logger.LogWarning("Foliage: "+e.Message); }
        Hook(typeof(OccludeAudio),"Update",nameof(AudioTick));
        Hook(typeof(EnemyAI),"DisableAnimatorWhenNotVisible",nameof(EnemyTick));
        Hook(typeof(SteamValveHazard),"Update",nameof(SteamTick));
        Hook(typeof(Turret),"Update",nameof(TurretTick));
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
        if(!ready || (listener-c.transform.position).sqrMagnitude <= far.Value*far.Value) return true;
        float now = Time.unscaledTime;
        if(deadlines.TryGetValue(c,out var nextTime) && now<nextTime) return false;
        deadlines[c] = now + Policy.Interval(hz.Value);
        return true;
    }
    static bool AudioTick(OccludeAudio __instance,AudioSource ___thisAudio) =>
        !current || !current.ready || !current.audioBudget.Value || !___thisAudio ||
        (___thisAudio.isPlaying && !___thisAudio.isVirtual) || current.Tick(__instance);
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

    void ScanEffects()
    {
        if(!master.Value) return;
        animated = skins.Value ? Find<SkinnedMeshRenderer>() : System.Array.Empty<SkinnedMeshRenderer>();
        hdr = volume.Value ? Find<HDAdditionalLightData>() : System.Array.Empty<HDAdditionalLightData>();
        ambient.Clear();
        if(particles.Value) foreach(var p in Find<ParticleSystem>())
        {
            if(!p.main.loop || p.collision.enabled || p.trigger.enabled || p.subEmitters.enabled) continue;
            var name = p.name.ToLowerInvariant();
            if((name.Contains("steam") || name.Contains("dust") || name.Contains("spark")) &&
                !p.GetComponentInParent<EnemyAI>() && !p.GetComponentInParent<GrabbableObject>())
                ambient.Add(p);
        }
    }
    void ApplyEffects(Camera camera)
    {
        ready = camera != null;
        if(!ready) return;
        listener = round.audioListener ? round.audioListener.transform.position : camera.transform.position;
        var eye = camera.transform.position;
        int range = effects.Value;
        foreach(var r in animated)
        {
            if(!r) continue;
            if(!r.isVisible && Policy.Cull((eye-r.transform.position).sqrMagnitude,range,changedSkins.Contains(r)))
            {
                if(r.updateWhenOffscreen) { changedSkins.Add(r); r.updateWhenOffscreen=false; }
            }
            else if(changedSkins.Remove(r)) r.updateWhenOffscreen=true;
        }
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
        muted.Clear(); paused.Clear(); changedSkins.Clear(); deadlines.Clear(); ambient.Clear();
        animated=System.Array.Empty<SkinnedMeshRenderer>();
        hdr=System.Array.Empty<HDAdditionalLightData>();
    }
}
