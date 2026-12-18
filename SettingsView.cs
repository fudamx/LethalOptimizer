using System;
using UnityEngine.EventSystems;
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
        InitLanguage();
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
            After(typeof(SettingsOption),"OnDisable",nameof(MenuClosed));
            After(typeof(SettingsOption),"OnEnable",nameof(MenuOpened));
        }
        catch(Exception e) { Logger.LogWarning("Settings integration: "+e.Message); }
    }

    static void SettingsApplied()
    {
        if(!current || !current.isActiveAndEnabled) return;
        current.PinPrimary();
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
        if(current.menuUI.StockMode) return;
        try { current.menuUI.Open(); }
        catch(Exception e)
        {
            current.menuUI.Remove();
            current.menuUI=null;
            current.Logger.LogWarning("Keeping stock settings: "+e);
        }
    }

    static void MenuClosed(SettingsOption __instance)
    {
        if(current && __instance.optionType==SettingsOptionType.TerrainGrass && current.menuUI?.Parent==__instance.transform.parent)
        {
            if(__instance.transform.parent.gameObject.activeInHierarchy) return;
            current.menuUI.StockMode=false;
            current.menuUI.Close();
        }
    }

    sealed partial class SettingsView
    {
        readonly Plugin plugin;
        internal readonly Transform Parent;
        readonly Dictionary<ConfigEntryBase,object> draft=new();
        readonly Action<bool> markChanged;
        RectTransform root;
        TMP_FontAsset font;
        internal bool StockMode;
        readonly Dictionary<Transform,Vector3> moved=new();
        RectTransform shell;
        SettingsSession session;
        RectTransform viewport;
        ScrollRect scroll;
        CanvasGroup opacity;
        Coroutine motion;
        bool blocked;
        RectTransform content;
        void Animate(bool opening)
        {
            if(motion!=null) session.StopCoroutine(motion);
            motion=session.StartCoroutine(Reveal(opening));
        }
        System.Collections.IEnumerator Reveal(bool opening)
        {
            for(float elapsed=0;elapsed<.14f;elapsed+=Time.unscaledDeltaTime)
            {
                float t=Mathf.Clamp01(elapsed/.14f);
                float left=(1-t)*(1-t);
                opacity.alpha=1-left;
                content.localPosition=Vector3.right*(left*12);
                yield return null;
            }
            content.localPosition=Vector3.zero;
            opacity.alpha=1;
            motion=null;
        }
        void Modal(bool visible)
        {
            blocked=visible;
            if(visible) Close();
            else if(Parent && Parent.gameObject.activeInHierarchy)
            {
                if(StockMode) backToTabs.gameObject.SetActive(true);
                else Open();
            }
        }
        void Launch(Button button)
        {
            button.onClick.Invoke();
            session.Check();
        }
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

        internal void Refresh()
        {
            if(!root || !root.gameObject.activeInHierarchy) return;
            refresh?.Invoke();
            status.text=draft.Count>0 || IngamePlayerSettings.Instance.changesNotApplied?L("ИЗМЕНЕНИЯ НЕ СОХРАНЕНЫ"):"LETHAL OPTIMIZER  /  2.10.0";
        }
        internal void Clear() { bool redraw=draft.ContainsKey(plugin.language); draft.Clear(); if(redraw && root && root.gameObject.activeInHierarchy) Show(page); else Refresh(); }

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

        Sprite border;
        AudioSource audio;
        AudioClip hover,click;
        TextMeshProUGUI impact,description,subject,status;
        TerminalInk preview;
        RectTransform list,popup,backToTabs;
        readonly List<TerminalInk> tabs=new();
        readonly List<TMP_Text> names=new();
        readonly List<Action> hints=new();
        int page;
        static readonly Color orange=new Color32(255,90,31,255), cream=new Color32(245,230,211,255),
            dark=new Color32(26,6,6,255), red=new Color32(59,11,11,255), edge=new Color32(175,76,45,255);

        internal void Remove()
        {
            foreach(var pair in moved)
                if(pair.Key && pair.Key.localPosition==pair.Value-Vector3.right*214) pair.Key.localPosition=pair.Value;
            if(session) {session.modal=null;session.enabled=false;}
            Cover(false);
            if(shell) Destroy(shell.gameObject);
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
        static Image Paint(RectTransform rect, Color color,bool target=false)
        {
            var image=rect.gameObject.AddComponent<Image>();
            image.color=color;
            image.raycastTarget=target;
            return image;
        }
        void Frame(RectTransform rect, Color tint)
        {
            var img=Paint(Box(rect,"Frame",0,0,rect.rect.width,rect.rect.height),tint);
            img.sprite=border;
            img.type=Image.Type.Sliced;
            img.fillCenter=false;
            img.pixelsPerUnitMultiplier=4;
        }
        TextMeshProUGUI TextAt(Transform parent,string text,float x,float y,float w,float size=17,
            bool center=false,float h=24)
        {
            var t=Box(parent,"Label",x,y,w,h).gameObject.AddComponent<TextMeshProUGUI>();
            t.font=font;
            t.raycastTarget=false;
            t.alignment=center?TextAlignmentOptions.Center:TextAlignmentOptions.MidlineLeft;
            t.enableAutoSizing=true;
            t.fontSizeMin=11;
            t.fontSizeMax=size;
            t.enableWordWrapping=h>30;
            t.text=L(text);
            t.color=cream;
            return t;
        }
        void Sound(AudioClip clip) { if(audio && audio.isActiveAndEnabled && clip) audio.PlayOneShot(clip,.45f); }

        void Focus(RectTransform rect,Action show)
        {
            var focus=rect.gameObject.AddComponent<MenuFocus>();
            focus.show=()=>{show();Sound(hover);};
        }
        Button Click(RectTransform rect,Action action,bool fill=true)
        {
            var button=rect.gameObject.AddComponent<Button>();
            button.transition=Selectable.Transition.None;
            if(fill)
            {
                if(!rect.TryGetComponent<MenuFocus>(out var focus)) focus=rect.gameObject.AddComponent<MenuFocus>();
                focus.normal=red;
                focus.background=Paint(rect,red,true);
                button.targetGraphic=focus.background;
            }
            button.onClick.AddListener(()=>{Sound(click);action();});
            return button;
        }
        void Command(RectTransform parent,string name,string text,float x,float y,float width,Action action)
        {
            var rect=Box(parent,name,x,y,width,31);
            Click(rect,action);
            Frame(rect,orange);
            var focus=rect.GetComponent<MenuFocus>();
            focus.normal=name=="Apply"?new Color32(152,43,12,255):new Color32(92,23,10,255);
            focus.background.color=focus.normal;
            TextAt(rect,text,0,0,width-10,18,true).color=cream;
        }

        void HidePopup()
        {
            if(!popup) return;
            popup.gameObject.SetActive(false);
            Destroy(popup.gameObject);
            popup=null;
        }
        internal void Close()
        {
            HidePopup();
            if(motion!=null && session) session.StopCoroutine(motion);
            motion=null;
            Cover(false);
            if(root) root.gameObject.SetActive(false);
            if(backToTabs) backToTabs.gameObject.SetActive(false);
        }
        internal void Open()
        {
            if(!root) return;
            session.Begin(Parent);
            if(blocked) return;
            StockMode=false;
            backToTabs.gameObject.SetActive(false);
            Cover(true);
            root.gameObject.SetActive(true);
            Show(page,true);
        }
        void Native(Button source=null)
        {
            StockMode=true;
            Close();
            backToTabs.gameObject.SetActive(true);
            if(source)
            {
                Launch(source);
            }
        }

        internal void Build()
        {
            font=Parent.Find("Headers/Graphics").GetComponent<TMP_Text>().font;
            if(!font || !font.HasCharacter('Я')) throw new InvalidOperationException("Missing Cyrillic font");
            foreach(var img in Parent.GetComponentsInChildren<Image>(true))
            {
                if(!img.sprite) continue;
                if(img.sprite.name=="DialogueBoxSimple") border=img.sprite;
            }
            foreach(var clip in Resources.FindObjectsOfTypeAll<AudioClip>())
            {
                if(clip.name=="HoverSFX") hover=clip;
                if(clip.name=="ButtonPress2") click=clip;
            }
            var mods=Parent.Find("Mod Settings Container(Clone)");
            if(mods && mods.Find("Open Mod Settings Button") &&
               (mods.localPosition-new Vector3(-57.86f,45.71f,0)).sqrMagnitude<.01f)
            {
                foreach(string part in new[]{"Open Mod Settings Button","Mod Settings Header"})
                {
                    var item=mods.Find(part);
                    if(!item) continue;
                    moved.Add(item,item.localPosition);
                    item.localPosition-=Vector3.right*214;
                }

            }
            shell=Box(Parent,"OptimizerHost",0,0,0,0);
            session=shell.gameObject.AddComponent<SettingsSession>();
            session.modal=Modal;
            var keys=Parent.Find("KeybindsPanel");
            if(keys)
            {
                shell.SetSiblingIndex(keys.GetSiblingIndex());
                var backing=Box(shell,"KeybindBackdrop",-60,44,2400,1600);
                Paint(backing,new Color32(15,3,3,255),true);
                session.keyBackdrop=backing.gameObject;
                session.keyBackdrop.SetActive(false);
            }
            backToTabs=Box(shell,"ReturnToOptimizer",-210,255,170,32);
            Command(backToTabs,"Return","< ОПТИМИЗАТОР",0,0,170,Open);
            backToTabs.gameObject.SetActive(false);
            root=Box(shell,"LethalOptimizer",-60,44,910,518);

            Paint(root,new Color32(15,3,3,255),true);
            audio=root.gameObject.AddComponent<AudioSource>();
            audio.playOnAwake=false;
            audio.ignoreListenerPause=true;
            var body=Box(root,"Console",0,-17,852,416);
            Paint(body,dark);
            Frame(body,edge);

            int[] widths={103,146,170,178,139,116};
            float left=-426;
            for(int i=0;i<labels.Length;i++)
            {
                if(i==1) left+=widths[5];
                if(i==5) left=-426+widths[0];
                int n=i,w=widths[i];
                var tab=Box(root,"Tab"+i,left+w*.5f,209,w-2,36);
                left+=w;
                var icon=tab.gameObject.AddComponent<TerminalInk>();
                icon.tab=true;
                icon.diagram=i;
                tabs.Add(icon);
                names.Add(TextAt(tab,labels[i],11,0,w-42,17,true));
                Click(tab,()=>Show(n),false);
                names[n].enableAutoSizing=false;
                names[n].fontSize=13;
                Focus(tab,()=>{});
                tab.GetComponent<MenuFocus>().tab=icon;
            }
            Paint(Box(root,"Rule",0,190,850,3),orange);
            content=Box(root,"Content",0,0,852,372);
            opacity=content.gameObject.AddComponent<CanvasGroup>();
            BuildScroll();
            var view=Box(content,"Preview",231,68,353,202);
            Paint(view,new Color32(35,7,7,255));
            Frame(view,edge);
            subject=TextAt(view,"",0,79,328,18);
            subject.color=orange;
            preview=Box(view,"Schematic",0,-12,320,156).gameObject.AddComponent<TerminalInk>();
            preview.raycastTarget=false;
            BuildComparison(view);
            var card=Box(content,"Impact",231,-101,353,121);
            Paint(card,red);
            Frame(card,edge);
            impact=TextAt(card,"",0,32,325,20);
            impact.fontStyle=FontStyles.Bold;
            description=TextAt(card,"",0,-15,325,17,false,65);
            Paint(Box(root,"Rule",0,-176,816,1),edge);
            status=TextAt(root,"",-72,-200,328,15,true);
            Command(root,"Cancel","< НАЗАД",-326,-200,160,()=>Parent.Find("BackButton").GetComponent<Button>().onClick.Invoke());
            Command(root,"Apply","ПРИМЕНИТЬ ИЗМЕНЕНИЯ >",240,-200,278,()=>{
                Parent.Find("Confirm").GetComponent<Button>().onClick.Invoke();
                if(root) Refresh();
            });
        }

        void BuildScroll()
        {
            var area=Box(content,"Scroll",-179,4,460,332);
            scroll=area.gameObject.AddComponent<ScrollRect>();
            viewport=Box(area,"Viewport",-8,0,442,332);
            Paint(viewport,Color.clear,true);
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll.viewport=viewport;
            scroll.horizontal=false;
            scroll.vertical=true;
            scroll.movementType=ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity=38;
            scroll.inertia=false;
            var rail=Box(area,"Scrollbar",223,0,12,332);
            Paint(rail,red,true);
            var grip=Box(rail,"Grip",0,0,0,0);
            var bar=rail.gameObject.AddComponent<Scrollbar>();
            bar.transition=Selectable.Transition.None;
            bar.targetGraphic=Paint(grip,orange,true);
            bar.handleRect=grip;
            bar.direction=Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar=bar;
            scroll.verticalScrollbarVisibility=ScrollRect.ScrollbarVisibility.AutoHide;
        }

        void Show(int index,bool opening=false)
        {
            HidePopup();
            page=index;
            LocalButtons();
            if(list) {list.gameObject.SetActive(false);Destroy(list.gameObject);}
            refresh=null;
            hints.Clear();
            list=Box(viewport,"Controls",0,0,442,332);
            list.pivot=new Vector2(.5f,1);
            list.anchorMin=list.anchorMax=new Vector2(.5f,1);
            list.anchoredPosition=Vector2.zero;
            scroll.content=list;
            for(int i=0;i<tabs.Count;i++)
            {
                tabs[i].selected=i==index;
                tabs[i].SetVerticesDirty();
                names[i].color=i==index?cream:new Color32(218,175,148,255);
                names[i].text=L(labels[i]);
            }
            switch(index)
            {
                case 0: General();break;
                case 1: World();break;
                case 2: Ship();break;
                case 3: Mods();break;
                case 4: Game();break;
                case 5: VisualPage();break;
            }
            scroll.StopMovement();
            hints[0]();
            Animate(opening);
            Refresh();
        }

        RectTransform Row(string name,string title,int diagram,int level,string hint)
        {
            float step=page==3 || page==4?46:page==0?36.8f:41;
            float y=-step*(hints.Count+.5f);
            list.sizeDelta=new Vector2(442,Mathf.Max(332,step*(hints.Count+1)));
            var r=Box(list,name,0,y,440,step-4);
            r.anchorMin=r.anchorMax=new Vector2(.5f,1);
            r.anchoredPosition=new Vector2(0,y);
            var label=TextAt(r,title,-90,0,247,18);
            Action show=()=>{
                if(!root) return;
                subject.text=L(title).ToUpperInvariant();
                Comparison(name);
                preview.diagram=diagram;
                preview.SetVerticesDirty();
                int gain=Policy.Gain(name,level);
                impact.text=Policy.Impact(name,level,Russian);
                impact.color=gain==2?new Color32(95,244,170,255):gain==1?new Color32(255,199,83,255):cream;
                if(page==5) VisualBadge(name);
                description.text=L(hint);
                foreach(Transform child in list) child.GetChild(0).GetComponent<TMP_Text>().color=cream;
                label.color=orange;
            };
            hints.Add(show);
            Focus(r,show);
            return r;
        }

        void Switch(string name,string title,int diagram,int level,string hint,Func<bool> read,Action toggle)
        {
            var r=Row(name,title,diagram,level,hint);
            Click(r,()=>{toggle();Refresh();});
            var label=TextAt(r,"",149,0,60,16,true);
            var square=Box(r,"Checkbox",198,0,19,19);
            Frame(square,cream);
            var dot=Paint(Box(square,"On",0,0,14,14),orange);
            refresh+=()=>{
                bool on=read();
                dot.enabled=on;
                label.color=on?orange:cream;
                label.text=L(on?"ВКЛ":"ВЫКЛ");
            };
        }
        void Flag(ConfigEntry<bool> e,string title,int d,int l,string hint)=>
            Switch(e.Definition.Key,title,d,l,hint,()=>Read(e),()=>Set(e,!Read(e)));

        void Select<T>(ConfigEntry<T> e,string title,int diagram,string hint,T[] values,Func<T,string> format,Func<T> current=null,Action prepare=null)
        {
            current??=()=>Read(e);
            var r=Row(e.Definition.Key,title,diagram,2,hint);
            Click(r,()=>{
                HidePopup();
                popup=Box(root,"Options",0,0,910,518);
                Click(popup,HidePopup,false);
                Paint(popup,new Color(0,0,0,.4f),true);
                float y=Mathf.Clamp(root.InverseTransformPoint(r.position).y,-146+30*(values.Length-1),156);
                for(int i=0;i<values.Length;i++)
                {
                    var v=values[i];
                    var opt=Box(popup,"Option"+i,-55,y-i*30,164,30);
                    Click(opt,()=>{prepare?.Invoke();Set(e,v);HidePopup();if(ReferenceEquals(e,plugin.language)) Show(page);});
                    Frame(opt,edge);
                    TextAt(opt,format(v),0,0,154,17,true).color=Equals(current(),v)?orange:cream;
                }
            });
            var box=Box(r,"Selector",133,0,164,26);
            Frame(box,edge);
            var value=TextAt(box,"", -9,0,135,17,true);
            refresh+=()=>value.text=L(format(current()));
            for(int side=-1;side<=1;side+=2)
            {
                var stroke=Box(box,"Chevron",66+side*3,0,10,2);
                stroke.localRotation=Quaternion.Euler(0,0,side*40);
                Paint(stroke,orange);
            }
        }

        void Range(string name,string title,int d,int l,string hint,float min,float max,bool whole,
            Func<float> read,Action<float> set,Func<float,string> format)
        {
            var r=Row(name,title,d,l,hint);
            Paint(r,red,true);
            var value=TextAt(r,"",190,0,56,16,true);
            var track=Box(r,"Track",104,0,102,18);
            Paint(Box(track,"Line",0,0,102,3),cream);
            var handle=Box(track,"Handle",0,0,12,-4);
            var slider=r.gameObject.AddComponent<Slider>();
            slider.transition=Selectable.Transition.None;
            slider.targetGraphic=Paint(handle,orange);
            slider.minValue=min;
            slider.maxValue=max;
            slider.wholeNumbers=whole;
            slider.handleRect=handle;
            slider.onValueChanged.AddListener(v=>{set(v);Refresh();});
            refresh+=()=>{float v=read();slider.SetValueWithoutNotify(v);value.text=format(v);};
        }
        void General()
        {
            Select(plugin.language,"Language / Язык",5,"Меняет язык интерфейса. Названия и команды сохраняются.",new[]{"English","Русский"},v=>v);
            Select(plugin.preset,"Профиль оптимизации",1,"Balanced сохраняет качество. Custom открывает ручное управление.",(Preset[])Enum.GetValues(typeof(Preset)),v=>v.ToString());
            Select(plugin.scalePreset,"Разрешение 3D",0,"Меняет детализацию мира. Текст и интерфейс сохраняют разрешение окна.",Sections.Choices,v=>v);
            Flag(plugin.enableFsr,"AMD FSR 1.0",0,2,"Масштабирует сцену при Custom и масштабе рендера ниже 1 в LethalConfig.");
            Range("FSRSharpness","Резкость FSR",0,0,"Усиливает края при активном FSR. Снизьте при появлении ореолов.",0,1,false,
                ()=>Read(plugin.sharpness),v=>Set(plugin.sharpness,v),v=>Mathf.RoundToInt(v*100)+"%");
            Flag(plugin.disableSync,"Отключить VSync",1,2,"Снимает привязку к частоте экрана. Возможны разрывы изображения.");
            Select(plugin.maxFps,"Лимит FPS",1,"При отключённом VSync задаёт предел кадров. В меню максимум 120.",new[]{0,165,144,120,60},v=>v==0?"Без лимита":v.ToString());
            Flag(plugin.smoothPacing,"Плавная подача кадров",1,1,"Очередь из двух кадров при выключенном режиме низкой задержки.");
            Switch("ShowOverlayHotkey",L("Оверлей · ")+(Read(plugin.key)==Key.None?Key.F10:Read(plugin.key)),1,0,
                "Разрешает показ счётчиков производительности по горячей клавише.",()=>Read(plugin.key)!=Key.None,
                ()=>Set(plugin.key,Read(plugin.key)==Key.None?Key.F10:Key.None));
        }
        void World()
        {
            Flag(plugin.portals,"Отсечение комнат",2,2,"Скрывает комнаты за поворотами и закрытыми дверями.");
            Flag(plugin.portalFx,"Свет и частицы за дверями",2,1,"Приостанавливает эффекты за двумя закрытыми дверями.");
            Flag(plugin.batching,"Статические меши комнат",2,1,"Объединяет геометрию при высадке. Ручной выбор в профиле Custom.");
            Range("MaxActiveShadowLights","Источники с тенями",3,2,"Меньше источников — выше FPS. Performance использует 4, UltraFPS — 2.",0,64,true,
                ()=>Read(plugin.shadowLimit),v=>Set(plugin.shadowLimit,(int)v),v=>v.ToString("0"));
            Flag(plugin.cacheMaps,"Тени по запросу",3,2,"Сохраняет карты теней ламп и обновляет их рядом с движением.");
        }
        void Ship()
        {
            Flag(plugin.shipGroup,"Оптимизация корабля",4,2,"Управляет группой корабля, сохраняя выбор отдельных функций.");
            Flag(plugin.shipCameras,"Мониторы · 24 Гц",1,2,"Ограничивает частоту камер и отключает их на пустом корабле.");
            Flag(plugin.orbitShip,"Камера шлема на орбите",4,2,"Пропускает отрисовку, когда штатный экран камеры скрыт.");
            Flag(plugin.shipClutter,"Предметы на корабле",4,1,"Скрывает костюмы и груз вдали от закрытого корабля.");
            Flag(plugin.exteriorGroup,"Оптимизация поверхности",4,1,"Общий переключатель наружных объектов. Настройте до высадки.");
            Flag(plugin.batchMoon,"Объединение объектов",4,1,"Группирует неподвижные объекты по секторам при загрузке.");
            Flag(plugin.microMoon,"Убрать тени мелкой травы",3,0,"Убирает тени мелкой травы. Деревья сохраняют тени. Кадр для примера.");
            Flag(plugin.distantMoon,"Дальние мелкие объекты",4,0,"Скрывает декор меньше двух метров на расстоянии свыше 100 м.");
        }
        void Mods()
        {
            Flag(plugin.paceGeneration,"Генерация по кадрам",5,2,"Распределяет работу DunGen по кадрам при высадке.");
            Flag(plugin.asyncNav,"Асинхронный NavMesh",5,2,"Готовит навигацию во время загрузки, где это безопасно.");
            Flag(plugin.pauseDoors,"Пауза при открытии дверей",5,1,"Останавливает фоновую индексацию на четыре секунды после посадки.");
            Flag(plugin.cosmetics,"MoreCompany",4,1,"Пропускает обновление невидимой косметики и костюмов.");
            Flag(plugin.mirage,"Mirage",6,0,"Реже проверяет препятствия для звука далёких противников.");
            Flag(plugin.bodyGuard,"OpenBodyCams",1,2,"Ограничивает камеры мониторов до 18 Гц, если мод это допускает.");
            Flag(plugin.entranceGuard,"ImmersiveEntrance",2,2,"Обновляет видимые порталы до 30 Гц на расстоянии до 14 м.");
            Flag(plugin.brutal,"BrutalCompanyMinus",5,0,"Проверяет готовность интерфейса и игрока перед обработкой ввода.");
            Flag(plugin.loader,"LethalLevelLoader",5,1,"Ожидает готовности подземелья перед генерацией на сервере.");
            Flag(plugin.scanGuard,"BetterItemScan",2,0,"Избегает повторного скрытия неактивной суммы сканера.");
        }

        void Game()
        {
            void Stock(SettingsOptionType type,string title,int d,string hint)
            {
                foreach(var option in Parent.GetComponentsInChildren<SettingsOption>(true))
                {
                    if(option.optionType!=type || !option.TryGetComponent<Slider>(out var s)) continue;
                    Range(type.ToString(),title,d,0,hint,s.minValue,s.maxValue,s.wholeNumbers,
                        ()=>s.value,v=>s.value=v,v=>v.ToString("0.##"));
                    break;
                }
            }
            Stock(SettingsOptionType.MasterVolume,"Общая громкость",6,"Регулирует общую громкость игры.");
            Stock(SettingsOptionType.LookSens,"Чувствительность",1,"Скорость поворота камеры при движении мыши.");
            var inv=Parent.Find("ControlsOptions/InvertYAxis").GetComponent<Button>();
            Switch("InvertYAxis","Инверсия оси Y",1,0,"Меняет направление движения камеры по вертикали.",
                ()=>IngamePlayerSettings.Instance.unsavedSettings.invertYAxis,()=>inv.onClick.Invoke());
            Stock(SettingsOptionType.Gamma,"Яркость",0,"Изменяет гамму с помощью штатного ползунка игры.");
            void Link(string id,string label,string hint,Action run)
            {
                var r=Row(id,label,5,0,hint);
                Click(r,run);
                TextAt(r,"ОТКРЫТЬ >",145,0,135,16,true).color=orange;
            }
            Link("Keybinds","Назначение клавиш","Открывает штатную панель управления.",()=>Launch(Parent.Find("KeybindingsButton").GetComponent<Button>()));
            Link("Stock","Все настройки игры","Микрофон, специальные возможности и дополнительные меню модов.",()=>Native());
            var buttons=Parent.parent.Find("MainButtons");
            if(buttons)
                foreach(var t in buttons.GetComponentsInChildren<TMP_Text>(true))
                    if(t.text.TrimStart('>',' ').Equals("LethalConfig",StringComparison.OrdinalIgnoreCase) &&
                       t.GetComponentInParent<Button>(true) is Button configButton)
                    {
                        Link("LethalConfig","LethalConfig","Открывает конфигурацию загруженных модов.",()=>Launch(configButton));
                        break;
                    }
            foreach(Transform child in Parent)
            {
                if(child==shell || !child.gameObject.activeSelf) continue;
                if(child.GetComponent<SettingsOption>() || child.name is "Headers" or "MicSettings" or "ControlsOptions" or
                    "BrightnessSetting" or "MasterVolume" or "JoinACrew" or "JoinCode" or "KeybindsPanel" or "PleaseConfirmChangesPanel") continue;
                foreach(var b in child.GetComponentsInChildren<Button>())
                {

                    string title=child.name.Contains("Mod Settings Container")?"LethalSettings":b.GetComponentInChildren<TMP_Text>()?.text;
                    if(string.IsNullOrWhiteSpace(title)) title=b.name;
                    Link("Mod-"+b.GetInstanceID(),title,"Открывает оригинальное меню мода с его настройками.",()=>Launch(b));
                }
            }
        }
    }
}
