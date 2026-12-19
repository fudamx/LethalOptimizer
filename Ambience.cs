using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> sway,panels,wetBlood;
    ConfigEntry<FloorStyle> paving;
    readonly Dictionary<MeshRenderer,Material> insulators=new();
    readonly Dictionary<Material,Material> finishes=new();
    readonly Dictionary<FloorStyle,Texture2D[]> floorMaps=new();
    Material polishedPanel;
    float nextFilm;
    Material traumaFilm;
    int filmAttempts;

    Renderer visorMesh;
    Material originalVisor,softVisor;
    int visorSlot;

    void SuppressVisorGlints()
    {
        if(softVisor || !round.localPlayerController || !round.localPlayerController.localVisor) return;
        // A transparent HUD visor can add full-strength specular streaks even
        // over dark geometry. Let its own alpha attenuate only that contribution.
        foreach(var r in round.localPlayerController.localVisor.GetComponentsInChildren<Renderer>(true))
        {
            if(r.name!="ScavengerHelmet") continue;
            var slots=r.sharedMaterials;
            for(int i=0;i<slots.Length;i++)
            {
                var m=slots[i];
                const string preserve="_EnableBlendModePreserveSpecularLighting";
                if(!m || m.name!="HelmetGlassCleaner" || m.shader.name!="HDRP/Lit" ||
                   !m.HasProperty(preserve) || m.GetFloat(preserve)==0 || m.GetFloat("_SurfaceType")!=1) continue;
                visorMesh=r;
                visorSlot=i;
                originalVisor=m;
                softVisor=new Material(m){name="LO visor glass"};
                softVisor.SetFloat(preserve,0);
                HDMaterial.ValidateMaterial(softVisor);
                slots[i]=softVisor;
                r.sharedMaterials=slots;
                return;
            }
        }
    }

    void DiscoverAmbience()
    {
        if(!round || !master.Value) return;
        WeatherShipFurniture(round.elevatorTransform);
        var style=Presets.Floor(graphicsPreset.Value,paving.Value);
        if(allowSsr) SuppressVisorGlints();
        bool mood=graphicsPreset.Value==VisualPreset.Atmospheric;
        if(mood || Visual(detailMap)) LightCabin(mood);
        bool steel=mood || allowSsr && Visual(panels);
        bool swing=Visual(sway);
        if(!steel && !swing && style==FloorStyle.Vanilla) { WetFilms(); return; }
        foreach(var r in FindObjectsOfType<MeshRenderer>(true))
        {
            var t=r.transform;
            if(!t.parent) continue;
            if(swing && !r.isPartOfStaticBatch &&
               ((r.name.StartsWith("HangingLamp") && t.parent.name=="ShipElectricLights") ||
                (Presets.Pendant(t.parent.name) && r.GetComponentInParent<DunGen.Tile>(true)))) AddLamp(r);
            if(mood && t.IsChildOf(round.elevatorTransform))
                foreach(var mat in r.sharedMaterials)
                    if(mat && mat.name is "ClosetRedFrame" or "ClosetRedDoor" && mat.shader.name=="HDRP/Lit" && RememberFinish(mat))
                        Weather(mat,Finish.Paint);
            if(steel && t.parent.name=="HangarShip")
            {
                if(r.name is "WallInsulator" or "WallInsulator2" && !insulators.ContainsKey(r) && r.sharedMaterial && r.sharedMaterial.name=="DefaultHDMaterial")
                {
                    if(!polishedPanel)
                    {
                        polishedPanel=new Material(r.sharedMaterial){name="LO ribbed steel"};
                        SteelFinish(polishedPanel);
                        if(mood) Weather(polishedPanel,Finish.Wall);
                    }
                    insulators[r]=r.sharedMaterial;
                    r.sharedMaterial=polishedPanel;
                }
                if(r.name=="ShipInside") foreach(var m in r.sharedMaterials)
                    if(m && m.name=="HangarShipRoomMetal" && RememberFinish(m)) { SteelFinish(m); if(mood) Weather(m,Finish.Wall); }
                    else if(m && m.name=="HangarShipFloor" && RememberFinish(m)) { if(mood) Weather(m,Finish.Deck); else SetGlossRange(m,.62f,.70f,.75f); }
            }
            if(style==FloorStyle.Vanilla || !landed || !r.GetComponentInParent<DunGen.Tile>()) continue;
            foreach(var m in r.sharedMaterials)
                if(m && m.name is "TileFloor" or "ConcreteFloor2" or "CementFloor1" or "CementFloor1 1" or "InsideMainFactoryFloor 1"
                    && m.shader.name=="HDRP/Lit" && RememberFinish(m)) ApplyFloor(m,style);
        }
        filmAttempts=0;
        nextFilm=0;
        WetFilms();
    }

    bool RememberFinish(Material m)
    {
        if(finishes.ContainsKey(m)) return false;
        finishes[m]=new Material(m){name="LO original finish"};
        return true;
    }

    static void SteelFinish(Material m)
    {
        m.SetFloat("_Metallic",.52f);
        SetGlossRange(m,.32f,.35f,.38f);
        if(m.HasProperty("_MetallicRemapMin")) m.SetFloat("_MetallicRemapMin",.45f);
    }

    static void SetGlossRange(Material m,float low,float value,float high)
    {
        m.SetFloat("_Smoothness",value);
        m.SetFloat("_SmoothnessRemapMin",low);
        m.SetFloat("_SmoothnessRemapMax",high);
    }

    void WetFilms()
    {
        if(traumaFilm || filmAttempts>=3 || !allowSsr || !Visual(wetBlood) || Time.unscaledTime<nextFilm) return;
        // Projectors are pooled. Inspect their shared materials, never each individual drop.
        filmAttempts++;
        nextFilm=Time.unscaledTime+3;
        foreach(var m in Resources.FindObjectsOfTypeAll<Material>())
        {
            if(!m || finishes.ContainsKey(m) || !m.shader || m.shader.name!="HDRP/Decal") continue;
            string n=m.name.Replace(" (Instance)","");
            if(n is not ("LT venous film" or "BloodDecal" or "BloodyScratchDecal")) continue;
            if(n=="LT venous film") traumaFilm=m;
            RememberFinish(m);
            SetGlossRange(m,.62f,.74f,.75f);
            if(m.HasProperty("_AffectSmoothness")) m.SetFloat("_AffectSmoothness",1);
            HDMaterial.ValidateMaterial(m);
        }
    }

    void RestoreAmbience()
    {
        RestoreFurniture();
        ResetInterior();
        if(visorMesh && softVisor)
        {
            var slots=visorMesh.sharedMaterials;
            if(visorSlot<slots.Length && slots[visorSlot]==softVisor)
            {
                slots[visorSlot]=originalVisor;
                visorMesh.sharedMaterials=slots;
            }
        }
        if(softVisor) Destroy(softVisor);
        softVisor=originalVisor=null;
        visorMesh=null;
        foreach(var lamp in pendulums) lamp.Reset();
        RestoreLampLevels();
        pendulums.Clear();
        foreach(var pair in insulators)
            if(pair.Key && pair.Key.sharedMaterial==polishedPanel) pair.Key.sharedMaterial=pair.Value;
        insulators.Clear();
        if(polishedPanel) Destroy(polishedPanel);
        polishedPanel=null;
        foreach(var pair in finishes)
        {
            if(pair.Key) pair.Key.CopyPropertiesFromMaterial(pair.Value);
            Destroy(pair.Value);
        }
        finishes.Clear();
        traumaFilm=null;
    }

    void ApplyFloor(Material m,FloorStyle style)
    {
        if(!floorMaps.TryGetValue(style,out var textures)) floorMaps[style]=textures=BuildPaving(Finish.Concrete);
        for(int i=0;i<3;i++) m.SetTexture(maps[i],textures[i]);
        m.SetColor("_BaseColor",Color.white);
        m.SetFloat("_NormalScale",.65f);
        m.SetFloat("_SmoothnessRemapMin",0);
        m.SetFloat("_SmoothnessRemapMax",1);
        m.SetFloat("_Metallic",0);
        HDMaterial.ValidateMaterial(m);
    }

    static Texture2D[] BuildPaving(Finish finish)
    {
        const int size=512;
        var rng=new System.Random(213);
        var height=new float[size*size];
        var pixels=new[]{new Color32[height.Length],new Color32[height.Length],new Color32[height.Length]};
        // Periodic value noise. Each octave wraps on an integer number of cells.
        var lattice=new float[256*256];
        for(int i=0;i<lattice.Length;i++) lattice[i]=(float)rng.NextDouble();
        float Noise(float u,float v,int period)
        {
            float x=u*period,y=v*period;
            int ix=Mathf.FloorToInt(x),iy=Mathf.FloorToInt(y),mask=period-1;
            x-=ix; y-=iy;
            x=x*x*(3-2*x); y=y*y*(3-2*y);
            int a=ix&mask,b=(ix+1)&mask,c=(iy&mask)*256,d=((iy+1)&mask)*256;
            return Mathf.LerpUnclamped(Mathf.LerpUnclamped(lattice[c+a],lattice[c+b],x),
                Mathf.LerpUnclamped(lattice[d+a],lattice[d+b],x),y);
        }
        for(int i=0;i<height.Length;i++)
        {
            float u=(i%size)/(float)size,v=(i/size)/(float)size;
            float grit=(float)rng.NextDouble()-.5f;
            float cloud=Noise(u,v,4),dust=Noise(u+.19f,v+.36f,16),wear=Noise(u,v,64);
            float coarse=Noise(u+.63f,v,128),fine=Noise(u,v,256);
            float damp=Mathf.Clamp01(1.9f*cloud+.6f*dust+.18f*wear-1.08f);
            float scuff=finish is Finish.Deck or Finish.Concrete?Presets.BootWear(u,v,wear):0;
            if(finish!=Finish.Concrete)
            {
                Coat(finish,pixels,height,i,u,v,cloud,dust,wear,fine,grit,damp,scuff);
                continue;
            }
            damp=Mathf.Clamp01(damp+.39f*scuff);
            float pits=Mathf.Clamp01((fine+.35f*coarse-1.05f)*5);
            float warp=(dust-.5f)*.046f+(wear-.5f)*.012f+(fine-.5f)*.003f;
            float line=Mathf.Abs(Noise(u+warp+.3f,v-warp,8)-.48f);
            float crack=Mathf.Clamp01(1-line*83)*Mathf.Clamp01(3*Noise(u,v+.3f,4)-1.5f);
            height[i]=.15f*wear+.07f*coarse+.09f*fine+.075f*grit-.33f*pits-.42f*crack-.08f*scuff;
            int c=Mathf.Clamp(Mathf.RoundToInt(98+24*(dust-.5f)+19*(wear-.5f)+17*(coarse-.5f)
                +22*grit-24*damp-31*pits-43*crack),32,144);
            pixels[0][i]=new Color32((byte)(c+1),(byte)c,(byte)(c-2),255);
            pixels[2][i]=new Color32(0,(byte)(255-64*pits-88*crack),0,
                (byte)(56+99*damp+18*wear-25*pits-18*crack));
        }
        for(int i=0;i<height.Length;i++)
        {
            int row=i&~511;
            var n=new Vector3(height[row|((i-1)&511)]-height[row|((i+1)&511)],
                height[(i-size)&(height.Length-1)]-height[(i+size)&(height.Length-1)],1).normalized;
            pixels[1][i]=finish==Finish.Concrete
                ? new Color(.5f+.5f*n.x,.5f+.5f*n.y,.5f+.5f*n.z,1)
                : new Color(((Color)pixels[0][i]).g+.08f,.5f+.5f*n.y,.5f,.5f+.5f*n.x);
        }
        var textures=new Texture2D[3];
        for(int j=0;j<3;j++)
        {
            var t=textures[j]=new Texture2D(size,size,TextureFormat.RGBA32,true,j!=0)
                {name="LO "+finish+" "+j,wrapMode=TextureWrapMode.Repeat,anisoLevel=16};
            t.SetPixels32(pixels[j]);
            t.Apply(true,true);
        }
        return textures;
    }
}
