# LethalOptimizer 1.1.0

[Скачать DLL / Download DLL](https://github.com/fudamx/LethalOptimizer/releases/download/v1.1.0/LethalOptimizer.dll) · [Профиль и тесты / Benchmark](PROFILE-1.1.md)

## Русский

Клиентский мод для Lethal Company с BepInEx 5. Скопируйте только `LethalOptimizer.dll` в `BepInEx/plugins` и перезапустите игру. LethalTrauma и MCP для работы не нужны.

**F10** открывает и скрывает панель. Средний FPS и время кадра обновляются каждые полсекунды. P95 охватывает последние 240 кадров или меньше после открытия. Если FrameTimingManager не отдаёт данные, панель усредняет доступные счётчики Main Thread и GPU Frame Time за полсекунды. При отсутствии измерений выводится unavailable. Строка Script CPU показывает три самые дорогие из отслеживаемых групп по времени на кадр во всей активной сцене. Открытие F10 временно подключает измерение методов через Harmony, что может вызвать короткую паузу. Для сравнения FPS закройте панель. Цветная строка даёт предположение по таймингам, сборкам мусора и количеству объектов. Она не измеряет стоимость каждого эффекта. Видимость учитывает все камеры Unity.

После запуска откройте `BepInEx/config/fudamx.lethaloptimizer.cfg`. Меняйте параметры при закрытой игре или через совместимый менеджер конфигурации.

| Параметр / Setting | По умолчанию / Default | Назначение / Effect |
|---|---|---|
| Enabled | true | Все оптимизации кроме панели / Optimization master switch |
| Interior, ShadowMeters | true, 40 | Тени света и мелких объектов в комнатах DunGen, 35–45 м / Facility shadow range, 35–45 m |
| Scrap | true | Убирать тени мелкого лежащего лома / Suppress small dropped scrap shadows |
| Sleep | true | Усыплять неподвижные физические тела через 2 с / Sleep still scrap and ragdoll bodies after 2 s |
| Cleanup | true | Выгружать неиспользуемые ресурсы при возврате на орбиту / Unload unused assets on return to orbit |
| Decals, DecalMeters | true, 25 | Ограничить дальность декалей, 1–100 м / Limit decal distance, 1–100 m |
| Key | F10 | Клавиша панели / Overlay key |

### Новое в 1.1.0 / New in 1.1.0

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

Client-side Lethal Company plugin for BepInEx 5. Copy only `LethalOptimizer.dll` to `BepInEx/plugins` and restart. No LethalTrauma or MCP dependency. Edit `BepInEx/config/fudamx.lethaloptimizer.cfg` after first launch with the game closed or use a compatible config manager.

Press **F10** for half-second FPS, mean frame time, rolling P95 (up to 240 frames), latest Unity CPU main/GPU timings, scene counts and memory. Unity ProfilerRecorder supplies fallback main-thread and GPU timings. Missing readings appear as unavailable. The top three sampled script groups are scene-wide inclusive CPU times. Opening the panel installs temporary Harmony probes and can cause a hitch. Close it for FPS benchmarking. The highlighted guess uses thresholds and cannot attribute actual frame cost. Renderer visibility includes other cameras. Counters refresh twice a second from a scene inventory refreshed every ten seconds. Room props and lights are indexed at landing. Inventory scans and text refreshes allocate memory. Hidden HUD skips sampling and rendering.

Facility shadows switch back on 3 m inside the cutoff. Visible transitions remain possible. Physics sleep preserves game update scripts and normal collision wake-up. Cleanup uses Unity's unused asset sweep without forcibly destroying resources owned by other plugins. Performance varies by scene.

## Сборка / Build

.NET SDK 10 for tests. Local game and BepInEx assemblies only. The project detects the adjacent game folder or one extra nested level. Override GameDir for other layouts.

```powershell
dotnet run --project tests -c Release
dotnet build -c Release -p:GameDir="D:\Games\Lethal Company"
```

Output: `bin/Release/netstandard2.1/LethalOptimizer.dll`. GitHub releases are published with GitHub CLI from a tested local build. Game assemblies are excluded.
