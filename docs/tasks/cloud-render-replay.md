# 体积云 GPU 与剪影回放

以 `fed20f8` 的云和昼夜链路作为基线。[回放](../../tests/CloudRenderReplay.cs) 创建一个原生 1920×1080、2× MSAA 的独立 HDR 视口。晴云、低太阳、暴雨云、乳状云与超级单体用固定姿态和天气，镜头跳转每帧交替横移 120 m，细栏杆按固定的八帧轨迹横向移动。画面读回关闭曝光曲线、色彩校正、辉光与景深。

每个工况先预热 48 帧，再采 120 个 GPU 时间戳。追踪使用棋盘历史或专用全量管线。CSV 分别记录追踪、全屏合成和 MSAA 颜色解析，夹具检查三个区间都产生了有效时间戳，以及整张历史是否按预期复用或因相机切换重建。统计只覆盖云提交的 GPU 阶段。画面读回独立于计时。剪影参考以无栏杆的云图乘上逐像素天空覆盖，覆盖由关闭云的黑栏杆图和晴空图求得。[分项采集](../../tests/CloudReplayTimestamps.cs) · [汇总脚本](../../tools/cloud_replay_report.mjs)

```powershell
& .\tools\godot.ps1 --headless --import --build-solutions
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --disable-vsync --script res://tests/CloudRenderReplay.cs '--' '.godot/cloud-ab/A1'
node tools/cloud_replay_report.mjs timing .godot/cloud-ab/A1
node tools/cloud_replay_report.mjs rails .godot/cloud-ab/A1
```

默认同时采集画面和计时，可在输出目录后指定 `timing` 或 `images`，再指定工况名，例如 `all Rails`。输出目录保存原始线性 RGBA32F 图和逐帧 CSV。联合对照以 A1、B1、B2、A2 顺序串行运行，预热、模拟步和截图条件一致。相同脚本可用 `lighting <A> <B>` 汇总五种天气的线性 RGB 差异。

## 基线

2026-11-27，RTX 4060、Godot 4.7.2 .NET、D3D12 Forward+。时间为上述独立视口的云通道 GPU 毫秒。相机跳转载入的 120 个样本均走全量追踪，其余工况通过稳态历史判定。

| 固定回放 | GPU P50 | GPU P95 | GPU P99 |
| --- | ---: | ---: | ---: |
| 晴云 | 1.112 | 1.827 | 2.265 |
| 低太阳角 | 0.834 | 1.198 | 1.933 |
| 暴雨云 | 0.956 | 1.349 | 1.706 |
| 乳状云 | 1.730 | 3.016 | 3.532 |
| 超级单体 | 2.372 | 3.612 | 4.826 |
| 连续相机跳转 | 4.654 | 8.020 | 8.947 |
| 移动细栏杆 | 1.100 | 2.029 | 2.781 |

## MSAA 剪影

云追踪保持相位和相机射线位置稳定，从整个半分辨率格的 2×2 全分辨率区域取最远场景深度。合成仍逐 MSAA 样本读取实际深度。被近景提前截断的云结果不参与重建更远一侧，云前缘在当前遮挡之后的错侧候选也被丢弃。实际在遮挡之前的候选保留原双边衰减。[追踪覆盖区](../../world/weather/cloud_rendering/cloud_trace.gdshaderinc) · [逐样本重建](../../world/weather/cloud_rendering/cloud_resolve.gdshaderinc)

在八帧轨迹的 191,966 个边缘样本上，线性 RGB 平均绝对误差 **0.01372 → 0.00517**，P95 **0.07064 → 0.02393**。71,926 个完全被栏杆遮挡的像素在两版均为零误差。无栏杆的五组天气画面逐像素一致。

同机串行 A1、B1、B2、A2，云通道 P50 为 1.138、1.838、1.254、1.076 ms。早几轮的 P95 在 12.5–16.1 ms，GPU 背景占用明显变化。A2 之后追加低干扰 B3，云通道 P50 **1.076 → 1.091 ms**，其中追踪 **0.794 → 0.801 ms**，合成 **0.229 → 0.228 ms**，MSAA 解析均为 **0.054 ms**。尾部结果随采样窗口波动。

## 普通云光向采样

A 使用已通过剪影验证的 `cbc0d19`。B 为普通云的中、远自阴影探针启用三维 mip 1 与 2。最近探针和相机方向的密度使用 mip 0。乳状云活动时保持全精度探针以覆盖跨云型光路。[普通云光向密度](../../world/weather/maritime_sky.gdshaderinc) · [云纹烘焙](../../world/weather/authoring/BakeCloudBillows.cs)

新版体纹理的 144 张 RG8 基底切片逐字节等同于 A，八个体纹理级别的尺寸及格式全部通过读回检查。压缩资源增加 759 KB。线性 RGB 画面对照中，乳状云逐像素相同。普通云的平均绝对误差分别为晴云 **0.01950**、低太阳角 **0.00498**、暴雨云 **0.00344**。超级单体工况包含共享路径渲染的背景普通云，平均误差 **0.00846**。暴雨云全图平均亮度降低 **3.37%**。

按 A1、B1、B2、A2 串行采样并追加 B3。B2 的乳状云对照帧耗超过其他轮次两倍，同期设备占用升至 100%。以相邻且耗时分布接近的 A2/B3 为主表，A1/B1 在三个普通云工况的追踪中位数也均下降。每侧每个工况 120 帧，单位为毫秒。

| 回放 | 追踪 P50 A → B | 云通道 P50 A → B | 云通道 P95 A → B |
| --- | ---: | ---: | ---: |
| 晴云 | 0.838 → 0.793 | 1.122 → 1.074 | 1.398 → 1.209 |
| 低太阳角 | 0.584 → 0.527 | 0.841 → 0.782 | 1.055 → 0.834 |
| 暴雨云 | 0.683 → 0.627 | 0.953 → 0.898 | 1.163 → 0.940 |
| 超级单体与背景云 | 2.110 → 2.030 | 2.374 → 2.292 | 2.748 → 2.445 |
| 连续相机跳转 | 4.567 → 4.567 | 4.845 → 4.849 | 5.523 → 5.373 |
| 移动细栏杆 | 0.780 → 0.741 | 1.066 → 1.026 | 1.318 → 1.107 |

## 四象限的远云稳定性

A 为 `b17a7ba` 的采样，B 将 Forward+ 中普通积云带和碎云每个步长内的偏移在 5–12 km 间逐渐收向中点，12 km 以上保留 18% 的原振幅。对照在同一个 1080p、2× MSAA 线性视口中进行，先固定岸上相机并以 60 Hz 推进云时钟及平流，再冻结天气并水平慢转相机。两段各 36 帧，覆盖关闭滤镜、四象限「日常薄涂」与「参考图 · 空间色块」。[回放夹具](../../tests/CloudRenderReplay.cs) · [距离衰减](../../world/weather/maritime_sky.gdshaderinc)

在 1,024 × 176 的远云区域统计相邻帧的线性亮度绝对差，慢转数据按已知相机旋转对齐再比较。两套四象限预设的首帧 12 px 局部亮度差增加约 0.8%，平均画面亮度变化小于 0.04%。[统计脚本](../../tools/cloud_replay_report.mjs)

| 工况 | 日常薄涂 A → B | 参考图 · 空间色块 A → B |
| --- | ---: | ---: |
| 固定机位、风动 | 0.00605 → 0.00405（−33%） | 0.00539 → 0.00357（−34%） |
| 冻结天气、慢转镜 | 0.00645 → 0.00470（−27%） | 0.00571 → 0.00412（−28%） |

RTX 4060 与 D3D12 下以低太阳角回放串行采集 B、A、B，各 120 帧。云通道 GPU P50 分别为 **0.804、0.786、0.800 ms**，P95 为 **0.839、0.827、0.828 ms**。这个区间覆盖追踪、全屏合成和 MSAA 色彩解析。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --disable-vsync --script res://tests/CloudRenderReplay.cs '--' '.godot/cloud-ab/horizon-B' horizon
node tools/cloud_replay_report.mjs horizon .godot/cloud-ab/horizon-A .godot/cloud-ab/horizon-B
```

在 `horizon` 后可指定 `Unpainted`、`Everyday` 或 `Landscape`。每段保存远云区域的逐帧线性 RGBA32F 和首帧预览。

.NET 构建以及 [CloudVolume](../../tests/CloudVolume.cs)、[CloudBlueNoiseTest](../../tests/CloudBlueNoiseTest.cs)、[CloudBindingReplay](../../tests/CloudBindingReplay.gd)、[OilPaintTile](../../tests/OilPaintTile.gd)、[OilPaint](../../tests/OilPaint.cs)、[SeaSkyReflectionTest](../../tests/SeaSkyReflectionTest.cs) 均通过。两个太阳角的天空倒影方向图同向线性 RGB 误差为 0.0386 和 0.0264。

## 回归

Godot .NET 构建通过。剪影版本通过 [CloudVolume](../../tests/CloudVolume.cs)、[CloudBindingReplay](../../tests/CloudBindingReplay.gd)、[BridgeLampCloudFog](../../tests/BridgeLampCloudFog.gd) 和 [CloudBlueNoiseTest](../../tests/CloudBlueNoiseTest.cs)。光向版本通过 [CloudVolume](../../tests/CloudVolume.cs)、[MammatusCoverageTest](../../tests/MammatusCoverageTest.cs)、[SupercellTest](../../tests/SupercellTest.cs)、[SeaCloudShadowTest](../../tests/SeaCloudShadowTest.cs) 与 [SeaSkyReflectionTest](../../tests/SeaSkyReflectionTest.cs)。双层云影对参考的平均透射率误差为 **0.0121**，天空方向图在两个太阳角的同向线性 RGB 误差为 **0.0386** 和 **0.0264**。
