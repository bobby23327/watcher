# 体积云 GPU 与剪影回放

以 `fed20f8` 的云和昼夜链路作为基线。[回放](../../tests/CloudRenderReplay.cs) 创建一个原生 1920×1080、2× MSAA 的独立 HDR 视口。晴云、低太阳、暴雨云、乳状云与超级单体用固定姿态和天气，镜头跳转每帧交替横移 120 m，细栏杆按固定的八帧轨迹横向移动。画面读回关闭曝光曲线、色彩校正、辉光与景深。

每个工况先预热 48 帧，再采 120 个 GPU 时间戳。追踪使用棋盘历史或专用全量管线。CSV 分别记录追踪、全屏合成和 MSAA 颜色解析，夹具检查三个区间都产生了有效时间戳，以及整张历史是否按预期复用或因相机切换重建。统计只覆盖云提交的 GPU 阶段。画面读回独立于计时。剪影参考以无栏杆的云图乘上逐像素天空覆盖，覆盖由关闭云的黑栏杆图和晴空图求得。[分项采集](../../tests/CloudReplayTimestamps.cs) · [汇总脚本](../../tools/cloud_replay_report.mjs)

```powershell
& .\tools\godot.ps1 --headless --import --build-solutions
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --disable-vsync --script res://tests/CloudRenderReplay.cs '--' '.godot/cloud-ab/A1'
node tools/cloud_replay_report.mjs timing .godot/cloud-ab/A1
node tools/cloud_replay_report.mjs rails .godot/cloud-ab/A1
```

默认同时采集画面和计时，可在输出目录后指定 `timing` 或 `images`。输出目录保存原始线性 RGBA32F 图和逐帧 CSV。联合对照以 A1、B1、B2、A2 顺序串行运行，预热、模拟步和截图条件一致。相同脚本可用 `lighting <A> <B>` 汇总五种天气的线性 RGB 差异。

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
