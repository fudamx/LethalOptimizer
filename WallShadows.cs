using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> wallOcclusion;
    readonly Dictionary<MeshRenderer,ShadowCastingMode> shellModes=new();
    readonly Dictionary<Light,HDAdditionalLightData> wallLamps=new();
    readonly Dictionary<Light,WallMap> wallMaps=new();
    readonly List<Light> retiringMaps=new();
    float nextWallCheck;
    bool lastShellComplete,doorsRegistered;
    sealed class WallMap
    {
        public LightShadows Original;
        public ShadowUpdateMode Mode;
        public HDAdditionalLightData Data;
        public float RefreshAt;
        public bool Dirty=true;
        public float? SavedDimmer;
    }

    static bool SmallProp(MeshRenderer r) => r && r.sharedMaterial &&
        Presets.TileProp(r.name,r.sharedMaterial.name,r.bounds.size.sqrMagnitude);

    bool RegisterShell(MeshRenderer r)
    {
        bool structure=Presets.Shell(r.name) || r.GetComponentInParent<DoorLock>(true) ||
            r.GetComponentInParent<DunGen.Doorway>(true) || r.GetComponentInParent<AnimatedObjectTrigger>(true);
        r.GetSharedMaterials(materials);
        bool opaque=false;
        foreach(var m in materials)
        {
            if(!m || !Presets.DungeonAsset(m.name) || m.renderQueue>2500 || m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"))
                continue;
            opaque=true;
            structure|=Presets.Shell(m.name);
        }
        if(!structure) return false;
        if(wallOcclusion.Value && opaque && Presets.DungeonAsset(r.name) && r.shadowCastingMode!=ShadowCastingMode.ShadowsOnly)
        {
            shellModes.TryAdd(r,r.shadowCastingMode);
            r.shadowCastingMode=ShadowCastingMode.TwoSided;
        }
        return true;
    }

    void RegisterWallLamp(Light l)
    {
        if(wallOcclusion.Value && l.type is LightType.Point or LightType.Spot &&
           !l.GetComponentInParent<Rigidbody>() && !l.GetComponentInParent<DoorLock>() &&
           !l.GetComponentInParent<GameNetcodeStuff.PlayerControllerB>() &&
           l.TryGetComponent<HDAdditionalLightData>(out var hd)) wallLamps[l]=hd;
    }

    bool NearShell(Light l,Vector3 eye) => wallOcclusion.Value &&
        ((l.transform.position-eye).sqrMagnitude<=484f || LightsVisibleRoom(l));

    static void AnimatedDoorEvent(AnimatedObjectTrigger __instance)
    {
        if(current && __instance && (__instance.GetComponent<DoorLock>() ||
            __instance.name.IndexOf("door",System.StringComparison.OrdinalIgnoreCase)>=0))
            current.DoorMoved(__instance);
    }

    void DoorMoved(Component door)
    {
        if(!door) return;
        var pos=door.transform.position;
        foreach(var pair in wallMaps)
        {
            var l=pair.Key;
            if(!l || (l.transform.position-pos).sqrMagnitude>(l.range+3)*(l.range+3)) continue;
            pair.Value.Dirty=true;
            // The event can precede the animation. Capture the settled door too.
            pair.Value.RefreshAt=Time.unscaledTime+.85f;
        }
        nextWallCheck=0;
    }

    void TickWallShadows()
    {
        if(!wallOcclusion.Value || !master.Value || !landed || !round || !round.localPlayerController ||
            !round.localPlayerController.isInsideFactory)
        {
            if(wallMaps.Count!=0) ReleaseWallMaps();
            return;
        }
        float now=Time.unscaledTime;
        if(now<nextWallCheck) return;
        nextWallCheck=now+.15f;
        if(!doorsRegistered)
        {
            doorsRegistered=true;
            foreach(var door in Find<DoorLock>())
            {
                if(!door) continue;
                // The interaction cube has its own invisible renderer. The leaf is on its parent.
                var parent=door.transform.parent;
                if(parent && parent.TryGetComponent<MeshRenderer>(out var leaf)) { RegisterShell(leaf); AddSill(door,leaf); }
                else if(door.TryGetComponent<MeshRenderer>(out leaf)) RegisterShell(leaf);
            }
        }
        SyncSills();
        var eye=round.localPlayerController.transform.position;
        bool complete=rooms!=null && roomIndex>=rooms.Count;
        foreach(var pair in wallLamps)
        {
            var l=pair.Key;
            var hd=pair.Value;
            bool near=l && hd && (l.isActiveAndEnabled || portalDark.Contains(l) || dark.Contains(l)) && NearShell(l,eye);
            if(near && (portalDark.Remove(l) | dark.Remove(l))) l.enabled=true;
            if(!near || !l.isActiveAndEnabled)
            {
                if(wallMaps.ContainsKey(l)) retiringMaps.Add(l);
                continue;
            }
            if(!wallMaps.TryGetValue(l,out var map))
            {
                if(cachedLights.Remove(l,out var old)) ReleaseMap(old);
                if(limited.Remove(l,out var original) || lights.Remove(l,out original)) l.shadows=original;
                wallMaps[l]=map=new WallMap{Original=l.shadows,Mode=hd.shadowUpdateMode,Data=hd};
                l.shadows=LightShadows.Soft;
                hd.shadowUpdateMode=ShadowUpdateMode.OnDemand;
            }
            UpdateDoorDensity(map,eye,l.transform.position);
            bool settled=map.RefreshAt>0 && now>=map.RefreshAt;
            if(map.Dirty || settled || (complete && !lastShellComplete))
            {
                RequestMap(hd);
                map.Dirty=false;
                if(settled) map.RefreshAt=0;
            }
        }
        lastShellComplete=complete;
        foreach(var l in retiringMaps)
            if(wallMaps.Remove(l,out var map)) RestoreWallMap(l,map);
        retiringMaps.Clear();
    }

    static void RestoreWallMap(Light l,WallMap map)
    {
        RestoreDoorDensity(map);
        if(map.Data && map.Data.shadowUpdateMode==ShadowUpdateMode.OnDemand) map.Data.shadowUpdateMode=map.Mode;
        if(l && l.shadows==LightShadows.Soft) l.shadows=map.Original;
    }
    void ReleaseWallMaps()
    {
        foreach(var pair in wallMaps) RestoreWallMap(pair.Key,pair.Value);
        wallMaps.Clear();
        retiringMaps.Clear();
    }
    void ClearWallShadows()
    {
        ReleaseWallMaps();
        ClearSills();
        wallLamps.Clear();
        lastShellComplete=doorsRegistered=false;
        foreach(var pair in shellModes)
            if(pair.Key && pair.Key.shadowCastingMode==ShadowCastingMode.TwoSided) pair.Key.shadowCastingMode=pair.Value;
        shellModes.Clear();
    }
}
