using System.Collections.Generic;
using System.Reflection;
using System.Diagnostics;
using HarmonyLib;
using Unity.Profiling;

namespace LethalOptimizer.Build130;

public sealed partial class Plugin
{
    ProfilerRecorder mainTime, gpuTime, drawCalls;
    Harmony monitor;
    sealed class SampleGroup
    {
        public string Name;
        public long Ticks;
    }
    readonly Dictionary<MethodBase,SampleGroup> monitored = new();
    readonly List<SampleGroup> groups = new();

    void StartSampling()
    {
        mainTime=ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Main Thread");
        gpuTime=ProfilerRecorder.StartNew(ProfilerCategory.Render,"GPU Frame Time");
        drawCalls=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
        monitor=new Harmony("fudamx.lo130.hud");
        Track(typeof(RoundManager),"Update","Round");
        Track(typeof(OccludeAudio),"Update","Audio");
        Track(typeof(AdjacentRoomCullingModified),"LateUpdate","Rooms");
        Track(typeof(Turret),"Update","Turrets");
        Track(typeof(SteamValveHazard),"Update","Steam");
        Track(typeof(Landmine),"Update","Mines");
        Track(typeof(GameNetcodeStuff.PlayerControllerB),"Update","Players");
        Track(AccessTools.TypeByName("LethalTrauma.LatePoseDriver"),"LateUpdate","Trauma pose");
        foreach(var enemy in Find<EnemyAI>()) Track(enemy.GetType(),"Update","Enemy AI");
    }
    void Track(System.Type type,string method,string name)
    {
        if(type==null) return;
        try
        {
            var target=AccessTools.Method(type,method,System.Type.EmptyTypes);
            if(target==null || monitored.ContainsKey(target) || target.IsAbstract) return;
            var group=groups.Find(g=>g.Name==name);
            if(group==null) { group=new SampleGroup{Name=name}; groups.Add(group); }
            monitored.Add(target,group);
            monitor.Patch(target,new HarmonyMethod(typeof(Plugin),nameof(TimeStart)),
                new HarmonyMethod(typeof(Plugin),nameof(TimeEnd)));
        }
        catch(System.Exception e) { Logger.LogWarning(name+" sampling: "+e.Message); }
    }
    static void TimeStart(out long __state) => __state=Stopwatch.GetTimestamp();
    static void TimeEnd(MethodBase __originalMethod,long __state)
    {
        long ticks=Stopwatch.GetTimestamp()-__state;
        if(current!=null && current.monitored.TryGetValue(__originalMethod,out var group)) group.Ticks+=ticks;
    }
    string Ranking(int samples)
    {
        groups.Sort((a,b)=>b.Ticks.CompareTo(a.Ticks));
        string result="";
        for(int i=0;i<groups.Count;i++)
        {
            var g=groups[i];
            if(i<3 && g.Ticks>0) result+=$"{g.Name} {g.Ticks*1000d/Stopwatch.Frequency/samples:F2}   ";
            g.Ticks=0;
        }
        return result;
    }
    void StopSampling()
    {
        monitor?.UnpatchSelf();
        monitor=null;
        groups.Clear(); monitored.Clear();
        mainTime.Dispose(); gpuTime.Dispose(); drawCalls.Dispose();
    }
}
