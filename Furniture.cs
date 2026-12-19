using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    readonly Dictionary<MeshRenderer,Material> stockFurniture=new();
    readonly Dictionary<(Material,string),Material> furnitureCoats=new();
    Texture2D furniturePattern;
    readonly Dictionary<(string,float,float),Texture2D> finishMasks=new();

    void WeatherShipFurniture(Transform ship)
    {
        if(!ship || ship.name!="HangarShip" || !Visual(detailMap)) return;
        foreach(var r in ship.GetComponentsInChildren<MeshRenderer>(true))
        {
            if(!r || r.isPartOfStaticBatch || r.HasPropertyBlock() || stockFurniture.ContainsKey(r)) continue;
            var m=r.sharedMaterial;
            if(!m || !m.shader || m.shader.name!="HDRP/Lit" || m.renderQueue>2500 || m.GetTexture(maps[2])) continue;
            var tex=m.GetTexture(BaseMapId);
            if(tex is RenderTexture || m.GetTexture("_EmissiveColorMap") || m.GetColor(EmissionId).maxColorComponent>0) continue;
            var kind=Presets.Furniture(r.transform.parent?.name,r.name,m.name,tex?tex.name:null);
            if(kind==null || kind=="Tools" && m!=cabinPaint) continue;
            if(!furnitureCoats.TryGetValue((m,kind),out var coat))
            {
                string patternKey=kind is "Panel" or "Frame" or "Housing"?kind:"Desk";
                if(!furniturePattern) furniturePattern=LoadSurface("brushed",8);
                coat=new Material(m){name="LO worn "+kind};
                coat.SetTexture(GrainMap,furniturePattern);
                coat.SetTextureOffset(GrainMap,Vector2.zero);
                coat.SetTextureScale(GrainMap,kind=="Tools"?new Vector2(8,1):Vector2.one);
                coat.SetFloat("_DetailAlbedoScale",.13f);
                coat.SetFloat("_DetailNormalScale",.18f);
                coat.SetFloat("_DetailSmoothnessScale",.12f);
                bool desk=kind=="Desk";
                coat.SetFloat("_Smoothness",desk?.58f:.22f);
                if(patternKey!="Desk")
                {
                    float metal=m.GetFloat("_Metallic"),smooth=m.GetFloat("_Smoothness");
                    var key=(kind,metal,smooth);
                    if(!finishMasks.TryGetValue(key,out var mask))
                        finishMasks[key]=mask=FurnitureMask(kind,metal,smooth);
                    coat.SetTexture(maps[2],mask);
                    coat.SetFloat("_MetallicRemapMin",0);
                    coat.SetFloat("_MetallicRemapMax",1);
                    coat.SetFloat("_SmoothnessRemapMin",0);
                    coat.SetFloat("_SmoothnessRemapMax",1);
                }
                else
                {
                    var c=m.GetColor("_BaseColor");
                    float shade=desk?.76f:.84f;
                    coat.SetColor("_BaseColor",new Color(c.r*shade,c.g*shade,c.b*shade,c.a));
                    coat.SetFloat("_Metallic",desk?.45f:.29f);
                }
                HDMaterial.ValidateMaterial(coat);
                furnitureCoats.Add((m,kind),coat);
            }
            // Only the first slot is casing. Radar, glass and labels retain their references.
            stockFurniture.Add(r,m);
            r.sharedMaterial=coat;
        }
    }

    // Black B disables the detail layer on the terminal's screen backing,
    // bed linen and painted control labels. Preserve their original finish.
    static Texture2D FurnitureMask(string kind,float metal,float smooth)
    {
        const int size=256;
        var pixels=new Color32[size*size];
        Color32 stock=new Color(metal,1,0,smooth), steel=new Color(.29f,1,1,.22f);
        for(int y=0;y<size;y++)
        for(int x=0;x<size;x++)
            pixels[(size-1-y)*size+x]=Presets.MetalPixel(kind,x*384/size,y*384/size)?steel:stock;
        var mask=new Texture2D(size,size,TextureFormat.RGBA32,true,true){name="LO finish "+kind};
        mask.SetPixels32(pixels);
        mask.Apply(true,true);
        return mask;
    }

    static Texture2D LoadSurface(string asset,int aniso)
    {
        using var stream=typeof(Plugin).Assembly.GetManifestResourceStream("LO."+asset+".png");
        using var reader=new System.IO.BinaryReader(stream);
        var map=new Texture2D(2,2,TextureFormat.RGBA32,true,true)
            {name="LO "+asset,anisoLevel=aniso,wrapMode=TextureWrapMode.Repeat};
        ImageConversion.LoadImage(map,reader.ReadBytes((int)stream.Length),true);
        return map;
    }

    void RestoreFurniture()
    {
        foreach(var pair in stockFurniture)
            if(pair.Key && pair.Value && furnitureCoats.ContainsValue(pair.Key.sharedMaterial))
                pair.Key.sharedMaterial=pair.Value;
        stockFurniture.Clear();
        foreach(var coat in furnitureCoats.Values) if(coat) Destroy(coat);
        furnitureCoats.Clear();
    }
}
