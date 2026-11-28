# 云内闪电的前云遮挡与局部漏光

站在海面上看一次云闪，亮区会从云腹的一部分透出来。挡在前面的厚云保留暗部，分开的薄云边缘仍能受光。U-2 在佐治亚州拍到的闪电照片中，同一片被照亮的云冠内部就有暗块。三维辐射传输研究还记录了邻云漫反射和厚云挡出的暗区。这里借用了这些空间关系，实时渲染使用有界的光程近似。[U-2 与空间站实拍，图 1 和图 2](https://agupubs.onlinelibrary.wiley.com/doi/full/10.1029/2019JD031055) · [云层厚度与光源位置的三维实验](https://agupubs.onlinelibrary.wiley.com/doi/full/10.1029/2020JD033231)

![正式航行中，近处低云挡在蓝白色放电前方，海面接到局部反光](../media/cloud-wall/cloud-discharge-near-peak.webp)

## 正式航行

两段回放均从正式工作艇的海上机位拍摄，保留原生 1080p、油画、雨、海面倒影和近海雾。固定镜头和灯塔转速后，等天气系统自己放电，以 1× 速度每秒采 30 帧。每段 40 帧，从首帧到末帧共 1.3 秒。近闪起始水平距离约 0.57 km，放电高度约 0.54 km，可以看见前云剪影和其后移动的亮区。另一道放电起始水平距离约 3.27 km，高约 2.00 km，海面收到的漏光更弱。[近闪原速](../media/cloud-wall/cloud-discharge-near.webp) · [远闪原速](../media/cloud-wall/cloud-discharge-distant.webp)

![相同云形与相同能量下，旧版和修订版的云腹对照](../media/cloud-wall/cloud-discharge-depth.webp)

## 同一机位的光学对照

以 `9174776` 为旧版，固定云形、相机、曝光、岛时和光源能量。从原生线性 HDR 画面生成 480 × 270 测量图，取顶部 183 行，各自扣除同机位熄灯帧。光源从左侧移到右侧时，按闪光亮度加权的水平中心在旧版移动了画宽的 **8.5%**，修订版移动了 **32.6%**。把源抬高 1.05 km 并后移 0.40 km 后，修订版画面的平均闪光贡献降到浅埋时的 **9.5%**。

前景遮挡试验固定后方闪电，只增减一团真实的小雷暴。在两版均有明显后方闪光、且被前云覆盖的同一组 4,206 个像素中，加入前云后保留的闪光中位数由 **78.3%** 降到 **68.9%**。旁边 3,413 个云隙像素在两版中均保留 **100%** 的中位闪光。把同一发光点切换到次要光源槽，测量图的响应一致。两个光源同时点亮时，相对于分别点亮之和的线性平均误差约为 **0.017%**。[固定机位](../../tests/CloudRenderReplay.Discharge.cs) · [像素验收](../../tools/cloud_replay_report.mjs)

## 性能

Windows Forward+、D3D12、RTX 4060 Laptop，原生 1920 × 1080、2× MSAA。每个工况预热 48 帧，再采 120 个连续 GPU 时间戳。毫秒数包括云追踪、合成和 MSAA 解析。逐帧改变强度的工况每帧都会刷新闪电历史。

| 工况 | 旧版 P50 | 旧版 P95 | 修订 P50 | 修订 P95 |
| --- | ---: | ---: | ---: | ---: |
| 墙内无放电 | 0.560 | 0.674 | 0.764 | 1.831 |
| 固定亮度的云内闪光 | 0.585 | 0.848 | 0.992 | 1.973 |
| 每帧改变强度的云闪 | 0.858 | 2.140 | 1.084 | 1.158 |
| 前景小雷暴与云墙同时放电 | 2.032 | 3.567 | 3.190 | 5.273 |

双闪压力工况的首轮 P95 为 5.27 ms，超出云通道 3.6 ms 预算。另按旧、新、新、旧交错重测同一机位，每轮 120 帧。各版本合并 240 帧，旧版为 2.07 ms，修订版为 **3.03 ms**。两组测试的尾部耗时有波动。全部样本及两段实机光源轨迹可逐帧复核。[原始 GPU CSV、测量结果与光源轨迹](../media/cloud-wall/cloud-discharge-measurements.zip)

## 复测

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --fixed-fps 60 --disable-vsync --audio-driver Dummy --script res://tests/CloudRenderReplay.cs '--' '.godot/discharge' discharge
node tools/cloud_replay_report.mjs discharge .godot/discharge
& .\tools\godot.ps1 --rendering-driver d3d12 --fixed-fps 60 --disable-vsync --audio-driver Dummy --script res://tests/CloudRenderReplay.cs '--' '.godot/discharge-timing' timing WallOverlapPulse
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 --fixed-fps 60 --disable-vsync --audio-driver Dummy '--' voyage-replay cloud-wall wall-study lightning-only
```

用 `WallInterior`、`WallFlash`、`WallPulse` 替换计时命令中的机位名可复测前三行。正式巡航回放的输出默认位于 `user://cloud-wall-replay/refinement/`。天空方向图带上全部活跃闪电，较慢更新的漫射环境光排除所有瞬时放电。落海回击、云闪位置、暂停与消退由独立实景回归检查。[反射检查](../../tests/SeaSkyReflectionTest.cs) · [雷电回归](../../tests/StormLightningTest.cs)
