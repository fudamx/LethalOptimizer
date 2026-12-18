using UnityEngine;
using UnityEngine.UI;

namespace LethalOptimizer.V1110;

// Coordinates for the diagrams are in a 320 x 156 terminal viewport.
internal sealed class TerminalInk : MaskableGraphic
{
    internal int diagram;
    internal bool tab, selected;
    float warmth;
    Coroutine tween;
    internal void Highlight(bool hot)
    {
        if(tween!=null) StopCoroutine(tween);
        tween=null;
        if(!isActiveAndEnabled){ warmth=0; return; }
        tween=StartCoroutine(Tint(hot?1:0));
    }
    System.Collections.IEnumerator Tint(float target)
    {
        while(warmth!=target)
        {
            warmth=Mathf.MoveTowards(warmth,target,Time.unscaledDeltaTime*10);
            SetVerticesDirty();
            yield return null;
        }
        tween=null;
    }
    VertexHelper mesh;
    static readonly Color Rust=new Color32(104,41,26,255), Fire=new Color32(255,90,31,255),
        Bone=new Color32(255,218,180,255), Ink=new Color32(33,6,6,255);

    void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color tint)
    {
        int i=mesh.currentVertCount;
        mesh.AddVert(a,tint,Vector2.zero);
        mesh.AddVert(b,tint,Vector2.zero);
        mesh.AddVert(c,tint,Vector2.zero);
        mesh.AddVert(d,tint,Vector2.zero);
        mesh.AddTriangle(i,i+1,i+2);
        mesh.AddTriangle(i,i+2,i+3);
    }
    void Fill(float x,float y,float w,float h,Color tint) =>
        Quad(new(x,y),new(x,y+h),new(x+w,y+h),new(x+w,y),tint);
    void Line(float x,float y,float u,float v,Color tint,float width=1.6f)
    {
        Vector2 a=new(x,y),b=new(u,v),n=new Vector2(y-v,u-x).normalized*(width/2);
        Quad(a-n,a+n,b+n,b-n,tint);
    }
    void Frame(float x,float y,float w,float h,Color tint)
    {
        Fill(x,y,w,2,tint); Fill(x,y+h-2,w,2,tint);
        Fill(x,y,2,h,tint); Fill(x+w-2,y,2,h,tint);
    }
    void Ring(float x,float y,float r,Color tint)
    {
        for(int i=0;i<32;i++)
        {
            float a=i*Mathf.PI/16,b=(i+1)*Mathf.PI/16;
            Line(x+r*Mathf.Cos(a),y+r*Mathf.Sin(a),x+r*Mathf.Cos(b),y+r*Mathf.Sin(b),tint);
        }
    }

    static readonly string[] glyphs={
        "001111100000100000011111110000001000111111100100000",
        "0011100010001010000011000001010001001111100001000",
        "0001000001110000111000101010111111110101011000001",
        "1110111101010111101110000000111011110101011110111",
        "0001000001100101110101111010111101000110010001000",
        "1111111100000110100011000001111111100010000011100"
    };
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        mesh=vh;
        vh.Clear();
        if(tab)
        {
            float w=rectTransform.rect.width/2,h=rectTransform.rect.height/2;
            Quad(new(-w,-h),new(-w+9,h),new(w-9,h),new(w,-h),selected?new Color32(161,45,13,255):Rust);
            if(!selected) Quad(new(-w+2,-h+1),new(-w+10,h-2),new(w-10,h-2),new(w-2,-h+1),Color.Lerp(new Color32(57,12,10,255),new Color32(121,38,12,255),warmth));
            for(int i=0;i<49;i++) if(glyphs[diagram][i]=='1')
                Fill(-w+13+i%7*2,5-i/7*2,2,2,selected?new Color32(245,230,211,255):Fire);
            return;
        }
        for(int i=-144;i<=144;i+=16) Fill(i,-76,.65f,152,Rust*.58f);
        for(int j=-64;j<=64;j+=16) Fill(-158,j,316,.65f,Rust*.58f);
        for(int i=-1;i<=1;i+=2) for(int j=-1;j<=1;j+=2)
        {
            Fill(i*156,j*73,-i*10,2,Fire);
            Fill(i*156,j*73,2,-j*10,Fire);
        }
        switch(diagram)
        {
            case 0: // Pixel sampling
                for(int s=0;s<2;s++)
                {
                    int x=s*152-134;
                    Frame(x,-42,116,84,s==0?Bone:Fire);
                    int step=s==0?12:4;
                    for(int i=0;i<96;i+=step)
                    {
                        int height=step*(1+(int)((48-Mathf.Abs(48-i))/step));
                        Fill(x+10+i,-32,step-1,height,s==0?Bone:Fire);
                    }
                }
                Line(-7,8,2,0,Fire); Line(2,0,-7,-8,Fire);
                break;
            case 1: // Frame delivery
                for(int i=0;i<20;i++)
                {
                    int x=-133+i*14;
                    Fill(x,-44,8,i<10?18+(i*37)%77:52,i<10?Bone:Fire);
                }
                Line(-140,-45,141,-45,Bone);
                for(int x=-140;x<140;x+=9) Fill(x,12,5,1,Fire);
                break;
            case 2: // Portals
                for(int i=0;i<3;i++)
                {
                    int x=i*94-135;
                    Frame(x,-39,81,78,i==2?Rust:Bone);
                    if(i==2) break;
                    Fill(x+79,-13,17,26,Ink);
                    Fill(x+79,-15,17,2,Fire); Fill(x+79,13,17,2,Fire);
                }
                Ring(-107,0,6,Fire);
                Line(-100,0,45,12,Fire); Line(-100,0,45,-12,Fire);
                Fill(45,-14,5,28,Fire);
                for(int i=60;i<115;i+=10) Line(i,-24,i+13,24,Rust);
                break;
            case 3: // Shadow cone
                Quad(new(-94,-45),new(-8,41),new(8,41),new(94,-45),Rust);
                Line(-94,-45,-8,41,Fire); Line(94,-45,8,41,Fire);
                Fill(-15,42,30,7,Bone); Fill(-6,49,12,8,Fire);
                Fill(-130,-47,260,2,Bone); Fill(10,-45,22,32,Ink);
                Frame(10,-45,22,32,Bone); Fill(32,-46,25,4,Ink);
                break;
            case 4: // Ship in orbit
                Ring(-55,-7,47,Bone);
                for(int i=-33;i<=33;i+=11) Line(-79+i*.3f,i-7,-39+i*.3f,i-7,Rust,4);
                Line(-128,-41,18,27,Fire,3);
                Frame(45,4,50,24,Bone); Frame(58,28,24,10,Bone);
                Fill(37,1,67,5,Fire);
                for(int i=0;i<3;i++) Fill(51+i*15,12,7,9,Fire);
                for(int i=0;i<4;i++) Line(49+i*14,-6,39+i*14,-29,Rust,3);
                break;
            case 5: // Jobs
                for(int i=0;i<4;i++)
                {
                    Frame(-134,42-30*i,36,14,Bone);
                    for(int j=0;j<=i;j++) Fill(-84+j*51,43-30*i,42,12,j==i?Fire:Rust);
                }
                break;
            default:
                for(int i=-28;i<=28;i++)
                {
                    float y=4+Mathf.Abs(Mathf.Cos(i*.4f)*Mathf.Sin(i*.14f))*48;
                    Fill(i*5,-y,3,y*2,Mathf.Abs(i)<14?Fire:Bone);
                }
                break;
        }
    }
}
