# 站点装配与规则的所有者

适用于正式巡视、独立导览和在同一棵场景树中实例化的测试站点。

| 改动 | 从哪里进入 | 校验 |
| --- | --- | --- |
| 天气阶段、六种调试预览、逐通道覆盖 | 在 [Weather 场景](../../world/weather/weather.tscn) 配置过程和预览。Weather 将 Resource 编译成每次播放独立的状态。风和雨分别通过 `SetWindOverride` 和 `SetRainOverride` 接管，`ReplayPreview` 可明确重演。 | WeatherDirectorTest、WeatherProcessIntegration、StormLightningTest |
| 站点内的海岸设施、风源与测绘 | [站点场景](../../world/watch_station.tscn) 显式引用设施、碎屑源与测绘几何。[风障测绘配置](../../world/station_coast.tres) 保存高度图、采样间距和障碍尺寸。运行与烘焙从同一份配置解析，位置随站点平移和绕竖轴转动。 | StationConfigurationTest、StationSmoke |
| 海面采样与漂流物 | 调用端提供世界 X/Z。Ocean 负责与当地测绘坐标互换。漂流物供给的投放区和活动区有独立边界。 | CoastalTraversal、OffshoreFlotsamTest |
| 巡视输入、地面和载荷 | 入口提供输入，行走控制器上报实际接触形状、承托面和步点。桥面登记与自己实际接触的承重角色。 | PlayerPatrol、PlayerContactTest、CrossingGeometry |
| 遮蔽、湿面与海鸥 | 在 [站点场景](../../world/watch_station.tscn) 装配暴露区、雨面配置、水洼与栖位。热区有优先级。运行中加入或移出节点时，各站点只更新本地接收者。 | RainSurfacePatrol、GullFlightTest |
| 路线开口、门槛与桥损 | [路线目录](../../world/island/routes/island_routes.tres) 收录路线和站台。每条路线引用共用的叉路测点，指定测点插入位置与终点做法。修改交叉口后，烘焙的踏步、栏杆和运行时链条读取同一测点。桥梁实例指定断绳和旧化木板。 | StationConfigurationTest、TerrainJoints、CrossingGeometry |
| 浪花合成 | 每个发射源登记到目标视口。视口共用半分辨率捕获和合成，最后一个源退出时恢复原始镜头状态。 | ShoreSpraySharedViewTest、ShoreSprayEdges，需要 Forward+ |

## 会话和订阅

[IslandVisit](../../game/IslandVisit.cs) 持有访问期间的站点、基础合成器和油画设置。当时 F5 首次选择开发导览时加载 `survey_module.tscn`，F6 直接装配该模块。访问结束时释放渲染资源。现行调试入口见[运行时调试控制台](2026-11-27-runtime-debug-console.md)。

纯规则位于 [Watcher.Domain](../../architecture/Watcher.Domain/Watcher.Domain.csproj)，依赖仅有 .NET。Godot Resource、节点、物理命中和材质留在游戏工程。对 Godot 数值的转换发生在引擎边界。同一个资源可以被多个站点引用，播放时间、角色接触、风接收者、桥面变形和外部事件订阅由实例持有。

对游戏事件订阅应保存发布者并在退出树时解绑。节点移出后可能重新入树。时钟将已经流逝的环境时间与接收者集合分别保存，重新挂载后用保留的时间同步新接收者。根级树通知通过站点范围过滤，动态生成网格待其就绪后再检查材质。

## 验证入口

```powershell
dotnet build watcher.sln
dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/StationConfigurationTest.cs
& .\tools\godot.ps1 --fixed-fps 60 --script res://tests/ShoreSpraySharedViewTest.cs
```

双站点用例在同一场景树放入两个具有相同设施 ID 的实例，将第二个站点平移、抬高并旋转，再移动接收者及卸载第一个站点。路线用例修改副本中的叉路测点，检查路线与栏杆开口一起移动。风图中灯塔屋顶的高度是该站点资产的回归断言。
