# 巡岛首帧分段定位

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 启动优化子任务 |
| 分支与起始提交 | `codex/full-performance-startup`、`0db7a2f` |
| 可写范围 | 启动计时夹具和本记录 |
| 依赖 | 使用归档审查快照的正式巡岛镜头与 Forward+ |
| 状态 | 实验 |

## 首帧复测

报告中的正式入口有约 34 秒落在场景就绪与首次巡岛绘制之间。本轮在相同两个信号之间加入首个 idle 处理和 `frame_pre_draw`，以区分场景回调和渲染提交。原报告的绝对耗时来自不同硬件与驱动。

| 路径 | 引擎开始计时后进入夹具 | 加载画面 | 装配提示 | 巡岛就绪 | 首次提交前 | 首次绘制信号 | 首次 idle 信号 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| D3D12 正式加载 | 10.237 s | 10.524 s | 49.519 s | 61.125 s | — | 中止前未完成 | — |
| Vulkan 直载 | 4.784 s | — | — | 14.517 s | 14.527 s | 70.370 s | 70.568 s |

Godot 4.7.2 .NET Debug，RTX 4060，驱动 610.88，1280×720，禁用垂直同步，Dummy。两轮为独立样本。D3D12 开始前显卡利用率 100%，温度 82 °C，场景就绪后等待约两分钟仍未收到首帧信号，手动结束。Vulkan 开始前显卡利用率 3%，温度 48 °C，退出码 0。Vulkan 的首个绘制区间占 55.843 秒，结束时计数为 Mesh 25、Surface 160、Draw 0。首个 idle 信号发生在绘制之后，因此首次闲置处理触发的水下捕获预热晚于这轮首帧。计数和墙钟区间仍需要由更细的渲染阶段证据区分。Vulkan 退出时报告一个未释放的 StorageBuffer RID，并输出引擎的 SPIR-V 动态向量索引诊断。

## 复测方法

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --disable-vsync --resolution 1280x720 --audio-driver Dummy --script res://tests/StartupTiming.gd
& .\tools\godot.ps1 --rendering-driver vulkan --disable-vsync --resolution 1280x720 --audio-driver Dummy --script res://tests/StartupTiming.gd '--' --direct --render-stages
```

`--render-stages` 在玩家镜头上记录每个合成阶段的 CPU 回调前后时刻。阶段 0 到 4 依次为不透明前、不透明后、天空后、透明前、透明后。镜头继续执行原有合成效果。标记仅覆盖玩家主视口，阶段之间的墙钟同时包含引擎渲染工作与等待。可选阶段标记已通过无界面脚本检查，图形实测待补。复测首个实际显示帧还需采集呈现时序。[启动计时夹具](../../tests/StartupTiming.gd) · [Godot 合成阶段](https://docs.godotengine.org/en/4.7/classes/class_compositoreffect.html)

## 发行包验证

工作区已有匹配的 4.7.2 Mono Windows x86_64 模板及 .NET 8.0.34 Windows 运行时包。将它们复制进独立工作树的 launcher 配置，并将 `TEMP` 与 `TMP` 指向该工作树内的可写目录后，`Windows Voyage` 无界面 Release 导出完成，包含 exe、PCK 和托管运行目录。Release 模板使用正式项目入口，性能回放经 `-- voyage-replay` 进入。[群岛航行回归](../guides/voyage.md#回归)

上述包是未烘焙的发行基线。Shader Baker 的导出与首帧收益仍需用图形 D3D12 环境做配对实测。[Godot Shader Baker](https://docs.godotengine.org/en/4.7/tutorials/performance/pipeline_compilations.html#shader-baker)
