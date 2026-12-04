# 航行海面随机漩涡系统与 D3D12 发行验收

## 范围

- **改动路径**：
  - 领域与可配置资源：[WhirlpoolProfile.cs](../../architecture/Watcher.Domain/Voyage/WhirlpoolProfile.cs)、[WhirlpoolField.cs](../../architecture/Watcher.Domain/Voyage/WhirlpoolField.cs)、[WhirlpoolConfig.cs](../../world/weather/whirlpool/WhirlpoolConfig.cs)、[WhirlpoolTierConfig.cs](../../world/weather/whirlpool/WhirlpoolTierConfig.cs)、[voyage_whirlpools.tres](../../world/weather/whirlpool/voyage_whirlpools.tres)
  - 共享海面与着色器：[Ocean.Whirlpools.cs](../../world/weather/whirlpool/Ocean.Whirlpools.cs)、[IWhirlpoolController.cs](../../world/weather/whirlpool/IWhirlpoolController.cs)、[whirlpool_surface.gdshaderinc](../../world/weather/whirlpool/whirlpool_surface.gdshaderinc)、[whirlpool_optics.gdshaderinc](../../world/weather/whirlpool/whirlpool_optics.gdshaderinc)、[ocean.gdshader](../../world/weather/ocean.gdshader)、[ocean_surface.gdshaderinc](../../world/weather/ocean_surface.gdshaderinc)、[ocean_grid_visibility.gdshaderinc](../../world/weather/ocean_grid_visibility.gdshaderinc)、[Ocean.cs](../../world/weather/Ocean.cs)、[Ocean.Hills.cs](../../world/weather/Ocean.Hills.cs)、[Ocean.HillMaterials.cs](../../world/weather/Ocean.HillMaterials.cs)、[Ocean.HillSurface.cs](../../world/weather/hills/Ocean.HillSurface.cs)
  - 调度、选址、玩法、视效与声场：[WhirlpoolPlacement.cs](../../game/voyage/whirlpools/WhirlpoolPlacement.cs)、[VoyageWhirlpoolDirector.cs](../../game/voyage/whirlpools/VoyageWhirlpoolDirector.cs)、[VoyageRuntime.Whirlpools.cs](../../game/voyage/whirlpools/VoyageRuntime.Whirlpools.cs)、[VoyageWhirlpoolVisuals.cs](../../game/voyage/whirlpools/VoyageWhirlpoolVisuals.cs)、[VoyageWhirlpoolAudio.cs](../../game/voyage/whirlpools/VoyageWhirlpoolAudio.cs)、[whirlpool_mist.gdshader](../../game/voyage/whirlpools/whirlpool_mist.gdshader)、[whirlpool_splash.gdshader](../../game/voyage/whirlpools/whirlpool_splash.gdshader)、[whirlpool_debris.gdshader](../../game/voyage/whirlpools/whirlpool_debris.gdshader)、[whirlpool_debug_ring.gdshader](../../game/voyage/whirlpools/whirlpool_debug_ring.gdshader)、[SurveyBoat.Hazards.cs](../../game/voyage/boat/SurveyBoat.Hazards.cs)、[SurveyWalker.cs](../../game/locomotion/SurveyWalker.cs)、[CoastalSubmersion.cs](../../world/weather/submersion/CoastalSubmersion.cs)、[StormFlotsamManager.cs](../../game/voyage/offshore/StormFlotsamManager.cs)
  - 调试面板、烘焙与测试：[DebugSeaPanel.Whirlpools.cs](../../game/debug/DebugSeaPanel.Whirlpools.cs)、[DebugSeaPanel.cs](../../game/debug/DebugSeaPanel.cs)、[BakeVoyageShaderPrograms.cs](../../world/voyage/pipeline_preparation/authoring/BakeVoyageShaderPrograms.cs)、[voyage_shader_programs.scn](../../world/voyage/pipeline_preparation/voyage_shader_programs.scn)、[WhirlpoolFieldTests.cs](../../architecture/Watcher.Domain.Tests/Voyage/WhirlpoolFieldTests.cs)、[VoyageWhirlpoolTest.cs](../../tests/VoyageWhirlpoolTest.cs)、[VoyageRouteReplay.Whirlpools.cs](../../tests/VoyageRouteReplay.Whirlpools.cs)
- **正式入口与所有者**：[VoyageRuntime](../../game/voyage/VoyageRuntime.cs) 在正式航行中默认创建并持有 `VoyageWhirlpoolDirector`、`VoyageWhirlpoolVisuals` 与 `VoyageWhirlpoolAudio`，经 `Ocean.PublishWhirlpools` 发布至共享海面（最多 8 槽、自然默认上限 6 槽且同场至多 1 个大/超大主涡；空闲时零循环、次级 MultiMesh 隐藏、音源全停）。瞬态现象，不写入第 19 版航程存档，读档/恢复点重置清空。
- **影响路线与工况**：港湾开场（`release-boot-harbour-1080p`）、远海自由航行与原点迁移、小艇浮力/拍击/熄火、落水潜泳与扣血、漂流物卷带、反引号调试海况面板与画质分档。未单跑 1440p 专项或全岛长途往返，依据：漩涡为局部海面解析场与 2 个极低面数 MultiMesh（满载 5 涡 ≤ 384 三角形 / +2.8 draw calls），已在原生 1080p 满载同机位 A1/B1/B2/A2 实测并验证零显存增量与零着色器缺项。

## 基线和预算

- **基线与候选**：隔离 worktree `.godot/worktrees/voyage-whirlpools`（分支 `feat/voyage-whirlpools`），基线快照 `e50c199c`（包含主工作区在途 31 项改动），候选包含完整漩涡实现。
- **硬件与口径**：Windows x64，NVIDIA GeForce RTX 4060 Laptop，Godot 4.7.2 .NET 自定义发行模板（`watcher-windows-release.exe`），Forward+ D3D12，原生 `1920x1080`、默认画质（2× MSAA、scale=1.0）、`--disable-vsync`、独立空应用目录。
- **预算与既有欠账**：
  - 相对 A/B 门禁：整帧 P95 ≤ `A + max(1.0 ms, 5%×A)`，整帧 P99 ≤ `A + max(1.0 ms, 5%×A)`，GPU P95 ≤ `A + max(0.5 ms, 5%×A)`，显存峰值 ≤ `1.10 × A`，主线程托管分配 ≤ `A + max(4096 B/帧, 10%×A)`。
  - 既有欠账：本机 RTX 4060 Laptop 在原生 1080p 全分辨率未限帧开阔海面工况下，空载基线 A 自身约为 P50 `21.6–21.9 ms` / P95 `24.0–25.0 ms`；`CoastGeometryBudget` 海岸基线既有超标（`watch-spawn` 642k 三角）；`RuntimeDebugConsoleTest` 第 523 行既有基线失败（提交 `020a7ca0` 将开局系缆改为锚泊允许 0.65 m 摆动，该行仍以 `IsEqualApprox` 断言零位移）。

## 操作和证据

- **构建与单测**：
  - `dotnet build watcher.csproj -c Debug --nologo`（0 警告 0 错误）与 `dotnet build watcher.csproj -c ExportRelease --nologo`（0 警告 0 错误）
  - `dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj -c Release --nologo`：99/99 通过（含 11 项 `WhirlpoolFieldTests`）
- **功能、UI 与图形回归**：
  - `VoyageWhirlpoolTest.cs`（无头 + D3D12 `1280x720` `--capture`）：配置、全避障选址（泊位/岸线/障碍/重叠）、CPU/GPU 表面与原点迁移连续性、小艇拖拽、落水深核扣血、`DebugSeaPanel` 漩涡控件与清空零残留全部通过；6 视角实机截图位于 `.godot/whirlpool-qa/01..06.png`（含俯视大涡+艇、低视角雾帘、辅助环、超大涡+漩涡群、黄昏斜角深凹、日间中涡近景）。
  - `OceanSurfaceGridTest.cs`（无头）：冻结近海变化 `0.000000 m`。
  - `SurveyBoatTest.cs`（无头）：浮态、巡航、倒车、转向、拍浪、海带、搁浅、抛锚、原点迁移与甲板接触全部通过。
  - `VoyageSeaContinuity.cs`（无头）：浪钟、原点迁移与远海波峰追踪通过。
  - `OceanGridWindingTest.cs`（D3D12 `960x540`）：12,359,040 GPU 三角形零翻转，最小面积比 `0.56955`，限幅一致性 `0.001465 m`。
  - `OceanWaterline.cs`（D3D12 `960x540`）：CPU/GPU 最大水线误差 `0.00374 m`（外海 `0.00835 m`，交叉海 `0.00071 m`）。
- **D3D12 着色器烘焙自检与 Release 1080p 复测**：
  - 重建 [voyage_shader_programs.scn](../../world/voyage/pipeline_preparation/voyage_shader_programs.scn)（11 项着色器样本，含 3 个新漩涡着色器）。
  - 图形导出 `Windows Voyage` 至 `.godot/whirlpool-release-review/release/`（`watcher.exe` SHA256 `6A2F1A79...`、`watcher.pck` `455,470,488 B`、`watcher.dll` SHA256 `7F214694...`）。
  - 空应用缓存首跑：`release-boot-harbour-1080p` 产生 120 份 `*.d3d12.cache`，`voyage-replay whirlpool-probe whirlpool-pair audit` 产生 77 份 `*.d3d12.cache`。
  - 使用 `tools/bundle_opening_shader_cache.ps1` 将去重后的 **132 份** D3D12 ShaderRD 容器补入同一发行包（`.godot/whirlpool-release-review/bundled-release/`，PCK `455,470,488 -> 558,465,972 B`，`+98.22 MiB`）。
  - 换用全新空应用缓存复跑两条路线：港湾开场与漩涡路线剩余 ShaderRD 缺项均为 **0**。

## 结果

### 1. 补齐缓存后的港湾开场（`release-boot-harbour-1080p`，空应用缓存）

- 退出码 `0`，错误 `0`，总墙钟 `27.52 s`，剩余 `*.d3d12.cache`：**0**。
- 分段时序：`cloud_warmup_ready -> patrol_assembled` `3,120 ms`；`patrol_assembled -> opening_waterline_frame_drawn` `1,026 ms`；`player_pre_draw -> player_frame_drawn` `252 ms`；启动至可操作 `9.58 s`（未补齐前 `287.28 s`），首次移动 `9.69 s`，登船 `12.07 s`。

### 2. 原生 1080p Release A1/B1/B2/A2 配对复测（SeaBreeze，无锁帧，RTX 4060）

| 工况（240 帧/轮） | Wall P50 (ms) | Wall P95 (ms) | Wall P99 (ms) | Max (ms) | GPU P95 (ms) | Render CPU P95 (ms) | >33.33ms 帧数 | VRAM 峰值 (MiB) |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A1 空载（无漩涡，首轮） | 21.93 | 24.43 | 25.88 | 26.25 | 21.22 | 2.43 | 0/240 | 1,603 |
| B1 满载（超大+3群，首轮） | 21.96 | 24.83 | 26.47 | 28.64 | 21.82 | 2.38 | 0/240 | 1,584 |
| B2 满载（超大+3群，首轮） | 22.44 | 24.84 | 26.01 | 26.89 | 21.40 | 2.22 | 0/240 | 1,584 |
| A2 空载（清空复原，首轮） | 21.98 | 25.06 | 25.86 | 26.93 | 21.56 | 2.20 | 0/240 | 1,582 |
| **首轮汇总 Δ（B − A）** | **+0.25** | **+0.09** | **+0.37** | **+1.18** | **+0.22** | **-0.02** | **0** | **~0** |
| B1 满载（超大+4群，补齐包） | 22.09 | 24.58 | 25.74 | 26.52 | 21.51 | 2.42 | 0/240 | 1,584 |
| B2 满载（超大+4群，补齐包） | 22.26 | 24.70 | 25.66 | 25.77 | 21.47 | 2.21 | 0/240 | 1,584 |
| A2 空载（清空复原，补齐包） | 21.60 | 23.99 | 24.77 | 24.81 | 20.63 | 2.19 | 0/240 | 1,582 |

- **分系统 CPU、绘制与托管分配（补齐包 CSV 实测，5 漩涡满载 vs 清空空载）**：
  - `voyage_ms` 均值：`0.175 ms -> 0.229–0.253 ms`（`+0.054–0.078 ms`）
  - `ocean_ms` 均值：`0.454 ms -> 0.377–0.476 ms`（基本持平）
  - `draw_calls` 均值：`201.8 -> 204.5–204.7`（`+2.8` 次，对应雾幕与碎物双批次）
  - `primitives` 均值：`324,863 -> 321,776–321,865`（无额外几何负担）
  - 主线程托管分配：`27,096–28,433 B/帧 -> 30,657–30,664 B/帧`（`+2,896 B/帧`，低于 `+4,096 B/帧` 门禁）
  - 稳态与清空后：`pipeline_draws = 0`、`pipeline_surfaces = 0`，`ActiveWhirlpoolCount = 0`，显存回落至 `1,582 MiB`，进程内存稳定在 `1,606 MiB` 无泄漏。
- **首现窗口与 PSO 隔离说明**：未补齐包首现 30 帧出现 1 次 `49.26 ms` 尖峰（ShaderRD 缺项）；补齐包后剩余缺项为 0，1× 常速首次绘制窗口中 `pipeline_draws` 与 `pipeline_surfaces` 增量均为 `0`（缓存热命中，无额外管线编译卡顿）。

## 判定

- **通过**（功能、视觉质量、D3D12 ShaderRD 空缓存归零与原生 1080p Release A/B 相对门禁全部通过；既有开阔海面原生 1080p 绝对帧时欠账与 `RuntimeDebugConsoleTest` 既有锚泊断言已单独注明）。

## 二次演进验收（圆润尖峰漏斗、海面水纹流线卷入与全视角动态水花）

- **改动概要**：
  - 将宽底碗状曲线改为 C∞ 连续圆润尖峰漏斗（`TipRadiusRatio = 0.17`、`FunnelPower = 3.05`，CPU `WhirlpoolField` 与 GPU `whirlpool_surface.gdshaderinc` 同源精确导数并随网格步距自适应防欠采样）。
  - 在 `whirlpool_optics.gdshaderinc` 与 `ocean.gdshader` 中复用海面原生 `wind_sea_detail` 纹理（双相位曲线流线旋转与内吸回溯 + 精确 Mip LOD 过滤），直接驱动近/远距 `sea_face_normal`、`wind_ripple_tone`、外缘 FFT 涌浪与海沫偏转，并在漏斗内衰减直风 `wavelet_ink` / `calm_short_ripple_face`；总采样数保持 `6`（中远）/ `8`（近距），零新增贴图与零显存开销。
  - 新增全视角零纹理动态水花飞沫合批 [whirlpool_splash.gdshader](../../game/voyage/whirlpools/whirlpool_splash.gdshader)（单次绘制调用、最多 96 簇、沿螺旋波脊法线抬升与抛物飞溅、8 粒动态水滴、严格内接圆防边缘与深度软混），缓存全部 `StringName` 消除每帧托管分配，并重建 [voyage_shader_programs.scn](../../world/voyage/pipeline_preparation/voyage_shader_programs.scn)（12 项程序）。
- **验证与证据（隔离 worktree `.godot/worktrees/voyage-whirlpools-v2`，基线 `bd44ce45`）**：
  - `Watcher.Domain.Tests`：**100/100 通过**（新增 `PointedFunnelHasSteepInnerConeAndSmoothRoundedApex`）。
  - `VoyageWhirlpoolTest.cs`（D3D12 `1280x720` `--capture`，7 视角含近距俯拍圆润尖峰 `07_closeup_pointed_throat.png`）、`OceanSurfaceGridTest.cs`（`0.000000 m`）、`SurveyBoatTest.cs`、`VoyageSeaContinuity.cs`、`OceanGridWindingTest.cs`（12,359,040 GPU 三角零翻转、最小面积比 `0.56955`）、`OceanWaterline.cs`（最大误差 `0.00374 m`、外海 `0.00878 m`）全部通过。
  - D3D12 着色器烘焙自检：图形导出 `Windows Voyage`（PCK `548.09 MiB`）-> 空缓存捕获港湾 48 份 + 漩涡 29 份 -> 合并去重 **51 份** ShaderRD 容器补入同一发行包（PCK `601.17 MiB`，`+53.08 MiB`）-> 全新空应用缓存复跑港湾开场（`exit=0`，总墙钟 `36.09 s`，启动至可操作 `16.02 s`）与漩涡路线，两条路线剩余 `*.d3d12.cache` 均为 **0**。
- **原生 1080p Release A1/B1/B2/A2 实测（补齐包空应用缓存，GPU 空闲，RTX 4060 Laptop）**：

| 工况（240 帧/轮，首现 45 帧） | Wall P50 (ms) | Wall P95 (ms) | Wall P99 (ms) | Max (ms) | GPU P95 (ms) | >16.67ms | >33.33ms | `voyage_ms` | `draw_calls` | Δ 管线编译 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 首现（XL+群+环，45 帧） | 11.03 | 12.89 | 18.99 | 18.99 | 11.92 | 1/45 | 0/45 | 0.198 | 207.7 | 0 / 0 |
| A1 空载（无漩涡） | 11.74 | 13.23 | 15.02 | 29.31 | 12.34 | 1/240 | 0/240 | 0.166 | 207.2 | 0 / 0 |
| B1 满载（超大+3群） | 11.94 | 13.33 | 15.10 | 17.17 | 12.42 | 1/240 | 0/240 | 0.197 | 212.5 | 0 / 0 |
| B2 满载（超大+4群） | 11.91 | 13.30 | 13.89 | 14.99 | 12.48 | 0/240 | 0/240 | 0.172 | 212.5 | 0 / 0 |
| A2 空载（清空复原） | 11.58 | 13.29 | 15.26 | 37.10 | 12.02 | 1/240 | 1/240 | 0.134 | 210.3 | 0 / 0 |
| **汇总 Δ（B 均值 − A 均值）** | **+0.26** | **+0.06** | **-0.65** | — | **+0.27** | **0** | **0** | **+0.035** | **+3.7** | **0 / 0** |

- **二次演进判定**：**通过**（60 Hz 绝对门禁 P95 `13.32 ms ≤ 16.7 ms` / P99 `14.50 ms ≤ 22.2 ms` / 首现峰值 `18.99 ms ≤ 33.3 ms`、相对 A/B 门禁、D3D12 空缓存 0 缺项与 0 管线编译全部通过）。
