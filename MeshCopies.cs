using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    // One copy per asset, never replace a source MeshFilter or MeshCollider.
    sealed class Copy
    {
        public Mesh Mesh;
        public int Pending;
        public bool Failed;
        public void Read(GraphicsBuffer buffer,int stream,int count)
        {
            Pending++;
            try
            {
                AsyncGPUReadback.Request(buffer,request=>
                {
                    try
                    {
                        if(!Mesh || request.hasError) { Failed=true; return; }
                        var bytes=request.GetData<byte>();
                        if(bytes.Length<count) { Failed=true; return; }
                        if(stream<0) Mesh.SetIndexBufferData(bytes,0,0,count);
                        else Mesh.SetVertexBufferData(bytes,0,0,count,stream);
                    }
                    catch(Exception) { Failed=true; }
                    finally { Pending--; buffer.Dispose(); }
                });
            }
            catch { Pending--; buffer.Dispose(); throw; }
        }
    }

    readonly Dictionary<Mesh,Copy> copies=new();
    int copied,copyFailed,copyBytes,joinedUnread;
    void ClearCopies()
    {
        ReleaseCopies();
        copied=copyFailed=joinedUnread=0;
    }
    void ReleaseCopies()
    {
        foreach(var c in copies.Values)
        {
            if(c.Mesh) Destroy(c.Mesh);
            c.Mesh=null;
        }
        copies.Clear();
        copyBytes=0;
    }
    void RequestCopy(Mesh src)
    {
        if(copies.ContainsKey(src)) return;
        var c=new Copy();
        copies.Add(src,c);
        try
        {
            var sm=src.GetSubMesh(0);
            if(sm.indexStart!=0 || sm.indexCount<=0 || sm.baseVertex!=0 || src.blendShapeCount!=0 ||
               src.vertexCount>65000 || src.vertexBufferCount<1 || !SystemInfo.supportsAsyncGPUReadback)
            { c.Failed=true; return; }
            int indices=checked(sm.indexCount*(src.indexFormat==IndexFormat.UInt16?2:4));
            int size=indices;
            for(int i=0;i<src.vertexBufferCount;i++) size=checked(size+src.vertexCount*src.GetVertexBufferStride(i));
            if(size>32*1024*1024-copyBytes) { c.Failed=true; return; }
            copyBytes+=size;
            c.Mesh=new Mesh{name="LO readback"};
            c.Mesh.SetVertexBufferParams(src.vertexCount,src.GetVertexAttributes());
            c.Mesh.SetIndexBufferParams(sm.indexCount,src.indexFormat);
            for(int i=0;i<src.vertexBufferCount;i++)
            {
                if(c.Mesh.GetVertexBufferStride(i)!=src.GetVertexBufferStride(i)) { c.Failed=true; return; }
                c.Read(src.GetVertexBuffer(i),i,src.vertexCount*src.GetVertexBufferStride(i));
            }
            c.Read(src.GetIndexBuffer(),-1,indices);
        }
        catch(Exception) { c.Failed=true; }
    }
    void FinishCopies()
    {
        foreach(var pair in copies)
        {
            var c=pair.Value;
            if(!c.Failed && c.Pending==0 && pair.Key && c.Mesh)
            try
            {
                c.Mesh.subMeshCount=1;
                c.Mesh.SetSubMesh(0,pair.Key.GetSubMesh(0));
                c.Mesh.bounds=pair.Key.bounds;
                // MeshData is available only on the readable staging mesh.
                using var data=Mesh.AcquireReadOnlyMeshData(c.Mesh);
                if(data[0].vertexCount==pair.Key.vertexCount &&
                   data[0].GetSubMesh(0).indexCount==pair.Key.GetIndexCount(0)) { copied++; continue; }
            }
            catch(Exception) { }
            c.Failed=true;
            copyFailed++;
        }
    }
}
