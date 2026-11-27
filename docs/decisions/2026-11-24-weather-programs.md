# 每座岛的天气过程与空间事件

正式巡视和导览共用 `WatchStation.Ocean`。默认由岛上的环境时钟推进自动天气。导览右上角可以选择过程、重演和恢复自动。数字键 1–6 和“调风雨”中的旧预设保留原有演示，包括乳状云闭合后转暴雨。

六种预览由天气场景的 `PreviewCatalog` 资源表装配。切换与重演使用相同的阶段时序，调风、调雨分别接管各自通道。[站点装配](2026-11-25-station-composition.md)

## 编排与接管

在[天气场景](../../world/weather/weather.tscn)的 `Processes` 中配置自动列表。第一项是开场，之后由 `WeatherSeed` 选择下一项。要给某座岛指定开场过程，可在 `WatchStation.InitialProcess` 绑定资源。已有场景的 `InitialPreset` 和 `WeatherChanged(SeaState)` 接线仍然有效。

每份 [WeatherProcess](../../world/weather/processes/WeatherProcess.cs) 由按顺序执行的阶段组成。每段定义时长、海况、风雨配置、对流单体和云底形态。局部乳状云跟随单体移动，全域云层独立铺展。两个相邻阶段使用同类单体时保留它的位置。过程切换时风雨和海况从当时实况过渡。环境倍率同时控制过程、风雨过渡和事件寿命。

```csharp
var weather = station.Ocean;
var passage = GD.Load<WeatherProcess>("res://world/weather/processes/storm_offshore.tres");
weather.PlayProcess(passage, 718);
weather.ResumeAutomatic(); // 剧情提前结束时交还调度。
```

重播会恢复阶段和同一种子的单体配置。昼夜、海面模拟和仍在生效的玩法事件沿用当前世界时间。指定过程自然结束后也会接回自动天气。用 `ProgramChanged` 监听过程与阶段切换，读取 `CurrentProcess`、`CurrentStage` 和 `ControlMode`。`Weather.ReplayPreview(preset)` 按 `weather.tscn` 的 `PreviewCatalog` 目录重播同一类过程。六个预览均配置 `HoldFinalStage`，最后一段持续接受环境时间。兼容接口在 `PresetPreview` 模式下返回空的 `CurrentProcess` 和 `CurrentStage`。单独调整雨率或风时使用 `SetRainOverride` 或 `SetWindOverride`，另一分量继续原来的过渡。

## 让玩法影响天气

- 改变局部风雨或云层时，向 `AddInfluence` 传入影响区域、持续时间和涉及的分量。返回的句柄可以提前撤销。观察者和物件用 `SampleAt(worldPosition)` 读取实际风雨，雨量单位为 mm/h。港区静风、多个雨区重叠、淡入淡出和优先级的例子见[玩法接口](../tasks/weather-influence.md)。
- 在世界坐标生成一团限时雷雨云，可调用 `SpawnStormCell(WeatherCellKind.Thundershower, centerXZ, durationSeconds, seed)`。最初实现让玩法单体临时接管背景云。2026-11-27 起，天气过程的云团和最多四个独立雷暴可同时渲染、降雨及放电，并通过局地外流相互影响。终局云墙使用独立的海图锋面。[现行接口](../guides/weather-runtime.md#终局云墙)
- 乳状云与对流单体可以共存。每座岛支持全域覆盖与四片局部覆盖，其中一个局部槽位留给过程，另外三个供玩法使用。覆盖区使用世界 X/Z 米。天空、岛上云影和海面倒影复用同一份空间数据。[覆盖渲染](../tasks/weather-coverage.md)
- 把可复用的效果资源添加到 `WeatherStage.Effects`，阶段进入时激活，切换、打断或重播时释放句柄。内置区域降雨效果可直接配置岛中心偏移、半径与雨率。新的效果类型继承 `WeatherStageEffect`，在 `Validate` 中校验配置，在 `Compile` 中复制配置并返回工厂。工厂接收站点变换与阶段时长，构建所需的 `WeatherInfluence`。运行时先准备整段的影响并检查容量，成功后统一更换句柄并通知观察者。每次激活的可变状态归句柄所有，资源可由多个站点共享。

## 验证

`WeatherDirectorTest` 验证调度，`WeatherInfluenceTest` 验证影响合成，`WeatherProcessIntegration` 用正式场景验证登陆、擦过、重播、暂停和作用域。`StationSmoke` 检查导览与整岛海况接线。在 Forward+ 下运行 `MammatusCoverageTest`、`LayeredRainTest` 和 `SeaSkyReflectionTest` 验证实际图形输出。天气设备、岛时及旧接口的沿革见[运行时架构](2026-11-23-runtime-architecture.md)。
