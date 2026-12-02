# FFT 连续快照缓冲与雷雨站岸复测

| 派工项 | 约定 |
| --- | --- |
| 起始提交 | `b1fe9220`，含 FFT 单端点发布 |
| 范围 | FFT 快照存储、原有发布和水面采样，以及测试专用计时 |
| 正式入口 | WATCH 巡视和群岛航行共用同一 `FftSea`。实景性能采样采用 WATCH 登塔步道 |
| 状态 | 已验收 |

## 发布与数值验证

每片海保留三个快照槽位，每个槽位持有一块 798,720 B 的四级联缓冲。worker 并行写互不重叠的区域。CPU 水面采样仍用原来的数组取值和插值运算，级联起点在每次查询时按固定跨度求得。连续一拍的 RD 发布直接传递新端点的字节视图，消除一次 798,720 B 的托管拼包复制。全量发布将两个端点按原次序写入一块可复用的 1,597,440 B 缓冲。海谱、时钟、纹理格式、发布顺序和 GPU 采样路径保持一致。[快照槽位与查询](../../world/weather/FftSea.cs) · [图集发布](../../world/weather/FftSea.Atlas.cs)

72 步确定性回放比较两端点的四级联字节和 CPU 位移、速度，摘要一致。`FftFourCascadeTest` 通过四带独立贡献、周期接缝和长浪钟检查。`FftSnapshotFailureTest` 通过四类 worker 失败传播及重建检查。D3D12 的 31 组读回比较了全部 `RGBA32F` 纹素、插值阶段和 CPU 采样，共 49,522,500 B 完全一致，覆盖跨拍、回拨、同帧多次发布、静海重设、多个海实例和卸载。[确定性回放](../../tests/FftForecastReplay.cs) · [图集读回](../../tests/FftSnapshotParity.gd) · [故障回归](../../tests/FftSnapshotFailureTest.cs)

## 性能复测

A 与 B 都启用相同的可选计时。Godot 4.7.2 .NET Debug、Forward+ D3D12，i9-13900H 与 RTX 4060 Laptop，驱动 591.86。固定 WATCH 登塔步道锚点和朝向，原生 1920×1080、2× MSAA、HDR2D、1× 浪钟，无垂直同步和限帧。采用 230° 来风、40 m/s、50 mm/h 和雷雨预设。先等 120 帧与 15 秒，然后在碰撞面落脚并确认触地。每轮采 600 帧，四轮均全程触地，配对起始眼位偏差小于 2 mm。按 A1、B1、B2、A2 串行执行。四轮外部 Godot 活动为零，对比沿用项目的相对预算。基线整帧 P95 已超 16.7 ms。[站岸雷雨夹具](../../tests/FftGroundedStormAudit.gd) · [预算判定](../../tools/compare_patrol_frames.ps1)

| 轮次 | 单端点发布帧 | 拼包和纹理更新 P50 / P95 µs | 整帧 P50 / P95 / P99 ms | GPU P95 ms | 超过 33.33 ms 的帧 |
| --- | ---: | ---: | ---: | ---: | ---: |
| A1 | 127 | 242.1 / 566.7 | 16.403 / 28.001 / 33.834 | 13.395 | 10 |
| B1 | 124 | 180.4 / 389.4 | 16.657 / 22.725 / 29.566 | 13.326 | 3 |
| B2 | 118 | 175.5 / 328.4 | 15.865 / 20.731 / 25.645 | 13.382 | 1 |
| A2 | 119 | 234.5 / 419.6 | 16.054 / 21.711 / 25.508 | 13.265 | 2 |

两个配对的拼包和更新 P95 分别减少 31.3% 和 21.7%，拼包本身由 236.0 与 182.0 µs 降至 1.5 与 1.4 µs。更新单项耗时略增，计入合计后仍有收益。整帧 P95 分别减少 5.276、0.980 ms。整帧 P99 一对下降 4.268 ms，另一对增加 0.137 ms，通过项目 GPU、整帧、显存及托管分配门限。整帧差值包含渲染和物理步数量波动。

首轮的编辑器活动与采样窗口重叠，排除该对数据。之后第一版曾把高频 CPU 采样改为读取 `Memory.Span`，两对单物理步的岸物回调 P50 分别增加 41 和 58 µs，第二对整帧 P95 超出预算。最终版恢复数组读路径，以上表复测作为判定依据。计时仅在夹具显式启用时生效。worker 指标汇总并行任务耗时，主线程等待单独计时。纹理更新、设备复制和预混指标记录 CPU 调用耗时。任务归档保留原始日志、`audit.json`、外部活动 CSV 和两份摘要，目录为 `.godot/fft-contiguous-validation/array-retest/`。

从目标工作树根目录运行，每轮设独立输出目录。

```powershell
$runOptions = @('--rendering-method','forward_plus','--rendering-driver','d3d12','--windowed',
    '--resolution','1920x1080','--disable-vsync','--audio-driver','Dummy',
    '--script','res://tests/FftGroundedStormAudit.gd','--','--size=1920x1080','--warmup=120','--frames=600',
    '--output=H:/Godot/project/watcher/.godot/fft-contiguous-validation/capture')
& .\tools\godot.ps1 @runOptions
```

## 第二阶段准备

1. 先做独立的 IFFT CPU 候选，将归一化移到最后一轮列蝶形，保持浮点运算顺序和写回结果。B 版每个发布帧的 worker 合计 P95 约 14–15 ms，主线程等待 P95 约 4 µs。先用变换隔离测试和快照摘要比较 CPU 总耗时与字节，再用站岸和 20× 加速回放核对尾帧。两种工况均沿用现有分辨率、节拍和 CPU 物理查询。
2. 先在渲染设备时间戳里分离纹理更新与两次设备内复制，再决定是否值得做双纹理层轮换。当前两次复制的 CPU 提交合计 P95 约 10 µs。若设备内时间也偏小，把它排在 IFFT 之后。轮换候选需要同时核对海面预混、材质、岸击速度和兼容后端，覆盖同帧连续发布、回拨与释放，沿用本轮逐字节门槛。[IFFT 实现](../../world/weather/FftSeaTransform.cs) · [海面预混](../../world/weather/FftSurfaceResolve.cs) · [岸击采样](../../world/weather/shore_impact/coastal_impact.glsl)
