using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    bool saveChanges;
    partial void BeginLayout()
    {
        saveChanges=Config.SaveOnConfigSet;
        Config.SaveOnConfigSet=false;
        // BepInEx 5 parses all unbound settings before Awake. Remap the raw
        // values before Bind so legacy names never reach the new converters.
        var prop=typeof(ConfigFile).GetProperty("OrphanedEntries",BindingFlags.Instance|BindingFlags.NonPublic);
        if(prop?.GetValue(Config) is not IDictionary<ConfigDefinition,string> entries)
        {
            Logger.LogWarning("Cannot migrate this BepInEx version. Leaving the original file untouched.");
            saveChanges=false;
            return;
        }
        var floorKey=new ConfigDefinition("Graphics","FacilityFloorStyle");
        if(entries.TryGetValue(floorKey,out var floor)) entries[floorKey]=Presets.UpgradeFloor(floor);
        var old=new ConfigDefinition("Resolution","ResolutionScalePreset");
        var mode=new ConfigDefinition(Sections.Quick,"ResolutionPreset");
        if(entries.TryGetValue(old,out var raw))
        {
            if(!entries.ContainsKey(mode))
            {
                var legacy=Sections.Legacy(raw);
                entries[mode]=legacy.mode;
                var custom=new ConfigDefinition(Sections.Quick,"CustomRenderScale");
                if(legacy.factor!=null && !entries.ContainsKey(custom)) entries[custom]=legacy.factor;
                if((raw=="Low_60" || raw=="Medium_75") &&
                   (!entries.TryGetValue(new ConfigDefinition("Upscaling","AutoFSR1"),out var auto) || auto=="true"))
                    entries[new ConfigDefinition("Upscaling","EnableFSR1")]="true";
            }
            entries.Remove(old);
        }
        foreach(var pair in entries.ToArray())
        {
            var key=pair.Key;
            if(key.Section.Length==0 || (char.IsDigit(key.Section[0]) && key.Section!=Sections.World)) continue;
            if(key.Section==Sections.World && Sections.Group(key.Section,key.Key)!="Graphics") continue;
            var target=new ConfigDefinition(Sections.Group(key.Section,key.Key),key.Section=="Overlay" && key.Key=="Key"?"ShowOverlayHotkey":key.Key);
            if(target.Equals(key)) continue;
            if(!entries.ContainsKey(target)) entries.Add(target,pair.Value);
            entries.Remove(key);
        }
    }

    partial void FinishLayout()
    {
        Config.SaveOnConfigSet=saveChanges;
        if(saveChanges) Config.Save();
    }

    // Register the same controls LethalConfig would generate, in section order.
    // Older versions can still discover the ConfigFile through automatic scanning.
    void RegisterMenu()
    {
        try
        {
            var manager=Type.GetType("LethalConfig.LethalConfigManager, LethalConfig");
            if(manager==null) return;
            var asm=manager.Assembly;
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
            var make=asm.GetType("LethalConfig.AutoConfig.AutoConfigGenerator")?.GetMethod("GenerateConfigForEntry",flags);
            var item=asm.GetType("LethalConfig.ConfigItems.BaseConfigItem");
            if(make==null || item==null) return;
            var add=manager.GetMethod("AddConfigItem",new[]{item,typeof(Assembly)});
            if(add==null) return;
            var options=item.GetProperty("Options",flags);
            var entries=(IEnumerable<KeyValuePair<ConfigDefinition,ConfigEntryBase>>)Config;
            foreach(var pair in entries.OrderBy(p=>p.Key.Section,StringComparer.Ordinal).ThenBy(p=>Priority(p.Key.Key)))
            {
                var control=make.Invoke(null,new object[]{pair.Value});
                if(control==null) continue;
                var settings=options?.GetValue(control);
                if(pair.Key.Section is Sections.Quick or Sections.Rate or Sections.Diagnostics || pair.Key.Key=="OptimizeImmersiveEntrance")
                    settings?.GetType().GetProperty("RequiresRestart",flags)?.SetValue(settings,false);
                add.Invoke(null,new[]{control,typeof(Plugin).Assembly});
            }
        }
        catch(Exception ex){ Logger.LogWarning("LethalConfig fallback: "+ex.GetBaseException().Message); }
    }

    static int Priority(string key)=>key switch
    {
        "Preset"=>0,
        "ResolutionPreset"=>1,
        "EnableFSR1"=>2,
        "FSRSharpness"=>3,
        "CustomRenderScale"=>4,
        "Enabled"=>5,
        "AutoFSR1"=>6,
        "DisableVSync"=>7,
        "MaxFPS"=>8,
        "LowLatencyMode"=>9,
        "MaxActiveShadowLights"=>10,
        "EnableOnDemandShadows"=>11,
        "FullDistantLightCulling"=>12,
        "PreserveEntranceFanAtmosphere"=>13,
        "EnablePortalRoomCulling"=>14,
        "EnablePortalLightAndParticleCulling"=>15,
        "CombineRoomStaticMeshes"=>16,
        "EnableSpatialChunkCombining"=>17,
        "ExteriorCullingInsideFactory"=>18,
        "ShowOverlayHotkey"=>19,
        "OverlayPosition"=>20,
        "OverlayFontSize"=>21,
        _=>100
    };
}
