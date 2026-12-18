using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> shipGroup, exteriorGroup;
    SettingsView menuUI;

    void InitMenu()
    {
        shipGroup=Config.Bind("Ship","OptimizeShip",true,"Enable the Ship group without changing individual switches. Static batches last until scene unload.");
        exteriorGroup=Config.Bind("Exterior","OptimizeExterior",true,"Enable the Exterior group. Set before landing for static batching.");
        void After(Type type,string method,string callback)
        {
            hooks.Patch(AccessTools.Method(type,method),postfix:new HarmonyMethod(typeof(Plugin),callback));
        }
        try
        {
            After(typeof(IngamePlayerSettings),"UpdateGameToMatchSettings",nameof(SettingsApplied));
            After(typeof(IngamePlayerSettings),"SaveChangedSettings",nameof(MenuSaved));
            After(typeof(IngamePlayerSettings),"DiscardChangedSettings",nameof(MenuDiscarded));
            After(typeof(IngamePlayerSettings),"ResetSettingsToDefault",nameof(MenuDiscarded));
            After(typeof(SettingsOption),"OnEnable",nameof(MenuOpened));
        }
        catch(Exception e) { Logger.LogWarning("Settings integration: "+e.Message); }
    }

    static void SettingsApplied()
    {
        if(!current || !current.isActiveAndEnabled) return;
        current.ApplyRate();
        current.UpdateLatency();
        current.nextScale=0;
    }

    static void MenuSaved()
    {
        if(!current || !current.isActiveAndEnabled) return;
        try { current.menuUI?.Commit(); }
        catch(Exception e) { current.Logger.LogError("Settings save: "+e); }
        finally { SettingsApplied(); }
    }

    static void MenuDiscarded() => current?.menuUI?.Clear();

    static void MenuOpened(SettingsOption __instance)
    {
        if(!current || !current.isActiveAndEnabled || !current.master.Value || __instance.optionType!=SettingsOptionType.TerrainGrass) return;
        var parent=__instance.transform.parent;
        if(!parent || parent.name!="SettingsPanel") return;
        if(current.menuUI?.Parent!=parent)
        {
            current.menuUI?.Remove();
            current.menuUI=new SettingsView(current,parent);
            try { current.menuUI.Build(); }
            catch(Exception e)
            {
                current.menuUI.Remove();
                current.menuUI=null;
                current.Logger.LogWarning("Keeping stock settings: "+e.Message);
                return;
            }
        }
        current.menuUI.Refresh();
    }

    sealed class SettingsView
    {
        readonly Plugin plugin;
        internal readonly Transform Parent;
        readonly Dictionary<ConfigEntryBase,object> draft=new();
        readonly List<GameObject> hidden=new();
        readonly Action<bool> markChanged;
        RectTransform root;
        TMP_FontAsset font;
        Transform movedContainer;
        Vector3 originalPosition;
        Action refresh;

        internal SettingsView(Plugin owner,Transform parent)
        {
            plugin=owner;
            Parent=parent;
            var method=AccessTools.Method(typeof(IngamePlayerSettings),"SetChangesNotAppliedTextVisible");
            markChanged=b=>method.Invoke(IngamePlayerSettings.Instance,new object[]{b});
        }

        T Read<T>(ConfigEntry<T> entry)=>draft.TryGetValue(entry,out var v)?(T)v:entry.Value;
        void Set<T>(ConfigEntry<T> entry,T value)
        {
            if(ReferenceEquals(entry,plugin.enableFsr)) draft[plugin.autoFsr]=false;
            draft[entry]=value;
            markChanged(true);
            Refresh();
        }

        internal void Refresh() { if(root && root.gameObject.activeInHierarchy) refresh?.Invoke(); }
        internal void Clear() { draft.Clear(); Refresh(); }

        internal void Commit()
        {
            if(!root || draft.Count==0) return;
            var cfg=plugin.Config;
            bool save=cfg.SaveOnConfigSet;
            try
            {
                cfg.SaveOnConfigSet=false;
                foreach(var pair in draft) pair.Key.BoxedValue=pair.Value;
                cfg.Save();
                Clear();
            }
            finally { cfg.SaveOnConfigSet=save; }
        }

        internal void Remove()
        {
            if(movedContainer && movedContainer.localPosition==originalPosition-Vector3.right*214)
                movedContainer.localPosition=originalPosition;
            if(root) Destroy(root.gameObject);
            foreach(var obj in hidden) if(obj) obj.SetActive(true);
        }

        static RectTransform Box(Transform parent,string name,float x,float y,float w,float h)
        {
            var obj=new GameObject(name,typeof(RectTransform));
            obj.layer=parent.gameObject.layer;
            var rect=(RectTransform)obj.transform;
            rect.SetParent(parent,false);
            rect.sizeDelta=new Vector2(w,h);
            rect.localPosition=new Vector3(x,y,0);
            return rect;
        }

        static Image Paint(RectTransform rect, Color color)
        {
            var image=rect.gameObject.AddComponent<Image>();
            image.color=color;
            return image;
        }

        TextMeshProUGUI Label(RectTransform parent,string name,float x,float y,float width)
        {
            var text=Box(parent,name,x,y,width,22).gameObject.AddComponent<TextMeshProUGUI>();
            text.font=font;
            text.raycastTarget=false;
            text.alignment=TextAlignmentOptions.Midline;
            text.enableAutoSizing=true;
            text.fontSizeMin=10;
            text.fontSizeMax=16;
            text.enableWordWrapping=false;
            return text;
        }

        void Cycle<T>(ConfigEntry<T> entry,string caption,float x,float y,Func<T,T> next,Func<T,string> format=null)
        {
            var rect=Box(root,entry.Definition.Key,x,y,184,23);
            var bg=Paint(rect,Color.white);
            var button=rect.gameObject.AddComponent<Button>();
            button.targetGraphic=bg;
            var colors=button.colors;
            colors.normalColor=new Color(.38f,.11f,.02f,.75f);
            colors.highlightedColor=colors.selectedColor=new Color(.85f,.25f,0);
            colors.pressedColor=new Color(.6f,.15f,0);
            button.colors=colors;
            button.onClick.AddListener(()=>Set(entry,next(Read(entry))));
            var label=Label(rect,"Value",0,0,178);
            refresh+=()=>{
                var v=Read(entry);
                label.text=caption+"  "+(format==null?v.ToString():format(v))+" >";
            };
        }

        void Sharpness()
        {
            var sliderBox=Box(root,"FSRSharpness",39,60,184,22);
            var label=Label(sliderBox,"Value",-42,0,99);
            var track=Box(sliderBox,"Track",50,0,82,20);
            Paint(track,new Color(0,0,0,.01f));
            Paint(Box(track,"Line",0,0,82,3),Color.white);
            var knob=Box(track,"Handle",0,0,10,-4);
            var slider=sliderBox.gameObject.AddComponent<Slider>();
            slider.targetGraphic=Paint(knob,new Color(1,.38f,0));
            slider.handleRect=knob;
            slider.onValueChanged.AddListener(v=>Set(plugin.sharpness,v));
            refresh+=()=>{
                float v=Read(plugin.sharpness);
                slider.SetValueWithoutNotify(v);
                label.text="Sharp "+Mathf.RoundToInt(v*100)+"%";
            };
        }

        internal void Build()
        {
            if(AccessTools.Method(typeof(IngamePlayerSettings),"SetChangesNotAppliedTextVisible")==null) throw new MissingMethodException();
            var title=Parent.Find("Headers/Graphics").GetComponent<TMP_Text>();
            font=title.font;
            foreach(string name in new[]{"FramerateCap","FullscreenMode","MotionBlur","PixelRes","Headers/Graphics"})
            {
                var obj=Parent.Find(name).gameObject;
                if(obj.activeSelf) hidden.Add(obj);
            }
            root=Box(Parent,"LethalOptimizer",0,0,0,0);
            root.SetSiblingIndex(Parent.Find("FramerateCap").GetSiblingIndex());
            var header=Label(root,"Title",39,235,190);
            header.text="LETHALOPTIMIZER";
            header.fontSizeMax=23;
            header.color=title.color;
            Cycle(plugin.preset,"Preset",39,141,v=>(Preset)(((int)v+1)%4));
            Cycle(plugin.scalePreset,"Resolution",39,114,v=>Sections.Choices[(Array.IndexOf(Sections.Choices,v)+1)%Sections.Choices.Length]);
            string State(bool b)=>b?"ON":"OFF";
            Cycle(plugin.enableFsr,"AMD FSR 1",39,87,v=>!v,v=>!v && Read(plugin.autoFsr)?"AUTO":State(v));
            Sharpness();
            Cycle(plugin.disableSync,"VSync",256,203,v=>!v,v=>State(!v));
            Cycle(plugin.maxFps,"FPS",256,176,Policy.NextCap,v=>v==0?"Unlimited":v.ToString());
            Cycle(plugin.exteriorGroup,"Exterior",256,149,v=>!v,State);
            Cycle(plugin.shipGroup,"Ship",256,122,v=>!v,State);
            Cycle(plugin.key,"Overlay",256,95,v=>v==Key.None?Key.F10:Key.None,v=>v==Key.None?"OFF":v.ToString());
            foreach(var obj in hidden) obj.SetActive(false);
            // Only relocate the known layout that overlaps Arachnophobia Mode.
            var mods=Parent.Find("Mod Settings Container(Clone)");
            if(mods && mods.Find("Open Mod Settings Button") &&
               (mods.localPosition-new Vector3(-57.86f,45.71f,0)).sqrMagnitude<.01f)
            {
                movedContainer=mods;
                originalPosition=mods.localPosition;
                mods.localPosition-=Vector3.right*214;
            }
        }
    }
}