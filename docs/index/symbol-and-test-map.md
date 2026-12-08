# 符号、着色器、拓扑与测试速查卡

返回[总索引](../index.md) · [项目文档库](../README.md)。本页专为 Agent `git grep` 1 跳检索设计，覆盖 `Watcher.Domain`、高频符号、着色器家族、渲染/CanvasLayer/音频总线拓扑、`playthrough_audit.json` 核心 ID 与 `tools/` 全表。

## 一、`Watcher.Domain` 13 目录速查

全量运行：`dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj`（单项加 `--filter FullyQualifiedName~<类名>`）。

| 领域目录 | 核心类型与职责 | 现行专题 |
| --- | --- | --- |
| `architecture/Watcher.Domain/Stations/` | `FixtureId`、`TowerWakeSequence`（5.2 s 复明包络） | [巡视与站点](../guides/runtime.md) |
| `architecture/Watcher.Domain/Locomotion/` | `WaterMovement`、步态、攀爬、陆水与承托 | [巡视与站点](../guides/runtime.md) |
| `architecture/Watcher.Domain/Keeper/` | `KeeperVitals`（`SecondsSinceDamage`、30 s 回血等待）、紧张度 | [巡视与站点](../guides/runtime.md#生命值与紧张度) |
| `architecture/Watcher.Domain/Magnetic/` | `MagneticFieldAccumulator`、磁针与方位环 | [巡视与站点](../guides/runtime.md) |
| `architecture/Watcher.Domain/Investigation/` | `InvestigationJournal`（`ValidateSnapshot` 前置校验）、`ObjectiveCatalog` | [叙事配置与本地化](../guides/narrative-data.md) |
| `architecture/Watcher.Domain/Acoustics/` | `AcousticVoicePolicy`、声部预算与波前传播 | [音频与声场](../guides/audio.md) |
| `architecture/Watcher.Domain/Bridges/` · `Routes/` | `BridgeCondition`、`RoutePlan`、栏杆净空 `RailingClearance` | [岛体与资产](../guides/assets.md) |
| `architecture/Watcher.Domain/Coast/` | `CoastalFlood`、潮池、测绘与浅水规则 | [海面、海岸与潮池](../guides/coast.md) |
| `architecture/Watcher.Domain/Equipment/` | `SeaEquipmentResponse`（海况驱动设备响应） | [巡视与站点](../guides/runtime.md) |
| `architecture/Watcher.Domain/Environment/` | `StoryTimeline`、表面饱和与海鸥决策规则 | [天气过程](../guides/weather-runtime.md) · [岛体与资产](../guides/assets.md) |
| `architecture/Watcher.Domain/Voyage/` | `HazardLifecycle`、`HelmSettings`/`HelmDynamics`、`WaveRhythmSolver`、`OffshoreRiseField`、`WhirlpoolProfile`、`LeviathanSimulation`、`BioluminescenceField` | [群岛航行](../guides/voyage.md) |
| `architecture/Watcher.Domain/Weather/` | `WeatherTimeline`（续接/`CanRestore`）、区域气候、`StormEscalation` | [天气过程与采样](../guides/weather-runtime.md) |

## 二、高频 C# / GDScript 符号 1 跳路由

| 关键词 / 符号 | 权威源码位置 | 对应专题与首选回归 |
| --- | --- | --- |
| 开局与退出：`CreateEvacuationOpening` / `SaveForExit` | `game/startup.gd` · `game/voyage/VoyageOpeningPlan.cs` · `game/Main.VoyageExit.cs` | [巡视与站点](../guides/runtime.md) · `tests/EvacuationRunTest.cs` · `tests/Wave1BRegressionTest.cs` |
| 交互与装备：`InteractionRay` / `PatrolInteraction` / `ControlCatalog` | `world/interaction/InteractionRay.cs` · `game/PatrolInteraction.cs` · `game/settings/ControlCatalog.cs` | [巡视与站点](../guides/runtime.md#玩家交互) · `tests/KeeperInteractionRegressionTest.cs` |
| 叙事与目标：`EvacuationDirector` / `StationRadio` / `StoryRadioChannel` / `KeeperVocalSfx` | `game/narrative/EvacuationDirector.cs` · `game/narrative/StationRadio.cs` · `game/narrative/StoryRadioChannel.cs` · `game/narrative/KeeperVocalSfx.cs` | [叙事配置](../guides/narrative-data.md) · `tests/NarrativeCatalogTest.cs` · `tests/ObjectiveTrackerTest.cs` |
| 界面与设置：`UiPresentationHub` / `PauseFrameCapture` / `InkModalController` / `RenderQuality` / `LighthousePreview` | `game/ui/UiPresentationHub.cs` · `game/ui/PauseFrameCapture.cs` · `game/ui/ink/InkModalController.cs` · `game/settings/RenderQuality.cs` · `game/settings/LighthousePreview.cs` | [渲染链路](../rendering.md#海墨界面与画质预览) · `tests/SeaInkBudget.cs` · `tests/PauseFrameCaptureTest.cs` |
| 航行与流送：`VoyageRuntime` / `VoyageStreaming` / `VoyageObstacleStreaming` / `VoyageSnapshot` | `game/voyage/VoyageRuntime.cs` · `world/voyage/VoyageStreaming.cs` · `world/voyage/obstacles/VoyageObstacleStreaming.cs` · `game/voyage/persistence/VoyageSnapshot.cs` | [群岛航行](../guides/voyage.md#流送缓存与原点迁移) · `tests/Wave3AVoyageWorldTest.cs` · `tests/VoyageResumeContinuationTest.cs` |
| 船体与海险：`SurveyBoat` / `BoatBuoyancy` / `VoyageLeviathanDirector` / `VoyageRogueWaveDirector` / `VoyageBioluminescenceDirector` | `game/voyage/boat/SurveyBoat.cs` · `game/voyage/boat/BoatBuoyancy.cs` · `game/voyage/leviathan/VoyageLeviathanDirector.cs` · `game/voyage/rogue_waves/VoyageRogueWaveDirector.cs` · `game/voyage/bioluminescence/VoyageBioluminescenceDirector.cs` | [群岛航行](../guides/voyage.md) · `tests/VoyageBoatRecoveryTest.cs` · `tests/VoyageLeviathanTest.cs` |
| WATCH 岛体与生态：`WindowStationIsland` / `WindowGeology` / `WindowShelf` / `CoastalHabitatStaging` / `FacilityBench` | `world/island/window_station/WindowStationIsland.cs` · `world/island/window_station/WindowGeology.cs` · `world/island/window_station/WindowShelf.cs` · `world/island/window_station/WindowStationRegions.cs` · `world/island/window_facilities/FacilityBench.cs` | [岛体与资产](../guides/assets.md) · `tests/WatchWindowPatrol.cs` · `tests/Wave3BPackagingTest.cs` |
| 天气与云：`WeatherDirector` / `AddInfluence` / `SpawnStormCell` / `CloudRenderEffect` / `SeaCloudShadows` / `CloudShadowReceivers` / `AuroraState` | `world/weather/processes/WeatherDirector.cs` · `world/weather/Weather.Programs.cs` · `world/weather/Weather.ConvectiveCells.cs` · `world/weather/cloud_rendering/CloudRenderEffect.cs` · `world/weather/SeaCloudShadows.cs` · `world/weather/CloudShadowReceivers.cs` · `world/weather/AuroraState.cs` | [天气过程](../guides/weather-runtime.md) · [云渲染](../guides/cloud-rendering.md) · `tests/Wave2BWeatherRebaseTest.cs` |
| 海洋与海岸：`Ocean` / `FftSea` / `WaveBarrierSlice` / `TidePoolStateController` / `FoamTransport` / `Spindrift` | `world/weather/Ocean.cs` · `world/weather/FftSea.cs` · `world/weather/WaveBarrierSlice.cs` · `world/weather/TidePoolStateController.cs` · `world/weather/FoamTransport.cs` · `world/weather/Spindrift.cs` | [海面与海岸](../guides/coast.md) · `tests/Wave2AOceanParityTest.cs` · `tests/TidePoolRendering.cs` |
| 飞沫、水下与风：`ShoreSprayHalfView` / `UnderwaterOpticsEffect` / `WetGlassGpu` / `WindEffects` / `Gulls` | `world/weather/shore_impact/ShoreSprayHalfView.cs` · `world/weather/submersion/UnderwaterOpticsEffect.cs` · `game/storm_optics/WetGlassGpu.cs` · `world/weather/wind/WindEffects.cs` · `world/weather/Gulls.cs` | [风雨与镜头](../guides/storm-effects.md) · `tests/Wave2CShoreSubmersionTest.cs` |
| 灯塔与油画：`LighthouseBeacon.UpdateProjectorEnergy` / `OffshoreBeamGpu` / `ModelPaint` / `OilPaintEffect` | `world/lighthouse/LighthouseBeacon.cs` · `world/lighthouse/OffshoreBeamGpu.cs` · `world/materials/model_paint/ModelPaint.cs` · `world/materials/oil_paint/OilPaintEffect.cs` | [灯塔](../guides/lighting.md) · [油画](../guides/oil-paint.md) · `tests/Wave2DIslandLightingTest.cs` · `tests/OilPaint.cs` |
| 音频：`ImmersionAudio` / `ShoreAcoustics` / `LighthouseFoghorn` / `BoatFeedback` / `VoyageLeviathanAudio` | `world/soundscape/ImmersionAudio.cs` · `world/soundscape/shore/ShoreAcoustics.cs` · `world/soundscape/LighthouseFoghorn.cs` · `game/voyage/boat/BoatFeedback.cs` · `game/voyage/leviathan/VoyageLeviathanAudio.cs` | [音频与声场](../guides/audio.md) · `tests/AudioRoutingTest.cs` · `tests/LighthouseFoghornTest.cs` |

## 三、着色器家族、渲染顺序、CanvasLayer 与音频总线拓扑

### 核心着色器家族

| 家族 | 关键入口着色器 / Compute / Include | 专题与烘焙 |
| --- | --- | --- |
| 海洋与异常海况 | `world/weather/ocean.gdshader` · `world/weather/ocean_surface.gdshaderinc` · `world/weather/fft_sampling.gdshaderinc` · `world/weather/swell_orbit_limit.gdshaderinc` · `world/weather/whirlpool/whirlpool_optics.gdshaderinc` | [海面与海岸](../guides/coast.md) |
| 天空、体积云、云影、极光与雨雾 | `world/weather/sky_composited.gdshader` · `world/weather/cloud_rendering/cloud_trace.gdshaderinc` · `world/weather/aurora_curtain.gdshaderinc` · `world/weather/sea_cloud_projection.gdshader` · `world/weather/fog/marine_fog.gdshader` · `world/weather/rain_curtain.gdshader` | [云渲染](../guides/cloud-rendering.md) · `BakeCloudShaders.cs` |
| 飞沫、水下与镜头光学 | `world/weather/shore_impact/shore_spray_capture.glsl` · `world/weather/shore_impact/coastal_spray_surface.gdshaderinc` · `world/weather/submersion/underwater_optics.glsl` · `game/storm_optics/glass_dynamics.glsl` · `world/weather/wind/island_particles.gdshader` | [风雨与镜头](../guides/storm-effects.md) |
| 灯塔与远光 | `world/lighthouse/offshore_trace.gdshaderinc` · `world/lighthouse/offshore_composite.glsl` | [灯塔与体积光](../guides/lighting.md) |
| 厚涂、ModelPaint 与油画 | `world/materials/oil_paint/OilPaintEffect.cs`（`oil_paint` / `quadrant_tile` / `quadrant_moments` / `paint_finish`）· `ModelPaintPrograms.Acquire`（`world/materials/model_paint/ModelPaint.cs`）· `tools/shader_bake_probe/RuntimeModelPaintProbe.cs` | [厚涂与油画](../guides/oil-paint.md) · [D3D12 烘焙](../guides/d3d12-shader-baking.md) |
| 岛体与浅滩材质 | `world/island/window_station/limestone.gdshader` · `world/island/window_station/limestone_surface.gdshaderinc` · `world/ecology/reef.gdshader` · `world/voyage/shoal_kit/materials/shoal_torn_net.gdshader` · `world/voyage/shoal_kit/materials/shoal_sand.gdshader` | [岛体与资产](../guides/assets.md) · [贴图材质规范](../guides/texture-material-rules.md) |
| 海墨界面与暂停捕获 | `frost_ink_modal` / `frost_ink_aperture` / `pause_frame` / `pause_scene` / `keeper_health`（参见 `game/ui/ink/InkModalRenderer.cs`、`game/Main.Opening.cs`） | [渲染链路](../rendering.md#海墨界面与画质预览) |
| D3D12 运行时烘焙目标 | `SceneForwardClusteredShaderRD`（`world/materials/runtime_shader_programs.scn` 205 项、`world/voyage/pipeline_preparation/voyage_shader_programs.scn` 22 项） | [D3D12 烘焙](../guides/d3d12-shader-baking.md) · [漏编排查](../guides/shader-coverage-audit.md) |

### 3D 通道顺序与 CanvasLayer 栈

- **3D 通道**：反射/云影准备 → 不透明几何与天空 → `PostSky`（接触阴影、大气透视、体积云/远雨）→ 原生透明 → `PostTransparent`（空气半分飞沫 或 水下光学 → 远光散射 → 油画合成 → 灯芯与光晕）→ 景深/辉光/色调映射 → Canvas。
- **CanvasLayer**：`-2` 水线 / `-1` 暗部颗粒 / `0` 离水湿膜 / `1` 风雨镜头 / `2` 冻结雾化帧与望远镜 / `3` 胸挂及航行提示 / `4` 声音字幕与值班簿墨底 / `5` 交互焦点、上下文 HUD、目标、剧情字幕、侧通知、值班簿内容与尾声、暂停墨底 / `6` 暂停控件 / `7` 受伤、生命徽标与闭眼睁眼 / `8` 设置墨底与检查光标 / `9` 设置控件及预览 / `30` 全局模态 / `100` 开场遮罩与首次启动卡。

### 运行时动态音频总线树（无 `default_bus_layout.tres`）

```text
Wind → Ambience ┐
Thunder ────────┼→ Exterior ─────────────┐
Foghorn → WorldEffects ┘                  │
Stone / Wood / Glass / Wheelhouse / Cave ┐│
KeeperEffort ────────────────────────────┴→ Local ─┐
Radio / KeeperVoice / ShelterAmbience ──────────────┼→ WorldAir → WorldMix ┐
Water / WaterEffects（含 LeviathanSubmerged）────────────────→ WorldMix ├→ Diegetic → Master
Music ──────────────────────────────────────────────────────────────────┘
```

## 四、`playthrough_audit.json` 核心 ID 与回归速查

运行入口（需 **PowerShell 7.2+**）：`pwsh -File .\tests\run_playthrough_audit.ps1 -Id <ID> -OutputDirectory <输出目录>`（Release 用例附 `-ReleaseExecutable <watcher.exe>`）。完整 165 项清单见 [playthrough_audit.json](../../tests/playthrough_audit.json)。

| 类别 | `playthrough_audit.json` 常用 ID | 说明 |
| --- | --- | --- |
| **Release 启动与开场** | `release-boot-input` · `release-boot-harbour-1080p` · `release-camera-presentation` · `release-boot-summit` · `release-boot-offshore` | 注意：空档正式开局为 `Offshore`，省略落点默认断言 `Harbour` 需显式港档/夹具 |
| **Release 稳态与画质消融** | `release-breeze-views` · `release-night-squall-views` · `perf-squall-a1` · `perf-squall-b1` · `perf-squall-b2` · `perf-squall-a2` · `perf-harbour-node-costs` · `perf-helm-cost-pairs` | 1080p/1440p 稳态五机位、75% 缩放 ABBA、港湾节点 CPU 与 1440p 消融 |
| **Release 航行、流送与云墙** | `release-kittiwake-roundtrip` · `release-legacy-roundtrip` · `release-legacy-handoff` · `release-legacy-departure` · `release-legacy-coast-overlap` · `release-wall-passage` · `release-wall-views` · `release-offshore-effects` | 外岛往返、旧岛流送退场/交叠、终局云墙与外海遭遇 |
| **Release 北海巨构** | `north-reach-platform-breeze` · `north-reach-platform-squall` · `north-reach-platform-native-breeze` · `north-reach-platform-native-squall` · `north-reach-fortress-approach` | 北海平台微风/暴雨（75% 与原生）及海堡逼近 |
| **Debug 图形与性能审计** | `watch-boot-input` · `perf-startup-to-draw` · `render-shore-walk` · `render-shore-20x` · `perf-storm-shore-1x` · `perf-storm-shore-4k` · `perf-storm-beach-1080` · `perf-storm-beach-4k` · `render-cloud-turn` · `render-cloud-wall` · `render-lens-live-water` · `memory-resident-station` | 含启动阶段、南岸/沙滩 1080p→4K、云重投影、水线与站点零泄漏探针 |
| **Wave 1–3 专项集成回归** | `tests/Wave1BRegressionTest.cs` · `tests/Wave2AOceanParityTest.cs` · `tests/Wave2BWeatherRebaseTest.cs` · `tests/Wave2CShoreSubmersionTest.cs` · `tests/Wave2DIslandLightingTest.cs` · `tests/Wave2DIslandStreamingTest.cs` · `tests/Wave3AVoyageWorldTest.cs` · `tests/Wave3BPackagingTest.cs` | 其中 Wave 2-A/B/C/D 与 Wave 3-A 含无头 + D3D12 双分支，需两模式各跑以覆盖全部断言 |

## 五、`tools/` 工具全表

| 分组 | 脚本路径与职责 |
| --- | --- |
| **运行、校验与 Worktree** | `tools/godot.ps1`（沙箱引擎封装）· `tools/godot_runtime.ps1` · `tools/validate.ps1`（`Docs`/`Domain`/`Import`/`Build`/`CloudShaders`/`Godot`）· `tools/check_docs.ps1` · `tools/cleanup_stale_godot.ps1` · `tools/worktree_status.ps1` · `tools/run_watcher_game.ps1` · `tools/watcher_game_executable.ps1` |
| **Release 导出与着色器缓存** | `tools/export_voyage_release.ps1`（`Auto`/`Graphical`/`Clean`、`-DryRun`、`-SeedFromProject`、`-VerifyBaked`）· `tools/seed_export_cache.ps1` · `tools/seed_debug_shader_cache.ps1` · `tools/invalidate_export_shader_cache.ps1` · `tools/transfer_pck_shader_cache.ps1` · `tools/shader_cache_container.ps1` · `tools/shader_export_inputs.ps1` · `tools/capture_opening_shader_cache.ps1` · `tools/bundle_opening_shader_cache.ps1` · `tools/opening_shader_cache_data.ps1` · `tools/audit_artifact_identity.ps1` · `tools/shader_bake_probe/RuntimeModelPaintProbe.cs` · `tools/shader_bake_probe/runtime_shader_probe.gd` |
| **原生开局模板与补丁** | [native_startup README](../../tools/native_startup/README.md) · `tools/native_startup/build_status_template.ps1` · `tools/native_startup/build_template.ps1` · `tools/native_startup/summarize_trace.ps1` · `tools/native_startup/prepare_canvas_fixture.py` · 5 份引擎 `.patch` 与 `status/watcher_startup_status.cpp` |
| **性能配对与视觉/海面分析** | `tools/measure_patrol_pair.ps1` · `tools/compare_patrol_frames.ps1` · `tools/measure_opening_pair.ps1`（PS 7.2+）· `tools/measure_patrol_spike.ps1` · `tools/measure_rain_upgrade.ps1` · `tools/patrol_capture_schema.ps1` · `tools/patrol_capture_validation.ps1` · `tools/oil_paint_comparison.py` · `tools/oil_paint_tile_report.py` · `tools/shore_spray_edges.py` · `tools/shore_spray_replay_report.py` · `tools/generate_rain_field.ps1` · `tools/compare_rain_upgrade.mjs` · `tools/cloud_replay_report.mjs` · `tools/kuwahara_cloud_report.mjs` · `tools/compare_ink_wavelets.py` · `tools/compare_reference_sea.py` · `tools/reference_sea_foam.py` · `tools/reference_sea_io.py` |
| **音频素材校验与母带处理** | `tools/check_audio_assets.ps1` · `tools/measure_audio_pcm.py` · `tools/process_raw_sounds.py` · `tools/process_sound2_leviathan.py` · `tools/build_wind_water_beds.py` · `tools/build_boat_water_audio.py` · `tools/build_shore_rain_audio.py` · `tools/blend_procedural_wind_water.py` · `tools/process_evac_music.py` |
