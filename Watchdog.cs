using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> enableHangWatchdog;
    HangMonitor hangMonitor;
    void InitWatchdog()
    {
        enableHangWatchdog=Config.Bind(Sections.Diagnostics,"EnableHangWatchdog",true,
            "Record a managed main-thread trace after four seconds without a gameplay frame.");
    }

    void PulseWatchdog()
    {
        if(!enableHangWatchdog.Value || !master.Value || !round || !round.localPlayerController)
        {
            if(hangMonitor!=null) StopWatchdog();
            return;
        }
        if(hangMonitor==null)
        {
            var plugins=new List<string>();
            foreach(var info in Chainloader.PluginInfos.Values)
                if(info.Instance) plugins.Add(info.Metadata.GUID+" "+info.Metadata.Version);
            hangMonitor=new HangMonitor(Path.Combine(Paths.BepInExRootPath,"LO-hang-trace.txt"),string.Join(", ",plugins));
        }
        hangMonitor.Pulse(UnityEngine.Time.frameCount,graphicsPreset.Value,landed,round.localPlayerController.isInsideFactory);
    }

    void StopWatchdog()
    {
        hangMonitor?.Stop();
        hangMonitor=null;
    }

    sealed class HangMonitor
    {
        readonly Thread main=Thread.CurrentThread;
        readonly string file,plugins;
        readonly ManualResetEvent stopping=new(false);
        volatile int frame;
        volatile VisualPreset visual;
        volatile bool landed,inside;
        readonly Thread worker;
        public HangMonitor(string path,string mods)
        {
            file=path;
            plugins=mods;
            worker=new Thread(Watch){IsBackground=true,Name="LO hang watchdog"};
            worker.Start();
        }
        public void Pulse(int number,VisualPreset mode,bool onMoon,bool indoors)
        {
            visual=mode;
            landed=onMoon;
            inside=indoors;
            frame=number;
        }
        public void Stop()=>stopping.Set();

        void Watch()
        {
            int last=-1;
            var elapsed=Stopwatch.StartNew();
            bool reported=false;
            try
            {
                while(!stopping.WaitOne(500))
                {
                    int current=frame;
                    if(last!=current)
                    {
                        last=current;
                        elapsed.Restart();
                        reported=false;
                        continue;
                    }
                    if(reported || elapsed.ElapsedMilliseconds<4000) continue;
                    reported=true;
                    try
                    {
                        Write($"{DateTime.UtcNow:O} frame={last} stalled>={elapsed.ElapsedMilliseconds}ms main={main.ManagedThreadId} graphics={visual} landed={landed} inside={inside}\n{plugins}");
                        if(frame!=last || stopping.WaitOne(0)) continue;
                        var method=typeof(Thread).GetMethod("Mono_GetStackTraces",BindingFlags.NonPublic|BindingFlags.Static);
                        var traces=method?.Invoke(null,null) as Dictionary<Thread,StackTrace>;
                        Write(traces!=null && traces.TryGetValue(main,out var trace) ? trace.ToString() : "Managed stack unavailable");
                    }
                    catch(Exception error)
                    {
                        try { Write(error.ToString()); } catch { }
                    }
                }
            }
            finally { stopping.Dispose(); }
        }

        void Write(string message)
        {
            using var stream=new FileStream(file,FileMode.Append,FileAccess.Write,FileShare.Read);
            using var writer=new StreamWriter(stream);
            writer.WriteLine(message);
            writer.Flush();
            stream.Flush(true);
        }
    }
}
