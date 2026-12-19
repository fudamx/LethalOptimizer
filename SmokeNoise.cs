using System;

namespace LethalOptimizer;

internal static class SmokeNoise
{
    internal const int Size=48;
    internal const byte Peak=217;

    static int Wrap(int i,int n)=>(i%n+n)%n;
    static uint Hash(int x,int y,int z,int period)
    {
        unchecked
        {
            uint h=(uint)(Wrap(x,period)*73856093 ^ Wrap(y,period)*19349663 ^ Wrap(z,period)*83492791);
            h=(h^(h>>16))*0x7feb352d;
            h=(h^(h>>15))*0x846ca68b;
            return h^(h>>16);
        }
    }

    static float Fade(float t)=>t*t*t*(t*(t*6-15)+10);
    static float Mix(float a,float b,float t)=>a+t*(b-a);
    static float Gradient(int x,int y,int z,int n,float u,float v,float w)
    {
        uint h=Hash(x,y,z,n)&15;
        float a=h<8?u:v,b=h<4?v:(h==12 || h==14?u:w);
        return ((h&1)==0?a:-a)+((h&2)==0?b:-b);
    }

    static float Perlin(float x,float y,float z,int n)
    {
        x*=n; y*=n; z*=n;
        int i=(int)Math.Floor(x),j=(int)Math.Floor(y),k=(int)Math.Floor(z);
        x-=i; y-=j; z-=k;
        float u=Fade(x),v=Fade(y);
        float Row(int dy,int dz)=>Mix(Gradient(i,j+dy,k+dz,n,x,y-dy,z-dz),
            Gradient(i+1,j+dy,k+dz,n,x-1,y-dy,z-dz),u);
        return Mix(Mix(Row(0,0),Row(1,0),v),Mix(Row(0,1),Row(1,1),v),Fade(z));
    }

    // Distance between the two closest periodic Worley cells yields thin ridges.
    static float Vein(float x,float y,float z)
    {
        const int n=4;
        x*=n; y*=n; z*=n;
        int a=(int)Math.Floor(x),b=(int)Math.Floor(y),c=(int)Math.Floor(z);
        float first=10,second=10;
        for(int i=a-1;i<=a+1;i++)
        for(int j=b-1;j<=b+1;j++)
        for(int k=c-1;k<=c+1;k++)
        {
            uint h=Hash(i,j,k,n);
            float dx=x-i-.1f-(h&255)*(.8f/255);
            float dy=y-j-.1f-((h>>8)&255)*(.8f/255);
            float dz=z-k-.1f-((h>>16)&255)*(.8f/255);
            float d=dx*dx+dy*dy+dz*dz;
            if(d<first) { second=first; first=d; }
            else if(d<second) second=d;
        }
        return Math.Max(0,1-6*(second-first));
    }

    internal static byte Density(float x,float y,float z)
    {
        float a=Perlin(x,y,z,2),b=Perlin(y+.27f,z,x,3);
        float u=x+.19f*b,v=y-.22f*a,w=z+.12f*(a-b);
        float cloud=.74f*a+.49f*Perlin(u,v,w,5)+.19f*Perlin(u,v,w,10);
        float d=Math.Min(1,Math.Max(0,2.1f*cloud+.67f*Vein(u,v,w)-.14f));
        return (byte)(Peak*Fade(d)+.5f);
    }

    internal static byte[] Bake()
    {
        var data=new byte[Size*Size*Size];
        int i=0;
        for(int z=0;z<Size;z++)
        for(int y=0;y<Size;y++)
        for(int x=0;x<Size;x++)
            data[i++]=Density(x/(float)Size,y/(float)Size,z/(float)Size);
        return data;
    }
}
