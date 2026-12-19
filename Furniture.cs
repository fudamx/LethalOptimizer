using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    readonly Dictionary<MeshRenderer,Material> stockFurniture=new();
    readonly Dictionary<(Material,string),Material> furnitureCoats=new();
    readonly Dictionary<string,Texture2D> furniturePatterns=new();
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
                if(!furniturePatterns.TryGetValue(patternKey,out var pattern))
                    furniturePatterns[patternKey]=pattern=FurnitureDetail(patternKey);
                coat=new Material(m){name="LO worn "+kind};
                coat.SetTexture(GrainMap,pattern);
                coat.SetTextureOffset(GrainMap,Vector2.zero);
                coat.SetTextureScale(GrainMap,kind=="Tools"?new Vector2(8,1):Vector2.one);
                coat.SetFloat("_DetailAlbedoScale",1);
                coat.SetFloat("_DetailNormalScale",.58f);
                coat.SetFloat("_DetailSmoothnessScale",.24f);
                coat.SetFloat("_Smoothness",.45f);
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
                    coat.SetColor("_BaseColor",new Color(c.r*.84f,c.g*.85f,c.b*.81f,c.a));
                    coat.SetFloat("_Metallic",.46f);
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
        Color32 stock=new Color(metal,1,0,smooth), steel=new Color(.46f,1,1,.45f);
        for(int y=0;y<size;y++)
        for(int x=0;x<size;x++)
            pixels[(size-1-y)*size+x]=Presets.MetalPixel(kind,x*384/size,y*384/size)?steel:stock;
        var mask=new Texture2D(size,size,TextureFormat.RGBA32,true,true){name="LO finish "+kind};
        mask.SetPixels32(pixels);
        mask.Apply(true,true);
        return mask;
    }

    static Texture2D FurnitureDetail(string kind)
    {
        const int size=512;
        var pixels=new Color32[size*size];
        var random=new System.Random(2153);
        float[] noise=new float[64*64];
        for(int i=0;i<noise.Length;i++) noise[i]=(float)random.NextDouble();
        float Sample(int x,int y,int step)
        {
            int k=x/step+64*(y/step);
            float a=(x%step)/(float)step,b=(y%step)/(float)step;
            return Mathf.Lerp(Mathf.Lerp(noise[k],noise[k+1],a),Mathf.Lerp(noise[k+64],noise[k+65],a),b);
        }
        for(int y=0;y<size;y++)
        for(int x=0;x<size;x++)
        {
            int i=(511-y)*size+x;
            if(!Presets.MetalPixel(kind,x*384/512,y*384/512))
            {
                pixels[i]=new Color32(128,128,128,128);
                continue;
            }
            float grit=(float)random.NextDouble()-.5f;
            float cloud=Sample(x,y,32),patch=Sample(x,y,9);
            float edge=Mathf.Max(0,1-Mathf.Min(Mathf.Min(x,511-x),Mathf.Min(y,511-y))/19f);
            float dirt=Mathf.Clamp01((cloud+.50f*patch+.32f*grit-.71f)*1.7f+.46f*edge);
            float scratch=((y*3+x+17*(x/111))%169<3 || (x*5-y+512)%353<4) && patch>.57f?1:0;
            float grey=kind=="Desk"?.51f:.459f;
            pixels[i]=new Color(grey-.115f*dirt+.10f*grit+.14f*scratch,
                .5f+.19f*grit-.14f*scratch,.52f-.11f*dirt+.065f*scratch,
                .5f+.16f*(patch-.5f)+.12f*grit+.18f*scratch);
        }
        var map=new Texture2D(size,size,TextureFormat.RGBA32,true,true)
            {name="LO wear "+kind,anisoLevel=8,wrapMode=TextureWrapMode.Repeat};
        map.SetPixels32(pixels);
        map.Apply(true,true);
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