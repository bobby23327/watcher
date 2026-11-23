# 运行时架构与扩展入口

2026-11-23 采纳。适用于正式巡视、独立导览和可单独实例化的整岛。

## 从入口找到状态的所有者

| 要改的行为 | 所有者 | 交界处 |
| --- | --- | --- |
| 出生、暂停、失焦、进入与退出开发导览 | [Main](../../game/Main.cs) | 会话切换玩家输入、导览输入、当前镜头和鼠标捕获。两台相机查看同一个世界。 |
| 两个入口都使用的节点和资源 | [IslandVisit 场景](../../game/island_visit.tscn)及[装配脚本](../../game/IslandVisit.cs) | 等子节点就绪后，把站点、相机、界面、观测点和画面材质交给导览组件。编辑出生点仍在 [main.tscn](../../game/main.tscn)。 |
| 选机位、导览快捷键、天气与时钟按钮 | [SurveyControls](../../survey/SurveyControls.cs) | 接受界面请求，调用站点或相机接口。监听状态信号使界面跟随世界。独立[导览入口](../../survey/island_survey.tscn)启动即启用它。 |
| 环视、飞行、导览步行、桥梁乘员注册 | [SurveyCamera](../../survey/SurveyCamera.cs)、[SurveyWalker](../../survey/SurveyWalker.cs)、[PatrolPlayer](../../game/PatrolPlayer.cs) | 相机接收入口标记和水高采样函数。两个角色共用行走与游泳逻辑。[悬索桥](../../world/island/rope_bridge/CoastalRopeBridge.cs)从乘员组识别桥上的角色并计算载荷。 |
| 当前海况、设备查找、时钟与设施接线 | [WatchStation](../../world/WatchStation.cs) 及[整岛场景](../../world/watch_station.tscn) | 每个实例维护自己的设备索引与海况。跨设施连接在整岛装配，单个设备继续管理自己的节点和资源。 |
| 风浪过渡、光照、海面高度、水下镜头 | [Weather](../../world/weather/Weather.cs)、[CoastalSubmersion](../../world/weather/submersion/CoastalSubmersion.cs) | 海面模拟提供世界坐标高度。水下镜头通过整岛场景绑定同一海面，使用独立的入水迟滞和光学响应时间。 |

## 输入与生命周期

F5 进入 `Main.Session.Patrol`。进入开发导览时停用玩家控制，启用导览组件与相机，保留玩家的位置和朝向。退出时收起调试面板、归位导览相机、恢复玩家控制。油画或调风雨面板打开时，第一次 `Esc` 关闭面板。再次按 `Esc`，独立导览回到当前观测点，正式巡视的开发导览回到玩家。

新增巡视会话在 `Main` 接入。新增导览命令在 `SurveyControls` 接入，按钮和快捷键调用同一个状态入口。新相机后处理可以插在油画效果前后，导览会按类型寻找唯一的 `OilPaintEffect`。

## 海况从请求传到设备

1. 玩法或导览调用 `WatchStation.SetWeatherPreset(WeatherPreset)`。就绪前的请求设置 `InitialPreset`，导览监听 `Weather.PresetChanged`。原有 `SetWeather(SeaState)` 继续选择对应的基础预设。无效值返回 `Error.InvalidParameter`。
2. 天气模块通过 `SeaChanged` 告知站点当前海况。站点在装配后发布一次初值，随后通过[整岛场景](../../world/watch_station.tscn)的 `WeatherChanged` 把海况变化转发给设备。乳状云铺满时进入暴雨海况，导览继续显示所选的乳状云。
3. `BlueHour = 0` 表示常态海风，`Squall = 1` 表示暴雨，`DeadCalm = 2` 表示异常静海。天色由 `IslandClock` 决定。需要向材质传递连续权重时，调用 [AtmosphereBlend](../../world/weather/SeaStateAtmosphere.cs)，X 为暴雨，Y 为异常静海。海面、主灯和水下光学分别控制自己的过渡速度。

原先使用设施私有枚举或直接给 `SetWeather` 传整数的 C# 调用方，改传 `WatchStation.SeaState`。已有场景中的 0、1、2 和 `WeatherChanged` 接线继续有效。

增加第四种海况时，应同时定义稳定值、大气权重、各设备的响应与导览标签，检查所有按枚举索引的风量和音量表，并补充场景信号回归。

## 设备和观测点

- 跨模块引用的设备，在其 `Node3D` 上设置唯一的字符串或 `StringName` 元数据 `fixture_id`。玩法可用 `station.RequireFixture<LighthouseBeacon>("lighthouse_beacon")` 校验类型。找不到设备、设备已经释放或类型不符时，查询抛出异常。
- 运行时增删设备后调用 `IndexFixtures()`。只有完整扫描通过才替换索引。空标识、重复标识或错误的元数据类型返回 `Error.InvalidData`，并报告节点位置。重建后再次查询即可取得新实例，已持有旧节点的订阅者需要重新绑定。
- 新增观测点时编辑 [viewpoints.tscn](../../survey/viewpoints.tscn)。`Facility` 相对站点解析，`EyeMarker` 和 `TargetMarker` 相对设施解析。省略标记时使用设施局部坐标。显式填写的路径必须能解析到 `Marker3D`，眼点和目标必须分开。

## 按改动选择回归

先运行 `dotnet build watcher.csproj`。下表中的脚本位于 `res://tests/`。前三行可用 `godot --headless --fixed-fps 60 --path . --script res://tests/PlayerPatrol.cs` 的形式运行。最后一行需要图形设备，运行时去掉 `--headless`。

| 改动 | 检查 |
| --- | --- |
| 场景入口、输入或镜头 | `PlayerPatrol.cs` 检查 F5、暂停导览输入、面板 Esc 顺序和玩家恢复。 `StationSmoke.cs` 运行 F6 导览并检查时钟、主灯和站点。 |
| 设备或海况信号 | `StationSmoke.cs` 检查设备索引重建、重复标识、海面、针塔和咖啡材质。 `InstrumentGeometry.cs` 和 `CrossingGeometry.cs` 逐种海况检查运动与碰撞。 |
| 观测点、地形或水面 | `SceneContacts.cs` 检查镜头接地与标记绑定。 `CoastalTraversal.cs` 检查水陆切换。 `CoastalDetailTest.cs -- --require-bake` 检查既有细节烘焙能否命中。 |
| 镜头合成或灯光 | 在支持 Forward+ 的设备上运行 `OilPaint.cs` 和 `BeaconLightingPatrol.cs`，检验真实渲染输出。 |
