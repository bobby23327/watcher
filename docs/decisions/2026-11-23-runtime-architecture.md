# 运行时架构与扩展入口

2026-11-23 采纳。会话装配、接触承载和站点资源的当前入口见[站点装配与规则的所有者](2026-11-25-station-composition.md)。

## 从入口找到状态的所有者

| 要改的行为 | 所有者 | 交界处 |
| --- | --- | --- |
| 出生、暂停、失焦、进入与退出开发导览 | [Main](../../game/Main.cs) | 会话切换玩家输入、导览输入、当前镜头和鼠标捕获。两台相机查看同一个世界。 |
| 两个入口都使用的节点和资源 | [IslandVisit 场景](../../game/island_visit.tscn)及[装配脚本](../../game/IslandVisit.cs) | 访问实例持有基础镜头配置，F5 首次启用导览时装配相机、界面和观测点。编辑出生点仍在 [main.tscn](../../game/main.tscn)。 |
| 选机位、导览快捷键、天气与时钟按钮 | [SurveyControls](../../survey/SurveyControls.cs) | 接受界面请求，调用站点或相机接口。监听状态信号使界面跟随世界。独立[导览入口](../../survey/island_survey.tscn)启动即启用它。 |
| 环视、飞行、导览步行、桥梁乘员注册 | [SurveyCamera](../../survey/SurveyCamera.cs)、[SurveyWalker](../../survey/SurveyWalker.cs)、[PatrolPlayer](../../game/PatrolPlayer.cs) | 相机接收入口标记和水高采样函数。两个角色共用行走与游泳逻辑。[悬索桥](../../world/island/rope_bridge/CoastalRopeBridge.cs)根据实际承托接触登记角色并计算载荷。 |
| 当前海况、设备查找、时钟与设施接线 | [WatchStation](../../world/WatchStation.cs) 及[整岛场景](../../world/watch_station.tscn) | 每个实例维护自己的设备索引与海况。跨设施连接在整岛装配，单个设备继续管理自己的节点和资源。 |
| 风浪过渡、光照、海面高度、水下镜头 | [Weather](../../world/weather/Weather.cs)、[CoastalSubmersion](../../world/weather/submersion/CoastalSubmersion.cs) | 海面模拟提供世界坐标高度。水下镜头通过整岛场景绑定同一海面，使用独立的入水迟滞和光学响应时间。 |

## 输入与生命周期

F5 进入 `Main.Session.Patrol`。进入开发导览时停用玩家控制，启用导览组件与相机，保留玩家的位置和朝向。退出时收起调试面板、归位导览相机、恢复玩家控制。油画或调风雨面板打开时，第一次 `Esc` 关闭面板。再次按 `Esc`，独立导览回到当前观测点，正式巡视的开发导览回到玩家。

新增巡视会话在 `Main` 接入。新增导览命令在 `SurveyControls` 接入，按钮和快捷键调用同一个状态入口。新相机后处理可以插在油画效果前后，访问实例按类型绑定唯一的 `OilPaintEffect`。

## 海况从请求传到设备

自动天气、编排过程和玩法事件的入口已更新，见[天气过程与空间事件](2026-11-24-weather-programs.md)。以下记录旧预设与设备信号的兼容行为。

1. 玩法或导览调用 `WatchStation.SetWeatherPreset(WeatherPreset)`。就绪前的请求设置 `InitialPreset`，导览监听 `Weather.PresetChanged`。原有 `SetWeather(SeaState)` 继续选择对应的基础预设。无效值返回 `Error.InvalidParameter`。
2. 天气模块通过 `SeaChanged` 告知站点当前海况。站点在装配后发布一次初值，随后通过[整岛场景](../../world/watch_station.tscn)的 `WeatherChanged` 把海况变化转发给设备。乳状云铺满时进入暴雨海况，导览继续显示所选的乳状云。
3. `BlueHour = 0` 表示常态海风，`Squall = 1` 表示暴雨，`DeadCalm = 2` 表示异常静海。天色由 `IslandClock` 决定。需要向材质传递连续权重时，调用 [AtmosphereBlend](../../world/weather/SeaStateAtmosphere.cs)，X 为暴雨，Y 为异常静海。海面、主灯和水下光学分别控制自己的过渡速度。

原先使用设施私有枚举或直接给 `SetWeather` 传整数的 C# 调用方，改传 `WatchStation.SeaState`。已有场景中的 0、1、2 和 `WeatherChanged` 接线继续有效。

增加第四种海况时，应同时定义稳定值、大气权重、各设备的响应与导览标签，检查所有按枚举索引的风量和音量表，并补充场景信号回归。

## 设备和观测点

- 跨模块引用的设备，在其 `Node3D` 上设置唯一的字符串或 `StringName` 元数据 `fixture_id`。玩法可用 `station.RequireFixture<LighthouseBeacon>("lighthouse_beacon")` 校验类型。找不到设备、设备已经释放或类型不符时，查询抛出异常。
- 运行时增删设备后调用 `IndexFixtures()`。只有完整扫描通过才替换索引。空标识、重复标识或错误的元数据类型返回 `Error.InvalidData`，并报告节点位置。重建后再次查询即可取得新实例，已持有旧节点的订阅者需要重新绑定。
- 新增观测点时编辑 [viewpoints.tscn](../../survey/viewpoints.tscn)。`Facility` 相对站点解析，`EyeMarker` 和 `TargetMarker` 相对设施解析。省略标记时使用设施局部坐标。显式填写的路径必须能解析到 `Marker3D`，眼点和目标必须分开。

## 让物体响应玩家碰撞

在物体的物理体或单个 `CollisionShape3D` 脚本上实现 `IPlayerContactReceiver.OnPlayerContact(PlayerContact)` 即可接入。巡视和导览步行共用这条入口，行走与游泳都在 `MoveAndSlide()` 后分发实际接触。命中的形状优先接收，形状未实现接口时才交给所属物理体。参数是世界坐标接触点、朝向角色的表面法线，以及角色滑动前速度减去被碰物在接触处的速度。持续顶住物体可以连续触发，同一物理步也可能报告多个接触点。[接触接口](../../game/PlayerContact.cs)

两端固定的护栏可复用 `FlexibleSpan`。每跨各自设置最大侧移、摆动频率和阻尼，用 `SpanContact` 把接触交给对应跨度。物理步推进一次后，用同一位移更新模型和碰撞形状。两端位移为零，中段让位最大。五条巡检路的桩位和开口来自各自的 `RouteProfile`，吊桥绳索则每步跟随活动桥板更新锚点。[铁链接入](../../world/island/routes/RailingChain.cs) · [吊桥绳索接入](../../world/island/rope_bridge/BridgeRopes.cs)

## 让物体响应风

把物体放在 `WatchStation` 场景下，在节点脚本实现 `IWindReceiver.SetWind(HorizontalWind wind)`。`Speed` 单位为米/秒，`FromDegrees` 是气象来向，`Heading` 和 `Velocity` 是风吹往的世界 X/Z 方向与速度。北风吹向世界 +Z。[风输入接口](../../world/weather/wind/HorizontalWind.cs)

每个站点的 `SceneWind` 从绑定的 `Weather.Conditions` 取当前风。节点就绪时收到一次初值，之后只在风速或风向变化时收到更新。运行中加入的节点也会收到初值，移出该站点即停止接收。接收方可保存本次风，在游戏物理步或材质中持续使用。独立测试某个物体时可以直接调用它的 `SetWind`。[场景接线](../../world/weather/wind/SceneWind.cs)

草叶、松针和电缆把风转成材质弯曲量。桥面取横桥方向的风分量，链条和扶手绳把风偏移与玩家碰撞位移合成后，同步更新模型和碰撞。环境时钟控制风致运动，角色碰撞和回弹使用物理时间。[沿岸摆动](../../world/island/CoastalWindSway.cs) · [护栏响应](../../world/interaction/FlexibleSpan.cs)

## 按改动选择回归

先运行 `dotnet build watcher.csproj`。下表中的脚本位于 `res://tests/`。前三行可用 `godot --headless --fixed-fps 60 --path . --script res://tests/PlayerPatrol.cs` 的形式运行。最后一行需要图形设备，运行时去掉 `--headless`。

| 改动 | 检查 |
| --- | --- |
| 场景入口、输入或镜头 | `PlayerPatrol.cs` 检查 F5、暂停导览输入、面板 Esc 顺序和玩家恢复。 `StationSmoke.cs` 运行 F6 导览并检查时钟、主灯和站点。 |
| 玩家接触与柔性护栏 | `PlayerContactTest.cs` 用实际角色检查铁链和扶手绳的局部让位、阻挡和回弹。`CrossingGeometry.cs` 检查各海况下完整扶手和断口的通行表现。 |
| 风输入与植被、护栏、桥体 | `WindReceiverTest.cs` 在同一海况下切换正反横风、顺桥风和静风，检查新接收方进出场景。使用图形设备运行时还核对植被材质。 |
| 设备或海况信号 | `StationSmoke.cs` 检查设备索引重建、重复标识、海面、针塔和咖啡材质。 `InstrumentGeometry.cs` 和 `CrossingGeometry.cs` 逐种海况检查运动与碰撞。 |
| 观测点、地形或水面 | `SceneContacts.cs` 检查镜头接地与标记绑定。 `CoastalTraversal.cs` 检查水陆切换。 `CoastalDetailTest.cs -- --require-bake` 检查既有细节烘焙能否命中。 |
| 镜头合成或灯光 | 在支持 Forward+ 的设备上运行 `OilPaint.cs` 和 `BeaconLightingPatrol.cs`，检验真实渲染输出。 |
