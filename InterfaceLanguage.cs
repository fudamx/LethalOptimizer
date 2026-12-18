using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<string> language;
    bool Ru=>language?.Value=="Русский";
    void InitLanguage()
    {
        language=Config.Bind(Sections.Quick,"Language","English",new ConfigDescription(
            "Interface language. Names and terminal commands are unchanged.",
            new AcceptableValueList<string>("English","Русский")));
        language.SettingChanged+=LanguageChanged;
        try
        {
            hooks.Patch(AccessTools.Method(typeof(TextMeshProUGUI),"OnEnable"),
                postfix:new HarmonyMethod(typeof(Plugin),nameof(EnableCaption)));
            var type=AccessTools.TypeByName("LethalTrauma.TraumaHud");
            if(type!=null && AccessTools.DeclaredMethod(type,"Label") is { } labelMethod)
                hooks.Patch(labelMethod,prefix:new HarmonyMethod(typeof(Plugin),nameof(TraumaCaption)));
        }
        catch(Exception e){Logger.LogWarning("Optional interface labels: "+e.Message);}
    }
    void LanguageChanged(object sender,EventArgs e)
    {
        foreach(var t in UnityEngine.Object.FindObjectsByType<TextMeshProUGUI>(FindObjectsSortMode.None))
            EnableCaption(t);
    }
    static void TraumaCaption(ref string __4)
    {
        if(current && current.Ru && __4!=null) __4=Caption.Medical(__4);
    }

    TMP_FontAsset cyrillic;
    static void EnableCaption(TextMeshProUGUI __instance)
    {
        if(!current || !__instance) return;
        var t=__instance;
        if(t.textPreprocessor is Caption owned)
        {
            if(current.Ru) return;
            t.textPreprocessor=null;
            if(owned.original && t.font==current.cyrillic)
            {
                t.font=owned.original;
                t.fontSharedMaterial=owned.material;
            }
            t.SetAllDirty();
            return;
        }
        if(!current.Ru || t.textPreprocessor!=null) return;
        bool vitals=t.name=="LT vitals";
        bool prompt=t.name.StartsWith("ControlTip",StringComparison.Ordinal) ||
            t.name is "CursorTip" or "CursorTipText" or "TipLeft1" or "PlacingObjectTip" or "TipText";
        if(!vitals && !prompt)
        {
            bool menu=false;
            for(var p=t.transform.parent;p;p=p.parent)
            {
                if(p.name is "OptimizerHost" or "ConfigMenu(Clone)" or "Mod Settings Container(Clone)" or "Terminal" or "PlayerList") return;
                if(p.name is "SettingsPanel" or "MainButtons" or "MenuContainer" or "QuickMenu" or "InitScene") menu=true;
            }
            if(!menu || (!Caption.Known(t.text) && t.transform.parent?.name!="Control Label")) return;
        }
        var caption=new Caption(vitals,prompt);
        if(t.font && !t.font.HasCharacter('Я'))
        {
            if(!current.cyrillic)
                foreach(var font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                    if(font && font.HasCharacter('Я')) {current.cyrillic=font;break;}
            if(current.cyrillic)
            {
                caption.original=t.font;
                caption.material=t.fontSharedMaterial;
                t.font=current.cyrillic;
            }
        }
        t.textPreprocessor=caption;
        t.SetAllDirty();
    }

    sealed class Caption:ITextPreprocessor
    {
        internal TMP_FontAsset original;
        internal Material material;
        readonly bool vitals,prompt;
        internal Caption(bool lt,bool hud){vitals=lt;prompt=hud;}
        static readonly Dictionary<string,string> words=new(StringComparer.OrdinalIgnoreCase)
        {
            ["ONLINE"]="ПО СЕТИ",["LAN"]="LAN",["Host LAN Server"]="Создать сервер LAN",
            ["Host"]="Создать игру",["Join LAN session"]="Игра по сети",["Join a crew"]="Найти команду",
            ["Settings"]="Настройки",["Credits"]="Авторы",["Quit"]="Выйти",["Resume"]="Продолжить",
            ["Invite friends"]="Пригласить друзей",["Disconnect"]="Отключиться",["Back"]="Назад",
            ["(Launched in LAN mode)"]="(Локальная сеть)",["Host public lobby"]="Открытое лобби",
            ["Local-only"]="Локально",["Allow remote connections"]="Разрешить внешние подключения",
            ["Save File"]="Сохранение",["Confirm"]="Подтвердить",["Discard"]="Отменить",
            ["Confirm changes?"]="Сохранить изменения?",["Unconfirmed changes!"]="Изменения не сохранены!",
            ["DISPLAY"]="ЭКРАН",["GRAPHICS"]="ГРАФИКА",["ACCESSIBILITY"]="ДОСТУПНОСТЬ",
            ["CONTROLS"]="УПРАВЛЕНИЕ",["REMAP CONTROLS"]="УПРАВЛЕНИЕ",
            ["Set to defaults"]="Сбросить",["Reset all to default"]="Сбросить всё",["Confirm changes"]="Применить",
            ["Change keybinds"]="Назначение клавиш",["Push to talk"]="Говорить",["Waiting for input"]="Ожидание ввода",
            ["Look sensitivity"]="Чувствительность",["Invert Y-Axis"]="Инверсия Y",["Master volume"]="Громкость",
            ["Gamma/Brightness"]="Гамма и яркость",["Head Bobbing"]="Качание головы",["Toggle Sprint"]="Переключать бег",
            ["Arachnophobia Mode"]="Арахнофобия",["Frame rate cap"]="Лимит FPS",["Display mode"]="Режим экрана",
            ["Terrain / Grass Detail"]="Детализация травы",["Motion Blur"]="Размытие движения",
            ["Pixel Resolution"]="Разрешение",["Indirect lighting"]="Непрямой свет",["Flip Screen Horizontally"]="Отразить экран",
            ["Walk forward"]="Вперёд",["Walk back"]="Назад",["Walk left"]="Влево",["Walk right"]="Вправо",
            ["Move forward"]="Вперёд",["Move backward"]="Назад",["Move left"]="Влево",["Move right"]="Вправо",
            ["Jump"]="Прыжок",["Walk"]="Ходьба",["Sprint"]="Бег",["Scan"]="Сканер",["Crouch"]="Присесть",
            ["Interact"]="Взаимодействие",["Grab"]="Взять",["Drop"]="Бросить",["Use"]="Использовать",
            ["Open"]="Открыть",["Close"]="Закрыть",["Enter"]="Войти",["Exit"]="Выйти",["Climb"]="Подняться",
            ["Start ship"]="Запустить корабль",["Land ship"]="Приземлиться",["Access terminal"]="Открыть терминал",
            ["Use terminal"]="Использовать терминал",["Open door"]="Открыть дверь",["Close door"]="Закрыть дверь",
            ["Critical injury"]="Тяжёлая травма",["Pick up"]="Поднять",["Store"]="Убрать",["Rotate"]="Повернуть",
            ["Use ladder"]="Использовать лестницу",["Open ship doors"]="Открыть двери",
            ["Close ship doors"]="Закрыть двери",["Switch light"]="Переключить свет",
            ["Turn on"]="Включить",["Turn off"]="Выключить",["Grab object"]="Взять предмет",
            ["Drop item"]="Бросить предмет",["Toggle light"]="Переключить свет",
            ["Hold"]="Удерживать",["Switch item"]="Сменить предмет",["Inspect"]="Осмотреть"
        };
        static readonly Dictionary<string,string> health=new()
        {
            ["UNCONSCIOUS"]="БЕЗ СОЗНАНИЯ",["Unconscious"]="Без сознания",["Healthy"]="Здоров",
            ["Light bleeding"]="Слабое кровотечение",["Heavy bleeding"]="Сильное кровотечение",
            ["Left arm"]="Левая рука",["Right arm"]="Правая рука",["Left leg"]="Левая нога",["Right leg"]="Правая нога",
            ["Fracture"]="Перелом",["Bleeding"]="Кровотечение",["Severed"]="Отсечено",["Splinted"]="Шина",
            ["No injuries"]="Травм нет",["No vital signs"]="Нет пульса",["Evacuate to ship"]="На корабль",
            ["Internal bleeding / return to ship"]="Внутреннее кровотечение",["Aim at patient to assist"]="Наведите на пациента",
            ["Aim away to treat yourself"]="Отведите взгляд для самолечения",["Use held supply"]="Применить предмет",
            ["Missing"]="Утрачено",["Broken"]="Перелом",["BROKEN"]="ПЕРЕЛОМ",["SPLINTED"]="ШИНА",
            ["Prosthetic"]="Протез",["Neck"]="Шея",["Eye"]="Глаз",["Ear"]="Ухо",["Pelvis"]="Таз",
            ["Ribs"]="Рёбра",["Lung"]="Лёгкое",["Concussion"]="Сотрясение",["Internal"]="Внутреннее",
            ["Ship treatment"]="Лечение",["Treating / stand still"]="Лечение / не двигайтесь",
            ["Wounds and fractures treated"]="Травмы обработаны",["Limbs restored in orbit"]="Конечности восстановлены",
            ["Oxygen reserve ready"]="Кислород готов",["Blood restored"]="Кровь восполнена",
            ["Conscious again"]="В сознании",["Bleeding stopped"]="Кровотечение остановлено",
            ["Dressing applied"]="Повязка наложена",["Splint applied"]="Шина наложена",
            ["Prosthesis attached"]="Протез установлен",["Rest / temporary symptoms"]="Отдых / временные симптомы",
            ["Return to ship for treatment"]="На корабль для лечения",["Injured"]="Ранен",
            ["INHALE"]="ВДОХ",["BLINK"]="МИГНУТЬ",["Air"]="Воздух",["Pulse"]="Пульс",
            ["Revive"]="Оживить",["Inspect"]="Осмотр",["Close"]="Закрыть",["Drag"]="Тащить",
            ["Head"]="Голова",["Chest"]="Грудь",["Abdomen"]="Живот",["Air restored"]="Дыхание восстановлено"
        };
        internal static string Medical(string s)
        {
            if(health.TryGetValue(s,out var value)) return value;
            if(s.StartsWith("Air ",StringComparison.Ordinal)||s.StartsWith("HOLD ",StringComparison.Ordinal)||
               s.StartsWith("Pulse ",StringComparison.Ordinal)||s.StartsWith("Blood ",StringComparison.Ordinal))
                return s.Replace("Air ","Воздух ").Replace("HOLD ","ПАУЗА ").Replace("Blink ","Миг ")
                    .Replace("Ready","Готов").Replace("Pulse ","Пульс ").Replace("out of air","нет воздуха")
                    .Replace("blood loss","потеря крови").Replace("cardiac arrest","остановка сердца")
                    .Replace("Blood ","Кровь ").Replace("Pain ","Боль ").Replace("Shock ","Шок ");
            return s;
        }
        internal static bool Known(string s)=>!string.IsNullOrEmpty(s) && words.ContainsKey(s.Trim(' ','>','[',']',':','\n'));
        public string PreprocessText(string s)
        {
            if(string.IsNullOrEmpty(s)) return s;
            if(vitals) return Medical(s);
            int i=prompt?s.IndexOf(':'):-1;
            var key=(i<0?s:s.Substring(0,i)).Trim(' ','>','[',']',':','\n');
            return words.TryGetValue(key,out var translated)?s.Substring(0,s.IndexOf(key,StringComparison.Ordinal))+translated+
                s.Substring(s.IndexOf(key,StringComparison.Ordinal)+key.Length):s;
        }
    }
}
