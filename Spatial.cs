using System.Collections.Generic;
using UnityEngine;
using Tile=DunGen.Tile;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    // Vanilla owns enabled. Only replace complete, uniformly visible groups.
    sealed class GridBatch
    {
        public MeshRenderer Output;
        public MeshRenderer[] Parts;
        public bool Active;
        public void Sync()
        {
            if(!Output) return;
            bool use=true;
            var mode=Output.shadowCastingMode;
            for(int i=0;i<Parts.Length;i++)
            {
                var r=Parts[i];
                if(!r || !r.enabled || !r.gameObject.activeInHierarchy) { use=false; break; }
                if(i==0) mode=r.shadowCastingMode;
                else if(r.shadowCastingMode!=mode) { use=false; break; }
            }
            if(use && Output.shadowCastingMode!=mode) Output.shadowCastingMode=mode;
            if(Active!=use)
            {
                foreach(var r in Parts) if(r) r.forceRenderingOff=use;
                Active=use;
            }
            if(Output.enabled!=use) Output.enabled=use;
        }
    }
    readonly List<GridBatch> grids=new();
    readonly Dictionary<Tile,List<GridBatch>> watchedTiles=new();
    readonly HashSet<MeshRenderer> gridSources=new();
    AdjacentRoomCullingModified vanillaCuller;
    Dictionary<Tile,List<Renderer>> vanillaLists;

    bool ManagedPart(Tile tile,MeshRenderer r)
    {
        if(!spatial.Value && !portals.Value) return false;
        if(!vanillaCuller && round && round.occlusionCuller)
        {
            vanillaCuller=round.occlusionCuller;
            vanillaLists=HarmonyLib.AccessTools.Field(typeof(AdjacentRoomCullingModified),"tileRenderers")?
                .GetValue(vanillaCuller) as Dictionary<Tile,List<Renderer>>;
            vanillaCuller.TileVisibilityChanged+=Visibility;
        }
        return tile && vanillaCuller && vanillaLists!=null && vanillaLists.TryGetValue(tile,out var list) &&
            list.Contains(r) && !vanillaCuller.OverrideRendererVisibilities.ContainsKey(r);
    }
    void Visibility(Tile tile,bool visible)
    {
        if(watchedTiles.TryGetValue(tile,out var list))
            foreach(var group in list) group.Sync();
    }
    void TrackGrid(MeshRenderer dest,MeshRenderer[] sources)
    {
        var group=new GridBatch{Output=dest,Parts=sources};
        grids.Add(group);
        foreach(var r in sources)
        {
            gridSources.Add(r);
            var tile=r.GetComponentInParent<Tile>();
            if(!watchedTiles.TryGetValue(tile,out var list)) watchedTiles.Add(tile,list=new());
            if(!list.Contains(group)) list.Add(group);
        }
        group.Sync();
    }
    void ClearGrid()
    {
        if(vanillaCuller) vanillaCuller.TileVisibilityChanged-=Visibility;
        vanillaCuller=null;
        vanillaLists=null;
        foreach(var group in grids)
            if(group.Active) foreach(var r in group.Parts) if(r) r.forceRenderingOff=false;
        grids.Clear();
        gridSources.Clear();
        watchedTiles.Clear();
    }
}
