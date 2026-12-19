using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    enum Finish { Concrete, Paint, Wall, Deck }
    readonly Dictionary<Finish,Texture2D[]> wearMaps=new();

    static void Coat(Finish kind,Color32[][] map,float[] relief,int i,float u,float v,
        float cloud,float dust,float wear,float fine,float grit,float damp,float scuff)
    {
        float grain=.14f*grit+.18f*(fine-.5f)+.23f*(wear-.5f);
        float scratch=Mathf.Clamp01(1-230*Mathf.Abs(Mathf.Repeat(v+u*3+.003f*fine,1)-.5f))
            *Mathf.Clamp01(5*dust-2);
        float patina=Mathf.Clamp01(.45f*cloud+.55f*dust+grain);
        float metal,sheen;
        Color albedo;
        if(kind==Finish.Paint)
        {
            float edge=Mathf.Max(Mathf.Abs(u-.5f),Mathf.Abs(v-.5f));
            float chip=Mathf.Clamp01(19*(patina+.11f*wear+.12f*Mathf.Clamp01(35*edge-16)-.94f)+scratch);
            albedo=Color.Lerp(new Color(.43f,.056f,.062f)*(1.08f-.29f*patina+grain),
                new Color(.49f,.47f,.44f),chip);
            metal=.18f+.71f*chip;
            sheen=.43f+.28f*chip+.13f*wear;
            relief[i]=grain*.32f-.23f*chip-.13f*scratch;
        }
        else if(kind==Finish.Wall)
        {
            float seam=Mathf.Clamp01(1-34*Mathf.Min(v,1-v));
            float run=Mathf.Clamp01(5*dust-2.85f)*Mathf.Clamp01(seam+1-4*v);
            float rust=Mathf.Clamp01(run+3*(patina-.78f)+.2f*seam);
            albedo=Color.Lerp(new Color(.58f,.59f,.61f)*(1+grain-.28f*seam),
                new Color(.39f,.21f,.134f),rust);
            metal=.64f-.38f*rust;
            sheen=.42f+.10f*Mathf.Clamp01(1-patina-rust+scratch);
            relief[i]=.32f*grain-.08f*rust-.13f*scratch;
        }
        else
        {
            float wet=Mathf.Clamp01(.8f*damp+.45f*scuff+.14f*wear);
            albedo=new Color(.40f,.417f,.439f)*(1+grain-.31f*wet);
            metal=.51f+.13f*wear;
            sheen=.44f+.32f*wet;
            relief[i]=grain*(.47f-.26f*wet)-.09f*scratch-.08f*scuff;
        }
        albedo.a=1;
        map[0][i]=albedo;
        map[2][i]=new Color(metal,.88f+.12f*wear,1,sheen);
    }

    void Weather(Material m,Finish finish)
    {
        if(!wearMaps.TryGetValue(finish,out var tex))
            wearMaps[finish]=tex=BuildPaving(finish);
        // Keep the stock galvanised relief and blend our wear through HDRP's detail channels.
        if(finish!=Finish.Deck || !m.GetTexture(maps[0]))
        {
            m.SetTexture(maps[0],tex[0]);
            m.SetColor("_BaseColor",Color.white);
        }
        else m.SetColor("_BaseColor",new Color(.57f,.59f,.61f));
        m.SetTexture(maps[2],tex[2]);
        m.SetFloat("_Metallic",1);
        m.SetFloat("_MetallicRemapMin",0);
        m.SetFloat("_MetallicRemapMax",finish==Finish.Paint?1f:.72f);
        SetGlossRange(m,0,.49f,1);
        m.SetTexture("_DetailMap",tex[1]);
        m.SetTextureScale("_DetailMap",Vector2.one);
        m.SetFloat("_DetailAlbedoScale",.43f);
        m.SetFloat("_DetailNormalScale",.62f);
        m.SetFloat("_DetailSmoothnessScale",0);
        HDMaterial.ValidateMaterial(m);
    }
}