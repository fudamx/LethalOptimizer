using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    static readonly int SurfaceId=Shader.PropertyToID("_SurfaceType");
    static readonly int RefractionId=Shader.PropertyToID("_RefractionModel");
    static readonly int BaseMapId=Shader.PropertyToID("_BaseColorMap");
    static readonly int BaseTintId=Shader.PropertyToID("_BaseColor");
    static readonly int BlendId=Shader.PropertyToID("_BlendMode");
    static readonly int GlassOwner=Shader.PropertyToID("_LethalOptimizerDoorTint");
    readonly List<Material> checkedSlots=new();

    static bool Positive(Vector3 s)=>Policy.PositiveScale(s.x,s.y,s.z);
    static bool UnitUv(Vector2 scale,Vector2 offset)=>Policy.DefaultUv(scale.x,scale.y,offset.x,offset.y);

    // Called at registration and again after any yields, immediately before submitting a batch.
    // Even numbers of negative axes can pass a positive determinant check.
    static bool SafeSurface(MeshRenderer r,List<Material> slots,bool dungeon=true)
    {
        if(slots.Count==0 || r.HasPropertyBlock() || r.additionalVertexStreams ||
           !Positive(r.transform.lossyScale) || !(r.localToWorldMatrix.determinant>0)) return false;
        foreach(var m in slots)
        {
            if(!m || !m.shader || Policy.ProtectedSurface(m.name) ||
               !Policy.OpaqueSlot(m.renderQueue,m.HasProperty(SurfaceId)?m.GetFloat(SurfaceId):0,
                    m.HasProperty(RefractionId)?m.GetFloat(RefractionId):0,
                    m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") || m.shader.name.Contains("Glass") ||
                    m.shader.name.Contains("Refraction") || m.GetTag("RenderType",false)=="Transparent")) return false;
            if(dungeon && (m.shader.name!="HDRP/Lit" ||
               !UnitUv(m.mainTextureScale,m.mainTextureOffset) ||
               (m.HasProperty(BaseMapId) && !UnitUv(m.GetTextureScale(BaseMapId),m.GetTextureOffset(BaseMapId))))) return false;
        }
        for(var t=r.transform;t;t=t.parent)
            if(!Positive(t.localScale) || Policy.ProtectedSurface(t.name)) return false;
        return !r.GetComponentInParent<DunGen.Doorway>(true) && !r.GetComponentInParent<DoorLock>(true) &&
               !r.GetComponentInChildren<DoorLock>(true);
    }

    bool BatchSurface(MeshRenderer r,bool dungeon=true)
    {
        r.GetSharedMaterials(checkedSlots);
        bool safe=SafeSurface(r,checkedSlots,dungeon);
        checkedSlots.Clear();
        return safe;
    }

    ConfigEntry<bool> darkDoorGlass;
    readonly List<(MeshRenderer renderer,int slot,Color tint)> tintedDoors=new();
    readonly MaterialPropertyBlock glassBlock=new();

    // The trigger is a child of DoorMesh. HelmetGlass 1 is also used by ceiling lamps.
    // Never edit that material asset or override another mod's property block.
    void RefreshGlass(bool apply)
    {
        foreach(var (renderer,slot,tint) in tintedDoors)
        {
            if(!renderer) continue;
            renderer.GetSharedMaterials(checkedSlots);
            if(slot>=checkedSlots.Count) continue;
            renderer.GetPropertyBlock(glassBlock,slot);
            if(glassBlock.GetFloat(GlassOwner)==1 && glassBlock.GetColor(BaseTintId)==tint)
                renderer.SetPropertyBlock(null,slot);
        }
        checkedSlots.Clear();
        tintedDoors.Clear();
        if(!apply || !Visual(darkDoorGlass)) return;
        foreach(var door in Find<DoorLock>())
        {
            var parent=door.transform.parent;
            if(!parent || parent.name!="DoorMesh" || !parent.TryGetComponent<MeshRenderer>(out var r) ||
               r.gameObject.layer!=24 || r.HasPropertyBlock() || r.isPartOfStaticBatch) continue;
            r.GetSharedMaterials(checkedSlots);
            for(int i=0;i<checkedSlots.Count;i++)
            {
                var m=checkedSlots[i];
                if(!m || m.name!="HelmetGlass 1" || !m.shader || m.shader.name!="HDRP/Lit" ||
                   m.renderQueue!=3000 || m.GetFloat(SurfaceId)!=1 || m.GetFloat(BlendId)!=1 ||
                   m.GetFloat(RefractionId)!=0 || m.GetTexture(BaseMapId)) continue;
                var c=m.GetColor(BaseTintId);
                if(!Policy.StockGlass(c.r,c.g,c.b,c.a)) continue;
                var tint=new Color(c.r*.46f,c.g*.46f,c.b*.46f,c.a);
                glassBlock.Clear();
                glassBlock.SetColor(BaseTintId,tint);
                glassBlock.SetFloat(GlassOwner,1);
                r.SetPropertyBlock(glassBlock,i);
                tintedDoors.Add((r,i,tint));
                break;
            }
        }
        checkedSlots.Clear();
    }
}
