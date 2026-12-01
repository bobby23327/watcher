# 统一雨场、雨丝受光与门廊湿度

| 项目 | 记录 |
| --- | --- |
| 起始提交 | `c0eb4125` |
| 状态 | 实验，默认档关闭 |
| 首轮切片 | `sun` 雨丝局部日照，`field` 共享雨场与中距消光，`porch` WATCH 门廊湿痕 |
| 主要验收 | 海陆正式回放逐项通过，原生 1080p 与 1440p 的整帧 GPU 均值及 P95 均零净增，20× 整帧 P95 与 P99 各至多增加 1 ms |

## 回放与对拍

项目入口用 `-- rain-upgrade=all` 启用三项。可分别选择 `sun`、`field`、`porch`、`off` 做定位。普通暴雨、沿岸雷雨、超级单体和云墙回放包含干眼位观雨、驶近、横摇和进入雨区。WATCH 机位包含门廊、门扇和南岸。GPU 时间取整帧硬件时间戳，附加视口与主视口另列。20× 用墙钟采样。 [回放夹具](../../tests/RainUpgradeReplay.cs) · [报告汇总](../../tools/compare_rain_upgrade.mjs)

固定步回放输出截图、首尾的色调映射前 EXR 及逐帧 CSV。计时记录另列物理追步、全量与棋盘云追踪及静态与动态遮雨重画。GPU 丢帧时保存剩余原始样本并判定该次回放无效。汇总同时核对合并统计和 ABBA 两次运行的变化范围。GPU 采集临时给 Godot 增加时间戳容量。自带 `override.cfg` 的工作树由该文件配置 `debug/settings/profiler/max_timestamp_query_elements`，建议为 2048。 [采集代码](../../tests/RainUpgradeReplay.Evidence.cs) · [运行脚本](../../tools/measure_rain_upgrade.ps1)

```powershell
& .\tools\generate_rain_field.ps1 -Check
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/RainFieldParity.cs
& .\tools\measure_rain_upgrade.ps1 -OutputDirectory .godot/rain-aa -Mode gpu -Candidate off -Route thundershower,watch-approach
& .\tools\measure_rain_upgrade.ps1 -OutputDirectory .godot/rain-ab-field -Mode gpu -Candidate field -Route thundershower,cloud-wall
& .\tools\measure_rain_upgrade.ps1 -OutputDirectory .godot/rain-ab-fast -Mode wall -Candidate all -Route watch-shore
```

## 专项结果

- 雨率与消光在 484 个世界坐标探针使用 D3D12 读回，与 CPU 求值相符。无界面测试覆盖四类雨源、局地归零与航区原点迁移。 [公式对拍](../../tests/RainFieldParity.cs)
- 峰值白化下，D3D12 雨雾体中的 25 m 航标保留无雨参考 36.8% 的局部对比。时间和迁移测试覆盖 1.5 秒上限、暂停及原点迁移。 [航标试验](../../tests/RainFieldParity.Whiteout.cs) · [白化时钟](../../world/weather/rain_field/RainWhiteout.cs)
- 雨丝像素回归通过云影开口、光强校正、其他光源、日落和解绑。旧雨层的视差、遮蔽及阵风雨墙也通过既有回归。 [局部日照](../../tests/RainStreakSolarTest.cs) · [分层雨](../../tests/LayeredRainTest.cs)
- 门廊在常规和冷缓存导入下通过专项，包含实际门扇遮蔽、风向反转、干燥、暂停和站点坐标迁移。 [门廊测试](../../tests/PorchRainWetnessTest.cs)
- 70 项纯领域测试通过。全开时通过天气过程、局地覆盖、艇棚遮雨、暴雨联动和湿面巡检。冻结基线的 `StationSmoke` 已复现八次浮标脱离浪面的报告。 [天气过程](../../tests/WeatherProcessIntegration.cs) · [湿面巡检](../../tests/RainSurfacePatrol.cs) · [浮标冒烟检查](../../tests/StationSmoke.cs)
- 停雨回放全开档的最后 26 帧均为零雨率，近、中两层停止发射。先后采集了四类海上天气、门廊走近和开关门的对照。超级单体、门扇和停雨复跑保留了首尾线性 HDR。原始画面见 `.godot/rain-upgrade/visual*/`。

## 发布判定

Windows Forward+ D3D12、RTX 4060、2× MSAA。下方 ABBA 的 A 为集成代码的 `off` 档。南岸 20× 使用真时钟，每组四次独立运行，每次 100 帧。

| 分辨率 | P95 基线 → 整包 | P99 基线 → 整包 | 结果 |
| --- | ---: | ---: | --- |
| 1920 × 1080 | 202.85 → 214.32 ms（+11.47 ms） | 223.93 → 237.59 ms（+13.66 ms） | 超过各 +1.0 ms 门槛 |
| 2560 × 1440 | 203.28 → 165.85 ms（−37.44 ms） | 221.44 → 220.73 ms（−0.71 ms） | 合并值达标，P99 轮次上界为 +4.50 ms |

1080p 各次均记录 800 个物理步、100 次全量云追踪和 3 次静态遮雨重画。两次关闭档的 P99 相差 30.26 ms。1440p 的 B2 在写出数据后报告了仪器场景资源加载错误，该组保留作诊断。整包保留在实验档。原始记录位于 `.godot/rain-upgrade/wall-all/`。

整帧 GPU 的每组 ABBA 使用每边合计 200 帧硬件样本。

| 分辨率与机位 | 均值基线 → 整包 | P95 基线 → 整包 | 结果 |
| --- | ---: | ---: | --- |
| 1080p 沿岸雷雨 | 12.005 → 12.052 ms（+0.047 ms） | 14.160 → 13.780 ms（−0.380 ms） | 均值未过线 |
| 1080p WATCH 门廊 | 12.575 → 20.625 ms（+8.050 ms） | 15.391 → 36.023 ms（+20.633 ms） | 均值与 P95 未过线 |
| 1440p 沿岸雷雨 | 19.554 → 19.375 ms（−0.180 ms） | 24.392 → 22.413 ms（−1.978 ms） | 合并值达标，轮次上界仍为正 |
| 1440p WATCH 门廊 | 19.588 → 21.040 ms（+1.452 ms） | 25.246 → 28.657 ms（+3.411 ms） | 均值与 P95 未过线 |

1080p 沿岸雷雨的独立 A/A 中，两组关闭档的均值相差 0.421 ms，P95 相差 1.312 ms。门廊各轮记录中主要增量出现在主视口。整包的失败已经挡住默认发布，逐切片的完整双分辨率 GPU 矩阵尚未采完。原始记录和汇总位于 `.godot/rain-upgrade/gpu-aa-sea-1080/`、`.godot/rain-upgrade/gpu-combined-verified/`、`.godot/rain-upgrade/gpu-sea-1080/`、`.godot/rain-upgrade/gpu-sea-1440/` 和 `.godot/rain-upgrade/gpu-land-eligible/`。
