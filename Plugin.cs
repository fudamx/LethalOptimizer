using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Tile = DunGen.Tile;

namespace LethalOptimizer.Release110;

[BepInPlugin("fudamx.lethaloptimizer", "LethalOptimizer", "1.1.0")]
public sealed partial class Plugin : BaseUnityPlugin
{
    ConfigEntry<bool> master, interior, scrap, sleep, clean, decals;
    ConfigEntry<int> distance, fade;
    ConfigEntry<Key> key;
    readonly Dictionary<Light,LightShadows> lights = new();
    readonly Dictionary<Renderer,ShadowCastingMode> meshes = new();
    readonly Dictionary<DecalProjector,(float distance,float fade)> marks = new();
    readonly Dictionary<Rigidbody,float> resting = new();
    readonly List<Light> indoor = new();
    readonly List<Renderer> props = new();
    readonly List<(Renderer mesh,GrabbableObject item)> loot = new();
    readonly List<(Rigidbody body,GrabbableObject item,DeadBodyInfo corpse)> bodies = new();
    Light[] allLights = {};
    DecalProjector[] projectors = {};
    Renderer[] renderers = {};
    EnemyAI[] enemies = {};
    float next, refresh;
    bool landed, pending, applied;
    StartOfRound round;

    void Awake()
    {
        ConfigEntry<bool> Flag(string name,string help) => Config.Bind("Optimization",name,true,help);
        master = Flag("Enabled","Enable optimizations independently of the overlay.");
        interior = Flag("Interior","Cull distant facility shadows.");
        scrap = Flag("Scrap","Suppress small dropped scrap shadows.");
        sleep = Flag("Sleep","Sleep settled dynamic bodies.");
        clean = Flag("Cleanup","Unload unused assets once on return to orbit.");
        decals = Flag("Decals","Limit decal draw distance.");
        distance = Config.Bind("Optimization","ShadowMeters",40,new ConfigDescription("Outer cutoff",new AcceptableValueRange<int>(Policy.MinDistance,Policy.MaxDistance)));
        fade = Config.Bind("Optimization","DecalMeters",25,new ConfigDescription("Maximum draw distance",new AcceptableValueRange<int>(Policy.MinDecal,Policy.MaxDecal)));
        key = Config.Bind("Overlay","Key",Key.F10,"Unity Input System key");
        InitializeBudget();
        Config.SettingChanged += Changed;
    }
    void Changed(object sender, SettingChangedEventArgs args) => ResetCache();

    static T[] Find<T>() where T: Object => Object.FindObjectsByType<T>(FindObjectsSortMode.None);
    bool indexed;
    readonly List<Renderer> scratch = new();
    void Scan()
    {
        bool show = panel && panel.activeSelf;
        if(show || !indexed) allLights = Find<Light>();
        if(show || decals.Value) projectors = Find<DecalProjector>();
        if(show)
        {
            renderers = Find<Renderer>();
            enemies = Find<EnemyAI>();
        }
        if(!indexed && landed && interior.Value)
        {
            indexed = true;
            foreach(var l in allLights)
                if(l.type != LightType.Directional && l.bakingOutput.lightmapBakeType != LightmapBakeType.Baked &&
                   l.GetComponentInParent<Tile>() && !l.GetComponentInParent<GrabbableObject>())
                    indoor.Add(l);
            foreach(var tile in Find<Tile>())
            {
                tile.GetComponentsInChildren(false,scratch);
                foreach(var r in scratch)
                    if(r is MeshRenderer && r.shadowCastingMode != ShadowCastingMode.Off &&
                       r.bounds.size.sqrMagnitude <= 2.25f && !r.GetComponentInParent<GrabbableObject>() &&
                       !r.GetComponentInParent<EnemyAI>()) props.Add(r);
            }
        }
        loot.Clear(); bodies.Clear();
        if(scrap.Value) foreach(var item in Find<GrabbableObject>())
        {
            if(!item.itemProperties || !item.itemProperties.isScrap) continue;
            item.GetComponentsInChildren(true,scratch);
            foreach(var r in scratch)
                if((r is MeshRenderer || r is SkinnedMeshRenderer) && r.bounds.size.sqrMagnitude <= 2.25f)
                    loot.Add((r,item));
        }
        scratch.Clear();
        if(show || sleep.Value)
        foreach(var b in Find<Rigidbody>())
        {
            var item = b.GetComponentInParent<GrabbableObject>();
            var corpse = b.GetComponentInParent<DeadBodyInfo>();
            if(corpse || (item && item.itemProperties && item.itemProperties.isScrap)) bodies.Add((b,item,corpse));
        }
        ScanEffects();
        refresh = Time.unscaledTime + 10;
    }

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
        ApplyEffects(cam);
        if(interior.Value && cam)
        {
            var eye = cam.transform.position;
            int range = distance.Value;
            foreach(var l in indoor)
            {
                if(!l) continue;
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
            foreach(var r in props)
                if(r)
                {
                    bool wasOff = meshes.ContainsKey(r);
                    bool off = Policy.Cull((eye-r.bounds.center).sqrMagnitude,range,wasOff);
                    if(off != wasOff) Shadow(r,off);
                }
        }
        if(scrap.Value) foreach(var pair in loot)
            if(pair.mesh) Shadow(pair.mesh,Dropped(pair.item));
        if(decals.Value) foreach(var d in projectors)
        {
            if(!d || d.drawDistance <= Policy.Decal(fade.Value)) continue;
            marks.TryAdd(d,(d.drawDistance,d.fadeScale));
            d.drawDistance = Policy.Decal(fade.Value);
            d.fadeScale = Mathf.Min(.8f,d.fadeScale);
        }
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

    void ResetCache()
    {
        foreach(var p in lights) if(p.Key && p.Key.shadows == LightShadows.None) p.Key.shadows = p.Value;
        foreach(var p in meshes) if(p.Key && p.Key.shadowCastingMode == ShadowCastingMode.Off) p.Key.shadowCastingMode = p.Value;
        foreach(var p in marks) if(p.Key) { p.Key.drawDistance = p.Value.distance; p.Key.fadeScale = p.Value.fade; }
        RestoreEffects();
        lights.Clear(); meshes.Clear(); marks.Clear(); resting.Clear();
        indoor.Clear(); props.Clear(); loot.Clear(); bodies.Clear();
        renderers = System.Array.Empty<Renderer>(); enemies = System.Array.Empty<EnemyAI>();
        allLights = System.Array.Empty<Light>(); projectors = System.Array.Empty<DecalProjector>();
        refresh = 0; applied = indexed = false;
    }

    void Update()
    {
        if(Keyboard.current != null && key.Value != Key.None && Keyboard.current[key.Value].wasPressedThisFrame) Toggle();
        if(panel && panel.activeSelf) Sample();
        if(Time.unscaledTime < next) return;
        next = Time.unscaledTime + .25f;
        var s = StartOfRound.Instance;
        if(!s || round != s)
        {
            if(round != s || applied) ResetCache();
            round = s; landed = pending = false;
            if(!s) return;
        }
        if(s.shipHasLanded && !s.inShipPhase)
        {
            if(!landed) ResetCache();
            landed = true; pending = false;
        }
        else if(landed)
        {
            ResetCache(); pending = true; landed = false;
        }
        if(pending && s.inShipPhase && !s.shipHasLanded)
        {
            pending = false;
            if(master.Value && clean.Value) Resources.UnloadUnusedAssets();
        }
        if(!master.Value && applied) ResetCache();
        if((!master.Value || !landed) && !(panel && panel.activeSelf)) return;
        if(Time.unscaledTime >= refresh) Scan();
        if(master.Value && landed) Optimize(s.activeCamera);
    }
    void OnDestroy()
    {
        StopSampling();
        hooks?.UnpatchSelf();
        current = null;
        Config.SettingChanged -= Changed;
        ResetCache();
        if(panel) Destroy(panel);
    }
}
