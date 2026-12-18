using System.Collections.Generic;
using TMPro;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    sealed partial class SettingsView
    {
        static readonly string[] labels={"ОБЩИЕ","СВЕТ И МИР","КОРАБЛЬ И УЛИЦА","ГЕНЕРАЦИЯ И МОДЫ","ИГРА И ЗВУК"};
        bool Russian=>Read(plugin.language)=="Русский";
        string L(string value)=>!Russian && english.TryGetValue(value,out var translated)?translated:value;
        void LocalButtons()
        {
            backToTabs.GetComponentInChildren<TMP_Text>(true).text=L("< ОПТИМИЗАТОР");
            root.Find("Cancel").GetComponentInChildren<TMP_Text>().text=L("< НАЗАД");
            root.Find("Apply").GetComponentInChildren<TMP_Text>().text=L("ПРИМЕНИТЬ ИЗМЕНЕНИЯ >");
        }
        static readonly Dictionary<string,string> english=new()
        {
            ["ИЗМЕНЕНИЯ НЕ СОХРАНЕНЫ"]="UNSAVED CHANGES",
            ["< ОПТИМИЗАТОР"]="< OPTIMIZER",
            ["< НАЗАД"]="< BACK",
            ["ПРИМЕНИТЬ ИЗМЕНЕНИЯ >"]="APPLY CHANGES >",
            ["ВКЛ"]="ON",
            ["ВЫКЛ"]="OFF",
            ["Меняет язык интерфейса. Названия и команды сохраняются."]="Changes interface language. Names and commands stay in English.",
            ["Профиль оптимизации"]="Optimization preset",
            ["Balanced сохраняет качество. Custom открывает ручное управление."]="Balanced preserves quality. Choose Custom to tune individual features.",
            ["Разрешение 3D"]="3D resolution",
            ["Меняет детализацию мира. Текст и интерфейс сохраняют разрешение окна."]="Changes world detail. Text and UI keep the window resolution.",
            ["Масштабирует сцену при Custom и масштабе рендера ниже 1 в LethalConfig."]="Upscales the scene at Custom scales below 1. Set the scale in LethalConfig.",
            ["Резкость FSR"]="FSR sharpness",
            ["Усиливает края при активном FSR. Снизьте при появлении ореолов."]="Sharpens edges with FSR. Reduce if halos appear.",
            ["Отключить VSync"]="Disable VSync",
            ["Снимает привязку к частоте экрана. Возможны разрывы изображения."]="Unlocks the display refresh limit. Tearing is possible.",
            ["Лимит FPS"]="FPS limit",
            ["При отключённом VSync задаёт предел кадров. В меню максимум 120."]="Caps FPS when VSync is off. Main menu limit is 120 FPS.",
            ["Без лимита"]="Unlimited",
            ["Плавная подача кадров"]="Smooth frame pacing",
            ["Очередь из двух кадров при выключенном режиме низкой задержки."]="Queues two frames when low latency mode is off.",
            ["Оверлей · "]="Overlay · ",
            ["Разрешает показ счётчиков производительности по горячей клавише."]="Enables the performance overlay hotkey.",
            ["Отсечение комнат"]="Room culling",
            ["Скрывает комнаты за поворотами и закрытыми дверями."]="Hides rooms around corners and behind closed doors.",
            ["Свет и частицы за дверями"]="Portal lights and particles",
            ["Приостанавливает эффекты за двумя закрытыми дверями."]="Pauses effects behind two closed doors.",
            ["Статические меши комнат"]="Static room batching",
            ["Объединяет геометрию при высадке. Ручной выбор в профиле Custom."]="Groups geometry on landing. Manual control requires Custom.",
            ["Источники с тенями"]="Shadow lights",
            ["Меньше источников — выше FPS. Performance использует 4, UltraFPS — 2."]="Fewer lights can raise FPS. Performance uses 4 and UltraFPS uses 2.",
            ["Тени по запросу"]="On-demand shadows",
            ["Сохраняет карты теней ламп и обновляет их рядом с движением."]="Reuses shadow maps until movement near a light.",
            ["Вентилятор у входа"]="Entrance fan",
            ["Сохраняет плавное вращение лопастей и их динамические тени."]="Preserves smooth blade movement and dynamic shadows.",
            ["Оптимизация корабля"]="Ship optimization",
            ["Управляет группой корабля, сохраняя выбор отдельных функций."]="Controls all ship options and keeps individual choices.",
            ["Мониторы · 24 Гц"]="Monitors · 24 Hz",
            ["Ограничивает частоту камер и отключает их на пустом корабле."]="Limits camera refresh and sleeps monitors on an empty ship.",
            ["Камера шлема на орбите"]="Helmet camera in orbit",
            ["Пропускает отрисовку, когда штатный экран камеры скрыт."]="Skips rendering when the camera screen is hidden.",
            ["Предметы на корабле"]="Ship clutter",
            ["Скрывает костюмы и груз вдали от закрытого корабля."]="Hides suits and cargo far from the closed ship.",
            ["Оптимизация поверхности"]="Exterior optimization",
            ["Общий переключатель наружных объектов. Настройте до высадки."]="Controls outdoor features. Set before landing.",
            ["Объединение объектов"]="Batch exterior props",
            ["Группирует неподвижные объекты по секторам при загрузке."]="Groups stationary geometry by sector during loading.",
            ["Убрать тени мелкой травы"]="Tiny grass shadows off",
            ["Убирает тени мелкой травы. Деревья сохраняют тени. Кадр для примера."]="Skips tiny foliage shadows. Trees keep theirs. Sample scene only.",
            ["Дальние мелкие объекты"]="Distant clutter",
            ["Скрывает декор меньше двух метров на расстоянии свыше 100 м."]="Hides props under 2 m beyond 100 m.",
            ["Генерация по кадрам"]="Generation pacing",
            ["Распределяет работу DunGen по кадрам при высадке."]="Spreads DunGen work over multiple frames during landing.",
            ["Асинхронный NavMesh"]="Async NavMesh",
            ["Готовит навигацию во время загрузки, где это безопасно."]="Prepares navigation during loading where safe.",
            ["Пауза при открытии дверей"]="Pause on door opening",
            ["Останавливает фоновую индексацию на четыре секунды после посадки."]="Pauses indexing for four seconds when the ship opens.",
            ["Пропускает обновление невидимой косметики и костюмов."]="Skips updates to hidden cosmetics and suits.",
            ["Реже проверяет препятствия для звука далёких противников."]="Checks sound occlusion less often for distant enemies.",
            ["Ограничивает камеры мониторов до 18 Гц, если мод это допускает."]="Caps monitor cameras at 18 Hz where supported.",
            ["Обновляет видимые порталы до 30 Гц на расстоянии до 14 м."]="Updates visible portals up to 30 Hz within 14 m.",
            ["Проверяет готовность интерфейса и игрока перед обработкой ввода."]="Checks UI and player readiness before processing input.",
            ["Ожидает готовности подземелья перед генерацией на сервере."]="Waits for the dungeon before server generation.",
            ["Избегает повторного скрытия неактивной суммы сканера."]="Avoids repeatedly hiding the inactive scan total.",
            ["Общая громкость"]="Master volume",
            ["Регулирует общую громкость игры."]="Adjusts overall game volume.",
            ["Чувствительность"]="Look sensitivity",
            ["Скорость поворота камеры при движении мыши."]="Sets camera speed when moving the mouse.",
            ["Инверсия оси Y"]="Invert Y axis",
            ["Меняет направление движения камеры по вертикали."]="Reverses vertical camera movement.",
            ["Яркость"]="Brightness",
            ["Изменяет гамму с помощью штатного ползунка игры."]="Adjusts gamma using the game slider.",
            ["ОТКРЫТЬ >"]="OPEN >",
            ["Назначение клавиш"]="Key bindings",
            ["Открывает штатную панель управления."]="Opens the game controls panel.",
            ["Все настройки игры"]="All game settings",
            ["Микрофон, специальные возможности и дополнительные меню модов."]="Microphone, accessibility and additional mod menus.",
            ["Открывает конфигурацию загруженных модов."]="Opens configuration for installed mods.",
            ["Открывает оригинальное меню мода с его настройками."]="Opens the original mod menu.",
            ["ОБЩИЕ"]="GENERAL",
            ["СВЕТ И МИР"]="LIGHT & WORLD",
            ["КОРАБЛЬ И УЛИЦА"]="SHIP & EXTERIOR",
            ["ГЕНЕРАЦИЯ И МОДЫ"]="GENERATION & MODS",
            ["ИГРА И ЗВУК"]="GAME & AUDIO",
        };
    }
}
