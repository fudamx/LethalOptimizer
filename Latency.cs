using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;

namespace LethalOptimizer.V1100;

public sealed partial class Plugin
{
    LowLatencyMode activeLatency;
    int oldQueue,oldSync,oldRate;
    NvQueue nv;
    [StructLayout(LayoutKind.Sequential)]
    struct ThreadPower { public uint version,control,state; }
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] static extern bool GetThreadInformation(IntPtr thread,int kind,ref ThreadPower value,int size);
    [DllImport("kernel32.dll")] static extern bool SetThreadInformation(IntPtr thread,int kind,ref ThreadPower value,int size);
    ThreadPower savedPower;
    bool boosted;
    // Called on Unity's main thread only. Request HighQoS without changing the power plan.
    void SetThreadBoost(bool enable)
    {
        if(enable==boosted || Application.platform!=RuntimePlatform.WindowsPlayer) return;
        const int ThreadPowerThrottling=3;
        try
        {
            var thread=GetCurrentThread();
            var value=new ThreadPower{version=1};
            if(enable)
            {
                if(!GetThreadInformation(thread,ThreadPowerThrottling,ref value,12)) return;
                savedPower=value;
                value.control|=1;
                value.state&=~1u;
            }
            else value=savedPower;
            if(SetThreadInformation(thread,ThreadPowerThrottling,ref value,12)) boosted=enable;
            else Logger.LogWarning("Thread QoS request rejected");
        }
        catch(EntryPointNotFoundException) { }
        catch(DllNotFoundException) { }
    }
    void UpdateLatency()
    {
        var mode=master.Value && round && Application.isFocused ?
            Presets.QueueMode(preset.Value,latency.Value,autoLatency.Value) : LowLatencyMode.Off;
        if(mode==activeLatency) return;
        StopLatency();
        if(mode==LowLatencyMode.Off) return;
        oldQueue=QualitySettings.maxQueuedFrames;
        oldSync=QualitySettings.vSyncCount;
        oldRate=Application.targetFrameRate;
        QualitySettings.maxQueuedFrames=1;
        QualitySettings.vSyncCount=0;
        // Don't expose a previously ignored low cap when VSync was enabled.
        if(oldSync>0) Application.targetFrameRate=-1;
        activeLatency=mode;
        SetThreadBoost(mode==LowLatencyMode.OnPlusBoost);
        if(Application.platform!=RuntimePlatform.WindowsPlayer || IntPtr.Size!=8 ||
           SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11 || SystemInfo.graphicsDeviceVendorID!=0x10de) return;
        try
        {
            nv=new NvQueue();
            nv.Start(mode==LowLatencyMode.OnPlusBoost);
            InputSystem.onBeforeUpdate+=BeforeInput;
            RenderPipelineManager.beginContextRendering+=BeginRender;
            RenderPipelineManager.endContextRendering+=EndRender;
            Logger.LogInfo("NVAPI low latency: "+mode);
        }
        catch(DllNotFoundException e){ Fallback(e); }
        catch(EntryPointNotFoundException e){ Fallback(e); }
        catch(Exception e){ Fallback(e); }
    }
    void BeforeInput()
    {
        if(nv==null || InputState.currentUpdateType!=InputUpdateType.Dynamic) return;
        try { nv.Begin(Time.frameCount); } catch(Exception e){ Fallback(e); }
    }
    void BeginRender(ScriptableRenderContext context,List<Camera> cameras)
    {
        try { nv?.Submit(); } catch(Exception e){ Fallback(e); }
    }
    void EndRender(ScriptableRenderContext context,List<Camera> cameras)
    {
        try { nv?.End(); } catch(Exception e){ Fallback(e); }
    }
    void Fallback(Exception e)
    {
        Logger.LogWarning("NVAPI unavailable, using Unity queue only: "+e.Message);
        StopDriver();
    }
    void StopDriver()
    {
        if(nv==null) return;
        InputSystem.onBeforeUpdate-=BeforeInput;
        RenderPipelineManager.beginContextRendering-=BeginRender;
        RenderPipelineManager.endContextRendering-=EndRender;
        nv.Dispose(); nv=null;
    }
    void StopLatency()
    {
        SetThreadBoost(false);
        if(activeLatency==LowLatencyMode.Off) return;
        StopDriver();
        if(QualitySettings.maxQueuedFrames==1) QualitySettings.maxQueuedFrames=oldQueue;
        if(QualitySettings.vSyncCount==0) QualitySettings.vSyncCount=oldSync;
        if(oldSync>0 && Application.targetFrameRate==-1) Application.targetFrameRate=oldRate;
        activeLatency=LowLatencyMode.Off;
    }
}

// Windows x64 only. Layouts and interface IDs from NVIDIA nvapi.h and
// nvapi_interface.h. No device creation, swap chain hooks or driver profiles.
internal sealed class NvQueue : IDisposable
{
    [DllImport("nvapi64.dll",EntryPoint="nvapi_QueryInterface",CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr Query(uint id);
    [StructLayout(LayoutKind.Explicit,Size=44)]
    struct Mode
    {
        [FieldOffset(0)] public uint version;
        [FieldOffset(4)] public byte enabled;
        [FieldOffset(5)] public byte boost;
    }
    [StructLayout(LayoutKind.Explicit,Size=88)]
    struct Marker
    {
        [FieldOffset(0)] public uint version;
        [FieldOffset(8)] public ulong id;
        [FieldOffset(16)] public uint type;
    }
    [StructLayout(LayoutKind.Explicit,Size=136)]
    struct Status
    {
        [FieldOffset(0)] public uint version;
        [FieldOffset(4)] public byte enabled;
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Global();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Sleep(IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Set(IntPtr device,ref Mode mode);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Get(IntPtr device,ref Status status);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Mark(IntPtr device,ref Marker marker);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void GetDevice(IntPtr resource,out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint Release(IntPtr device);
    static T Api<T>(uint id) where T:Delegate
    {
        var address=Query(id);
        if(address==IntPtr.Zero) throw new EntryPointNotFoundException(id.ToString("X"));
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }
    static T Com<T>(IntPtr obj,int slot) where T:Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size));
    static void Check(int status,string operation)
    {
        if(status!=0) throw new InvalidOperationException(operation+" "+status);
    }
    IntPtr device;
    Sleep sleep;
    Set set;
    Mark mark;
    Global unload;
    bool initialized,configured;
    int stage,last=-1;
    ulong id;
    public void Start(bool boost)
    {
        unload=Api<Global>(0xd22bdd7e);
        Check(Api<Global>(0x0150e828)(),"Initialize");
        initialized=true;
        sleep=Api<Sleep>(0x852cd1d2);
        set=Api<Set>(0xac1ca9e0);
        mark=Api<Mark>(0xd9984c05);
        var get=Api<Get>(0xaef96ca1);
        // Texture.GetNativeTexturePtr on D3D11 is an ID3D11Resource.
        // ID3D11DeviceChild.GetDevice follows the three IUnknown slots and AddRefs.
        var resource=Texture2D.whiteTexture.GetNativeTexturePtr();
        if(resource==IntPtr.Zero) throw new InvalidOperationException("No D3D11 resource");
        Com<GetDevice>(resource,3)(resource,out device);
        if(device==IntPtr.Zero) throw new InvalidOperationException("No D3D11 device");
        var status=new Status{version=0x10000+136};
        Check(get(device,ref status),"GetSleepStatus");
        if(status.enabled!=0) throw new InvalidOperationException("Latency already controlled externally");
        var mode=new Mode{version=0x10000+44,enabled=1,boost=(byte)(boost?1:0)};
        Check(set(device,ref mode),"SetSleepMode");
        configured=true;
    }
    void Stamp(uint type)
    {
        var m=new Marker{version=0x10000+88,id=id,type=type};
        Check(mark(device,ref m),"Marker");
    }
    public void Begin(int frame)
    {
        if(last==frame) return;
        last=frame;
        Check(sleep(device),"Sleep");
        id=(ulong)frame;
        Stamp(0); stage=1;
    }
    public void Submit()
    {
        if(stage!=1) return;
        Stamp(1); Stamp(2); stage=2;
    }
    public void End()
    {
        if(stage!=2) return;
        Stamp(3); stage=0;
    }
    public void Dispose()
    {
        try
        {
            if(configured)
            {
                var off=new Mode{version=0x10000+44};
                Check(set(device,ref off),"ResetSleepMode");
            }
        }
        catch(Exception e){ Debug.LogWarning(e.Message); }
        finally
        {
            if(device!=IntPtr.Zero) Com<Release>(device,2)(device);
            device=IntPtr.Zero;
            if(initialized) unload();
            initialized=configured=false;
        }
    }
}
