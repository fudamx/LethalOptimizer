# LethalOptimizer 1.15.0

[Скачать DLL / Download DLL](https://github.com/fudamx/LethalOptimizer/releases/download/v1.15.0/LethalOptimizer.dll) · [Профиль и тесты / Benchmark](PROFILE-1.15.md) · [1.14.1](PROFILE-1.14.1.md) · [1.14.0](PROFILE-1.14.md) · [1.13.0](PROFILE-1.13.md) · [1.12.0](PROFILE-1.12.md) · [1.11.0](PROFILE-1.11.md) · [1.10.0](PROFILE-1.10.md) · [1.9.0](PROFILE-1.9.md) · [1.8.0](PROFILE-1.8.md) · [1.7.0](PROFILE-1.7.md) · [1.6.0](PROFILE-1.6.md) · [1.5.0](PROFILE-1.5.md) · [1.4.0](PROFILE-1.4.md) · [1.3.0](PROFILE-1.3.md) · [1.2.0](PROFILE-1.2.md) · [1.1.0](PROFILE-1.1.md)

## Русский

Клиентский мод для Lethal Company с BepInEx 5. Скопируйте только `LethalOptimizer.dll` в `BepInEx/plugins` и перезапустите игру. LethalTrauma и MCP для работы не нужны.

**F10** открывает и скрывает панель. Средний FPS и время кадра обновляются каждые 0,2 с, при отключении OptimizeCanvasRebuilds каждые 0,5 с. P95 охватывает последние 240 кадров или меньше после открытия. Если FrameTimingManager не отдаёт данные, панель усредняет доступные счётчики Main Thread и GPU Frame Time за интервал обновления. При отсутствии измерений выводится unavailable. Строка Script CPU показывает три самые дорогие из отслеживаемых групп по времени на кадр во всей активной сцене. Открытие F10 временно подключает измерение методов через Harmony, что может вызвать короткую паузу. Для сравнения FPS закройте панель. Цветная строка даёт предположение по таймингам, сборкам мусора и количеству объектов. Она не измеряет стоимость каждого эффекта. Видимость учитывает все камеры Unity.

После запуска откройте `BepInEx/config/fudamx.lethaloptimizer.cfg`. Меняйте параметры при закрытой игре или через совместимый менеджер конфигурации.

| Параметр / Setting | По умолчанию / Default | Назначение / Effect |
|---|---|---|
| Enabled | true | Все оптимизации кроме панели / Optimization master switch |
| Interior, ShadowMeters | true, 40 | Тени света и мелких объектов в комнатах DunGen, 35–45 м / Facility shadow range, 35–45 m |
| Scrap | true | Убирать тени мелкого лежащего лома / Suppress small dropped scrap shadows |
| Sleep | true | Усыплять неподвижные физические тела через 2 с / Sleep still scrap and ragdoll bodies after 2 s |
| Decals, DecalMeters | true, 25 | Ограничить дальность декалей, 1–100 м / Limit decal distance, 1–100 m |
| Key | F10 | Клавиша панели / Overlay key |

## Настройки 1.15.0

```ini
[Generation]
OptimizeDungeonGenerationPacing = true
OptimizeNavMeshGeneration = true
TimeSlicePostGeneration = true
PreserveEntranceFanAtmosphere = true
PauseBackgroundWorkOnDoorOpen = true
HostOnlyNavMeshGeneration = false
```

* **Входной зал.** Вентиляторы IndustrialFan и CeilingFan сохраняют штатную частоту анимации. В стартовой комнате с вентилятором мод исключает теневой свет из кэша OnDemand и даёт ему приоритет в пределах 45 м. Интенсивность задаёт игра.
* **Открытие дверей.** Команда открытия в StartOfRound.openingDoorsSequence приостанавливает индексацию и объединение геометрии на 4 секунды реального времени. Отсчёт начинается с движения створок, независимо от значения shipHasLanded.
* **Клиенты.** HostOnlyNavMeshGeneration действует на подключённом клиенте и пропускает сборку поверхностей текущего подземелья и OutsideLevelNavMesh. Это экспериментальная настройка для сборок, где вся навигация выполняется на сервере. В обычной игре EnemyAI.ChangeOwnershipOfEnemy передаёт управление клиенту, поэтому оставьте false, чтобы избежать сбоев поиска пути. Настройку нужно менять на клиенте до посадки.

* **DunGen.** Игра уже запускает генерацию асинхронно с бюджетом 1 мс. Переключатель задаёт 3,5 мс, временно скрывает геометрию строящихся комнат, разносит создание дверей и обработку локального декора, глобального декора и замков по разным кадрам до завершающих обработчиков DunGen. При активной инкрементальной сборке мусора целевое время шага GC на этапе создания секций ограничено 1 мс. Принудительный полный GC не вызывается.
* **Навигация.** Для полного построения сетки адаптером DunGen с одним обработчиком, одним типом агента и совместимой дочерней геометрии мод заранее вызывает `NavMeshSurface.UpdateNavMesh` на новой сетке. Для этих операций используется до трёх рабочих потоков с резервом двух при достаточном размере пула. Общий пул Unity не изменяется. Игра завершает генерацию после готовности сетки. Мод подставляет её при штатном вызове `BuildNavMesh` для этой же поверхности. На хосте с совместимым адаптером независимо от типа интерьера наружная поверхность также обновляется асинхронно после размещения препятствий. Завершение DunGen ждёт окончания этой операции. При несовместимой конфигурации сохраняется штатный путь. Если SpawnSyncedProps не перехвачен другим модом на момент запуска, хост создаёт сетевой декор в исходном порядке группами до четырёх объектов. Сервер размещает лом и ловушки в соседних кадрах до отправки завершающего RPC. Во время синхронного шага создания тайлов физика переключается в `SimulationMode.Script`. Прежний режим восстанавливается в `finally` до передачи управления следующему кадру.
* **Индексация.** Работа начинается после генерации во время подлёта корабля. Мод ограничивает количество комнат за кадр и проверяет время между операциями. Цель для обработки комнат, проёмов и объединения мешей составляет 1,2 мс на кадр. Расчёт числа комнат ориентирован на 15 кадров. Большая карта или долгий неделимый вызов Unity могут увеличить время. При отключении действует прежний `CPU.BudgetMs`.
* **Эффекты.** Состояние света и частиц пересчитывается при входе в другую секцию, смене состояния двери и восстановлении видимости. `CombineNonReadableMeshes` теперь по умолчанию выключен. Для существующего профиля с явным значением `true` установите `false` вручную в разделе `[AdvancedRender]`, если хотите отключить чтение с GPU.

## Настройки 1.14.0

В `BepInEx/config/fudamx.lethaloptimizer.cfg` доступны четыре независимых переключателя.

```ini
[AdvancedRender]
CombineNonReadableMeshes = false
EnablePortalLightAndParticleCulling = true
EnableSRPBatcherUnblocking = true
ThrottleOccludedEnemyAI = true
```

* **Нечитаемые меши.** Для сетки `EnableSpatialChunkCombining` 24 × 24 м доступны дополнительные одноматериальные конструкции, трубы и ограждения. Unity отклоняет `Mesh.AcquireReadOnlyMeshData` на нечитаемых объектах. Мод асинхронно копирует буферы GPU в доступный для чтения временный меш и проверяет его через MeshData. Общий лимит запрошенных данных составляет 32 МиБ на индексацию. При неподдерживаемом формате, ошибке или задержке копирования остаётся исходная геометрия. Исходные меши и коллайдеры не заменяются.
* **Свет и частицы.** Мод ограничивает точечные источники с радиусом до 12 м и зацикленные фоновые эффекты за двумя распознанными закрытыми дверями на всех путях. Комнаты ближе 15 м защищены. Смена состояния двери вызывает пересчёт в LateUpdate. Этот механизм не меняет параметры теней и работает независимо от отсечения геометрии. Существующие ограничения профиля продолжают действовать.
* **SRP Batcher.** Мод проверяет пустые блоки свойств рендерера и материала на конструкциях HDRP/Lit. Непустые блоки остаются без изменений. Для одинаковых копий материалов применяется существующая проверка свойств статических объектов. Глобальные настройки HDRP не меняются.
* **Патруль.** Лимит 15 Гц применяется к частым вызовам DoAIInterval из EnemyAI.Update. Повторно используется только подтверждённое перекрытие того же луча неподвижным препятствием. Допускаются только HoarderBugAI и CrawlerAI в состоянии 0 при поиске, дальше 28 м, за двумя закрытыми дверями и вдали от проёмов. Проверки отключают ограничитель при погоне, интересе к цели, неопределённом маршруте или наличии другого живого игрока. Слух и движение не изменяются. Включение этого режима ограничивает также старый кеш лучей ThrottleOccludedChecks.

## Настройки 1.13.0

В `BepInEx/config/fudamx.lethaloptimizer.cfg` четыре независимых параметра для всех профилей.

```ini
[RenderPacing]
EnablePortalRoomCulling = true
EnableSpatialChunkCombining = true
EnablePhysicsCallbackReuse = true
EnableUpdateTimeSlicing = true
```

* **Проёмы.** После индексации DunGen мод ищет кратчайший путь и путь с наименьшим числом закрытых дверей. На расстоянии от трёх переходов он скрывает подходящие конструкции за поворотами, сохраняя прямые линии обзора. Если на всех путях закрыты минимум две распознанные двери, отсечение возможно и на втором переходе. Неоднозначные двери считаются открытыми. Секции в радиусе 8 м защищены. Для обычных источников тени используется `ShadowsOnly`, двусторонние тени остаются прежними. Коллайдеры и навигация не меняются. При выключении действует прежняя настройка `EnableRoomStructureCulling`.
* **Блоки.** Сетка 24 × 24 м в плоскости XZ объединяет читаемые непрозрачные конструкции с одним общим материалом и совместимыми настройками рендера. Если видна только часть группы или различаются режимы теней, игра показывает исходные объекты. Старый режим `CombineAdjacentStructures` на 16 м применяется лишь при отключённой новой сетке. Результат зависит от карты, а объединённые меши требуют дополнительной памяти.
* **Физика.** Unity может повторно использовать объект `Collision`. Моды, сохраняющие его после выхода из обработчика, должны копировать нужные данные. Если игра уже включила эту опцию, переключатель оставляет её включённой. Он не устраняет выделения от чтения `Collision.contacts`.
* **Распределение работы.** Остаток от деления номера кадра на шесть задаёт очередь проверок реверберации, дальних ламп, мониторов, частиц, объёмного света и наружных объектов. Проверки сохраняют интервалы по времени. Изменения состояния дверей и бюджет теней не ждут своей очереди.

## Настройки 1.12.0

В `BepInEx/config/fudamx.lethaloptimizer.cfg` для всех профилей по умолчанию действуют следующие значения.

```ini
[Engine]
DisableVSync = true
MaxFPS = 0

[Run]
RecordHitches = true
ThrottleOccludedChecks = true
BudgetRoomWake = true
```

* `DisableVSync` отключает синхронизацию Unity. `MaxFPS = 0` снимает программный лимит, значения 1–1000 задают целевой FPS. При `DisableVSync = false` частотой и синхронизацией управляет игра. Возможны разрывы изображения. Ограничения драйвера сохраняются.
* После посадки лимит теней действует на поверхности и внутри комплекса. Индекс света создаётся до обхода комнат, учитывает включение новых источников HDRP и очищается при отлёте. В орбите лимит снят.
* `ThrottleOccludedChecks` повторно использует отрицательные результаты видимости для одинаковых лучей длиннее 25 м, перекрытых неподвижной геометрией. Положение и состояние коллайдера проверяются перед повторным использованием. Срок хранения до 75 мс. Для перекрытого пространственного звука за 25 м интервал обновления фильтра составляет 80 мс. Обработка шума ИИ, навигация и урон остаются штатными.
* `BudgetRoomWake` ограничивает обход мелких объектов до 0,4 мс за кадр. Отдельный вызов Unity может выйти за этот ориентир. Гистерезис в 5 м снижает переключения у границ. Видимые конструкции и критические анимации восстанавливаются сразу.
* `RecordHitches` хранит 300 последних кадров в памяти после посадки, пока окно активно. F10 показывает последний кадр дольше 14 мс, координаты, число источников теней S и живых активных противников AI. Shift + F10 (или Shift и назначенная клавиша панели) вызывает `DumpHitches()` и выводит медленные кадры из буфера в журнал по запросу. Стадия с наибольшим временем среди измеренных может включать ожидание GPU. Её название само по себе не доказывает причину задержки.

## Настройки 1.11.0

В разделе `[FrameCost]` доступны четыре новых переключателя для всех профилей.

| Параметр | По умолчанию | Назначение |
|---|---|---|
| ExpandRoomMaterials | false | Расширяет CombineRoomStaticMeshes на совместимые непрозрачные HDRP/Lit меши слоёв 0, 8 и 24. Объединяет треугольники по ссылке на материал, в том числе у мешей с несколькими материалами. |
| CombineAdjacentStructures | false | При включённом расширении группирует подходящие стены, потолки и полы соседних секций в ячейках 16 м. Группа видна, пока видна хотя бы одна секция. По умолчанию выключено из-за увеличения числа команд отрисовки в тестовой сцене. |
| ThrottleDistantAnimatorRate | true | Целевая частота 18 Гц для невидимых циклических анимаций дальше 28 м. При приближении и попадании в поле зрения возвращается штатная частота. При отключении снова действует прежняя настройка ThrottleDistantEnemyAnimators. |
| CacheVanillaChecks | true | Кэширует поиск Move, Sprint и Interact в текущем наборе действий, распределяет проверки спящих ламп по кадрам и пропускает часть обновлений неиграющих источников при включённом Distance.Audio. |

Для проверки прежнего режима отключите `EnableSpatialChunkCombining`. Для проверки всех материалов включите `ExpandRoomMaterials`. Для объединения соседних секций дополнительно включите `CombineAdjacentStructures`. В тестах на Experimentation эти режимы не показали устойчивого выигрыша FPS. Оба требуют `CombineRoomStaticMeshes`.

Ручной режим исключает контроллеры с событиями анимации, корневым движением, несколькими слоями или StateMachineBehaviour. Двери и предметы не включаются в новую группировку. Исходные коллайдеры сохраняются. Нечитаемые меши, зеркальные трансформации, нестандартные шейдеры, динамические объекты и материалы LT_ пропускаются. Группировка требует дополнительной памяти и иногда увеличивает число видимых треугольников.

## Настройки 1.10.0

В `BepInEx/config/fudamx.lethaloptimizer.cfg` раздел `[FrameCost]` действует во всех профилях. Каждая функция отключается отдельно. При отключении мод восстанавливает затронутые компоненты.

| Параметр | По умолчанию | Как работает |
|---|---|---|
| EnableOnDemandShadows | true | Для выбранных бюджетом стационарных источников внутри комплекса HDRP кэширует карты теней. Проверка до 6 раз в секунду учитывает живых игроков, врагов и движущиеся физические тела в радиусе 12 м, а также изменение света. На резких движениях тени могут запаздывать. Требуется EnableShadowBudget. |
| OptimizeUICamera | true | Только у UICamera с маской UI отключает непрозрачный проход, тени, декали, объёмное освещение и постобработку. При нестандартном интерфейсе могут отличаться цвета. |
| CombineRoomStaticMeshes | true | Объединяет совместимые читаемые меши Pipe1, BrickWall, DarkSteel и MetalWall внутри секции DunGen. Не меняет коллайдеры, исходные ассеты и материалы. Создаёт дополнительные меши в памяти, может укрупнить границы отсечения. |
| CullInvisibleOverlays | true | Перед обновлением Canvas отключает только неинтерактивные веки, периферийное зрение и конденсат на визоре при альфа-канале до 0,005. Возвращает их при повышении непрозрачности. Не перехватывает dirty-флаги и не меняет LT vitals. |
| ReduceDistantSkinWeights | true | Для невидимых мешей дальше 20 м ограничивает число весов костей двумя, возвращает исходное значение при приближении или видимости. |
| ThrottleDistantAudio | true | При включённом Distance.Audio ограничивает частоту OccludeAudio для пространственных источников за пределами maxDistance и порога Distance.Meters. Не меняет слух ИИ. |

В `[Latency]` параметр `AutoUltraLatency` теперь по умолчанию равен `false`. В существующем конфиге проверьте его значение после обновления. Профиль UltraFPS сохраняет выбранный вручную LowLatencyMode. Для максимального FPS оставьте Off.

## Настройки 1.9.0

В `BepInEx/config/fudamx.lethaloptimizer.cfg` исходный профиль Balanced + Native сохраняет картинку и настройки синхронизации игры.

```ini
[Upscaling]
EnableFSR1 = false
AutoFSR1 = true
FSRSharpness = 0.75

[Latency]
LowLatencyMode = Off
AutoUltraLatency = false
```

* Выберите `Medium_75` или `Low_60` в разделе `[Resolution]`. AutoFSR1 автоматически включает встроенный FSR 1 HDRP. При Custom с масштабом менее 1 выставьте EnableFSR1 = true. Для обычного уменьшения отключите оба флага. Начиная с 100% FSR не применяется.
* Камера игры рисует сцену в уменьшенном разрешении. EASU возвращает её к размеру PlayerScreen. Резкость RCAS задаётся от 0 до 1. HDRP округляет размеры до чётных, например 646×390 для Medium_75 при 860×520. Камера интерфейса и панели LethalTrauma остаются без изменений. Стоимость масштабирования может превысить выигрыш при низком исходном разрешении.
* On запрашивает очередь в один кадр. Off и потеря фокуса возвращают сохранённую длину очереди. Синхронизация и лимит кадров управляются отдельно в `[Engine]`. Для автоматического включения On в UltraFPS включите AutoUltraLatency.
* На NVIDIA с Windows x64 и D3D11 используются [NVAPI Sleep и маркеры](https://docs.nvidia.com/nvapi/group__dx.html) симуляции и отправки команд. OnPlusBoost запрашивает ускорение GPU и [HighQoS](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-setthreadinformation) главного потока Windows. Частоты выбирают драйвер и ОС. Возможен рост энергопотребления. При недоступности NVAPI остаётся управление очередью Unity. Интеграция не включает маркеры Present или измерение задержки ввода.

## Настройки 1.8.0

В `BepInEx/config/fudamx.lethaloptimizer.cfg` раздел `[Pacing]` действует поверх Balanced, Performance, UltraFPS и Custom. Каждый переключатель можно отключить отдельно без перехода на Custom.

| Переключатель | По умолчанию | Действие |
|---|---|---|
| PreserveShadowBudget | true | При смене Balanced, Performance и UltraFPS сохраняет индекс комнат и переиспользует список источников. Применяет лимит 6 / 4 / 2 без временного возврата всех теней. Для Custom возможна переиндексация с сохранением бюджета. Требует EnableShadowBudget. |
| CullCosmeticAnimators | true | Переводит проверенные вентиляторы IndustrialFan без событий, физики и игровой логики в CullCompletely. Светильники со звуковыми событиями, двери, игроки и враги исключены. |
| CullExteriorTerrain | true | Скрывает terrainMap с сеткой Grid в глубине комплекса при свободном корабельном мониторе. |
| CullExteriorTerrainCollider | false | Экспериментально отключает коллайдер Grid только на клиенте, когда все живые игроки внутри. |
| CullDistantTrimColliders | false | На клиенте временно отключает только статичные декоративные MeshCollider с префиксом CeilingTrim или DecorativeTrim дальше 50 м от всех живых игроков. |
| GuardRadarText | true | Объединяет частые изменения ванильного имени цели на свободном мониторе до 10 Гц, пока локальный игрок внутри. |
| GuardInventoryFrames | true | Пропускает повторные значения и ограничивает до 5 Гц декоративную смену спрайтов пустых невыбранных рамок инвентаря. Не фильтрует события Graphic, визора и LT vitals. |

Хост продолжает рассчитывать внешнюю физику. Коллайдеры на хосте и в одиночной игре сохраняются. На клиенте экспериментальные флаги могут повлиять на локальные лучи и физику модов. При выходе, телепортации или отключении функции мод возвращает изменённые состояния. Оставьте оба флага физики выключенными для обычной игры.

Для исходной картинки оставьте Balanced и Native. Если при 1920×1080 время GPU близко к длительности кадра, попробуйте Medium_75. Размер 3D-текстуры зависит от исходного PlayerScreen.

## Настройки 1.7.0

В `BepInEx/config/fudamx.lethaloptimizer.cfg` масштаб сцены задаётся отдельно от пресета производительности.

```ini
[Resolution]
ResolutionScalePreset = Native
CustomRenderScale = 1.00
```

| ResolutionScalePreset | Масштаб по каждой оси | При исходных 860×520 |
|---|---:|---:|
| Native | 100% | 860×520 |
| Low_60 | 60% | 516×312 |
| Medium_75 | 75% | 645×390 |
| High_125 | 125% | 1075×650 |
| Ultra_150 | 150% | 1290×780 |
| Custom | CustomRenderScale от 0.50 до 2.00 | при 1.10 получается 946×572 |

Далее описано масштабирование при отключённом FSR. Для слабой видеокарты попробуйте Medium_75. Для большей чёткости попробуйте High_125. После изменения через менеджер настроек или перезагрузки конфигурации мод меняет размеры существующей текстуры PlayerScreen игровой камеры. Размер окна и интерфейс остаются прежними. Native возвращает исходный размер текстуры, который может отличаться от разрешения монитора. Мод пропускает сторонние цели рендеринга с другим именем.

| Раздел | Параметр | По умолчанию | Действие |
|---|---|---|---|
| Graphics | EnableShadowBudget | true | После посадки 5 раз в секунду выбирает источники теней по направлению света, пересечению области освещения с полем зрения и расстоянию. Остальные сохраняют освещение. На границе возможна смена теней. |
| Graphics | MaxActiveShadowLights | 6 | Для Balanced и Custom от 0 до 64. Ноль убирает все управляемые тени. В Performance лимит 4, в UltraFPS 2. |
| Camera | DisableMotionVectors | false | Отключает MotionVectors и ObjectMotionVectors при неактивном Motion Blur внутри комплекса. В Performance и UltraFPS это происходит автоматически. |
| CPU | ThrottleDistantEnemyAnimators | true | Через кадр обновляет простые циклические анимации врагов дальше 30 м за закрытой дверью. Исключает root motion, события и сложные состояния. |

Дедупликация требует статический MeshRenderer внутри DunGen.Tile. Иерархии игроков, тел и SkinnedMeshRenderer, а также объекты и материалы LT_ исключены. Отдельное исправление для LethalTrauma возвращает исходный материал костюма отделённым конечностям и голове перед удалением временного материала пятен. Оно действует только на слоты, ссылающиеся на удаляемый экземпляр. После этого пятна на отделённой части могут исчезнуть. Старый параметр Cleanup больше не действует. При возвращении на орбиту мод не запускает глобальную выгрузку ресурсов. LT vitals и остальные панели LethalTrauma работают без ограничений частоты обновления.

## Настройки 1.6.1

В 1.6.1 удалено ограничение вызовов LethalTrauma.Visor.Show, которое могло вызывать мигание и появление запасной панели поверх LT vitals. Ограничение частоты обновлений и проверка повторов текста не применяются к интерфейсу модов. Оптимизатор больше не отключает GraphicRaycaster на чужих панелях. Менять конфигурацию не требуется.

В секции `[PlayerLoop]` каждый переключатель работает независимо от пресета. Balanced сохраняет SSAO. Для сравнения версий закрывайте F10.

| Ключ | По умолчанию | Действие |
|---|---|---|
| DisableSmallPropShadows | false | Отключает тени мелкого декора с диагональю габаритов менее 1,8 м и настенной отделки за 28 м. Исключает основные стены, двери, полы, игроков, врагов и статические пакеты. На тестовой сцене отключение теней увеличило число вызовов отрисовки. |
| CullDistantSkinnedMeshes | true | Скрывает невидимые SkinnedMeshRenderer за 45 м, если они снаружи комплекса или вне прямого обзора через проёмы. Локальный игрок исключён. Возвращает рендер при смене зоны, приближении или использовании консоли. |
| OptimizeFacilityAnimators | true | Приостанавливает завершённые незацикленные анимации стандартных светильников, дверей и подходящих клапанов, если все живые игроки дальше 25 м. Проверяет изменение параметров дверей и питания, а также приближение игроков. Сохраняет состояние контроллера. |
| OptimizeCanvasRebuilds | true | Обновляет F10 до 5 раз в секунду, штатные часы (clockNumber) и вес (weightCounter) до 10 раз в секунду. Очистка поля выполняется сразу. |

Настройки применяются к текущему раунду. При конфликтах с модами, которые меняют аниматоры, параметры дверей или дополнительные камеры, отключите соответствующий флаг. Враги, боевые события, анимации игроков, прицел, выносливость и подсказки взаимодействия не входят в новую оптимизацию анимаций и интерфейса.


## Настройки 1.5.0

По умолчанию выбран Balanced с включённым SSAO. Переключатели секции `[Structure]` действуют независимо от пресета. Для отключения конкретной функции задайте `false` при закрытой игре.

| Ключ | По умолчанию | Действие |
|---|---|---|
| EnableRoomStructureCulling | true | Скрывает дальние статичные меши стен, полов, потолков, настилов и труб, если через цепочку проёмов DunGen нет прямого обзора. |
| DeduplicateSharedMaterials | true | До объединения статических мешей ищет одинаковые копии HDRP/Lit с суффиксом (Instance) у конструкций с одним материалом без MaterialPropertyBlock. Сравнивает имя, шейдер, проходы, ключевые слова, очередь, текстуры, их смещение и масштаб, цвета и числовые свойства. |
| LowerDecorativeColliderThreshold | true | При активном CeilingMeshColliderCleanup включает порог 3,2 м от начала тайла и верхнюю декоративную отделку стен. При false остаются потолочные элементы выше 4,5 м. |
| ShowBoundVerdict | true | В F10 сравнивает время главного потока и GPU. Метки [CPU BOUND] и [GPU BOUND] указывают большее время. При равенстве выводится [MIXED], без данных — [NO TIMING]. Ожидание синхронизации кадров может входить во время CPU. |

При выключенном `EnablePortalRoomCulling` прежнее отсечение использует запас в 1 м сверх дистанции 42 м, пересчитывается при смещении на 0,5 м и учитывает все направления взгляда. Двери считаются открытыми. Проверка ограничивает обзор только через стандартные NormalDoor и HallwayConnector. Отсечение восстанавливает меши при выходе, смене камеры и использовании консоли. Коллайдеры и навигация от него не зависят. Для нестандартных карт с окнами между тайлами или дополнительными камерами можно отключить EnableRoomStructureCulling. Если высота пола отличается от начала тайла, отключите очистку коллайдеров через Custom.


## Настройки 1.4.0

В секции `[Engine]` выберите `Preset` и перезапустите игру. Значения отдельных переключателей сохраняются при смене профиля. Все три готовых профиля включают перечисленные ниже функции, кроме двух настроек изображения, указанных в таблице. Старые настройки дистанций и лимитов остаются отдельными.

| Preset | SSAO | Объёмный туман в комплексе | Другие эффекты камеры |
|---|---|---|---|
| Balanced (по умолчанию) | включено | игровой | игровые |
| Performance | включено | бюджет 0,10 | игровые |
| UltraFPS | выключено | бюджет 0,04 | отключает SSS, Transmission, Distortion и SSR |
| Custom | по флагу | игровой или 0,10 | секция `[Camera]` |

Для ручной настройки используйте `Preset = Custom`. Значения принимают `true` или `false`. По умолчанию последние два флага выключены, остальные включены.

| Ключ | Действие |
|---|---|
| EnableStaticBatching | Объединяет доступные для чтения неподвижные конструкции и трубы в пределах одной комнаты. Отключение вступает в силу при новой генерации. |
| DisableIdleShipCameras | Приостанавливает радар и камеры корабля, когда в радиусе 8 м от монитора нет живых игроков. |
| FullDistantLightCulling | Гасит вторичные точечные источники с радиусом до 12 м за 38 м, возвращает в пределах 36 м. |
| ExteriorCullingInsideFactory | Скрывает выбранные наружные меши и погодные эффекты дальше 60 м внутри комплекса при пустой консоли. |
| CeilingMeshColliderCleanup | Отключает только декоративные потолочные MeshCollider с именами decor/trim выше 4,5 м от начала тайла. Для нестандартных карт лучше выключить. |
| DisableAutoSyncTransforms | Отключает автоматическую синхронизацию физики. Выключите флаг при конфликтах с модами, перемещающими коллайдеры перед запросами. |
| DistantAudioReverbCulling | Отключает AudioReverbFilter за 30 м. |
| UiRebuildGuard | Пропускает повторы текста только у штатных часов, веса и метки F10. |
| LogSpamThrottle | Пропускает подряд идущие одинаковые строки Debug.Log(object) в течение секунды. При включённом OptimizeDungeonGenerationPacing также фильтрует отладочные буквы и расчёты вероятностей только внутри RoundManager.PredictAllOutsideEnemies. Предупреждения и ошибки сохраняются. |
| CacheTraumaBones | Кэширует Transform.Find в четырёх методах поз LethalTrauma через Harmony. |
| DisableSSAO | Отключает экранное затенение основной камеры. |
| ReduceVolumetricFog | Задаёт бюджет тумана в HDRP. При низком исходном качестве проверьте эффект по GPU. |


### CPU 1.3.0

В разделе CPU параметр BudgetMs задаёт целевое время регистрации комнат и объектов на кадр (0,35 мс по умолчанию, диапазон 0,1–1 мс). При уменьшении значения заполнение списков займёт больше кадров. Нативные операции Unity могут выйти за пределы бюджета. Динамические объекты обнаруживаются постепенно, поэтому счётчики F10 могут запаздывать.

DecorativeAnimators разрешает полное отсечение невидимых декоративных аниматоров за пределами Distance.Meters (45 м). Плагин исключает персонажей, игровые триггеры, коллайдеры, корневое движение и клипы с событиями. Логика слуха, сетевые обновления и скрипты LethalTrauma сохраняются. В тесте снизился пик Update оптимизатора, но общий FPS не вырос.

CPU.BudgetMs sets a cooperative registration target of 0.35 ms per frame (0.1–1 ms). Smaller values delay discovery and HUD counts. CPU.DecorativeAnimators allows distant offscreen cosmetic animators to stop updating. Gameplay logic, player poses and networking remain active. See the benchmark for observed peaks and limitations.

### Графика 1.2.0 / Graphics 1.2.0

В тестовой сцене с отключёнными HDLCPatch и Chameleon среднее число вызовов отрисовки сократилось с 1041 до 840. Мод не меняет разрешение игры и не отключает другие плагины самостоятельно. / In one facility test with HDLCPatch and Chameleon disabled, average draw calls dropped from 1041 to 840. This plugin leaves resolution and other plugins unchanged.

| Раздел и настройка / Setting | Значение / Default | Назначение / Effect |
|---|---|---|
| Graphics · Instancing | true | Разрешить инстансинг общих непрозрачных HDRP/Lit материалов в комнатах / Enable instancing for eligible opaque room materials |
| Graphics · SmallProps, PropMeters | true, 33 | Скрывать дальние трубы и мелкий декор, порог 30–35 м / Hide distant pipes and small props with a 2 m return margin |
| Graphics · RoomDecals | true | Ограничить проекторы комнат порогом PropMeters / Cap room projector distance at PropMeters |
| Graphics · MinorShadows, ShadowPixels | true, 256 | Предел для точечных источников радиусом до 12 м, 128/256/512 / Short-range room point light shadow cap |
| Camera · DisableSubsurfaceScattering, DisableTransmission, DisableDistortion, DisableSSR, DisableTransparentSSR | true | Упрощать отрисовку внутри комплекса / Disable selected HDRP passes on the interior gameplay camera |
| Camera · DisableVolumetrics | false | Оставлять объёмный туман / Keep volumetric fog by default |

F10 показывает количество скрытых объектов и материалов, для которых мод включил инстансинг. Эта цифра не равна количеству объединённых вызовов. Если пропадают детали на удалённых камерах, отключите SmallProps. Если изменились стекло, блики или эффекты других модов, верните нужный проход через Camera. Изменения общих материалов и рендереров видны другим камерам.

F10 shows hidden objects and materials changed by the instancing option. Actual batch counts depend on the render pipeline. Shared renderer and material changes affect secondary views. Turn off SmallProps for missing distant details or restore individual Camera passes for glass, reflections and modded effects. Room registration is time-sliced. Distance checks handle up to 192 details at a time when the viewpoint moves.

### Настройки расстояния / Distance settings

В разделе Distance все переключатели по умолчанию включены. Параметры можно менять независимо. / Distance switches default to on and can be changed independently.

| Параметр / Setting | Эффект / Effect |
|---|---|
| SharedLeaves | Сравнение материалов листвы без клонирования / Compare shared foliage materials without cloning |
| Audio | Реже обновлять далёкие неслышимые источники / Throttle distant silent or virtual sources |
| Hazards | Только отключённые турели, неактивные мины и отремонтированные клапаны без тумана / Idle hazards only |
| EnemyVisibility | Проверка видимости аниматора без замедления ИИ / Animator visibility only, no AI logic throttling |
| Meters, Hz | Порог 45 м (40–50), целевая частота 12 Гц (10–15) / Distance and target rate |
| Skinning, Particles | Ограничить невидимые дальние меши и зацикленные эффекты пара, пыли и искр / Limit distant offscreen skinning and ambient loops |
| Volumetrics | Убрать вклад дальних точечных источников в туман / Suppress distant point light scattering |
| EffectsMeters | 38 м (35–40) / Visual cutoff |

Тени возвращаются на 3 м ближе порога. Резкие изменения всё ещё возможны. Мод сохраняет игровые скрипты подбора и сетевые обновления. Очистка использует Resources.UnloadUnusedAssets и не удаляет вручную ресурсы других модов. Выигрыш FPS зависит от сцены. Для сравнения переключайте Enabled при одинаковом положении камеры.

## English

Version 1.8.0 keeps the light budget during preset changes. [Pacing] switches work independently across all profiles. Cosmetic fan culling, terrain rendering and vanilla HUD guards are enabled by default. Experimental collider switches are off by default and never remove host collision.

Version 1.7.0 limits facility shadow lights to 6 / 4 / 2 by preset. Set ResolutionScalePreset in [Resolution] to Native, Low_60, Medium_75, High_125, Ultra_150 or Custom (CustomRenderScale 0.50–2.00). This scales PlayerScreen independently of UI. Motion vectors can be skipped when motion blur is off. Detached LethalTrauma parts fall back to the original suit when their temporary stain material expires.

Client-side Lethal Company plugin for BepInEx 5. Copy only `LethalOptimizer.dll` to `BepInEx/plugins` and restart. No LethalTrauma or MCP dependency. Edit `BepInEx/config/fudamx.lethaloptimizer.cfg` after first launch with the game closed or use a compatible config manager.

Press **F10** for FPS at up to 5 Hz, mean frame time, rolling P95 (up to 240 frames), latest Unity CPU main/GPU timings, scene counts and memory. Unity ProfilerRecorder supplies fallback main-thread and GPU timings. Missing readings appear as unavailable. The top three sampled script groups are scene-wide inclusive CPU times. Opening the panel installs temporary Harmony probes and can cause a hitch. Close it for FPS benchmarking. The highlighted guess uses thresholds and cannot attribute actual frame cost. Renderer visibility includes other cameras. Counters refresh twice a second from cached inventories. Dynamic object types refresh on separate schedules. Room props and lights are indexed at landing. Inventory scans and text refreshes allocate memory. Hidden HUD skips sampling and rendering.

Facility shadows switch back on 3 m inside the cutoff. Visible transitions remain possible. Physics sleep preserves game update scripts and normal collision wake-up. Cleanup uses Unity's unused asset sweep without forcibly destroying resources owned by other plugins. Performance varies by scene.

## Сборка / Build

.NET SDK 10 for tests. Local game and BepInEx assemblies only. The project detects the adjacent game folder or one extra nested level. Override GameDir for other layouts.

```powershell
dotnet run --project tests -c Release
dotnet build -c Release -p:GameDir="D:\Games\Lethal Company"
```

Output: `bin/Release/netstandard2.1/LethalOptimizer.dll`. GitHub releases are published with GitHub CLI from a tested local build. Game assemblies are excluded.
