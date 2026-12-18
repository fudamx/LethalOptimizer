using System.Collections.Generic;
using BepInEx.Configuration;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> batchMoon,microMoon,distantMoon;
    readonly Dictionary<(int scene,int x,int z,Material mat),List<MeshRenderer>> moonGroups=new();
    readonly Dictionary<MeshRenderer,ShadowCastingMode> moonShadows=new();
    readonly HashSet<MeshRenderer> moonDetails=new(),moonHidden=new();
    int moonBatched;
    bool moonPending;
    Vector3 moonEye;
    float safeMoveSq;

    void InitMoonProps()
    {
        batchMoon=Config.Bind("Exterior","BatchExteriorStaticProps",true,
            "Batch compatible fixed moon structures in 40 m sectors. Disable before landing to opt out.");
        microMoon=Config.Bind("Exterior","CullMicroFoliageShadows",true,
            "Remove shadows only on ground foliage and pebbles smaller than 1.2 m.");
        distantMoon=Config.Bind("Exterior","CullDistantExteriorClutter",true,
            "Hide small decorative details under 2 m beyond 100 m. Does not change camera range.");
    }

    static bool FixedMoonProp(MeshRenderer r)
    {
        if(!r || !r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff ||
           r.shadowCastingMode==ShadowCastingMode.ShadowsOnly || r.transform.position.y<=-90 ||
           !r.gameObject.scene.name.StartsWith("Level",System.StringComparison.Ordinal)) return false;
        var root=r.transform.root;
        if(root.name!="Environment" && root.name!="Map") return false;
        var net=r.GetComponentInParent<NetworkObject>();
        if(net && net.transform!=root && net.name!="Map") return false;
        if(r.GetComponentInParent<Rigidbody>() || r.GetComponentInParent<Animator>() ||
           r.GetComponentInParent<DunGen.Tile>() || r.GetComponentInParent<GrabbableObject>() ||
           r.GetComponentInParent<EnemyAI>() || r.GetComponentInParent<GameNetcodeStuff.PlayerControllerB>()) return false;
        for(var t=r.transform;t && t!=root;t=t.parent)
        {
            var n=t.name.ToLowerInvariant();
            if(n.Contains("door") || n.Contains("ship") || n.Contains("teleport") || n.Contains("moving") ||
               n.Contains("valve") || n.Contains("ladder") || n.Contains("lever") || n.Contains("animated") ||
               n.Contains("collider") || n.Contains("trigger") || n.StartsWith("lt_") ||
               t.GetComponent("Animation") || t.GetComponent<InteractTrigger>()) return false;
        }
        return true;
    }

    void IndexMoonProp(MeshRenderer r)
    {
        if(!master.Value || !exteriorGroup.Value || (!batchMoon.Value && !microMoon.Value && !distantMoon.Value) ||
            !r.enabled || r.transform.position.y<=-90) return;
        var name=r.name.ToLowerInvariant();
        bool detail=Policy.MoonDetail(name);
        if(!detail && (!batchMoon.Value || r.isPartOfStaticBatch || !Policy.MoonStructure(name))) return;
        if(detail && (name.Contains("tree") || name.Contains("rock") || name.Contains("cliff") ||
           name.Contains("terrain") || name.Contains("boulder"))) return;
        if(!FixedMoonProp(r) || !r.sharedMaterial || r.sharedMaterial.name.StartsWith("LT_")) return;
        var b=r.bounds;
        if(detail)
        {
            float size=b.size.sqrMagnitude;
            if(microMoon.Value && Policy.GroundDetail(name) && Policy.MicroShadow(size) &&
               r.shadowCastingMode!=ShadowCastingMode.Off && !moonShadows.ContainsKey(r))
            {
                moonShadows.Add(r,r.shadowCastingMode);
                r.shadowCastingMode=ShadowCastingMode.Off;
            }
            if(distantMoon.Value && size>0 && size<4 && moonDetails.Add(r)) moonPending=true;
            return;
        }
        if(r.GetComponent<Collider>() || r.GetComponent<MonoBehaviour>() || r.HasPropertyBlock() ||
           r.GetComponentInParent<LODGroup>() || !r.TryGetComponent<MeshFilter>(out var f) ||
           !f.sharedMesh || !f.sharedMesh.isReadable || f.sharedMesh.subMeshCount!=1 ||
           r.sharedMaterials.Length!=1 || r.sharedMaterial.renderQueue>2500) return;
        var key=(r.gameObject.scene.handle,Policy.MoonSector(b.center.x),Policy.MoonSector(b.center.z),r.sharedMaterial);
        if(!moonGroups.TryGetValue(key,out var group)) moonGroups[key]=group=new List<MeshRenderer>();
        group.Add(r);
    }

    void FlushMoonGroup()
    {
        if(moonGroups.Count==0) return;
        using var e=moonGroups.GetEnumerator();
        if(!e.MoveNext()) return;
        var pair=e.Current;
        moonGroups.Remove(pair.Key);
        if(!landed || !master.Value || !exteriorGroup.Value || !batchMoon.Value || pair.Value.Count<2) return;
        var items=new List<GameObject>(pair.Value.Count);
        foreach(var r in pair.Value)
        {
            if(!FixedMoonProp(r) || r.isPartOfStaticBatch || r.sharedMaterial!=pair.Key.mat || r.HasPropertyBlock() ||
               r.GetComponent<Collider>() || r.GetComponent<MonoBehaviour>() || !BatchSurface(r,false)) continue;
            items.Add(r.gameObject);
        }
        if(items.Count<2) return;
        try
        {
            StaticBatchingUtility.Combine(items.ToArray(),null);
            foreach(var obj in items) if(obj && obj.GetComponent<MeshRenderer>().isPartOfStaticBatch) moonBatched++;
        }
        catch(System.Exception ex) { Logger.LogWarning("Skipping exterior sector: "+ex.Message); }
    }

    void TickMoonProps()
    {
        if(moonDetails.Count==0) return;
        var p=round ? round.localPlayerController : null;
        if(!landed || !master.Value || !exteriorGroup.Value || !distantMoon.Value || !p || p.isInsideFactory || p.isPlayerDead ||
           !round.activeCamera || round.activeCamera!=p.gameplayCamera || Time.unscaledTime<portalUntil)
        {
            if(moonHidden.Count!=0) ShowMoonDetails();
            return;
        }
        var eye=round.activeCamera.transform.position;
        if(!moonPending && ((eye-moonEye).sqrMagnitude<safeMoveSq || eye==moonEye)) return;
        float margin=float.MaxValue;
        moonPending=false;
        moonEye=eye;
        foreach(var r in moonDetails)
        {
            if(!r) continue;
            var bounds=r.bounds;
            float distanceSq=bounds.SqrDistance(eye);
            margin=Mathf.Min(margin,Policy.MoonMargin(distanceSq));
            if(Policy.RemoteDetail(bounds.size.sqrMagnitude,distanceSq))
            {
                if(!r.forceRenderingOff) { r.forceRenderingOff=true; moonHidden.Add(r); }
            }
            else if(moonHidden.Remove(r)) r.forceRenderingOff=false;
        }
        safeMoveSq=margin*margin;
    }

    void ShowMoonDetails()
    {
        foreach(var r in moonHidden) if(r) r.forceRenderingOff=false;
        moonHidden.Clear();
        moonPending=true;
    }

    void ResetMoonProps()
    {
        ShowMoonDetails();
        foreach(var pair in moonShadows)
            if(pair.Key && pair.Key.shadowCastingMode==ShadowCastingMode.Off) pair.Key.shadowCastingMode=pair.Value;
        moonShadows.Clear();
        moonDetails.Clear();
        moonGroups.Clear();
        moonBatched=0;
    }
}
