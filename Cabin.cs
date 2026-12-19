using System.Collections.Generic;
using UnityEngine;
using BepInEx.Configuration;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> cabinDetails;
    readonly List<GameObject> cabinParts=new();
    Material cabinPaint;
    Texture2D cabinPalette;

    void ClearCabin()
    {
        foreach(var part in cabinParts)
        {
            if(!part) continue;
            part.SetActive(false);
            Destroy(part.GetComponent<MeshFilter>().sharedMesh);
            Destroy(part);
        }
        cabinParts.Clear();
        if(cabinPaint) Destroy(cabinPaint);
        if(cabinPalette) Destroy(cabinPalette);
    }

    void DecorateCabin(Transform ship)
    {
        if(!cabinDetails.Value || ship.name!="HangarShip") return;
        MeshRenderer hull=null,cabinet=null;
        foreach(var r in ship.GetComponentsInChildren<MeshRenderer>(true))
        {
            if(r.name=="ShipInside" && r.sharedMaterial && r.sharedMaterial.name=="HangarShipHull") hull=r;
            if(r.name=="FileCabinet" && r.sharedMaterial && r.sharedMaterial.name=="BunkbedsTex") cabinet=r;
        }
        if(!hull || (hull.localBounds.size-new Vector3(18.84f,7.82f,8.64f)).sqrMagnitude>.02f) return;
        var shader=hull.sharedMaterial.shader;
        if(!shader || shader.name!="HDRP/Lit") return;
        cabinPaint=new Material(shader){name="LO Service enamel"};
        cabinPalette=new Texture2D(8,1,TextureFormat.RGBA32,false){filterMode=FilterMode.Point};
        cabinPalette.SetPixels32(new Color32[]{
            new(30,27,25,255),new(72,73,68,255),new(143,140,121,255),new(206,189,145,255),
            new(178,61,24,255),new(211,153,43,255),new(93,39,26,255),new(62,78,71,255)});
        cabinPalette.Apply(false,true);
        cabinPaint.SetTexture("_BaseColorMap",cabinPalette);
        cabinPaint.SetColor("_BaseColor",new Color(.72f,.70f,.68f,1));
        cabinPaint.SetFloat("_Metallic",.23f);
        cabinPaint.SetFloat("_Smoothness",.34f);
        var board=new CabinMesh();
        board.Panel();
        AddCabinPart(board,ship,new Vector3(9.73f,2.38f,-5.51f),Quaternion.Euler(0,90,0),hull.gameObject.layer);
        if(cabinet && (cabinet.localBounds.size-new Vector3(1.34f,.86f,1.78f)).sqrMagnitude<.01f)
        {
            var tools=new CabinMesh();
            tools.Tools();
            var box=cabinet.localBounds;
            AddCabinPart(tools,cabinet.transform,new Vector3(box.center.x,box.center.y,box.max.z),Quaternion.Euler(90,0,0),cabinet.gameObject.layer);
        }
    }

    void AddCabinPart(CabinMesh data,Transform parent,Vector3 position,Quaternion rotation,int layer)
    {
        var go=new GameObject("LO Service fittings",typeof(MeshFilter),typeof(MeshRenderer)){layer=layer};
        go.transform.SetParent(parent,false);
        go.transform.localPosition=position;
        go.transform.localRotation=rotation;
        go.GetComponent<MeshFilter>().sharedMesh=data.Build();
        go.GetComponent<MeshRenderer>().sharedMaterial=cabinPaint;
        cabinParts.Add(go);
        refreshTextures=true;
    }

    // One opaque mesh per support. No behaviours, physics, lights or network objects.
    sealed class CabinMesh
    {
        readonly List<Vector3> pos=new();
        readonly List<int> indices=new();
        readonly List<Vector2> uv=new();
        void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,int paint)
        {
            int k=pos.Count;
            pos.Add(a);pos.Add(b);pos.Add(c);pos.Add(d);
            // Stay inside one point-sampled palette cell while giving detail maps face UVs.
            uv.Add(new Vector2((paint+.04f)/8,.04f));
            uv.Add(new Vector2((paint+.96f)/8,.04f));
            uv.Add(new Vector2((paint+.96f)/8,.96f));
            uv.Add(new Vector2((paint+.04f)/8,.96f));
            indices.Add(k);indices.Add(k+1);indices.Add(k+2);
            indices.Add(k);indices.Add(k+2);indices.Add(k+3);
        }
        void Box(float x,float y,float z,float w,float h,float depth,int paint,float angle=0)
        {
            var p=new Vector3(x,y,z);
            var rot=Quaternion.Euler(0,angle,0);
            var a=rot*Vector3.right*(w*.5f);
            var b=Vector3.up*(h*.5f);
            var c=rot*Vector3.forward*(depth*.5f);
            void Side(Vector3 v,Vector3 u,Vector3 n)
            {
                var m=p+n;
                Face(m-v-u,m+v-u,m+v+u,m-v+u,paint);
            }
            Side(a,b,c);Side(-a,b,-c);Side(b,c,a);Side(-b,c,-a);Side(c,a,b);Side(-c,a,-b);
        }
        void Cap(Vector3 a,Vector3 b,Vector3 c,int paint)
        {
            int k=pos.Count;
            pos.Add(a);pos.Add(b);pos.Add(c);
            for(int i=0;i<3;i++) uv.Add(new Vector2((paint+.5f)/8,.5f));
            indices.Add(k);indices.Add(k+1);indices.Add(k+2);
        }
        void Rod(Vector3 a,Vector3 b,float radius,int paint,int sides=10)
        {
            var axis=(b-a).normalized;
            var u=Vector3.Cross(axis,Mathf.Abs(axis.y)>.9f?Vector3.right:Vector3.up).normalized*radius;
            var v=Vector3.Cross(axis,u);
            Vector3 Ring(int i) => u*Mathf.Cos(i*2*Mathf.PI/sides)+v*Mathf.Sin(i*2*Mathf.PI/sides);
            for(int i=0;i<sides;i++)
            {
                var x=Ring(i);var y=Ring(i+1);
                Face(a+x,a+y,b+y,b+x,paint);
                Cap(a,a+y,a+x,paint);
                Cap(b,b+x,b+y,paint);
            }
        }
        internal void Panel()
        {
            // Conduits, isolator housing, louvers, breakers and brass fasteners.
            for(int i=0;i<3;i++)
            {
                float x=-.22f+i*.095f;
                Rod(new(x,-.97f,-.044f),new(x,1.33f,-.044f),.032f,i==1?6:1);
                foreach(float y in new[]{-.72f,.62f,1.12f}) Box(x,y,-.048f,.094f,.052f,.102f,2);
            }
            foreach(float y in new[]{-.97f,1.33f})
            {
                Box(-.125f,y,-.021f,.43f,.16f,.19f,1);
                Box(-.125f,y,-.124f,.39f,.125f,.022f,7);
                foreach(float x in new[]{-.285f,.035f})
                    Rod(new(x,y,-.135f),new(x,y,-.15f),.015f,2,6);
            }
            Box(0,0,-.076f,.82f,.86f,.16f,0);
            Box(0,0,-.115f,.78f,.81f,.15f,7);
            Box(0,.034f,-.197f,.705f,.65f,.022f,1);
            Box(0,.04f,-.213f,.66f,.61f,.014f,2);
            for(int i=0;i<6;i++) Box(-.15f,.2f-.049f*i,-.229f,.25f,.024f,.025f,0);
            Box(.167f,.099f,-.229f,.22f,.313f,.026f,0);
            for(int i=0;i<3;i++)
            {
                Box(.105f+.062f*i,.094f,-.255f,.047f,.23f,.035f,1);
                Box(.105f+.062f*i,i==2?.04f:.15f,-.28f,.044f,.069f,.052f,i==2?4:3);
            }
            Box(0,-.17f,-.226f,.55f,.08f,.021f,0);
            for(int i=0;i<9;i++) Box(-.238f+i*.059f,-.17f,-.24f,.033f,.048f,.012f,5);
            foreach(float x in new[]{-.352f,.352f})
                foreach(float y in new[]{-.355f,.355f}) Rod(new(x,y,-.19f),new(x,y,-.212f),.019f,3,6);
        }
        internal void Tools()
        {
            // Append the Blender mesh to this draw, preserving the palette UVs.
            using var reader=new System.IO.BinaryReader(typeof(Plugin).Assembly.GetManifestResourceStream("LO.case.mesh"));
            int first=pos.Count,vertices=reader.ReadInt32(),count=reader.ReadInt32();
            for(int i=0;i<vertices;i++)
            {
                pos.Add(new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle()));
                uv.Add(new Vector2(reader.ReadSingle(),reader.ReadSingle()));
            }
            for(int i=0;i<count;i++) indices.Add(first+reader.ReadUInt16());
            for(int i=0;i<4;i++)Box(.35f,.016f+i*.031f,-.12f,.4f,.03f,.295f,i%2==0?3:2,i*7-9);
            Box(.35f,.132f,-.12f,.41f,.017f,.3f,7,12);
            Box(.36f,.143f,-.15f,.19f,.006f,.065f,3,12);
            Rod(new(.43f,0,.2f),new(.43f,.34f,.2f),.095f,1);
            Rod(new(.43f,.08f,.2f),new(.43f,.26f,.2f),.097f,5);
            Rod(new(.43f,.34f,.2f),new(.43f,.375f,.2f),.065f,4);
        }
        internal Mesh Build()
        {
            var mesh=new Mesh{name="LO Service fittings"};
            mesh.SetVertices(pos);mesh.SetUVs(0,uv);mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();
            return mesh;
        }
    }
}
