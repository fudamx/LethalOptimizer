using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    Light[] indexedOutside;
    readonly List<Light> lightCandidates=new(), hiddenExterior=new();
    float portalUntil;
    bool outsideSuspended,portalWrapped;

    // Fixed level fixtures only. Ship lights, items, sun and weather stay under game control.
    static bool MoonFixture(Light l)
    {
        if(!l || (l.type!=LightType.Spot && l.type!=LightType.Point) ||
           !l.gameObject.scene.name.StartsWith("Level",System.StringComparison.Ordinal) ||
           l.transform.position.y<=-90 || l.range>60 || l.GetComponentInParent<DunGen.Tile>() ||
           l.GetComponentInParent<Rigidbody>() || l.GetComponentInParent<Animator>() ||
           l.GetComponentInParent<GrabbableObject>() || l.GetComponentInParent<EnemyAI>() ||
           l.GetComponentInParent<GameNetcodeStuff.PlayerControllerB>()) return false;
        var root=l.transform.root;
        var net=l.GetComponentInParent<NetworkObject>();
        return root.name=="Environment" && (!net || net.transform==root);
    }

    void TickOutsideLights()
    {
        var local=GameNetworkManager.Instance?.localPlayerController;
        bool suspend=outsideCull.Value && master.Value && landed && round && local && !local.isPlayerDead &&
            local.isInsideFactory && round.activeCamera==local.gameplayCamera && Time.unscaledTime>=portalUntil &&
            (!BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.github.zehsteam.ImmersiveEntrance") || portalWrapped);
        if(!suspend) { if(outsideSuspended) RestoreOutsideLights(); return; }
        if(indexedOutside!=allLights)
        {
            RestoreOutsideLights();
            lightCandidates.Clear();
            indexedOutside=allLights;
            foreach(var l in allLights) if(MoonFixture(l)) lightCandidates.Add(l);
        }
        if(outsideSuspended) return;
        outsideSuspended=true;
        var eye=local.gameplayCamera.transform.position;
        foreach(var l in lightCandidates)
        {
            if(!l || !l.isActiveAndEnabled || l.shadows!=LightShadows.None ||
               !Policy.IsolatedLight(eye.y,l.transform.position.y,l.range)) continue;
            hiddenExterior.Add(l);
            l.enabled=false;
        }
    }

    void RestoreOutsideLights()
    {
        foreach(var l in hiddenExterior) if(l && !l.enabled) l.enabled=true;
        hiddenExterior.Clear();
        outsideSuspended=false;
    }

    // Disabling an LODGroup alone can draw every LOD. Only sleep groups whose
    // renderers are already disabled by the tile culler, never live shadow casters.
    readonly HashSet<LODGroup> culledLods=new();
    readonly List<LODGroup> tileLods=new();
    void IndexLods(DunGen.Tile tile,Cell cell)
    {
        tile.GetComponentsInChildren(true,tileLods);
        foreach(var g in tileLods)
        {
            if(!g || g.GetComponentInParent<Animator>() || g.GetComponentInParent<GrabbableObject>() ||
               g.GetComponentInParent<EnemyAI>() || g.GetComponentInParent<DunGen.Tile>()!=tile) continue;
            cell.Lods.Add((g,g.GetLODs()));
        }
        tileLods.Clear();
    }
    void SetLods(Cell cell,bool hide)
    {
        foreach(var pair in cell.Lods)
        {
            var g=pair.group;
            if(!g) continue;
            if(!hide)
            {
                if(culledLods.Remove(g)) g.enabled=true;
                continue;
            }
            if(!g.enabled || !g.gameObject.activeInHierarchy) continue;
            bool safe=true;
            foreach(var level in pair.levels)
                foreach(var r in level.renderers)
                    if(r && r.enabled) safe=false;
            if(safe) { culledLods.Add(g); g.enabled=false; }
        }
    }
    void RestoreLods()
    {
        foreach(var g in culledLods) if(g) g.enabled=true;
        culledLods.Clear();
    }
}
