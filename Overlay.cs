using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Profiling;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    public enum Corner { TopLeft,TopRight,BottomLeft,BottomRight }
    BepInEx.Configuration.ConfigEntry<Corner> overlayCorner;
    BepInEx.Configuration.ConfigEntry<int> overlaySize;
    void LayoutOverlay()
    {
        if(!label) return;
        bool right=overlayCorner.Value is Corner.TopRight or Corner.BottomRight;
        bool top=overlayCorner.Value is Corner.TopRight or Corner.TopLeft;
        var rect=(RectTransform)label.transform.parent;
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(right?1:0,top?1:0);
        rect.anchoredPosition=new Vector2(right?-16:16,top?-16:16);
        label.fontSize=overlaySize.Value;
        float scale=overlaySize.Value/16f;
        rect.sizeDelta=new Vector2(760,274)*scale;
        label.rectTransform.sizeDelta=new Vector2(734,258)*scale;
        rect.localScale=Vector3.one*Mathf.Clamp(Mathf.Min((Screen.width-32)/rect.sizeDelta.x,
            (Screen.height-32)/rect.sizeDelta.y),.1f,1f);
    }

    GameObject panel;
    Text label;
    readonly float[] history = new float[240], sorted = new float[240];
    readonly FrameTiming[] timing = new FrameTiming[1];
    int count, index, collections, frames;
    float elapsed;
    long cpuSum,gpuSum;
    int cpuSamples,gpuSamples;
    void Toggle()
    {
        if(!panel)
        {
            panel = new GameObject("LethalOptimizer HUD",typeof(Canvas));
            DontDestroyOnLoad(panel);
            var canvas = panel.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            canvas.pixelPerfect=false;
            if(canvas.TryGetComponent<GraphicRaycaster>(out var ray)) ray.enabled=false;
            var box = new GameObject("Background",typeof(Image)).GetComponent<Image>();
            box.transform.SetParent(panel.transform,false);
            box.color = new Color(.02f,.03f,.05f,.89f);
            var rect = box.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = new Vector2(16,-16);
            rect.sizeDelta = new Vector2(760,274);
            label = new GameObject("Metrics",typeof(Text)).GetComponent<Text>();
            label.transform.SetParent(rect,false);
            label.rectTransform.sizeDelta = new Vector2(734,258);
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 16;
            label.raycastTarget=box.raycastTarget=false;
            label.supportRichText = true;
        }
        else panel.SetActive(!panel.activeSelf);
        if(panel.activeSelf) { LayoutOverlay(); refresh = 0; StartSampling(); }
        else StopSampling();
        count = index = frames = 0; elapsed = 0;
        cpuSum=gpuSum=cpuSamples=gpuSamples=0;
        collections = GC.CollectionCount(0);
    }

    void Sample()
    {
        FrameTimingManager.CaptureFrameTimings();
        if(mainTime.Valid && mainTime.LastValue>0) { cpuSum+=mainTime.LastValue; cpuSamples++; }
        if(gpuTime.Valid && gpuTime.LastValue>0) { gpuSum+=gpuTime.LastValue; gpuSamples++; }
        float dt = Time.unscaledDeltaTime;
        history[index] = dt*1000;
        index = (index+1)%history.Length;
        count = Mathf.Min(count+1,history.Length);
        elapsed += dt;
        frames++;
        if(elapsed < (canvasGuard.Value ? .2f : .5f)) return;
        float fps = frames/elapsed;
        string top = Ranking(frames);
        frames = 0; elapsed = 0;
        Array.Copy(history,sorted,count);
        Array.Sort(sorted,0,count);
        float p95 = sorted[Mathf.CeilToInt(.95f*count)-1];
        bool valid = FrameTimingManager.GetLatestTimings(1,timing)>0;
        double cpu = valid ? timing[0].cpuMainThreadFrameTime : 0;
        double gpu = valid ? timing[0].gpuFrameTime : 0;
        if(cpu<=0 && cpuSamples>0) cpu=cpuSum/1e6/cpuSamples;
        if(gpu<=0 && gpuSamples>0) gpu=gpuSum/1e6/gpuSamples;
        cpuSum=gpuSum=cpuSamples=gpuSamples=0;
        int visible=0, shadow=0, off=0, decal=0, awake=0, ai=0;
        foreach(var l in allLights) if(l && l.isActiveAndEnabled && l.bakingOutput.lightmapBakeType != LightmapBakeType.Baked)
        {
            if(l.shadows != LightShadows.None) shadow++;
            else if(lights.ContainsKey(l)) off++;
        }
        foreach(var r in renderers) if(r && r.isVisible && (r is MeshRenderer || r is SkinnedMeshRenderer)) visible++;
        foreach(var d in projectors) if(d && d.isActiveAndEnabled) decal++;
        foreach(var b in bodies) if(b.body && !b.body.isKinematic && !b.body.IsSleeping()) awake++;
        foreach(var e in enemies) if(e && e.isActiveAndEnabled && !e.isEnemyDead) ai++;
        int gc = GC.CollectionCount(0);
        int delta = gc-collections;
        collections = gc;
        string guess = cpu<=0 || gpu<=0 ? "timings unavailable" :
            gpu > cpu*1.1 ? "GPU" : cpu > gpu*1.1 ? "CPU main" : "mixed / frame cap";
        if(delta>0 && p95>25) guess = "possible GC spike";
        else if(guess=="GPU" || guess=="timings unavailable")
        {
            if(decal>=150 && decal/150f>shadow/12f) guess = $"check decals ({decal})";
            else if(shadow>=12) guess = $"check shadow lights ({shadow})";
        }
        if((guess=="CPU main" || guess=="timings unavailable") && awake>=80) guess = $"check physics ({awake})";
        string color = fps<40 ? "#ff725e" : "#ffd459";
        string display = (ShowConflict ? $"<color=#ffd459>Graphics conflict? {conflicts}   [F9] dismiss</color>   {fps:F1} FPS\n" :
            $"<b>LETHAL OPTIMIZER   /   {(master.Value?"ON":"OFF")}     {fps:F1} FPS</b>\n")+
            $"Frame {1000/fps:F2} ms     P95 {p95:F2} ms\n"+
            $"CPU main {Ms(cpu)}     GPU {Ms(gpu)}   Draws {(drawCalls.Valid ? drawCalls.LastValue : 0)}\n"+
            $"Shadow lights {shadow}    Culled {off}    Decals {decal}\n"+
            $"Visible meshes {visible}    Awake {awake}    AI {ai}\n"+
            $"Mono {Profiler.GetMonoUsedSizeLong()>>20} MB   Unity {Profiler.GetTotalAllocatedMemoryLong()>>20} MB   GC +{delta}\n"+
            $"Script CPU (ms/frame)   {top}\n"+
            $"Fog {muted.Count}   Skins {changedSkins.Count}   FX {paused.Count}   Props {hiddenCount}   Inst. mats {instanced.Count}\n"+
            $"<color={color}><b>{(verdict.Value?Policy.Bound(cpu,gpu):"BOTTLENECK?")}   {guess}</b></color>\nLast hitch >14ms ({hitchCount}) {Latest()}";
        if(Ru) display=display.Replace("Frame ","Кадр ").Replace("Draws ","Вызовов ").Replace("Shadow lights ","Тени ")
            .Replace("Culled ","Скрыто ").Replace("Decals ","Декали ").Replace("Visible meshes ","Меши ")
            .Replace("Awake ","Активны ").Replace("Script CPU (ms/frame)","Скрипты (мс/кадр)").Replace("Fog ","Туман ")
            .Replace("Skins ","Модели ").Replace("Props ","Объекты ").Replace("Last hitch","Скачок")
            .Replace("timings unavailable","нет данных").Replace("mixed / frame cap","смешанная / лимит FPS")
            .Replace("possible GC spike","возможна сборка мусора").Replace("Graphics conflict?","Конфликт графики?")
            .Replace("dismiss","закрыть").Replace("BOTTLENECK?","НАГРУЗКА?");
        if(!Use(ui) || label.text!=display) label.text=display;
    }
    static string Ms(double value) => value>0 ? $"{value:F2} ms" : "unavailable";
}
