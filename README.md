# LethalOptimizer 1.0.0

[Скачать DLL / Download DLL](https://github.com/fudamx/LethalOptimizer/releases/download/v1.0.0/LethalOptimizer.dll) · [Benchmark](BENCHMARK.md)

## Русский

Клиентский мод для Lethal Company с BepInEx 5. Скопируйте только `LethalOptimizer.dll` в `BepInEx/plugins` и перезапустите игру. LethalTrauma и MCP для работы не нужны.

**F10** открывает и скрывает панель. Средний FPS и время кадра обновляются каждые полсекунды. P95 охватывает последние 240 кадров или меньше после открытия. CPU и GPU показывают последний доступный замер Unity. При отсутствии данных выводится n/a. Цветная строка даёт предположение по таймингам, сборкам мусора и количеству объектов. Она не измеряет стоимость каждого эффекта. Видимость учитывает все камеры Unity.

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

Тени возвращаются на 3 м ближе порога. Резкие изменения всё ещё возможны. Мод сохраняет игровые скрипты подбора и сетевые обновления. Очистка использует Resources.UnloadUnusedAssets и не удаляет вручную ресурсы других модов. Выигрыш FPS зависит от сцены. Для сравнения переключайте Enabled при одинаковом положении камеры.

## English

Client-side Lethal Company plugin for BepInEx 5. Copy only `LethalOptimizer.dll` to `BepInEx/plugins` and restart. No LethalTrauma or MCP dependency. Edit `BepInEx/config/fudamx.lethaloptimizer.cfg` after first launch with the game closed or use a compatible config manager.

Press **F10** for half-second FPS, mean frame time, rolling P95 (up to 240 frames), latest Unity CPU main/GPU timings, scene counts and memory. Missing timings appear as n/a. The highlighted guess uses thresholds and cannot attribute actual frame cost. Renderer visibility includes other cameras. Counters refresh twice a second from a scene inventory refreshed every ten seconds. Room props and lights are indexed at landing. Inventory scans and text refreshes allocate memory. Hidden HUD skips sampling and rendering.

Facility shadows switch back on 3 m inside the cutoff. Visible transitions remain possible. Physics sleep preserves game update scripts and normal collision wake-up. Cleanup uses Unity's unused asset sweep without forcibly destroying resources owned by other plugins. Performance varies by scene.

## Сборка / Build

.NET SDK 10 for tests. Local game and BepInEx assemblies only. The project detects the adjacent game folder or one extra nested level. Override GameDir for other layouts.

```powershell
dotnet run --project tests -c Release
dotnet build -c Release -p:GameDir="D:\Games\Lethal Company"
```

Output: `bin/Release/netstandard2.1/LethalOptimizer.dll`. GitHub releases are published with GitHub CLI from a tested local build. Game assemblies are excluded.
