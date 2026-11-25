# 天气过程与自动调度

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 天气过程执行器 |
| 分支与起始提交 | `codex/weather-process`，`c4e773a` |
| 可写范围 | `world/weather/processes/`、`tests/WeatherDirectorTest.cs`、`tests/WeatherProcessIntegration.cs` 及其 UID、本记录 |
| 依赖 | 天气节点负责将过程阶段同步到风雨、海况与空间事件；环境时钟提供经过倍率换算的秒数。 |

## 使用与验收

按时间顺序向 `WeatherProcess.Stages` 添加 `WeatherStage`。每段设置海况、单体类型和乳状云范围；Air 留空时继承海况的风雨配置。局部乳状云跟随同一单体的世界坐标，MammatusRadiusKm 定义外缘。过程级 SpawnDistanceKm 和 CrossTrackKm 分别控制单体生成点的上风距离与横向偏距。

`WeatherStage.CoverageTransitionSeconds` 控制乳状云覆盖抵达本段目标的时间。零值沿用场景 Weather 的 TransitionSeconds。「乳状云压境」用 75 个环境秒铺展云底，用 50 秒消散。

在阶段的 `Effects` 数组里添加 `WeatherRainAreaEffect` 即可编排局部雨区。CenterOffsetMeters 从站点原点沿站点局部 X/Z 轴以米计量，RadiusMeters 指定外缘，FeatherMeters 指定边缘渐弱带的宽度。RainRate 是雨区中心的最低雨量，单位为 mm/h。可以在同一阶段摆放多个雨区。

新增现象时继承 `WeatherStageEffect`。在 `Validate()` 校验编辑器输入，在 `Compile()` 捕获已验证的设置并返回 `StageInfluenceFactory`。工厂根据站点变换和阶段时长生成影响描述。地点与容量校验通过后，执行器统一创建句柄。阶段自然结束、重播或被接管时会释放句柄。资源由多个站点共享，正在播放的状态保存在各自的句柄中。

自动列表的首个过程用于开场，后续使用站点种子选取，并在列表有多个过程时避开刚播放的自动过程。指定过程可独立于列表，重新选择同一过程从第一段重播，允许指定单体放置种子。剧情结束或手动交还控制会选取下一段自动过程。剧情期间保留自动选取器的随机状态。

`WeatherDirector.Advance` 按每个阶段的边界切分环境时间。回调读取该片结束时的阶段进度，最后一片消费完后发布新阶段。环境时间为零时冻结过程。场景应在进入过程时初始化单体，跨阶段保留仍活跃的同类型单体。

## 交接记录

- 六个 `.tres` 提供海风、风暴登陆、风暴擦过、全天乳状云、沿岸雷阵雨、异常静海。登陆和擦过以相同生成距离和风速沿不同偏距行进。
- 在 Godot 4.7.2 .NET 运行 `dotnet build watcher.csproj`，无错误、无警告。无界面 `--import` 成功，`--headless --path . --script res://tests/WeatherDirectorTest.cs` 验证资源读取、可重复自动序列、接管和恢复、分片、冻结及无效配置。
- 在集成工作区运行 `WeatherProcessIntegration.cs`，登陆与擦过两条路径的岛心降雨峰值分别为 72.0 和 0.0 mm/h。同种子重播、时钟暂停、玩法接管、结束时撤销区域雨和岛屿释放句柄均通过。
