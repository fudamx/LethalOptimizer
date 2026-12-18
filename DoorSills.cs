using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> sealDoorGaps;
    readonly List<(MeshRenderer sill,MeshRenderer leaf)> sillLeaves=new();
    Mesh sillMesh;
    readonly Dictionary<AnimatedObjectTrigger,MeshRenderer> sills=new();

    // A unit box without a physics component. Share both geometry and the leaf's opaque material.
    Mesh SillMesh()
    {
        if(sillMesh) return sillMesh;
        var vertices=new Vector3[8];
        for(int i=0;i<8;i++) vertices[i]=new Vector3(i&1,(i>>1)&1,(i>>2)&1)-Vector3.one*.5f;
        sillMesh=new Mesh{name="LO Shadow Sill",vertices=vertices,
            triangles=new[]{0,2,1,1,2,3,4,5,6,5,7,6,0,4,2,2,4,6,1,3,5,3,7,5,
                            0,1,4,4,1,5,2,6,3,3,6,7}};
        sillMesh.RecalculateNormals();
        sillMesh.RecalculateBounds();
        return sillMesh;
    }

    void AddSill(DoorLock door,MeshRenderer leaf)
    {
        if(leaf.name!="DoorMesh" || !door.TryGetComponent<AnimatedObjectTrigger>(out var trigger) ||
           sills.ContainsKey(trigger) || !leaf.sharedMaterial || leaf.sharedMaterial.renderQueue>2500) return;
        var t=leaf.transform;
        var b=leaf.localBounds;
        var scale=t.lossyScale;
        var size=b.size;
        var center=b.center;
        // The imported leaf is rotated. Find vertical in its own coordinate system.
        var up=t.InverseTransformDirection(Vector3.up);
        int vertical=Mathf.Abs(up.x)>.99f?0:Mathf.Abs(up.y)>.99f?1:2;
        if(Mathf.Abs(up[vertical])<.99f) return;
        for(int i=0;i<3;i++)
        {
            float factor=Mathf.Abs(scale[i]);
            if(factor<.0001f) return;
            if(i==vertical)
            {
                if(size[i]*factor<1.6f || size[i]*factor>4) return;
                center[i]-=Mathf.Sign(up[i]*scale[i])*size[i]*.5f;
                size[i]=.24f/factor;
            }
            else size[i]=Mathf.Max(size[i],.24f/factor);
        }
        var node=new GameObject("LO shadow sill"){layer=leaf.gameObject.layer};
        node.transform.SetParent(t,false);
        node.transform.localPosition=center;
        node.transform.localScale=size;
        node.AddComponent<MeshFilter>().sharedMesh=SillMesh();
        var r=node.AddComponent<MeshRenderer>();
        r.sharedMaterial=leaf.sharedMaterial;
        r.renderingLayerMask=leaf.renderingLayerMask;
        r.shadowCastingMode=ShadowCastingMode.ShadowsOnly;
        r.receiveShadows=false;
        r.lightProbeUsage=LightProbeUsage.Off;
        r.reflectionProbeUsage=ReflectionProbeUsage.Off;
        r.enabled=Presets.SealDoor(sealDoorGaps.Value,trigger.boolValue);
        sills.Add(trigger,r);
        sillLeaves.Add((r,leaf));
    }

    void SyncSills()
    {
        foreach(var pair in sills)
        {
            if(!pair.Value) continue;
            bool show=pair.Key && Presets.SealDoor(sealDoorGaps.Value,pair.Key.boolValue);
            if(pair.Value.enabled==show) continue;
            pair.Value.enabled=show;
            if(pair.Key) DoorMoved(pair.Key);
        }
    }

    // A shadow-only mesh cannot block the unshadowed fraction of an HDRP light.
    // Test the segment in leaf-local space so rotated doors work as well.
    void UpdateDoorDensity(WallMap map,Vector3 eye,Vector3 lamp)
    {
        if(sealDoorGaps.Value)
        {
            foreach(var (sill,leaf) in sillLeaves)
            {
                if(!sill || !sill.enabled || !leaf || !leaf.enabled || !leaf.gameObject.activeInHierarchy) continue;
                var t=leaf.transform;
                Vector3 a=t.InverseTransformPoint(eye), b=t.InverseTransformPoint(lamp);
                var box=leaf.localBounds;
                if(!box.IntersectRay(new Ray(a,b-a),out float distance) ||
                   !Presets.BlocksSegment(distance,(b-a).sqrMagnitude)) continue;
                if(map.Data.shadowDimmer<1f)
                {
                    map.SavedDimmer??=map.Data.shadowDimmer;
                    map.Data.shadowDimmer=1f;
                }
                return;
            }
        }
        RestoreDoorDensity(map);
    }

    static void RestoreDoorDensity(WallMap map)
    {
        if(map.SavedDimmer.HasValue && map.Data && map.Data.shadowDimmer==1f)
            map.Data.shadowDimmer=map.SavedDimmer.Value;
        map.SavedDimmer=null;
    }

    void ClearSills()
    {
        foreach(var r in sills.Values)
            if(r) { r.enabled=false; Destroy(r.gameObject); }
        sills.Clear();
        sillLeaves.Clear();
        if(sillMesh) Destroy(sillMesh);
        sillMesh=null;
    }
}
