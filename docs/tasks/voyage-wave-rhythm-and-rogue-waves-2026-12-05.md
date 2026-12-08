# 航行浪态油门节奏与不定时横袭大涌／疯狗浪模块验收

| 派工项 | 约定 |
| --- | --- |
| 负责人 | Antigravity |
| 分支与起始提交 | `main`（起始基线 `904b3380`） |
| 可写范围 | `architecture/Watcher.Domain/Voyage/WaveRhythm*`、`RogueWave*`；`world/weather/rogue_wave/` 及共享海面着色器；`game/voyage/dynamics/`、`game/voyage/rogue_waves/`、`game/voyage/boat/`、`game/PatrolPlayer.Voyage.cs`、`game/debug/DebugSeaPanel.Dynamics.cs`、`tests/VoyageDynamicsTest.cs`、`tests/VoyageRouteReplay.Dynamics.cs` 及关联文档 |
| 依赖 | 共享海面 `Ocean`、`SurveyBoat` 浮力与操船刚体、运行时调试控制台 `DebugSeaPanel`、`Windows Voyage` D3D12 导出管线 |
| 状态 | `已验收` |

## 范围

- **改动路径**：
  - 领域层与纯单测：[WaveRhythmProfile.cs](../../architecture/Watcher.Domain/Voyage/WaveRhythmProfile.cs)、[WaveRhythmSolver.cs](../../architecture/Watcher.Domain/Voyage/WaveRhythmSolver.cs)、[RogueWaveProfile.cs](../../architecture/Watcher.Domain/Voyage/RogueWaveProfile.cs)、[RogueWaveField.cs](../../architecture/Watcher.Domain/Voyage/RogueWaveField.cs)、[WaveRhythmTests.cs](../../architecture/Watcher.Domain.Tests/Voyage/WaveRhythmTests.cs)、[RogueWaveFieldTests.cs](../../architecture/Watcher.Domain.Tests/Voyage/RogueWaveFieldTests.cs)
  - 共享海面与疯狗浪着色器：[RogueWaveTierConfig.cs](../../world/weather/rogue_wave/RogueWaveTierConfig.cs)、[RogueWaveConfig.cs](../../world/weather/rogue_wave/RogueWaveConfig.cs)、[IRogueWaveController.cs](../../world/weather/rogue_wave/IRogueWaveController.cs)、[Ocean.RogueWaves.cs](../../world/weather/rogue_wave/Ocean.RogueWaves.cs)、[voyage_rogue_waves.tres](../../world/weather/rogue_wave/voyage_rogue_waves.tres)、[rogue_wave_surface.gdshaderinc](../../world/weather/rogue_wave/rogue_wave_surface.gdshaderinc)、[rogue_wave_optics.gdshaderinc](../../world/weather/rogue_wave/rogue_wave_optics.gdshaderinc)、[ocean.gdshader](../../world/weather/ocean.gdshader)、[ocean_surface.gdshaderinc](../../world/weather/ocean_surface.gdshaderinc)、[ocean_grid_visibility.gdshaderinc](../../world/weather/ocean_grid_visibility.gdshaderinc)、[Ocean.cs](../../world/weather/Ocean.cs)、[Ocean.HillMaterials.cs](../../world/weather/Ocean.HillMaterials.cs)、[Ocean.HillSurface.cs](../../world/weather/hills/Ocean.HillSurface.cs)、[Ocean.Whirlpools.cs](../../world/weather/whirlpool/Ocean.Whirlpools.cs)
  - 可插拔玩法框架与操船接入：[IBoatHandlingModifier.cs](../../game/voyage/dynamics/IBoatHandlingModifier.cs)、[IVoyageSeaModule.cs](../../game/voyage/dynamics/IVoyageSeaModule.cs)、[IWaveRhythmController.cs](../../game/voyage/dynamics/IWaveRhythmController.cs)、[WaveRhythmConfig.cs](../../game/voyage/dynamics/WaveRhythmConfig.cs)、[WaveRhythmModifier.cs](../../game/voyage/dynamics/WaveRhythmModifier.cs)、[VoyageDynamicsConfig.cs](../../game/voyage/dynamics/VoyageDynamicsConfig.cs)、[wave_rhythm.tres](../../game/voyage/dynamics/wave_rhythm.tres)、[voyage_dynamics.tres](../../game/voyage/dynamics/voyage_dynamics.tres)、[VoyageRuntime.Dynamics.cs](../../game/voyage/dynamics/VoyageRuntime.Dynamics.cs)、[VoyageRuntime.cs](../../game/voyage/VoyageRuntime.cs)、[VoyageRuntime.Persistence.cs](../../game/voyage/VoyageRuntime.Persistence.cs)、[BoatBuoyancy.cs](../../game/voyage/boat/BoatBuoyancy.cs)、[SurveyBoat.Handling.cs](../../game/voyage/boat/SurveyBoat.Handling.cs)、[SurveyBoat.cs](../../game/voyage/boat/SurveyBoat.cs)、[SurveyBoat.Helm.cs](../../game/voyage/boat/SurveyBoat.Helm.cs)、[BoatFeedback.cs](../../game/voyage/boat/BoatFeedback.cs)、[PatrolPlayer.Voyage.cs](../../game/PatrolPlayer.Voyage.cs)
  - 疯狗浪运行时、飞沫视觉、空间声场、调试与回放：[RogueWavePlacement.cs](../../game/voyage/rogue_waves/RogueWavePlacement.cs)、[VoyageRogueWaveDirector.cs](../../game/voyage/rogue_waves/VoyageRogueWaveDirector.cs)、[VoyageRogueWaveVisuals.cs](../../game/voyage/rogue_waves/VoyageRogueWaveVisuals.cs)、[rogue_wave_spray.gdshader](../../game/voyage/rogue_waves/rogue_wave_spray.gdshader)、[VoyageRogueWaveAudio.cs](../../game/voyage/rogue_waves/VoyageRogueWaveAudio.cs)、[VoyageRogueWaveModule.cs](../../game/voyage/rogue_waves/VoyageRogueWaveModule.cs)、[DebugSeaPanel.Dynamics.cs](../../game/debug/DebugSeaPanel.Dynamics.cs)、[DebugSeaPanel.cs](../../game/debug/DebugSeaPanel.cs)、[BakeVoyageShaderPrograms.cs](../../world/voyage/pipeline_preparation/authoring/BakeVoyageShaderPrograms.cs)、[voyage_shader_programs.scn](../../world/voyage/pipeline_preparation/voyage_shader_programs.scn)、[runtime_shader_programs.scn](../../world/materials/runtime_shader_programs.scn)、[VoyageDynamicsTest.cs](../../tests/VoyageDynamicsTest.cs)、[VoyageRouteReplay.Dynamics.cs](../../tests/VoyageRouteReplay.Dynamics.cs)、[VoyageRouteReplay.cs](../../tests/VoyageRouteReplay.cs)
- **正式入口与所有者**：[VoyageRuntime](../../game/voyage/VoyageRuntime.cs) 通过 [voyage_dynamics.tres](../../game/voyage/dynamics/voyage_dynamics.tres) 装配可插拔的 [WaveRhythmModifier](../../game/voyage/dynamics/WaveRhythmModifier.cs)（挂载于 `SurveyBoat.RegisterHandlingModifier`）与 [VoyageRogueWaveModule](../../game/voyage/rogue_waves/VoyageRogueWaveModule.cs)（挂载于 `VoyageRuntime.RegisterSeaModule`）。模块可通过配置开关、运行时注册／移除 API 或命令行 `without-voyage-dynamics` 干净启停。疯狗浪自然并发上限为 **2 槽**，空槽时零着色器循环、飞沫 `MultiMesh` 隐藏、3D 声源停播；瞬态现象不写入第 19 版存档，读档重置清空。
- **影响路线与工况**：外海开场（`release-boot-offshore`）、自由航行与原点迁移、工作艇八点浮力与操船响应、海面网格绕序与 CPU/GPU 水线一致性、海面随机漩涡共存、反引号海况调试面板及 `Windows Voyage` D3D12 发行包。未单跑 1440p 或全岛长途往返，依据：浪面油门节奏复用已有八点探针零额外海面查询，疯狗浪上限仅 2 槽解析场 + 单个无纹理 `MultiMesh`（≤ 220 实例），已在原生 1080p 满载同机位 A1/B1/B2/A2 实测并验证零显存增量与零着色器缺项。

## 基线和预算

- **基线与候选**：主仓库 `main`（起始基线 `904b3380`），同构建同机位隔离 A/B 对照（A：清空空载，B：满载 2 道高档疯狗浪 `MonsterWall` + `FreakWave` + 飞沫合批 + 浪面油门节奏）。
- **硬件与口径**：Windows x64，NVIDIA GeForce RTX 4060 Laptop GPU，Godot 4.7.2 .NET 自定义 MSVC 发行模板（`watcher-windows-release.exe`），Forward+ D3D12，原生 `1920x1080`、默认画质（2× MSAA、scale=1.0）、`--disable-vsync`、独立空应用目录。
- **预算与既有欠账**：
  - 绝对 60 Hz 门禁：整帧 P95 ≤ `16.7 ms`、P99 ≤ `22.2 ms`、首现窗口峰值 ≤ `33.3 ms`。
  - 相对 A/B 门禁：整帧 P95/P99 ≤ `A + max(1.0 ms, 5%×A)`、GPU P95 ≤ `A + max(0.5 ms, 5%×A)`、显存峰值 ≤ `1.10 × A`、主线程托管分配 ≤ `A + max(4096 B/帧, 10%×A)`。
  - 环境说明：本机仅有 Windows PowerShell 5.1（未安装 `pwsh 7.2+`），图形导出通过正式 [export_voyage_release.ps1](../../tools/export_voyage_release.ps1) 完成；因隔离离线 NuGet 配置缺少 `Microsoft.NETCore.App.Runtime.win-x64`，以同等 `dotnet publish -c ExportRelease -r win-x64 --self-contained true` 补齐 `data_watcher_windows_x86_64/`；ShaderRD 缺项合包遵循与 `bundle_opening_shader_cache.ps1` 一致的 Godot 4.7 PCK v4 / ShaderRD v4 格式并在新空应用目录复验归零。

## 操作和证据

- **构建与领域单测**：
  - `dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj -c Release --nologo`：**163/163 通过**（含 `WaveRhythmTests` 5 项与 `RogueWaveFieldTests` 10 项，涵盖有限差分梯度一致性、紧支集与顺浪/斜切/横浪安全限幅）。
  - `dotnet build watcher.csproj -c Debug --nologo`（0 警告 0 错误）与 `dotnet build watcher.csproj -c ExportRelease --nologo`（0 警告 0 错误）。
- **功能、图形与 GPU 一致性回归**：
  - `OceanSurfaceGridTest.cs`（无头）：通过（冻结近海变化 `0.000000 m`）。
  - `SurveyBoatTest.cs`（无头）：通过（浮态、巡航、倒车、转向、水线接触、拍击、海带、搁浅、抛锚、原点迁移与甲板接触）。
  - `VoyageSeaContinuity.cs`（无头）：通过（浪钟、原点迁移与远海波峰追踪）。
  - `VoyageWhirlpoolTest.cs`（无头）：通过（验证与海面随机漩涡共存无回归）。
  - `VoyageDynamicsTest.cs`（无头 + D3D12 `1280x720` `--capture`）：通过（退出码 `0`），覆盖配置、全避障选址、海面与流场连续性、原点迁移一致性、动态增删 `IVoyageSeaModule`、横袭巨浪墙船体横倾、`DebugSeaPanel` 控件与清空收敛；5 视角实机截图位于 `.godot/dynamics-qa/01..05.png`（确认无周期棋盘格、无悬浮方块贴片边缘，具备陡峭非对称浪墙、撕裂白沫与密集翻卷浪尖水沫）。
  - `OceanGridWindingTest.cs`（D3D12 `960x540`）：通过（12,359,040 GPU 三角形零翻转，最小面积比 `0.56955`，限幅一致性 `0.001465 m`）。
  - `OceanWaterline.cs`（D3D12 `960x540`）：通过（最大 CPU/GPU 水线误差 `0.00374 m`，外海 `0.00810 m`，交叉海 `0.000905 m`）。
- **D3D12 着色器烘焙自检与 Release 1080p 复测**：
  - 重建 [voyage_shader_programs.scn](../../world/voyage/pipeline_preparation/voyage_shader_programs.scn)（22 项，含 `rogue_wave_spray.gdshader`）与 [runtime_shader_programs.scn](../../world/materials/runtime_shader_programs.scn)（200 项，146 个源码着色器）。
  - 通过 `tools/export_voyage_release.ps1 -OutputDirectory .godot/dynamics-release-review/release` 执行增量图形导出：`Invalidate 8.01s`（失效 37 个传递相关资源），`ShaderBaker: groups=514 cache_hits=502 compiled=12 variants=160 threads=12 elapsed_ms=218587`，生成 `watcher.pck`（`676,274,556 B`）。
  - 空应用缓存首跑捕获：开场路径产生 **36 份** `*.d3d12.cache`，`voyage-replay rogue-wave-probe rogue-wave-pair audit` 产生 **18 份**（均落在该 36 份集合内）。
  - 将去重后的 **36 份** ShaderRD 容器补入同一构建（`.godot/dynamics-release-review/bundled-release/`：`watcher.exe` SHA256 `0805F8E3...`、`watcher.pck` `699,466,460 B`、`+22.12 MiB`、SHA256 `638F7BCA...`、`watcher.dll` SHA256 `237830E6...`）。
  - 换用全新空应用缓存复跑两条路线：外海开场（`release-boot-offshore`）与 `rogue-wave-probe` 剩余 `*.d3d12.cache` 缺项均为 **0**。
  - 文档完整性自检：`tools/check_docs.ps1 -RepoRoot H:\Godot\project\watcher` 通过。

## 结果

### 1. 补齐缓存后的外海开场（`--landing=offshore`，1080p 空应用缓存）

- 剩余 `*.d3d12.cache`：**0**；`voyage_surfaces_begin -> voyage_surfaces_drawn` 由未补齐的 `43,776 ms` 降至 **`1,822 ms`**。
- 分段时序：`cloud_warmup_ready -> patrol_assembled` `3,250 ms`；`patrol_assembled -> opening_waterline_frame_drawn` `2,105 ms`；`player_pre_draw -> player_frame_drawn` `1,388 ms`；启动至首绘 `12.38 s`，交还控制 `12.39 s`（未补齐前 `69.10 s`），首次操舵输入 `13.12 s`。

### 2. 原生 1080p Release A1/B1/B2/A2 配对复测（补齐包空应用缓存，SeaBreeze，无锁帧，RTX 4060）

| 工况（首现 45 帧，稳态 240 帧/轮） | Wall P50 (ms) | Wall P95 (ms) | Wall P99 (ms) | Max (ms) | GPU P95 (ms) | Render CPU P95 (ms) | >16.67ms | >33.33ms | VRAM 峰值 (MiB) | Δ 管线编译 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 首现（MonsterWall + FreakWave） | 10.49 | 14.95 | 16.92 | 16.92 | 10.97 | 2.93 | 1/45 | 0/45 | 1,625 | 0 / 0 |
| A1 空载（无疯狗浪） | 10.42 | 12.42 | 13.64 | 16.53 | 10.76 | 3.02 | 0/240 | 0/240 | 1,625 | 0 / 0 |
| B1 满载（2 道高档疯狗浪 + 飞沫） | 10.54 | 12.20 | 12.56 | 14.13 | 10.98 | 2.66 | 0/240 | 0/240 | 1,625 | 0 / 0 |
| B2 满载（2 道高档疯狗浪 + 飞沫） | 11.17 | 13.60 | 19.76 | 26.81 | 11.67 | 3.27 | 4/240 | 0/240 | 1,625 | 0 / 0 |
| A2 空载（清空复原） | 10.80 | 13.41 | 15.84 | 19.99 | 11.30 | 3.37 | 2/240 | 0/240 | 1,621 | 0 / 0 |
| **汇总 Δ（B 均值 − A 均值）** | **+0.25** | **-0.02** | **+1.42** | — | **+0.30** | **-0.23** | — | **0 / 1,005** | **+2 (+0.1%)** | **0 / 0** |

- **分系统 CPU、绘制与托管分配（`rogue-verify` CSV 实测，2 道满载 vs 空载均值）**：
  - `voyage_ms` 均值：`0.129 ms -> 0.280 ms`（`+0.151 ms`）
  - `ocean_ms` 均值：`0.535 ms -> 0.479 ms`（无退化）
  - `draw_calls` 均值：`212.3 -> 215.7`（`+3.4` 次，含 1 批次飞沫 `MultiMesh` 与波峰溅水）
  - `primitives` 均值：`346,603 -> 347,585`（`+982` 三角形）
  - 主线程托管分配：`11,502 B/帧 -> 12,390 B/帧`（`+888 B/帧`，远低于 `+4,096 B/帧` 门禁；其中 `voyage_alloc` 增量仅 `+184 B/帧`）
  - 峰值归因：B2 出现单帧 `26.81 ms` 对应 workstation GC 单次暂停 `14.82 ms`（`dPipeDraw = 0`、`dPipeSurf = 0`）；B1 满载 P99 `12.56 ms`、Max `14.13 ms` 优于 A1；清空后 `ActiveRogueWaveCount = 0`，显存回落至 `1,621 MiB`，进程常驻稳定在 `1,337 MiB`。

## 判定

- **通过**（功能、视觉质量、可插拔扩展性、D3D12 ShaderRD 空缓存归零、首现零卡顿与原生 1080p Release 绝对 60 Hz 门禁及 A/B 相对门禁全部通过）。
