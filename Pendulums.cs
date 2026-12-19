using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    readonly List<Pendulum> pendulums=new();
    float nextSwingShadow;
    const float LampGain=.55f;
    readonly Dictionary<HDAdditionalLightData,(float intensity,float fog)> lampLevels=new();
    readonly List<Material> lampSlots=new();
    MaterialPropertyBlock insertBlock;
    static readonly int EmissionId=Shader.PropertyToID("_EmissiveColor");

    // ShipLights animates the material reference. Override only the lit slot,
    // withdrawing the override as soon as the animator selects the dark insert.
    void ToneLamp(Pendulum lamp)
    {
        if(lamp.Entrance) return;
        var r=lamp.Fixture;
        r.GetSharedMaterials(lampSlots);
        if(lamp.Insert && lamp.Slot<lampSlots.Count && lampSlots[lamp.Slot]==lamp.Insert) return;
        ClearInsert(lamp);
        if(r.HasPropertyBlock()) return;
        for(int i=0;i<lampSlots.Count;i++)
        {
            var m=lampSlots[i];
            if(!m || !m.HasProperty(EmissionId) || m.GetColor(EmissionId).maxColorComponent<=0 ||
                !m.name.StartsWith("LEDLight")) continue;
            insertBlock??=new MaterialPropertyBlock();
            insertBlock.Clear();
            lamp.Tint=m.GetColor(EmissionId)*LampGain;
            insertBlock.SetVector(EmissionId,lamp.Tint);
            r.SetPropertyBlock(insertBlock,i);
            lamp.Slot=i;
            lamp.Insert=m;
            break;
        }
    }

    void ClearInsert(Pendulum lamp)
    {
        if(lamp.Slot<0 || !lamp.Fixture) return;
        lamp.Fixture.GetSharedMaterials(lampSlots);
        if(lamp.Slot<lampSlots.Count)
        {
            lamp.Fixture.GetPropertyBlock(insertBlock,lamp.Slot);
            if(insertBlock.GetVector(EmissionId)==lamp.Tint) lamp.Fixture.SetPropertyBlock(null,lamp.Slot);
        }
        lamp.Slot=-1;
        lamp.Insert=null;
    }

    void RestoreLampLevels()
    {
        foreach(var pair in lampLevels)
        {
            var hd=pair.Key;
            if(!hd) continue;
            if(Mathf.Approximately(hd.intensity,pair.Value.intensity*LampGain)) hd.intensity=pair.Value.intensity;
            if(Mathf.Approximately(hd.volumetricDimmer,pair.Value.fog*LampGain)) hd.volumetricDimmer=pair.Value.fog;
        }
        lampLevels.Clear();
        foreach(var lamp in pendulums) ClearInsert(lamp);
        lampSlots.Clear();
    }
    sealed class Pendulum
    {
        public MeshRenderer Fixture;
        public Material Insert;
        public int Slot=-1;
        public Vector4 Tint;
        public Transform Anchor;
        public Vector3 Pivot;
        public Light Spot;
        public HDAdditionalLightData Data;
        public DunGen.Tile Room;
        public float Phase,Boost,LastKick,Deflection;
        public bool Running,Moving,Inherited,Entrance;
        public readonly List<(Transform part,Vector3 original,Quaternion rotation,Vector3 offset)> Parts=new();
        public void Attach(Transform part,Vector3 position)
        {
            Parts.Add((part,part.localPosition,part.localRotation,Anchor.InverseTransformPoint(position)-Pivot));
        }
        public void Reset()
        {
            if(!Moving) return;
            foreach(var item in Parts) if(item.part && item.part.parent==Anchor)
                item.part.SetLocalPositionAndRotation(item.original,item.rotation);
            Moving=false;
        }
        public void Kick()
        {
            // Keep the angle continuous. Only velocity changes on impact.
            float t=Time.time-LastKick;
            Deflection=Deflection*Mathf.Exp(-1.05f*t)*Mathf.Cos(5*t)+Boost*Mathf.Exp(-1.05f*t)*Mathf.Sin(5*t);
            Boost=Mathf.Sin(Time.time*3.1f+Phase+.8f)>=0 ? 10f : -10f;
            LastKick=Time.time;
        }
    }

    void AddLamp(MeshRenderer r)
    {
        foreach(var old in pendulums) if(old.Fixture==r) return;
        var parent=r.transform.parent;
        var tile=r.GetComponentInParent<DunGen.Tile>(true);
        if(tile)
        {
            for(var node=r.transform;node && node!=tile.transform;node=node.parent)
            {
                string n=node.name.ToLowerInvariant();
                if(n.Contains("fan") || n.Contains("wallfixture") || n.Contains("floorlight") ||
                   n.Contains("recess") || node.GetComponent<Rigidbody>()) return;
            }
            // One fixture owns a light, even when its housing has several named parts.
            foreach(var old in pendulums) if(old.Anchor==parent) return;
        }
        var b=r.bounds;
        var lamp=new Pendulum{Fixture=r,Anchor=parent,Room=tile,Phase=b.center.x+b.center.z,
            Entrance=tile && Presets.Entrance(tile.name,tile.Placement.IsOnMainPath,tile.Placement.PathDepth),
            Pivot=parent.InverseTransformPoint(b.center+Vector3.up*b.extents.y)};
        lamp.Attach(r.transform,r.transform.position);
        if(tile && b.size.y<.18f) return;
        foreach(var light in parent.GetComponentsInChildren<Light>(true))
        {
            if(light.type is not (LightType.Point or LightType.Spot)) continue;
            bool child=light.transform.IsChildOf(r.transform);
            if(!child && light.transform.parent!=parent) continue;
            var delta=light.transform.position-b.center;
            if(delta.x*delta.x+delta.z*delta.z>1 || Mathf.Abs(delta.y)>2) continue;
            var pos=light.transform.position;
            if(light.type==LightType.Spot)
            {
                if(Vector3.Dot(light.transform.forward,Vector3.down)<.7f) continue;
                lamp.Spot=light;
                lamp.Data=light.GetComponent<HDAdditionalLightData>();
                // The facility grille is recessed. Higher than 9 cm, the cage shadows its own bulb.
                float inset=tile?.09f:.025f;
                if(!tile || b.extents.y<.8f) pos=b.center-Vector3.up*(b.extents.y-inset);
            }
            if(light.TryGetComponent<HDAdditionalLightData>(out var hd) && !lamp.Entrance && !lampLevels.ContainsKey(hd))
            {
                lampLevels.Add(hd,(hd.intensity,hd.volumetricDimmer));
                if(light.type==LightType.Point) hd.intensity*=LampGain;
                hd.volumetricDimmer*=LampGain;
            }
            // Child lights already inherit the housing's rotation.
            if(!child) lamp.Attach(light.transform,pos);
            else lamp.Inherited=true;
            if(!lamp.Spot && light.type==LightType.Point)
            {
                lamp.Spot=light;
                lamp.Data=hd;
            }
        }
        if(lamp.Parts.Count==1 && !lamp.Inherited) return;
        if(tile)
            foreach(var part in parent.GetComponentsInChildren<MeshRenderer>(true))
                if(part!=r && part.transform.parent==parent && !part.isPartOfStaticBatch &&
                   (part.name.StartsWith("Shade") || part.name.StartsWith("Grille") || part.name.StartsWith("Bulb")))
                    lamp.Attach(part.transform,part.transform.position);
        ToneLamp(lamp);
        pendulums.Add(lamp);
    }

    static void LampExplosion(Vector3 __0)
    {
        if(!current) return;
        foreach(var lamp in current.pendulums)
            if(lamp.Anchor && (lamp.Anchor.TransformPoint(lamp.Pivot)-__0).sqrMagnitude<100) lamp.Kick();
    }

    void SwingLamps()
    {
        if(pendulums.Count==0 || !round || !round.localPlayerController || !visualCamera) return;
        var player=round.localPlayerController;
        var enemies=RoundManager.Instance?.SpawnedEnemies;
        float best=22*22;
        Pendulum nearest=null;
        foreach(var lamp in pendulums)
        {
            if(!lamp.Fixture || !lamp.Anchor || !lamp.Fixture.gameObject.activeInHierarchy)
            { ClearInsert(lamp); lamp.Reset(); continue; }
            var pivot=lamp.Anchor.TransformPoint(lamp.Pivot);
            float d=(pivot-player.transform.position).sqrMagnitude;
            if(d>45*45) { ClearInsert(lamp); lamp.Reset(); continue; }
            ToneLamp(lamp);
            bool running=false;
            foreach(var p in round.allPlayerScripts)
                if(p && p.isPlayerControlled && !p.isPlayerDead && p.isSprinting && Passing(pivot,p.transform.position))
                { running=true; break; }
            if(running && !lamp.Running) lamp.Kick();
            lamp.Running=running;
            if(enemies!=null && Time.time-lamp.LastKick>.68f)
                foreach(var e in enemies)
                    if(e && !e.isEnemyDead && e is CrawlerAI or ForestGiantAI or RadMechAI &&
                       Passing(pivot,e.transform.position) && e.agent && e.agent.enabled && e.agent.velocity.sqrMagnitude>4)
                    { lamp.Kick(); break; }
            float phase=Time.time*3.1f+lamp.Phase;
            float t=Time.time-lamp.LastKick;
            float kick=t>8?0:Mathf.Exp(-1.05f*t)*(lamp.Deflection*Mathf.Cos(5*t)+lamp.Boost*Mathf.Sin(5*t));
            var angle=Mathf.Clamp(2.5f*Mathf.Sin(phase)+kick,-8,8);
            // Imported fixtures can be pitched -90 degrees. Swing about a horizontal world axis.
            var worldTilt=Quaternion.AngleAxis(angle,new Vector3(.65f,0,.76f));
            foreach(var item in lamp.Parts)
                if(item.part && item.part.parent==lamp.Anchor)
                    item.part.SetPositionAndRotation(pivot+worldTilt*lamp.Anchor.TransformVector(item.offset),worldTilt*lamp.Anchor.rotation*item.rotation);
            lamp.Moving=true;
            if(d<best && lamp.Spot && lamp.Spot.isActiveAndEnabled && lamp.Data && lamp.Spot.shadows!=LightShadows.None &&
               (lamp.Room ? lamp.Room.Placement.Bounds.Contains(player.gameplayCamera.transform.position) : player.isInHangarShipRoom))
            { nearest=lamp; best=d; }
        }
        if(nearest!=null && Time.unscaledTime>=nextSwingShadow && nearest.Data.shadowUpdateMode==ShadowUpdateMode.OnDemand)
        {
            RequestMap(nearest.Data);
            nextSwingShadow=Time.unscaledTime+1f/30;
        }
    }

    static bool Passing(Vector3 pivot,Vector3 feet)
    {
        var d=pivot-feet;
        return Presets.LampReach(d.y,d.x*d.x+d.z*d.z);
    }
}
