using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    IndirectLightingController ambientControl;
    ColorAdjustments steelContrast;
    int interiorZone=-1;
    readonly Dictionary<Light,(Color tint,float dim,float air,float angle,float inner,float range,float power,bool volume)> cabinOriginal=new();
    GameObject cabinetBounce;
    Light cabinetSource;

    void UpdateInteriorLight()
    {
        var p=round.localPlayerController;
        int zone=p.isInsideFactory?2:p.isInHangarShipRoom?1:0;
        if(cabinetBounce && cabinetSource && cabinetBounce.activeSelf!=cabinetSource.isActiveAndEnabled)
            cabinetBounce.SetActive(cabinetSource.isActiveAndEnabled);
        if(zone==interiorZone) return;
        interiorZone=zone;
        if(!ambientControl)
        {
            ambientControl=contactProfile.Add<IndirectLightingController>();
            steelContrast=contactProfile.Add<ColorAdjustments>();
        }
        bool ship=zone==1;
        ambientControl.indirectDiffuseLightingMultiplier.Override(ship?.39f:.68f);
        ambientControl.indirectDiffuseLightingMultiplier.overrideState=zone!=0;
        steelContrast.contrast.Override(ship?9:5);
        steelContrast.contrast.overrideState=zone!=0;
        if(activeMist)
        {
            activeMist.globalLightProbeDimmer.Override(ship?.22f:.61f);
            activeMist.globalLightProbeDimmer.overrideState=zone!=0;
            activeMist.meanFreePath.Override(780);
            activeMist.meanFreePath.overrideState=ship;
            activeMist.albedo.Override(new Color(.45f,.48f,.50f));
            activeMist.albedo.overrideState=ship;
        }
    }

    void LightCabin()
    {
        var ship=round.elevatorTransform;
        if(!ship || ship.name!="HangarShip") return;
        foreach(var l in ship.GetComponentsInChildren<Light>(true))
        {
            var parent=l.transform.parent;
            if(!parent || cabinOriginal.ContainsKey(l) || !l.TryGetComponent<HDAdditionalLightData>(out var hd)) continue;
            bool monitor=parent.name=="Cube.001" && l.name=="Point Light" &&
                (ship.InverseTransformPoint(l.transform.position)-new Vector3(9.11f,2.04f,-7.72f)).sqrMagnitude<.5f;
            if(!monitor && (parent.name!="ShipElectricLights" || !l.name.StartsWith("Area Light"))) continue;
            cabinOriginal.Add(l,(l.color,hd.lightDimmer,hd.volumetricDimmer,l.spotAngle,hd.innerSpotPercent,l.range,hd.intensity,hd.affectsVolumetric));
            if(monitor)
            {
                l.color=new Color(.14f,1,.43f);
                hd.lightDimmer*=2.6f;
                l.range=4;
                continue;
            }
            l.color=new Color(.86f,.93f,1);
            if(l.type==LightType.Spot)
            {
                cabinetSource=l;
                l.spotAngle=151;
                hd.innerSpotPercent=64;
                hd.lightDimmer*=.60f;
                hd.volumetricDimmer=.065f;
            }
            else
            {
                hd.affectsVolumetric=true;
                hd.volumetricDimmer=l.name=="Area Light (8)"?6f:.55f;
                hd.SetIntensity(180,LightUnit.Lumen);
                l.range=1.5f;
            }
        }
        if(cabinetBounce) return;
        foreach(var r in ship.GetComponentsInChildren<MeshRenderer>())
        {
            if(r.name!="StorageCloset" || !r.sharedMaterial || r.sharedMaterial.name!="ClosetRedFrame") continue;
            cabinetBounce=new GameObject("LO locker rim");
            var t=cabinetBounce.transform;
            t.SetParent(r.transform,false);
            t.position=r.bounds.center+ship.TransformDirection(new Vector3(-.84f,1.81f,-.89f));
            var l=cabinetBounce.AddComponent<Light>();
            l.type=LightType.Point;
            l.range=3.45f;
            l.color=new Color(1,.035f,.023f);
            l.shadows=LightShadows.None;
            var hd=cabinetBounce.AddComponent<HDAdditionalLightData>();
            hd.SetIntensity(255,LightUnit.Lumen);
            hd.volumetricDimmer=.08f;
            break;
        }
    }

    void ResetInterior()
    {
        cabinetSource=null;
        ambientControl=null;
        steelContrast=null;
        interiorZone=-1;
        if(cabinetBounce) { cabinetBounce.SetActive(false); Destroy(cabinetBounce); }
        foreach(var pair in cabinOriginal)
        {
            var l=pair.Key;
            if(!l || !l.TryGetComponent<HDAdditionalLightData>(out var hd)) continue;
            var old=pair.Value;
            l.color=old.tint;
            hd.lightDimmer=old.dim;
            l.range=old.range;
            hd.affectsVolumetric=old.volume;
            hd.volumetricDimmer=old.air;
            if(l.type==LightType.Point) hd.intensity=old.power;
            if(l.type==LightType.Spot) { l.spotAngle=old.angle; hd.innerSpotPercent=old.inner; }
        }
        cabinOriginal.Clear();
    }
}