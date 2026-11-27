# 巡视、导览与站点装配

本页说明 F5 正式巡视与 F6 独立导览的场景装配、`WatchStation` 站点接口、玩家接触承托和领域层规则边界。玩家操作与开发快捷键见[项目首页](../../README.md)。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [Main](../../game/Main.cs) · [IslandVisit](../../game/IslandVisit.cs) · [WatchStation](../../world/WatchStation.cs) · [SurveyControls](../../survey/SurveyControls.cs) |
| 主要代码目录 | `game/` · `survey/` · `world/` · `world/interaction/` · `world/storm_fixtures/` · `architecture/Watcher.Domain/` |
| 关联专题 | [群岛航行](voyage.md) · [岛体与资产](assets.md) · [天气过程与采样](weather-runtime.md) · [渲染链路](../rendering.md) |
| 任务与决策索引 | [巡视与站点任务](../tasks/index/runtime.md) · [运行时架构](../decisions/2026-11-23-runtime-architecture.md) · [站点装配决策](../decisions/2026-11-25-station-composition.md) |

## 入口与状态所有者

| 要改的行为 | 从这里开始 |
| --- | --- |
| 启动画面、异步加载、巡视首帧 | [startup.tscn](../../game/startup.tscn) 是项目主场景。后台读取资源，主线程装配 [main.tscn](../../game/main.tscn)，再进入巡视。按所选场景导出时纳入两者。 |
| 出生点、输入、暂停和镜头交接 | 在 [main.tscn](../../game/main.tscn) 移动或旋转 `PlayerStart`（局部 −Z 指向出生视线）。步速、快走、灵敏度和基础视野角在 [player.tscn](../../game/player.tscn)。[Main](../../game/Main.cs) 交接玩家输入、导览相机和鼠标捕获。 |
| F5 与 F6 共用的站点、镜头和导览 | [IslandVisit](../../game/IslandVisit.cs) 持有访问实例的 [WatchStation](../../world/watch_station.tscn) 和基础合成器。F5 的开发导览首次打开时加载 [survey_module.tscn](../../survey/survey_module.tscn)，沿用当前站点。F6 独立入口[island_survey.tscn](../../survey/island_survey.tscn)直接装配该模块。 |
| 导览控制和观测点 | [SurveyControls](../../survey/SurveyControls.cs) 将按钮和快捷键交给相同入口。[viewpoints.tscn](../../survey/viewpoints.tscn) 中的 `Facility` 相对站点解析，`EyeMarker`、`TargetMarker` 相对设施解析。显式标记路径应指向不同的 `Marker3D`。 |
| 站点设备、风雨、暴露区和海岸 | [WatchStation](../../world/WatchStation.cs) 持有设备索引、天气入口和时钟，[站点场景](../../world/watch_station.tscn) 装配接收者。 |
| 纯 .NET 领域规则与边界 | [Watcher.Domain](../../architecture/Watcher.Domain/) 保存纯 .NET 规则（`Stations`、`Locomotion`、`Routes`、`Bridges`、`Equipment`、`Weather`、`Coast`、`Environment`）。在游戏边界转换 Godot 状态，播放状态、事件订阅和缓存按实例持有。 |
| 行走、游泳、脚步与受力 | [玩家接触接口](../../game/PlayerContact.cs) 从实际滑动碰撞取得接触；由形状优先接收，否则交给物理体。表面声学与搁浅承托见 [GroundSurface](../../world/interaction/GroundSurface.cs)，可变形跨度与桥面承托见 [FlexibleSpan](../../world/interaction/FlexibleSpan.cs)、[桥体](../../world/island/rope_bridge/CoastalRopeBridge.cs)。[接触与承托](../tasks/refactor-character-contacts.md) |
| 通行度量白盒（Gym） | [3C_Metrics_Gym.tscn](../../game/gym/3C_Metrics_Gym.tscn) 用于独立度量楼段、阶梯高度与扶手净空，不接入正式岛屿流程。 |
| 画质设置和独立预览 | [画质配置](../../game/settings/RenderQuality.cs) 设置正式场景，[LighthousePreview](../../game/settings/LighthousePreview.cs) 在设置打开时绘制共享世界的子视口。[设置面板](../../game/settings/SettingsPanel.cs) 的全屏不透明底板覆盖主视口时，暂停其 3D 绘制。 |

## 玩法接入

### 设备索引与位置约定

在站点就绪后用 `RequireFixture<T>(id)` 按类型取得设备。设施节点的 `fixture_id` 元数据在站点内唯一，替换模型时必须保留该标识：
- 常见已登记标识：`lighthouse_beacon`、`emergency_cutoff`、`telegraph`、`hydrophone_winch`、`acoustic_probe`、`gyroscope`、`diesel_engine`、`buoy_bell`、`anemometer`、`telescope`。
- 运行时成组增删设备后调用 `IndexFixtures()`。空标识、重复标识或元数据类型错误时返回 `Error.InvalidData`，保留原索引；查找缺失、已释放或类型错误的设备会抛出异常。
- 成组移动灯塔时调整 `LighthouseSite`。岛体各基坪、岸线和海面以约定的世界坐标生成，涉及岸形与基坪的改动需同步更新关联路线和岸涌。

```csharp
var station = GetNode<WatchStation>("WatchStation");
Error result = station.SetWeather(WatchStation.SeaState.Squall);
if (result != Error.Ok)
    throw new InvalidOperationException($"无法切换海况：{result}");

var beacon = station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
beacon.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Ultraviolet;
float height = station.SeaHeightAt(new Vector2(12, 30));
```

### 预留点的环境读数

`DeviceSite` 保存安装位置、朝向与水平净空。装置可在物理帧按感测部位的世界坐标调用 `WatchStation.SampleTerrainExposure(position)`。返回的 `Air` 保留来风方向和风雨单位，风速与雨率由共享的 8 米迎风、迎雨射线修正。岩檐等显式遮蔽体内，`Sheltered` 为真，风雨读数归零。水位继续通过 `SeaHeightAt` 按世界 X/Z 读取。[地形采样](../../world/ExposureField.cs) · [双岛小区](assets.md#双岛小区与装置预留)

### 天气、风与风暴设施信号

- **海面与天气入口**：海面查询接收世界 X/Z。天气过程、天气预设和位置采样从 `station.Ocean` 进入，实际海面节点是 `station.Ocean.Sea`。[天气时序与接口](weather-runtime.md)
- **海况与遮蔽订阅**：`WeatherChanged` 在目标海况改变时通知设备。`ShelterChanged` 按当前相机与站点暴露区判断。新增订阅时保存发布者并在退出树时解绑。[站点装配决策](../decisions/2026-11-25-station-composition.md)
- **场景风接收器**：实现 `IWindReceiver.SetWind(HorizontalWind)`。玩法风雨取具体世界位置，地面结构变动还要检查相应风场测绘资源。[风接收入口](../../world/weather/wind/SceneWind.cs) · [装配与编辑](assets.md)
- **风暴设施电路与索具**：[StormFixtures](../../world/storm_fixtures/StormFixtures.cs) 监听放电预报与近雷压力波，驱动避雷针/针塔电晕、暖灯压降与 GPU 索具摆动。[风暴设施记录](../tasks/storm-fixtures.md)

## 回归

构建后选用下列无图形脚本，调用方式见[构建与验证](../validation.md)。纯领域规则运行 `dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj`。

| 改动 | 用例 |
| --- | --- |
| 巡视、导览、设置与镜头交接 | [PlayerPatrol](../../tests/PlayerPatrol.cs) · [StationSmoke](../../tests/StationSmoke.cs) · [PatrolSettingsTest](../../tests/PatrolSettingsTest.cs) · [PatrolGymRoute](../../tests/PatrolGymRoute.cs) |
| 设备索引、站点变换和双实例 | [StationConfigurationTest](../../tests/StationConfigurationTest.cs) · [集成验收](../tasks/station-architecture-integration.md) |
| 移动、落脚、承托与水陆切换 | [PatrolLocomotionTest](../../tests/PatrolLocomotionTest.cs) · [PlayerContactTest](../../tests/PlayerContactTest.cs) · [SceneContacts](../../tests/SceneContacts.cs) · [CrossingGeometry](../../tests/CrossingGeometry.cs) · [CoastalTraversal](../../tests/CoastalTraversal.cs) |
| 风压门、望远镜、设施响应与风暴反馈 | [PatrolStormTest](../../tests/PatrolStormTest.cs) · [StormFixtureTest](../../tests/StormFixtureTest.cs) · [实景与声场](storm-effects.md#回归) |

背景和专项实测见[巡视与站点任务索引](../tasks/index/runtime.md)。
