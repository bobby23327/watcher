# 2026-11-25 云与渲染回归

本页保存原机制说明中的历史验证和硬件数据。渲染样本来自当时以 `4641376` 为起点的工作区。当前验证入口见[渲染链路](../rendering.md)和[天气与云](../weather-and-volumetric-clouds.md)。

## 渲染像素回归

在 Windows 上使用仓库的 Godot 启动脚本。无界面导入及 .NET 构建退出 0，图形专项使用 RTX 4060、D3D12 Forward+ 和固定 60 Hz。

| 专项 | 本次结果 |
| --- | --- |
| 油画 | `OilPaint` 退出 0，控制器和像素检查零失败，覆盖原画分屏、2 m 近景保护、17 m 柱体剪影、45 m 背景及配置保存读取。[测试](../../tests/OilPaint.cs) |
| 灯塔体积光 | `BeaconVolume` 退出 0。原生雾的 60 个采样点中，无遮挡显示亮度均值 0.1050，遮挡后 0.0026，断电为 0。附加整束光验证琥珀、插入遮挡和紫色滤光。[测试](../../tests/BeaconVolume.cs) |
| 水线湿膜 | `WetLensRender` 退出 0。在首次分层、跨水线和直接入水取样中均无新增白像素，另覆盖弯月、排水、重入和镜头跳转。[测试](../../tests/WetLensRender.cs) |
| 半分辨率拍岸飞沫 | `ShoreSpraySharedViewTest` 退出 0，两个独立飞沫源共享稳定的捕获视口，各自水柱均合成一次。[测试](../../tests/ShoreSpraySharedViewTest.cs) |
| HDR 缓冲与辉光 | `BeaconHdr` 退出 0，浮点缓冲保留高于 1.0 的灯芯和闪电亮度，辉光随距离衰减。水下环境的 AgX／ACES 切换也通过。测试窗口报告实际显示为 SDR。[测试](../../tests/BeaconHdr.cs) |

对应命令可从仓库根目录运行。HDR 实屏峰值和完整天气路线的最新整机性能沿用各自专项范围，本次验证针对渲染机制和像素行为。

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/OilPaint.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/BeaconVolume.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/WetLensRender.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/ShoreSpraySharedViewTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/BeaconHdr.cs
```

## 天气与云回归

2026-11-25 在当前工作区通过 Godot .NET 构建、三个无界面天气回归，以及 D3D12 Forward+ 下的 `CloudVolume`、`MammatusCoverageTest`、`SeaCloudShadowTest` 和 `SeaSkyReflectionTest`。集成测试的岛上峰值降雨为登陆 72.0 mm/h、擦过 0.0 mm/h。云影与双层高采样参考图的平均透射率绝对误差为 0.0121。两个太阳高度下的海面方向图，同向天空采样的平均线性 RGB 绝对误差为 0.0373、0.0190。 [登陆与擦过用例](../../tests/WeatherProcessIntegration.cs) · [云影对照](../../tests/SeaCloudShadowTest.cs) · [倒影方向对照](../../tests/SeaSkyReflectionTest.cs)

实景素材和既有 GPU 测量按各自机位、显卡和分辨率解读。 [晴云与暴雨对照](../media/volumetric-clouds.webp) · [云带翻卷实录](../media/cloud-bank-motion.webp) · [超级单体逼近](../media/supercell-approach.webp) · [云影日照对照](../media/solar-cloud-passage.jpg) · [云影历史回归](../tasks/sea-cloud-shadows.md) · [海面倒影历史回归](../tasks/sea-sky-reflection.md)

## 云历史纹理与 GPU 计时

| 历史纹理有效载荷 | 1920 × 1080 主视口 | 3840 × 2160 主视口 |
| --- | ---: | ---: |
| 主视口 | 15.82 → 13.84 MiB | 63.28 → 55.37 MiB |
| 主视口加半宽半高海面倒影 | 19.78 → 16.81 MiB | 79.10 → 67.24 MiB |

数值包含两组时域历史纹理。GPU 分配对齐、主场景颜色和深度缓冲、MSAA 与共享天气纹理有各自的开销。

在 RTX 4060 Laptop、D3D12、1080p 与 2× MSAA 下，同一进程交替测量固定视口，各配置采样 72 帧。计时包括云追踪、全屏合成与合成后的 MSAA 颜色解析。全量重追通过每帧交替改变云时钟来触发。

| 场景 | GPU P50 | GPU P95 |
| --- | ---: | ---: |
| 超级单体，连续全量重追 | 4.42 → 3.89 ms | 6.53 → 5.51 ms |
| 超级单体，历史可复用 | 1.96 → 1.98 ms | 3.52 → 3.50 ms |
| 晴云，历史可复用 | 0.92 → 0.93 ms | 1.25 → 1.74 ms |
