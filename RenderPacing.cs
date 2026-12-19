using BepInEx.Configuration;
using UnityEngine;
using System.Collections.Generic;
using Mode=UnityEngine.Rendering.ShadowCastingMode;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> portals,spatial,reuse,slices;
    bool ownsReuse;
    readonly float[] scheduled=new float[6];
    void InitRenderPacing()
    {
        ConfigEntry<bool> Bind(string name,string help)=>Config.Bind(Sections.Group("RenderPacing",name),name,true,help);
        portals=Bind("EnablePortalRoomCulling","Use DunGen routes and closed doors. Retain structural shadow casters.");
        spatial=Bind("EnableSpatialChunkCombining","Join compatible opaque structures in 24 m grid cells.");
        reuse=Bind("EnablePhysicsCallbackReuse","Reuse Collision objects. Disable if another mod retains collision callbacks.");
        slices=Bind("EnableUpdateTimeSlicing","Stagger secondary checks across six frame slots.");
        ApplyReuse();
    }
    void ApplyReuse()
    {
        if(!master.Value || !reuse.Value) { RestoreReuse(); return; }
        if(!Physics.reuseCollisionCallbacks) { Physics.reuseCollisionCallbacks=true; ownsReuse=true; }
    }
    void RestoreReuse()
    {
        if(ownsReuse && Physics.reuseCollisionCallbacks) Physics.reuseCollisionCallbacks=false;
        ownsReuse=false;
    }

    void SliceWork(Camera cam)
    {
        int i=Policy.Slice(Time.frameCount);
        if(Time.unscaledTime<scheduled[i]) return;
        scheduled[i]=Time.unscaledTime+(i==2?.12f:.20f);
        switch(i)
        {
            case 0: CheckFilters(); break;
            case 1: CheckDark(cam.transform.position); break;
            case 2: MonitorSleep(Idle()); break;
            case 3: CheckParticles(cam.transform.position,effects.Value); break;
            case 4: CheckVolumeLights(cam.transform.position,effects.Value); break;
            case 5: CheckExterior(Inside(cam),Idle(),cam.transform.position); break;
        }
    }

    readonly Queue<Cell> routes=new();
    readonly Dictionary<MeshRenderer,Mode> concealed=new();
    readonly List<Opening> locks=new();
    static readonly HarmonyLib.AccessTools.FieldRef<DoorLock,bool> opened=HarmonyLib.AccessTools.Field(typeof(DoorLock),"isDoorOpened")==null ? null :
        HarmonyLib.AccessTools.FieldRefAccess<DoorLock,bool>("isDoorOpened");
    bool mapped;
    int portalRooms;
    void ClearPortals()
    {
        RestorePortalCulledRooms();
        portalDark.Clear(); portalPaused.Clear(); patrols.Clear(); phased.Clear();
        ClearCopies();
        audited=emptyBlocks=0;
        locks.Clear();
        routes.Clear();
        indexPeak=indexFrames=0;
        mapped=false;
        System.Array.Clear(scheduled,0,scheduled.Length);
    }
    void RestorePortalCulledRooms()
    {
        foreach(var p in concealed) if(p.Key && p.Key.shadowCastingMode==Mode.ShadowsOnly)
            p.Key.shadowCastingMode=p.Value;
        traceOrigin=null;
        traced=false;
        RestoreLods();
        effectsOrigin=null;
        concealed.Clear();
        foreach(var group in grids) group.Sync();
        portalRooms=0;
        foreach(var c in cells.Values) { c.Hidden=false; Effects(c,false); }
    }
    void BindDoors()
    {
        foreach(var _ in MapDoors()) { }
    }
    IEnumerable<int> MapDoors()
    {
        doorsDirty=true;
        var doors=Find<DoorLock>();
        foreach(var c in cells.Values) foreach(var edge in c.Doors)
        {
            yield return 0;
            if(!cells.TryGetValue(edge.Target,out edge.Next) || !edge.Normal) continue;
            foreach(var d in doors)
            {
                if(!d) continue;
                var v=d.transform.position-edge.Base;
                if(v.y<0 || v.y>3 || v.x*v.x+v.z*v.z>.49f) continue;
                if(edge.Lock) { edge.Lock=null; break; }
                edge.Lock=d;
            }
            if(edge.Lock) locks.Add(edge);
        }
        mapped=true;
    }
    bool DoorsChanged()
    {
        doorsDirty=false;
        bool change=false;
        foreach(var edge in locks)
        {
            var d=edge.Lock;
            bool shut=d && d.isActiveAndEnabled && opened!=null && !opened(d);
            if(shut==edge.Shut) continue;
            edge.Shut=shut;
            change=true;
        }
        return change;
    }

    // Distances are independent minima. A short branch cannot discard a longer open route.
    void RouteCounts()
    {
        routes.Clear();
        foreach(var c in cells.Values)
        {
            c.Hops=c.Closed=int.MaxValue;
            if(c.Bounds.SqrDistance(portalEye)>1f) continue;
            c.Hops=c.Closed=0;
            routes.Enqueue(c);
        }
        while(routes.Count!=0)
        {
            var c=routes.Dequeue();
            foreach(var d in c.Doors)
            {
                var other=d.Next;
                if(other==null) continue;
                int hops=c.Hops+1,closed=c.Closed+(d.Shut?1:0);
                if(hops>=other.Hops && closed>=other.Closed) continue;
                other.Hops=Mathf.Min(hops,other.Hops);
                other.Closed=Mathf.Min(closed,other.Closed);
                routes.Enqueue(other);
            }
        }
    }
    void Conceal(MeshRenderer r,bool hide)
    {
        if(!r) return;
        if(!hide)
        {
            if(concealed.Remove(r,out var old) && r.shadowCastingMode==Mode.ShadowsOnly)
            {
                r.shadowCastingMode=old;
                GridChanged(r);
            }
            return;
        }
        // Never change a two-sided caster or re-enable a non-caster.
        if(r.shadowCastingMode!=Mode.On || r.bounds.SqrDistance(portalEye)<64) return;
        GridChanged(r);
        concealed[r]=Mode.On;
        r.shadowCastingMode=Mode.ShadowsOnly;
    }
    void ApplyPortals()
    {

        portalRooms=0;
        foreach(var c in cells.Values)
        {
            bool hide=!c.Border && c.Area.SqrDistance(portalEye)>64 && Policy.PortalHide(c.Hops,c.Closed,c.Seen);
            if(hide) portalRooms++;
            if(c.Hidden==hide) continue;
            if(outsideCull.Value) SetLods(c,hide);
            c.Hidden=hide;
            foreach(var r in c.Parts) Conceal(r,hide);
        }
        foreach(var g in sharedChunks)
        {
            bool hide=g.owners.Count!=0;
            foreach(var owner in g.owners) if(!owner.Hidden) { hide=false; break; }
            Conceal(g.mesh,hide);
        }
        if(!incremental.Value || dirtyGrids.Count!=0) SyncGrids();
        culledParts=concealed.Count;
    }
}
