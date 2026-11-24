# 玩法天气影响与局部采样

| 派工项 | 约定 |
| --- | --- |
| 负责人 | influence |
| 分支与起始提交 | `codex/weather-influence`，`c4e773a`。接收方既有改动基线为 `c275f08`。 |
| 可写范围 | 玩法影响集合、场景风接收、巡视风载、门体风压、材质和积水、风雨声场、对应回归 |
| 集成接口 | 每岛由 `Weather` 持有集合，按环境秒推进，发布岛心实况。空间消费者调用 `SampleAt`。 |

## 港区静风与局部降雨

```csharp
var weather = station.Ocean;
var port = WeatherArea.Circle(new Vector2(portPosition.X, portPosition.Z), 30f, 8f);
var shelter = weather.AddInfluence(new WeatherInfluence(port, 45,
    wind: new HorizontalWind(234, 0), priority: 20, fadeInSeconds: 2, fadeOutSeconds: 3));
var shower = weather.AddInfluence(new WeatherInfluence(port, 30, rain: RainInfluence.AtLeast(25)));
AirConditions here = weather.SampleAt(player.GlobalPosition);
shelter.Cancel();
```

所有写入由游戏主线程执行。圆区使用世界 X/Z 米，半径计算到影响归零处，内侧羽化宽度可为零。全域使用 `WeatherArea.Global`。每项独立选择风、雨和乳状云，空的影响描述、非法风雨范围、超出云渲染容量的注册会立即失败。

风按最短方位角插值，零风速仍保留目标来向。风雨按照优先级从低到高合成，同级按创建顺序合成。用 `RainInfluence.Override` 强制雨率，用 `AtLeast` 添加雨区，多个雨区取局部较强雨率。乳状云覆盖独立取较强值，GPU 槽位中一个保留给天气过程，其余可用于玩法。纯云形事件只改变云层覆盖。

淡入和淡出均计入总时长。提前撤销从当前强度淡出，重复撤销无副作用。环境时间暂停时生命周期冻结，观察者移动仍能跨越区域边界。过期后读取那一刻的背景天气。切换天气过程时，未过期的玩法影响继续生效。

## 采样与验证

风接收节点以自身位置采样，非空间接收节点使用站点的天气节点位置。巡视暴露、门体风压、迎风声、玻璃雨声与落点遮蔽按实际位置取风。室外材质保存独立的湿润历史，使用几何体包围盒中心；大网格的一个材质实例显示同一湿润度。两处水洼和滴水声各自保留局部雨水。整岛同一风雨时，材质共用基准湿润演算，只有偏离基准的实例需要单独积分。海面和高空云场的背景输入可由 `SampleGlobal` 取得。

Godot 4.7.2 .NET 的独立无界面回归已通过，构建为 0 警告、0 错误。回归命令为 `godot --headless --path . --script res://tests/WeatherInfluenceTest.cs`。覆盖空间柔边、角度过零、按渠道合成、相同优先级、自动到期、提前撤销、分步推进、暂停、实例隔离、全域采样、云作用域及容量预检。整岛运行另复测 `WindReceiverTest.cs`、`RainSurfacePatrol.cs` 和 `StormAcousticsTest.cs`。

整岛主工作区的 WindReceiverTest、RainSurfacePatrol 和 StormAcousticsTest 已通过 Godot 4.7.2 无界面回归。销毁站点时清空集合，持有句柄的玩法随即看到影响已结束。
