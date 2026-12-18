using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    readonly List<Pendulum> pendulums=new();
    float nextSwingShadow;
    sealed class Pendulum
    {
        public MeshRenderer Fixture;
        public Transform Anchor;
        public Vector3 Pivot;
        public Light Spot;
        public HDAdditionalLightData Data;
        public DunGen.Tile Room;
        public float Phase,Boost,LastKick,Deflection;
        public bool Running,Moving;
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
            Boost=Mathf.Cos(Time.time*3.1f+Phase)>=0 ? 9f : -9f;
            LastKick=Time.time;
        }
    }

    void AddLamp(MeshRenderer r)
    {
        foreach(var old in pendulums) if(old.Fixture==r) return;
        var parent=r.transform.parent;
        var tile=r.GetComponentInParent<DunGen.Tile>();
        if(tile && (tile.name.Contains("StartRoom") || tile.name.Contains("IndustrialFan"))) return;
        var b=r.bounds;
        var lamp=new Pendulum{Fixture=r,Anchor=parent,Room=tile,Phase=b.center.x+b.center.z,
            Pivot=parent.InverseTransformPoint(b.center+Vector3.up*b.extents.y)};
        lamp.Attach(r.transform,r.transform.position);
        foreach(var light in parent.GetComponentsInChildren<Light>(true))
        {
            if(light.transform.parent!=parent || light.type is not (LightType.Point or LightType.Spot)) continue;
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
                pos=b.center-Vector3.up*(b.extents.y-inset);
            }
            lamp.Attach(light.transform,pos);
        }
        if(lamp.Parts.Count>1) pendulums.Add(lamp);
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
            { lamp.Reset(); continue; }
            var pivot=lamp.Anchor.TransformPoint(lamp.Pivot);
            float d=(pivot-player.transform.position).sqrMagnitude;
            if(d>32*32) { lamp.Reset(); continue; }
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
            var angle=Mathf.Clamp(2.5f*Mathf.Sin(phase)+kick,-9,9);
            var tilt=Quaternion.AngleAxis(angle,new Vector3(.65f,0,.76f));
            var worldTilt=lamp.Anchor.rotation*tilt*Quaternion.Inverse(lamp.Anchor.rotation);
            foreach(var item in lamp.Parts)
                if(item.part && item.part.parent==lamp.Anchor)
                    item.part.SetPositionAndRotation(pivot+worldTilt*lamp.Anchor.TransformVector(item.offset),lamp.Anchor.rotation*tilt*item.rotation);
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
        return d.y>0 && d.y<6 && d.x*d.x+d.z*d.z<=3.5f*3.5f;
    }
}
