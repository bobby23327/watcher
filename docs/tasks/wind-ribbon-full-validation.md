# 风线完整回归

2026-11-25 使用工作区当前版本，Godot 4.7.2 .NET、RTX 4060。全量 `dotnet build --no-restore` 通过，零警告和零错误。D3D12 Forward+ 为主测试环境，另外用 Vulkan Forward+ 复核。

| 项目 | 验证范围与结果 |
| --- | --- |
| 障碍高度图与天气接线 | 旋转和垂直薄壁、斜屋顶、庭院开口、局地风、风雨独立、天气过程、岛站场景与风接收方均通过。 |
| 复杂白模 | 六机位 × 西风与西北风 × 18 和 40 m/s。D3D12 在 30、60、120 FPS 下通过 72 组，Vulkan 在 60 FPS 下通过另外 24 组。轨迹探针覆盖退台、曲墙、庭院、薄墙、拱桥占用与转弯半径。 |
| 风线轨迹 | D3D12 与 Vulkan 的塔身分流、反向大风、运行中反转、窄墙渐隐、贴浪与迎风抬升均通过。 |
| 真实场景 | 复拍整岛微风、18 m/s 西风和 24 m/s 西崖风浪。导览开关、局地风和近远层绑定的渲染回归通过。 |
| 镜头与时间 | [播放回归](../../tests/WindRibbonPlaybackTest.cs)覆盖暂停、继续、镜头旋转/FOV 变化、远距离瞬移、静风清空、反向重新起风。D3D12 的 30、60、120 FPS 及 67% 渲染比例（关闭 MSAA），以及 Vulkan 60 FPS 通过。暂停后 24 帧无可见像素漂移，瞬移后的旧拖尾无可见像素残留。 |

## 结果

在 18 米合成岩壁前，18 和 40 m/s 来风的最大单步转角分别为 4.9°、5.6°，最小浪面净空分别为 0.89 米、0.61 米。D3D12 和 Vulkan 的报告一致。

白模每组取三帧，至少两帧需达到 65 个风线像素差异。60 FPS、40 m/s 西风下，D3D12 和 Vulkan 均在迎风机位和西门机位各观测到一帧低于阈值，差异为 13 与 37 像素。这两组的其余帧通过。D3D12 的 30 FPS 与 120 FPS 采样帧均达到阈值。拱门和连廊下的实际净空仍按高度图整列占用处理。强风西崖实景中，风线颜色较暗，侧视白模更便于追踪同类转弯。

隔离舞台在 D3D12、960 × 540 下每档测量 180 帧。数值覆盖舞台视口的 GPU 渲染。

| 风速 | 中位数 | P95 |
| --- | --- | --- |
| 0 m/s | 0.143 ms | 0.146 ms |
| 4 m/s | 0.181 ms | 0.183 ms |
| 18 m/s | 0.172 ms | 0.174 ms |
| 40 m/s | 0.169 ms | 0.172 ms |
| 回到 0 m/s | 0.131 ms | 0.133 ms |

原始日志和截图位于项目的 `.godot/wind-full-2026-11-25`，`suites.tsv` 记录的 24 次独立运行全部以 0 退出。岛站冒烟脚本会主动试注册重复的测试设施，日志中相应的拒绝消息为预期输出。

```shell
godot --rendering-driver d3d12 --disable-vsync --fixed-fps 60 --path . --script res://tests/WindRibbonPlaybackTest.cs
godot --rendering-driver d3d12 --disable-vsync --fixed-fps 60 --path . --script res://tests/WindObstacleScene2Test.cs -- --output=res://.godot/wind-full-2026-11-25/whitebox-60 --record-motion
```
