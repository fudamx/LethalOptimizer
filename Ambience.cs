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

    void DiscoverAmbience()
    {
        if(!round || !master.Value) return;
        var style=Presets.Floor(graphicsPreset.Value,paving.Value);
        bool steel=allowSsr && Visual(panels);
        bool swing=Visual(sway);
        if(!steel && !swing && style==FloorStyle.Vanilla) { WetFilms(); return; }
        foreach(var r in FindObjectsOfType<MeshRenderer>(true))
        {
            var t=r.transform;
            if(!t.parent) continue;
            if(swing && !r.isPartOfStaticBatch &&
               ((r.name.StartsWith("HangingLamp") && t.parent.name=="ShipElectricLights") ||
                (r.name=="Mesh" && t.parent.name=="HangingLight"))) AddLamp(r);
            if(steel && t.parent.name=="HangarShip")
            {
                if(r.name is "WallInsulator" or "WallInsulator2" && !insulators.ContainsKey(r) && r.sharedMaterial && r.sharedMaterial.name=="DefaultHDMaterial")
                {
                    if(!polishedPanel)
                    {
                        polishedPanel=new Material(r.sharedMaterial){name="LO ribbed steel"};
                        SteelFinish(polishedPanel);
                    }
                    insulators[r]=r.sharedMaterial;
                    r.sharedMaterial=polishedPanel;
                }
                if(r.name=="ShipInside") foreach(var m in r.sharedMaterials)
                    if(m && m.name=="HangarShipRoomMetal" && RememberFinish(m)) SteelFinish(m);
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
        m.SetFloat("_Smoothness",.68f);
        m.SetFloat("_SmoothnessRemapMin",.62f);
        m.SetFloat("_SmoothnessRemapMax",.72f);
        if(m.HasProperty("_MetallicRemapMin")) m.SetFloat("_MetallicRemapMin",.45f);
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
            m.SetFloat("_Smoothness",.9f);
            m.SetFloat("_SmoothnessRemapMin",.85f);
            m.SetFloat("_SmoothnessRemapMax",.92f);
            if(m.HasProperty("_AffectSmoothness")) m.SetFloat("_AffectSmoothness",1);
            HDMaterial.ValidateMaterial(m);
        }
    }

    void RestoreAmbience()
    {
        foreach(var lamp in pendulums) lamp.Reset();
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
        if(!floorMaps.TryGetValue(style,out var textures)) floorMaps[style]=textures=BuildPaving(style);
        for(int i=0;i<3;i++) m.SetTexture(maps[i],textures[i]);
        m.SetColor("_BaseColor",Color.white);
        m.SetFloat("_NormalScale",.65f);
        m.SetFloat("_SmoothnessRemapMin",0);
        m.SetFloat("_SmoothnessRemapMax",1);
        m.SetFloat("_Metallic",style==FloorStyle.MetalPlate?.75f:0);
        HDMaterial.ValidateMaterial(m);
    }

    static Texture2D[] BuildPaving(FloorStyle style)
    {
        const int size=512;
        var rng=new System.Random(213);
        var height=new float[size*size];
        var pixels=new[]{new Color32[height.Length],new Color32[height.Length],new Color32[height.Length]};
        bool plate=style==FloorStyle.MetalPlate,tile=style==FloorStyle.FacilityTile;
        int cell=plate?256:tile?64:512;
        for(int i=0;i<height.Length;i++)
        {
            int x=i%size,y=i/size,u=x%cell,v=y%cell;
            int edge=Mathf.Min(Mathf.Min(u,cell-1-u),Mathf.Min(v,cell-1-v));
            bool ridge=plate && ((x+y)%32<4 && (x-y+512)%32<17 || (x-y+512)%32<4 && (x+y)%32>=17);
            float noise=(float)rng.NextDouble()-.5f;
            float relief=edge==0?-.32f:edge==1?-.10f:ridge?.22f:0;
            height[i]=relief+noise*(tile?.025f:plate?.06f:.13f);
            byte c=(byte)((tile?141:plate?118:124)+noise*(tile?9:plate?15:35)+relief*105);
            pixels[0][i]=new Color32(c,c,(byte)(c+(plate?6:-4)),255);
            pixels[2][i]=new Color32((byte)(plate?190:0),(byte)(edge==0?175:255),0,(byte)((plate?165:tile?135:78)+noise*24));
        }
        for(int i=0;i<height.Length;i++)
        {
            int row=i&~511;
            var n=new Vector3(height[row|((i-1)&511)]-height[row|((i+1)&511)],
                height[(i-size)&(height.Length-1)]-height[(i+size)&(height.Length-1)],1).normalized;
            pixels[1][i]=new Color(.5f+.5f*n.x,.5f+.5f*n.y,.5f+.5f*n.z,1);
        }
        var textures=new Texture2D[3];
        for(int j=0;j<3;j++)
        {
            var t=textures[j]=new Texture2D(size,size,TextureFormat.RGBA32,true,j!=0)
                {name="LO "+style+" "+j,wrapMode=TextureWrapMode.Repeat,anisoLevel=16};
            t.SetPixels32(pixels[j]);
            t.Apply(true,true);
        }
        return textures;
    }
}
