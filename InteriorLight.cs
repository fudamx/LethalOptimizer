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
        SyncLockerLamp();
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

    void LightCabin(bool mood)
    {
        var ship=round.elevatorTransform;
        if(!ship || ship.name!="HangarShip") return;
        foreach(var l in ship.GetComponentsInChildren<Light>(true))
        {
            var parent=l.transform.parent;
            if(!parent || cabinOriginal.ContainsKey(l) || !l.TryGetComponent<HDAdditionalLightData>(out var hd)) continue;
            bool monitor=l.type==LightType.Point && Presets.MonitorSpill(parent.parent?.name,parent.name,l.name);
            if(!monitor && (!mood || parent.name!="ShipElectricLights" || !l.name.StartsWith("Area Light"))) continue;
            cabinOriginal.Add(l,(l.color,hd.lightDimmer,hd.volumetricDimmer,l.spotAngle,hd.innerSpotPercent,l.range,hd.intensity,hd.affectsVolumetric));
            if(monitor)
            {
                l.color=new Color(.83f,.92f,1f);
                // In 2.15.3 only the radar was boosted to 2.6x in Atmospheric.
                hd.lightDimmer*=mood && parent.name=="Cube.001" ? .65f : .25f;
                hd.volumetricDimmer*=.25f;
                if(parent.name=="Cube.001") l.range=Mathf.Min(l.range,4);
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
        if(cabinetBounce || !cabinetSource) return;
        // The alarm is on the bulkhead. StorageCloset can be moved or put in storage.
        var fixture=ship.Find("ShipModels2b/Light (2)");
        if(!fixture || !fixture.TryGetComponent<MeshRenderer>(out var housing)) return;
        var alarm=fixture.Find("RedLight");
        if(!alarm || !alarm.TryGetComponent<Light>(out var signal)) return;
        var slots=housing.sharedMaterials;
        if(slots.Length!=2 || !slots[1] || !slots[1].HasProperty(EmissionId)) return;
        alarmSignal=signal;
        lockerLens=housing;
        cabinetBounce=new GameObject("LO locker rim");
        var t=cabinetBounce.transform;
        t.SetParent(fixture,false);
        // Local -X faces the aisle, -Z points down. Sit just outside the lens.
        t.localPosition=new Vector3(-.115f,.15f,-.05f);
        t.localRotation=Quaternion.LookRotation(new Vector3(-.85f,-.18f,-1f),Vector3.right);
        var spot=cabinetBounce.AddComponent<Light>();
        spot.type=LightType.Spot;
        spot.spotAngle=157;
        spot.range=3.9f;
        spot.color=new Color(1,.08f,.055f);
        spot.shadows=LightShadows.None;
        var data=cabinetBounce.AddComponent<HDAdditionalLightData>();
        data.innerSpotPercent=30;
        data.shapeRadius=.17f;
        data.SetIntensity(105,LightUnit.Lumen);
        data.volumetricDimmer=.08f;
        cabinetBounce.SetActive(false);
        SyncLockerLamp();
    }

    MeshRenderer lockerLens;
    Light alarmSignal;
    MaterialPropertyBlock lensBlock;
    static readonly Color LensTint=new(1.48f,.039f,.014f,1);
    bool ownsLens;

    void SyncLockerLamp()
    {
        if(!cabinetBounce) return;
        bool lit=cabinetSource && cabinetSource.isActiveAndEnabled && lockerLens &&
            lockerLens.enabled && lockerLens.gameObject.activeInHierarchy && alarmSignal && !alarmSignal.isActiveAndEnabled;
        if(cabinetBounce.activeSelf==lit) return;
        cabinetBounce.SetActive(lit);
        if(!lit) { ReleaseLens(); return; }
        // The game swaps alarm materials. Never write into the shared ShinySteel.
        if(lockerLens.HasPropertyBlock()) return;
        lensBlock??=new MaterialPropertyBlock();
        lensBlock.Clear();
        lensBlock.SetColor(EmissionId,LensTint);
        lockerLens.SetPropertyBlock(lensBlock,1);
        ownsLens=true;
    }

    void ReleaseLens()
    {
        if(ownsLens && lockerLens)
        {
            lockerLens.GetPropertyBlock(lensBlock,1);
            if(lensBlock.GetColor(EmissionId)==LensTint) lockerLens.SetPropertyBlock(null,1);
        }
        ownsLens=false;
    }

    void ResetInterior()
    {
        ReleaseLens();
        lockerLens=null;
        alarmSignal=null;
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
