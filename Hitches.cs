using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.Rendering;
using Unity.Profiling;
using Clock=System.Diagnostics.Stopwatch;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    enum Stage { Other, Update, LateUpdate, Physics, Animation, Canvas, FinishFrameRendering }
    struct Hitch
    {
        public Vector3 Position;
        public float Millis,StageMs,GameplayMs,GpuMs;
        public int Requests;
        public int Frame,Shadows,Enemies;
        public Stage Top;
    }
    readonly Hitch[] window=new Hitch[300];
    readonly long[] costs=new long[7];
    int writeAt,hitchCount;
    Hitch lastHitch;
    long stageStart,previousEnd;
    bool installed;
    ProfilerRecorder hitchGpu;
    Camera timedCamera;
    long cameraStart,cameraTicks;
    int cameraFrame=-1;
    void BeginGameplay(ScriptableRenderContext context,Camera cam)
    {
        if(!round || !round.localPlayerController || cam!=round.localPlayerController.gameplayCamera) return;
        if(cameraFrame!=Time.frameCount) {cameraFrame=Time.frameCount;cameraTicks=0;}
        timedCamera=cam;
        cameraStart=Clock.GetTimestamp();
    }
    void EndGameplay(ScriptableRenderContext context,Camera cam)
    {
        if(!ReferenceEquals(cam,timedCamera)) return;
        cameraTicks+=Clock.GetTimestamp()-cameraStart;
        timedCamera=null;
    }
    sealed class ProbeMarker {}
    static Stage Category(string name)=>name switch
    {
        "ScriptRunBehaviourUpdate"=>Stage.Update,
        "ScriptRunBehaviourLateUpdate"=>Stage.LateUpdate,
        "PhysicsFixedUpdate" or "PhysicsUpdate"=>Stage.Physics,
        "DirectorUpdateAnimationBegin" or "DirectorUpdateAnimationEnd" or "UpdateAllSkinnedMeshes"=>Stage.Animation,
        "PlayerUpdateCanvases"=>Stage.Canvas,
        "FinishFrameRendering"=>Stage.FinishFrameRendering,
        _=>Stage.Other
    };
    void RecordFrame()
    {
        bool on=recordHitches.Value && master.Value && landed && round;
        if(on!=installed) SetProbes(on);
    }
    void SetProbes(bool on)
    {
        if(on==installed) return;
        var loop=PlayerLoop.GetCurrentPlayerLoop();
        var phases=loop.subSystemList;
        for(int i=0;i<phases.Length;i++)
        {
            var entries=phases[i].subSystemList;
            if(entries==null) continue;
            var items=new List<PlayerLoopSystem>(entries.Length+12);
            foreach(var entry in entries)
            {
                if(entry.type==typeof(ProbeMarker)) continue;
                var stage=Category(entry.type?.Name);
                if(!on || stage==Stage.Other) { items.Add(entry); continue; }
                items.Add(new PlayerLoopSystem{type=typeof(ProbeMarker),updateDelegate=BeginStage});
                items.Add(entry);
                items.Add(new PlayerLoopSystem{type=typeof(ProbeMarker),updateDelegate=()=>EndStage(stage)});
            }
            phases[i].subSystemList=items.ToArray();
        }
        PlayerLoop.SetPlayerLoop(loop);
        installed=on;
        if(on)
        {
            hitchGpu=ProfilerRecorder.StartNew(ProfilerCategory.Render,"GPU Frame Time");
            RenderPipelineManager.beginCameraRendering+=BeginGameplay;
            RenderPipelineManager.endCameraRendering+=EndGameplay;
        }
        else
        {
            RenderPipelineManager.beginCameraRendering-=BeginGameplay;
            RenderPipelineManager.endCameraRendering-=EndGameplay;
            if(hitchGpu.Valid) hitchGpu.Dispose();
            timedCamera=null;
            cameraFrame=-1;
        }
        previousEnd=0;
        System.Array.Clear(costs,0,costs.Length);
    }
    void BeginStage()=>stageStart=Clock.GetTimestamp();
    void EndStage(Stage stage)
    {
        long end=Clock.GetTimestamp();
        costs[(int)stage]+=end-stageStart;
        if(stage!=Stage.FinishFrameRendering) return;
        bool focused=Application.isFocused;
        if(previousEnd!=0 && landed && round && focused)
        {
            int best=0;
            for(int i=1;i<costs.Length;i++) if(costs[i]>costs[best]) best=i;
            int count=0;
            var manager=RoundManager.Instance;
            if(manager && manager.SpawnedEnemies!=null)
                foreach(var e in manager.SpawnedEnemies)
                    if(e && !e.isEnemyDead && e.isActiveAndEnabled) count++;
            var local=round.localPlayerController;
            var item=new Hitch{
                Position=local ? local.transform.position : Vector3.zero,
                Frame=Time.frameCount,Shadows=shadowNow,Enemies=count,
                GameplayMs=cameraFrame==Time.frameCount ? (float)(cameraTicks*1000d/Clock.Frequency) : 0,
                GpuMs=hitchGpu.Valid ? hitchGpu.LastValue*.000001f : 0,
                Requests=requestFrame==Time.frameCount ? shadowRequests : 0,
                Millis=(float)((end-previousEnd)*1000d/Clock.Frequency),
                Top=(Stage)best,StageMs=(float)(costs[best]*1000d/Clock.Frequency)
            };
            window[writeAt]=item;
            writeAt=Policy.Advance(writeAt);
            if(Policy.Hitch(item.Millis)) { lastHitch=item; hitchCount++; }
        }
        previousEnd=focused ? end : 0;
        System.Array.Clear(costs,0,costs.Length);
    }
    string Describe(Hitch h)=>$"#{h.Frame} {h.Millis:F1}ms {h.Top} {h.StageMs:F1}ms | {h.Position:F0} S:{h.Shadows} AI:{h.Enemies} Cam:{h.GameplayMs:F2}ms GPU:{(h.GpuMs>0?h.GpuMs.ToString("F2"):"n/a")} Req:{h.Requests}";
    string Latest()=>!recordHitches.Value ? "off" : hitchCount==0 ? "none" : Describe(lastHitch);
    public void DumpHitches()
    {
        for(int i=0;i<window.Length;i++)
        {
            var h=window[(writeAt+i)%window.Length];
            if(Policy.Hitch(h.Millis)) Logger.LogInfo(Describe(h));
        }
    }
}
