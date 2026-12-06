# 多 Agent 按需查找总索引

本页为跨模块检索枢纽：只需知道**代码目录、接口名称、烘焙脚本或问题状态**，即可直接定位对应的现行专题（`docs/guides/`）、入口源码和回归脚本。全库路由见[项目文档库](README.md)。

## 一、按代码目录查找

| 代码目录 | 负责内容与核心所有者 | 现行专题 | 主要回归入口 |
| --- | --- | --- | --- |
| `game/` | 正式启动 [startup.tscn](../game/startup.tscn)、主控 [Main.cs](../game/Main.cs)、访问装配 [IslandVisit.cs](../game/IslandVisit.cs)、玩家与接触 | [巡视与站点](guides/runtime.md) | [PlayerPatrol](../tests/PlayerPatrol.cs) · [StationSmoke](../tests/StationSmoke.cs) |
| `game/narrative/` · `game/ui/story/` | 叙事配置表、左上角当前目标、固定接收机播报、多语种字幕、守望员自语与值班簿 | [叙事配置与本地化](guides/narrative-data.md) · [20 分钟撤离篇导演手册](evac-director-brief.md) · [英文配音导演手册](voice-direction.md) | [NarrativeCatalogTest](../tests/NarrativeCatalogTest.cs) · [ObjectiveTrackerTest](../tests/ObjectiveTrackerTest.cs) · [StationRadioTest](../tests/StationRadioTest.cs) |
| `game/locomotion/` · `game/footsteps/` | 第一人称步态、攀爬、阶梯探测、镜头视点与脚步声 | [巡视与站点](guides/runtime.md) | [PatrolLocomotionTest](../tests/PatrolLocomotionTest.cs) · [PlayerContactTest](../tests/PlayerContactTest.cs) |
| `game/gym/` | 3C 通行白盒 [3C_Metrics_Gym.tscn](../game/gym/3C_Metrics_Gym.tscn) 与楼梯度量 | [巡视与站点](guides/runtime.md) · [3C 计划](tasks/first-person-3c.md) | [PatrolGymRoute](../tests/PatrolGymRoute.cs) |
| `game/settings/` | 画质/显示设置页、持久化与设置预览 `LighthousePreview` | [渲染链路](rendering.md#画质设置) · [巡视与站点](guides/runtime.md) | [PatrolSettingsTest](../tests/PatrolSettingsTest.cs) |
| `game/storm/` · `game/storm_interaction/` · `game/storm_optics/` · `game/breath_vapor/` | 风阻漂移、风压推门、暴雨镜头水珠 compute、呼气白雾 | [风雨、飞沫与镜头](guides/storm-effects.md) · [巡视与站点](guides/runtime.md) | [PatrolStormTest](../tests/PatrolStormTest.cs) · [PatrolStormOpticsRender](../tests/PatrolStormOpticsRender.cs) · [BreathVaporRender](../tests/BreathVaporRender.cs) |
| `game/voyage/` · `world/voyage/` | 群岛海图、小艇驾驶、流送缓存、局部测深切片、原点迁移与存档 | [群岛航行](guides/voyage.md) | [VoyagePatrol](../tests/VoyagePatrol.cs) · [SurveyBoatTest](../tests/SurveyBoatTest.cs) · [VoyageContentTest](../world/voyage/authoring/VoyageContentTest.cs) |
| `game/debug/` | Debug 运行时控制台、观测机位、调参和诊断 | [运行时调试控制台](guides/runtime.md#运行时调试控制台) | [RuntimeDebugConsoleTest](../tests/RuntimeDebugConsoleTest.cs) |
| `architecture/Watcher.Domain/` | 纯 .NET 领域规则（`Stations`、`Locomotion`、`Routes`、`Bridges`、`Equipment`、`Weather`、`Coast`、`Environment`） | [巡视与站点](guides/runtime.md) · [站点装配决策](decisions/2026-11-25-station-composition.md) | `dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj` |
| `world/WatchStation.cs` · `world/ExposureField.cs` | 整岛实例根 [WatchStation](../world/WatchStation.cs)、设备索引、遮蔽场与塔内遮蔽 | [巡视与站点](guides/runtime.md) | [StationConfigurationTest](../tests/StationConfigurationTest.cs) |
| `world/island/` | 玄武岩地形、巡检线、悬索桥、沙床海床、林地、足印变形与漂浮来物 | [岛体与资产](guides/assets.md) · [海岸](guides/coast.md) | [TerrainJoints](../tests/TerrainJoints.cs) · [CrossingGeometry](../tests/CrossingGeometry.cs) · [OffshoreFlotsamTest](../tests/OffshoreFlotsamTest.cs) |
| `world/coastal_detail/` · `world/interaction/` | 木桩/钢构/岩缝接地装饰烘焙、表面声学与搁浅承托、可变形桥跨接触 | [岛体与资产](guides/assets.md) · [巡视与站点](guides/runtime.md) | [CoastalDetailTest](../tests/CoastalDetailTest.cs) · [SceneContacts](../tests/SceneContacts.cs) |
| `world/lighthouse/` · `world/quarters/` · `world/harbour/` · `world/instruments/` | 灯塔壳体与旋转主灯、三层室内、港口栈桥浮标柴油机、听音碗与标定针塔 | [岛体与资产](guides/assets.md) · [灯塔与体积光](guides/lighting.md) | [TowerEnvelope](../tests/TowerEnvelope.cs) · [QuartersCollision](../tests/QuartersCollision.cs) · [HarbourGeometry](../tests/HarbourGeometry.cs) · [InstrumentGeometry](../tests/InstrumentGeometry.cs) |
| `world/storm_fixtures/` | 近雷电晕预报、暖灯压降与 GPU 索具摆动 | [岛体与资产](guides/assets.md) · [风暴设施](tasks/storm-fixtures.md) | [StormFixtureTest](../tests/StormFixtureTest.cs) |
| `world/lighting/` | 体素反弹光 `VoxelGI`、HDR 曲线与灯芯、灯室三维雾流、侧散射、门廊/桥头积水 | [灯塔与体积光](guides/lighting.md) · [厚涂、油画与显示](guides/oil-paint.md) | [BeaconVolume](../tests/BeaconVolume.cs) · [BeaconBounce](../tests/BeaconBounce.cs) · [BeaconReflections](../tests/BeaconReflections.cs) · [BeaconHdr](../tests/BeaconHdr.cs) |
| `world/materials/` | `BakeImpasto` 厚涂材质母版、`OilPaintEffect` 后处理 compute 与暗部颗粒 | [厚涂、油画与显示](guides/oil-paint.md) · [贴图、材质与海岸着色规范](guides/texture-material-rules.md) | [OilPaint](../tests/OilPaint.cs) · [OilPaintTile](../tests/OilPaintTile.gd) · [MsaaEdgeRadiance](../tests/MsaaEdgeRadiance.gd) |
| `world/soundscape/` | 站点混音、室外传播、局部干声、浸没、材质雨声、悬索受力声与传播雷声 | [音频与声场](guides/audio.md) · [音频搜集](audio-sourcing.md) | [AudioRoutingTest](../tests/AudioRoutingTest.cs) · [StormAcousticsTest](../tests/StormAcousticsTest.cs) · [ThunderPropagationTest](../tests/ThunderPropagationTest.cs) |
| `world/weather/`（过程与调度） | `Weather`、岛时 `IslandClock`、`processes/`、`influences/`、海况设备配置 | [天气过程与采样](guides/weather-runtime.md) | [WeatherDirectorTest](../tests/WeatherDirectorTest.cs) · [WeatherInfluenceTest](../tests/WeatherInfluenceTest.cs) · [WeatherProcessIntegration](../tests/WeatherProcessIntegration.cs) |
| `world/weather/`（天空与云影） | `cloud_rendering/`、`sky.gdshader`、`CloudWind`、`MammatusCoverage`、云影与天空倒影缓存 | [体积云、云影与天空倒影](guides/cloud-rendering.md) | [CloudVolume](../tests/CloudVolume.cs) · [CloudBindingReplay](../tests/CloudBindingReplay.gd) · [SeaCloudShadowTest](../tests/SeaCloudShadowTest.cs) |
| `world/weather/`（海面、岸浪与潮池） | `FftSea*`、`Ocean*`、`WaveParticles*`、`ShoreBreaker*`、`FoamTransport`、`TidePool*`、`SeaReflection*`、`Horizon` | [海面、海岸与潮池](guides/coast.md) · [群岛航行](guides/voyage.md) | [FftSeaTransformTest](../tests/FftSeaTransformTest.cs) · [SwellShelterTest](../tests/SwellShelterTest.cs) · [TidePoolRendering](../tests/TidePoolRendering.cs) |
| `world/weather/`（雨、飞沫、风与水下） | `LayeredRain`、`fog/`、`rain_surfaces/`、`shore_impact/`、`Spindrift`、`wind/`、`submersion/`、`wading/` | [风雨、飞沫与镜头](guides/storm-effects.md) · [海岸](guides/coast.md) | [LayeredRainTest](../tests/LayeredRainTest.cs) · [ShoreSpraySharedViewTest](../tests/ShoreSpraySharedViewTest.cs) · [WetLensRender](../tests/WetLensRender.cs) |
| `world/weather/gulls/` | 银鸥栖位、滑翔避障决策与距离分档 | [岛体与资产](guides/assets.md#海鸥飞行与表现) | [GullRigTest](../tests/GullRigTest.cs) · [GullFlightTest](../tests/GullFlightTest.cs) |
| `tools/` | Godot 启动、按需验证、worktree 状态、配对性能采帧与截图分析 | [构建与验证](validation.md#辅助脚本tools) · [性能复测](guides/performance.md) | `& .\tools\validate.ps1 -Step Docs` |

## 二、跨模块契约、节点组与运行配置速查

| 契约类型 | 名称与取值 | 生产者 / 使用规范 |
| --- | --- | --- |
| 设备元数据 `fixture_id` | `lighthouse_beacon`、`emergency_cutoff`、`telegraph`、`hydrophone_winch`、`acoustic_probe`、`gyroscope`、`diesel_engine`（另有 `buoy_bell`、`anemometer`、`telescope` 等） | 在 [WatchStation](../world/WatchStation.cs) 站点内唯一；通过 `RequireFixture<T>(id)` 获取；增删节点后调 `IndexFixtures()`，详见[巡视与站点](guides/runtime.md#玩法接入) |
| 节点组 `wave_barrier` | 码头、防波墩、可拆除海工构件及其空间父节点 | 加入组后自动纳入背浪遮蔽与绕行传播，详见[海面、海岸与潮池](guides/coast.md) |
| 节点组 `sea_reflection_occluder` | 固定岩体、实体墙面、屋顶（仅整子树均静态时标在父节点） | 生成静态海面反射遮挡高度图；风动草木、布料、雨衣、玻璃与架空桥面**不得加入**，详见[海岸反射](guides/coast.md#光源与环境如何进入反射) |
| 场景风接口 | `IWindReceiver.SetWind(HorizontalWind)` | 北为 `0°`、东为 `90°`（世界 +X 东、+Z 南）；由 `SceneWind` 分发，详见[巡视与站点](guides/runtime.md#玩法接入) |
| 核心站点与天气信号 | `WatchStation.WeatherChanged(SeaState)`、`WatchStation.ShelterChanged(bool)`、`Weather.ProgramChanged` | 订阅时须保存发布者并在 `_ExitTree()` 解绑，详见[站点装配决策](decisions/2026-11-25-station-composition.md) |
| 环境与声水信号 | `CoastalSubmersion.ImmersionChanged(bool)`、`StormThunder.NearPealArrived` | 切换水下/空中状态与近雷声压反馈，详见[岛体与资产](guides/assets.md)与[天气过程](guides/weather-runtime.md) |
| 接地与用途组 | 元数据 `ground_surface`（[GroundSurface](../world/interaction/GroundSurface.cs)）；用途组 `detail_piles` / `detail_steel` / `detail_basalt` / `detail_apron` / `detail_foundation` / `detail_steps` | 决定脚步声与搁浅承托判断，以及 `CoastalDetails` 局部接地烘焙，详见[海岸细节](tasks/coastal-details.md) |
| 运行时设置与导出 | `user://settings.cfg`、`user://oil-paint.cfg`、`user://voyage-replay-metrics.log`、导出预设 `Windows Voyage` | 画质/窗口持久化、24 项油画参数存档、航程回放日志与完整目录导出，详见[渲染链路](rendering.md)与[群岛航行](guides/voyage.md) |

## 三、场景入口与离线烘焙脚本速查

| 资产 / 输出 | 烘焙入口与方式 | 何时重新生成 |
| --- | --- | --- |
| 表面厚涂纹理 `impasto.png` | [BakeImpasto.cs](../world/materials/BakeImpasto.cs)（Godot 脚本运行） | 调整笔触种子或起伏尺度时；详情见[厚涂与油画](guides/oil-paint.md#随物体受光的厚涂材质) |
| 体积云 3D 噪声 `cloud_billows.res` | [BakeCloudBillows.cs](../world/weather/authoring/BakeCloudBillows.cs) | 调整大尺度/侵蚀噪波参数时；详情见[云渲染](guides/cloud-rendering.md) |
| 海面短风浪细节 `wind_sea_detail.res` | [BakeWindSea.cs](../world/weather/authoring/BakeWindSea.cs) | 调整毛细波谱或泡沫胞元时 |
| 翻卷浪截面网格 `beach_roller_mesh.res` | [bake_beach_roller.gd](../world/weather/authoring/bake_beach_roller.gd) | 修改翻卷水唇、飞沫分段密度时 |
| 异常静海冰墙 `crystal_wall.res` | 打开 [horizon.tscn](../world/weather/horizon.tscn) 根节点点击 `Bake crystal wall` | 修改 [Horizon.cs](../world/weather/Horizon.cs) 冰墙截面或卷浪形体后 |
| 海床测深、潮池门槛与岩壁水线切片 | [BakeCoastalBed.cs](../world/weather/authoring/BakeCoastalBed.cs) · [BakeRockWaterlines.cs](../world/weather/authoring/BakeRockWaterlines.cs)（读取 [island_bake.tres](../world/weather/authoring/island_bake.tres)） | 双岛海岸、沙滩、礁石几何改动后；详情见[海面、海岸与潮池](guides/coast.md) |
| 风场障碍高度图 | [BakeWindObstacles.cs](../world/weather/authoring/BakeWindObstacles.cs)（读取 `station_coast.tres`） | 地面、塔体或建筑风障几何改动后 |
| 双岛地形、踏步与巡检线 | [BakeIsland.cs](../world/island/authoring/BakeIsland.cs)（`--mainland-vegetation` 可单烘植被） | 调整山脊、桥头基坪或路线交叉口后 |
| 沙湾海床与潮线沉积 | [BakeLittoral.cs](../world/island/littoral/BakeLittoral.cs)（`--strandline-only` 单烘滩砾） | 调整沙湾剖面或海床深度后 |
| 草甸纹理与植物网格 | [BakeMeadowTextures.cs](../world/island/woodland/BakeMeadowTextures.cs) · [BakeSpecies.cs](../world/island/woodland/BakeSpecies.cs) | 调整草皮纹理或松树/草丛形态后 |
| 海岸实体接地装饰 `world/coastal_detail/baked/` | 在 `WatchStation/CoastalDetails` 检查器点击 `Bake coastal details`（图形模式） | 修改 `GeneratorRevision`、摆放算法或宿主网格后；详见[海岸细节](tasks/coastal-details.md) |
| 灯塔体素反弹光 `VoxelGI` | [BakeBeaconBounce.cs](../world/lighting/bounce/BakeBeaconBounce.cs)（需 Forward+） | 调整近崖或灯室静态表面与颜料反射率后 |
| 屋檐径流雨幕贴图 `runoff_streams.png` · `runoff_veil.png` | [BakeRunoffMaps.cs](../world/weather/rain_surfaces/authoring/BakeRunoffMaps.cs)（Godot 无头脚本运行） | 调整檐口断续水股、落珠斜率或多级模糊喷雾场时；详情见[风雨、飞沫与镜头](guides/storm-effects.md#降雨湿面与可见风) |
| 拍岸浪花序列帧 | `python world/weather/shore_impact/authoring/bake_shore_spray.py` 生成普通水片，加 `--surge` 生成强浪图集、裁切轮廓和发射边缘 | 修改三维粒子模拟后还需用 [bake_surge_body.py](../world/weather/shore_impact/authoring/bake_surge_body.py) 重烘闭合水体。独立的高频液丝纹理由 [bake_spray_filaments.py](../world/weather/shore_impact/authoring/bake_spray_filaments.py) 生成。[现行采样约定](guides/storm-effects.md#拍岸飞沫与浪尖飞沫) |
| 灯塔 / 港口 / 航行小艇 / 设施模型 | `node world/lighthouse/source/bake.mjs` · `node world/harbour/model_source/bake_voyage.mjs` · `node world/voyage/authoring/bake_kittiwake.mjs` · `node world/instruments/authoring/build.mjs` | 调整对应程序化模型脚本后；含索桥音频 `node world/soundscape/rope_strain/source/render_strain.mjs` |

## 四、现行专题指南

| 专题 | 核心覆盖范围 | 对应历史任务索引 |
| --- | --- | --- |
| [巡视与站点](guides/runtime.md) | F5 入口、调试控制台、出生点、`WatchStation` 装配、`fixture_id`、接触、场景风与 `Watcher.Domain` | [巡视与站点任务](tasks/index/runtime.md) |
| [叙事配置与本地化](guides/narrative-data.md) | 五张数据表 Schema（含左上角目标表 `objectives.csv`）、中英字幕与英文干声回退、值班簿事实前置、零代码内容更新与校验回归 | [主线设计](gdd/narrative.md) · [英文配音导演手册](voice-direction.md) |
| [群岛航行](guides/voyage.md) | 工作艇驾驶、海图流送、6 项场景 LRU、1,024 m 原点迁移、近镜头细浪与 `Windows Voyage` 导出 | [巡视与站点任务](tasks/index/runtime.md#群岛航行) |
| [岛体与资产](guides/assets.md) | 双岛地形、建筑、巡检线、悬索桥、接地装饰、风暴设施、设备海况响应与海鸥模拟 | [岛体与资产任务](tasks/index/assets.md) |
| [Tripo 资产制作与性能验收](guides/asset-pipeline.md) | Studio MCP、Smart Mesh P2、智能 UV、PBR、Godot 贴图实测和资产分档 | [岛体与资产任务](tasks/index/assets.md) |
| [贴图、材质与海岸着色规范](guides/texture-material-rules.md) | 色彩空间与暗色下限、AO/天光防死黑、镂空外扩防糊、压缩分带与海床折射边界约束 | [岛体与资产任务](tasks/index/assets.md) |
| [天气过程与采样](guides/weather-runtime.md) | `WeatherDirector` 自动与剧情过程、六种预览、环境时钟、`AddInfluence` 与 `SampleAt` 分发 | [天气任务](tasks/index/weather.md) |
| [体积云、云影与天空倒影](guides/cloud-rendering.md) | `PostSky` 棋盘重投影、三层云、乳状云、超级单体、两级云影缓存、倒影方向图与三层雾 | [天气任务](tasks/index/weather.md) |
| [海面、海岸与潮池](guides/coast.md) | 四层 FFT、挡浪场、卷浪条带、泡沫输运、潮池门槛、双程吸收、近岸折射与静态遮挡 | [海面与海岸任务](tasks/index/coast.md) |
| [灯塔与体积光](guides/lighting.md) | 聚光、四类散射雾、灯室 20 Hz 雾流、公里级远光锥、`VoxelGI` 反弹光与项目边界 | [画面任务](tasks/index/rendering.md) |
| [厚涂、油画与显示](guides/oil-paint.md) | `BakeImpasto` 材质、三种屏幕油画算法与六套预设、景深、ACES/AgX 与暗部颗粒 | [画面任务](tasks/index/rendering.md) |
| [风雨、飞沫与镜头](guides/storm-effects.md) | 分层雨、湿材质、GPU 拍岸与浪尖飞沫、半分辨率合成、可见风线、水下与暴雨镜头 | [天气任务](tasks/index/weather.md) · [海岸飞沫](tasks/index/coast.md#飞沫) |
| [玩法与场景扩展性能规约](guides/performance-rules.md) | 开工预算、扩展成本上限、正式工况、性能门禁和 Agent 交付证据 | [性能与验收任务](tasks/index/performance.md) |
| [D3D12 着色器烘焙自检](guides/d3d12-shader-baking.md) | 检查新变体、图形导出、捕获并补齐发行缓存、空应用缓存验收 | [性能与验收任务](tasks/index/performance.md) |
| [着色器漏编排查手册](guides/shader-coverage-audit.md) | 从运行时工厂和路线清单检查 PCK 覆盖，将 ShaderRD 缺项和驱动 PSO 等待定位到帧 | [性能与验收任务](tasks/index/performance.md) |
| [性能复测](guides/performance.md) | A1/B1/B2/A2 配对测量、内存寿命口径、缓存有效性边界、夹具选用与验收门槛 | [性能与验收任务](tasks/index/performance.md) |

## 五、当前待办、待批与未闭环事项雷达

| 事项 | 当前状态 | 关键卡点或后续方向 | 记录入口 |
| --- | --- | --- | --- |
| 性能回归夹具债（3 项） | **待批** | 海鸥脚掌 2 mm 收紧、泡沫退出音频报错、72 波包满载测试 | [夹具债审批](tasks/performance-fixture-debt-2026-11-25.md) |
| P0-1 FFT 快照缓冲复用 | **已实施·暂缓签收** | 数值与 900 帧卷浪已在新构建通过，等待独占 GPU 专项对照后正式签收 | [P0-1 验收记录](tasks/fft-snapshot-buffer-2026-11-25.md) |
| 群岛航行主岛暴雨性能 | **已落地·仍有峰值超预算** | 晴天全程与暴雨实船出港 P95（15.37 ms）已入预算；仍有 96.04 ms 单帧峰值与 17 帧超 33.33 ms（主岛港外固定机位待复测） | [航行实录](tasks/voyage-north-reach.md) |
| 岸边小物与风暴来物后续 | **运动与投放已接入** | 存档持久化与捡拾/互动玩法待实施 | [岸边来物决策](decisions/2026-11-24-shore-flotsam.md) |
| 岛屿音频素材补充 | **部分基准已就位** | 逐次岩岸浪击声剪辑与塔内真实短混响仍在搜集和试听接入 | [音频搜集指南](audio-sourcing.md) |
