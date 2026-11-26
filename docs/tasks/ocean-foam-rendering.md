# 海面泡沫着色与动态对照

模拟继续使用岛屿坐标中的 192 × 192 双缓冲、24 Hz 更新时间和逐帧历史插值。海面片元先判断瞬时破浪、历史薄膜和拍岸沉积，再决定是否采样泡孔纹理。模拟区域外跳过历史图，只有残膜或岸沫有效时才读取双相流动纹理。低于 `0.001` 的历史薄膜贡献省略，原有含气水显色仍取自破浪强度与历史。

远处的瞬时白冠从逐孔纹理平滑过渡到像素平均覆盖率。海面使用原有 FFT 压缩、坡度、水深和浪脊判据。覆盖率以原泡孔纹理在 512 米见方、147,456 个坐标上的平均值拟合。在 17 个破浪强度测点上的最大拟合残差为 `0.00111`。随视距 65～125 米或单像素足迹 0.35～1.2 米做过渡。历史薄膜和岸沫仍随实际浓度显示。

薄沫覆盖度低于 0.22 时，12 米内最多补回被泡沫压低的 68% 水膜反射权重。补偿随覆盖度增至 0.65 或视距增至 28 米而减为零。粗糙度和反射复用现有水面光照，泡沫色、透射遮挡和散射仍使用原表面覆盖度。

## 外海浪冠

浮标旁和远处的中等浪峰也能卷出断续的白沫。默认海岸尺度下，平均水深从 3 米增加到 12 米时，海面逐渐降低起沫所需的浪高和水平挤压量。浪峰的朝向仍决定哪一侧会破碎。海面白冠、随水漂移的残沫和迎风飞沫共用这个破浪判据。

实景对照逐对固定机位、波浪时钟与泡沫历史，切换海面材质中的外海起沫门槛。上排是微风时的浮标，下排是暴雨中的岛上远眺。[调整前后实景](../media/offshore-whitecaps.webp)

`tests/OceanFoamAB.gd` 的远眺机位在每种天气各采 4 对新生白冠遮罩，帧间隔为 0.3 秒。在两版共同可见的海面上，微风的平均白沫覆盖从 3.44% 增至 5.52%，暴雨从 2.58% 增至 4.19%。两种海况分别预热 150 帧和 480 帧，采到的浪群相位不同。

D3D12 飞沫回归通过，静海的飞沫像素为零。水线回归中，隔离目录内交替使用调整前后门槛各跑三轮，90° 风向转弯后的 CPU/GPU 水位误差均为 1.46 厘米，超过 1 厘米容差。两版的破浪强度跨网格接缝跳变量均低于 0.05 的容差。

## 同机位动态对照

[9.6 秒动态 A/B](../media/ocean-foam-ab.webp)依次为沙湾、码头桩脚、暴雨浮标及灯塔远眺。左为改动前，右为改动后。192 对画面使用相同的相机变换、波浪时钟和历史图。每个机位同时包含水面变化及相机横移。

另以每机位 8 对遮罩隔离来源。沙湾和桩脚只留岸沫通道，浮标和远眺只留当帧破浪。比较两版共同可见的正面水面，将遮罩解码回线性覆盖度再积分。改版覆盖度不高于 0.003 且原版达到 0.03 的样点计入下表最后一列。

| 机位和来源 | 改版 / 基线覆盖积分 | 接近消失的边缘样点 / 原版可见样点 |
| --- | ---: | ---: |
| 沙湾岸沫 | 98.75% | 12 / 1,395 |
| 码头桩脚岸沫 | 100.01% | 0 / 469 |
| 浮标瞬时白冠 | 100.01% | 8 / 532,294 |
| 远眺瞬时白冠 | 100.00% | 1 / 42,480 |

四个机位都保留了对应的白冠或岸沫。沙湾的差异集中在前两次取样的侵蚀边缘。远眺遮罩的水平相邻像素覆盖度差值总量下降约 7.6%。

## 主视口 GPU 耗时

RTX 4060、Godot 4.7.2 Forward+、D3D12，暴雨。每个版本、分辨率和机位合并两轮共 288 个实测帧。全路线按四个机位等量合并。计时单位为毫秒。

| 分辨率 | 机位 | 基线 P50 | 基线 P95 | 改版 P50 | 改版 P95 |
| --- | --- | ---: | ---: | ---: | ---: |
| 1080p | 沙湾 | 23.86 | 25.80 | 21.36 | 24.96 |
| 1080p | 码头桩脚 | 24.73 | 26.72 | 23.98 | 26.96 |
| 1080p | 暴雨浮标 | 14.26 | 16.71 | 13.69 | 16.95 |
| 1080p | 灯塔远眺 | 13.79 | 15.01 | 13.51 | 15.79 |
| 1080p | 全路线 | 17.34 | 25.76 | 15.28 | 25.30 |
| 4K | 沙湾 | 71.88 | 76.66 | 73.23 | 78.91 |
| 4K | 码头桩脚 | 74.38 | 88.36 | 73.77 | 79.29 |
| 4K | 暴雨浮标 | 47.24 | 57.28 | 49.93 | 58.08 |
| 4K | 灯塔远眺 | 40.01 | 45.39 | 41.94 | 44.47 |
| 4K | 全路线 | 58.12 | 78.74 | 58.10 | 78.24 |

测试期间有其他进程共享显卡。4K 码头桩脚的基线 P95 在两轮间为 79.04～90.23 ms，改版为 79.00～80.66 ms。4K 浮标的改版 P50 两轮都高于基线，分别为 49.87～50.00 ms 和 47.06～47.24 ms。本组实测记录该负载下的整场景表现，无法从主视口时间单独归因到泡沫着色。

## 复现

`tests/OceanFoamAB.gd` 以独立主视口加载正式岛屿场景，采用原生渲染分辨率和 2× MSAA。画面对照、遮罩与 A 计时需要冻结的 A 着色器，默认路径为 `.godot/foam_ab/baseline.gdshader`，可用 `--baseline=路径` 指定。B 的计时、回放与泡源检查可直接加载当前海面着色器。要还原记录中的 A，在仓库根目录从 `9286264` 提取并内联当时的泡沫采样代码。

```powershell
$lf = [string][char]10
$shader = (git show '9286264:world/weather/ocean.gdshader') -join $lf
if ($LASTEXITCODE -ne 0) { throw '无法读取旧海面着色器。' }
$sampling = (git show '9286264:world/weather/foam_transport_sampling.gdshaderinc') -join $lf
if ($LASTEXITCODE -ne 0) { throw '无法读取旧泡沫采样。' }
$baseline = ($shader + $lf).Replace('#include "res://world/weather/foam_transport_sampling.gdshaderinc"', $sampling + $lf)
$folder = Join-Path $PWD '.godot/foam_ab'
[IO.Directory]::CreateDirectory($folder) | Out-Null
$baselineFile = Join-Path $folder 'baseline.gdshader'
[IO.File]::WriteAllText($baselineFile, $baseline, [Text.UTF8Encoding]::new($false))
(Get-FileHash -Algorithm SHA256 -LiteralPath $baselineFile).Hash
```

还原文件的 SHA-256 应为 `5A666AEA124735110F416E405AC9252B481209102972ACFECCF435E7494326CA`。按[构建与验证](../validation.md)完成导入及构建后，在 Forward+ 下运行对应模式。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --fixed-fps 60 --script res://tests/OceanFoamAB.gd -- --mode=capture --output=res://.godot/foam_ab/capture
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --fixed-fps 60 --script res://tests/OceanFoamAB.gd -- --mode=mask --output=res://.godot/foam_ab/mask
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --fixed-fps 60 --script res://tests/OceanFoamAB.gd -- --mode=timing --variant=a --size=1920x1080 --output=res://.godot/foam_ab/round-1
```

计时模式每种分辨率按 A、B、B、A 启动独立进程。每次预热 480 帧，每个机位等待 16 帧再采 144 帧。画面采集和 GPU 计时分开运行。每次计时保留各机位主视口的 GPU 原始样本。
