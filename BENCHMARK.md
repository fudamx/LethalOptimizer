# v1.0.0 · Experimentation

**Итог повторной серии** — 49,90 → 57,39 FPS, 20,04 → 17,43 мс за кадр. Прирост около 15% относится к одной сцене. Первый замер пересекался с пересборкой. Вторая серия прошла без команд сборки.

Live Lethal Company via BepInEx MCP, Unity 2022.3.62f2, Mono, BepInEx 5.4.23.5. Solo host, mod pack includes LethalTrauma, HDLCPatch, MoreCompany and Mirage. Fixed gameplay camera at interior entrance, player on ship, 102 DunGen tiles. Simulation continued, game in background. DLL hot-loaded from plugins, module ID d1d238b9-bfc1-4052-9bb0-864eff5d2760. No Unity Editor Play Mode.

Each series used OFF / ON / ON / OFF, ~1.8 s settling per interval, HUD hidden. Counted Update callbacks over realtime elapsed. Pooled FPS = total frames / seconds. Mean frame time = seconds × 1000 / frames.

| Series | OFF FPS | ON FPS | ON FPS | OFF FPS | Pooled OFF | Pooled ON |
|---|---:|---:|---:|---:|---:|---:|
| Initial, concurrent rebuild | 44.31 | 58.64 | 58.67 | 55.67 | 49.99 | 58.66 |
| Repeat | 47.93 | 59.55 | 55.23 | 51.88 | 49.90 | 57.39 |

Repeat OFF 1110 frames / 22.24234 s, ON 1272 frames / 22.16528 s. Differences include normal scene variation. No general FPS guarantee.

Virtual F10 through Unity Input System opened and closed the HUD. Sample with optimizations enabled showed 21 active shadow lights, 33 culled, 41 decals and 9 AI. CPU main and GPU timings unavailable. This is a smoke test. Multiplayer, full-day cleanup, GC allocation profiling and all mod interactions remain unverified.
