using BepInEx.Configuration;
using UnityEngine;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    sealed partial class SettingsView
    {
        void VisualPage()
        {
            var profile=plugin.graphicsPreset;
            bool Effective(ConfigEntry<bool> e)=>Presets.Visual(Read(profile),Read(e),e==plugin.anisotropic || e==plugin.darkDoorGlass);
            SpatialAA CurrentAA()=>Presets.Edges(Read(profile),Read(plugin.spatialAA));
            FloorStyle Style()=>Presets.Floor(Read(profile),Read(plugin.paving));
            void Customize()
            {
                if(Read(profile)==VisualPreset.Custom) return;
                foreach(var e in new[]{plugin.anisotropic,plugin.detailMap,plugin.contactShadows,plugin.gtao,plugin.reflections,plugin.qualityFog,plugin.filmic,plugin.sway,plugin.smoke,plugin.dustMotes,plugin.panels,plugin.reflectiveWater,plugin.wetBlood,plugin.darkDoorGlass,plugin.preserveFan})
                    draft[e]=Effective(e);
                draft[plugin.paving]=Style();
                draft[plugin.spatialAA]=CurrentAA();
                draft[profile]=VisualPreset.Custom;
            }
            void Option(ConfigEntry<bool> e,string title,string hint)=>
                Switch(e.Definition.Key,title,3,0,hint,()=>Effective(e),()=>{ Customize(); Set(e,!Read(e)); });

            Select(profile,"Профиль графики",3,"Crisp улучшает чёткость. Atmospheric добавляет тени, туман и отражения.",
                new[]{VisualPreset.Vanilla,VisualPreset.Crisp,VisualPreset.Atmospheric,VisualPreset.Custom},v=>v.ToString());
            Option(plugin.anisotropic,"Анизотропия 16x","Сохраняет детали пола и решёток при взгляде под углом.");
            Option(plugin.detailMap,"Микрорельеф","Добавляет мелкие царапины на однотонные поверхности комплекса.");
            Option(plugin.contactShadows,"Контактные тени","Короткие тени в местах касания предметов с полом.");
            Option(plugin.gtao,"Затенение GTAO","Мягко затемняет стыки стен и пола в радиусе 65 см.");
            Option(plugin.reflections,"Отражения SSR","Отражает видимые объекты на гладком металле. Требуется поддержка SSR.");
            Option(plugin.sway,"Подвесные лампы","Бег и взрывы раскачивают плафон вместе с лучом света.");
            Option(plugin.smoke,"Неоднородный туман / дым в воздухе","В лучах света медленно плывут клубы дыма. Требуется объёмный туман высокого качества.");
            Option(plugin.dustMotes,"Пыль в воздухе","В лучах фонаря и ламп на корабле и в комплексе видны пылинки.");
            Option(plugin.panels,"Стены корабля","Полуматовая обшивка и глянцевый пол при включённом SSR.");
            Option(plugin.reflectiveWater,"Отражения на воде","Включает отражения на совместимой воде при активном SSR.");
            Option(plugin.wetBlood,"Влажная кровь","Добавляет блики на лужах и брызгах крови при включённом SSR.");
            Select(plugin.paving,"Пол комплекса",3,"Исходное покрытие или старый бетон с трещинами и влажными пятнами.",
                new[]{FloorStyle.Vanilla,FloorStyle.OldConcrete},
                v=>v==FloorStyle.OldConcrete ? (Russian?"Старый бетон":"Old concrete") : (Russian?"Исходный":"Vanilla"),Style,Customize);
            Option(plugin.qualityFog,"Объёмный туман","Уточняет сетку тумана и рассеивание света в лучах фонаря.");
            Option(plugin.filmic,"Свечение ламп","Смягчает яркие источники света и сохраняет нейтральные полутона.");
            Select(plugin.spatialAA,"Сглаживание",3,"SMAA сглаживает края без смешивания соседних кадров.",
                new[]{SpatialAA.Vanilla,SpatialAA.Off,SpatialAA.SMAA},v=>v==SpatialAA.Off?L("ВЫКЛ"):v.ToString(),CurrentAA,Customize);
            Option(plugin.darkDoorGlass,"Тёмное стекло дверей","Убирает яркий синий оттенок у стёкол внутренних дверей.");
            Option(plugin.preserveFan,"Вентилятор у входа","Сохраняет плавное вращение лопастей и их динамические тени.");
        }

        void VisualBadge(string key)
        {
            bool cost=key is "GraphicsPreset" or "EnableContactShadows" or "EnhanceFlatMaterialsWithDetailMap" or "AntiAliasingMode";
            impact.text=cost ? (Russian?"-1..3 FPS · УЛУЧШЕНИЕ ГРАФИКИ":"-1..3 FPS · VISUAL UPGRADE")
                             : (Russian?"0 FPS · КАЧЕСТВО":"0 FPS · QUALITY");
            if(key is "GraphicsPreset" or "EnableScreenSpaceReflections" or "ReflectiveWaterSurfaces" or "HighQualityVolumetricFog" or "EnableAmbientOcclusionGTAO" or "EnableFilmicLightBloom")
            {
                cost=true;
                bool heavy=key is "GraphicsPreset" or "EnableScreenSpaceReflections" or "ReflectiveWaterSurfaces" or "HighQualityVolumetricFog";
                impact.text=heavy?(Russian?"-FPS · ВЫСОКАЯ НАГРУЗКА":"-FPS · HIGH GPU COST")
                                 :(Russian?"-FPS · СРЕДНЯЯ НАГРУЗКА":"-FPS · MEDIUM GPU COST");
            }
            if(key is "SwayingCeilingLamps" or "ReflectiveShipWalls" or "ReflectiveBloodDecals" or "FacilityFloorStyle")
            {
                cost=key=="SwayingCeilingLamps";
                impact.text=cost?(Russian?"-FPS · ДИНАМИЧЕСКИЕ ТЕНИ":"-FPS · DYNAMIC SHADOWS"):(Russian?"КАЧЕСТВО · МАТЕРИАЛЫ":"QUALITY · MATERIALS");
            }
            if(key=="PatchyVolumetricSmoke") impact.text=Russian?"GPU · ЛОКАЛЬНЫЙ ТУМАН":"GPU · LOCAL FOG";
            if(key=="AtmosphericDustMotes") impact.text=Russian?"КАЧЕСТВО · ЧАСТИЦЫ":"QUALITY · PARTICLES";
            impact.color=cost?new Color32(255,199,83,255):cream;
        }
    }
}
