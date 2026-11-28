# 外海浪峰后的碎泡与短浪坡度

2026-11-28 在 `a020120` 的正式航行海面上做对照。实现、图像和计时夹具在 `codex/offshore-foam` 集成。现行行为见[海面与海岸](../guides/coast.md#航行外海的短浪与残泡)。

## 浪峰过后

在海图坐标 **(4.375, 764.375) m**，暴雨浪峰经过后的两个采样时刻，泡源都已归零，残泡浓度从 **0.55 降到 0.35**。下图直接读取 192² GPU 历史，每列间隔 0.4 波秒。局部取样框固定在海图上，标记中心始终为同一格，数值由 8 位诊断图读出。[同一海图格的泡源与残泡](../media/offshore-foam-trail.webp)

回放以 60 Hz 固定步在航行探针 (12, 820) 预热。种子 40352，天气先适应 120 环境秒，从波时 31.375 秒起画 180 帧。每个相位的三种镜头均冻结相机、FFT 和历史，再切换外海残泡及底纹。两次 0.4 秒间隔里，统计上一帧泡源高于 0.20、下一帧低于 0.005 且残泡仍高于 0.025 的格点事件。微风有 **3,932** 次，暴雨有 **4,945** 次。[外海回放](../../tests/OffshoreFoamReplay.cs)

## 底纹与岸区

采用 `sea_foam.png` 作为默认外海薄膜纹理。相同浓度下，现有泡壁连成较均匀的网格，上游图案把浪背的边缘分成大小不一的碎孔。两者以实际导入数据校准平均密度，画面的白核保持在同一道浪脊上。图中两行分别取微风、暴雨的同机位局部，均为波时 35.175 秒。[三种材质输入的原像素对照](../media/offshore-foam-density-ab.webp)

| 参考纹理 / 原纹理的薄膜覆盖积分 | 36 米内 | 36–88 米 | 88 米及以外 |
| --- | ---: | ---: | ---: |
| 微风，三机位 × 三相位 | 99.25% | 99.46% | 99.99% |
| 暴雨，三机位 × 三相位 | 99.23% | 99.48% | 99.97% |

原纹样每 7.2 米重复，参考纹样每 3.2 米重复。开启 mip 和各向异性过滤，像素足迹从 0.08 到 0.40 米逐步回归平均泡壁覆盖 0.469。原图最高分辨率下，跨左右、上下边缘的 R 通道平均跳变分别为 0.045、0.050，内部相邻像素约 0.019。到 32² mip 时，跨边平均为 0.104、0.084，内部为 0.107、0.109。

在同一组原先有膜的近景像素上，将航行测深分别置为 **2 / 7 / 15 米**。微风的平均薄膜覆盖为 **0 / 0.00493 / 0.01496**，暴雨为 **0 / 0.01211 / 0.02107**。详细与简化着色都按同一浓度和水深淡出，已有岸膜与外海膜取较大覆盖。[浅深水对照](../../tests/OffshoreFoamReplay.Shelf.cs)

## 短浪与白沫位置

短带保留位移层，以 `i·kx`、`i·kz` 对同一频谱的高度和水平位移求导。偶数网格在各自求导方向上将直流、Nyquist 分量置零。计算借用快照现有缓冲和导数图层。波长 5 米的轴向单波格距为 1.25 米，格点坡度峰值由 **0.800000** 恢复到解析值 **1.256637**。换风、跨周期和端点混合与直接 DFT 相符。三组输入的两版短带位移字节摘要均为 `9E8FA19A49FC68B91538306DD021CF14E9F9E3C381A15E7DAF0CAA336A643E8A`。[数值验收](../../tests/FftSeaTransformTest.ShortWind.cs)

在冻结图集上，只将短带的两轴导数换回周期中心差分，读取相同顶点和卷浪场的屏幕泡源。下表统计波时 34.375 秒、共同可见水面上越过约 0.16 出生强度门槛的像素。[冻结图集与泡源对照](../../tests/OffshoreFoamReplay.Derivatives.cs)

| 海况 | 中心差分 | 频域导数 | 仍在原位置 | 新越过门槛 | 移出门槛 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 微风 | 17,068 | 17,720 | 16,658 | 1,062 | 410 |
| 暴雨 | 15,631 | 16,455 | 15,371 | 1,084 | 260 |

在 i9-13900H 的优化构建中，每轮预热及计时各 120 个短带快照。A/B/B/A 的单快照 CPU 中位数为 **0.367 / 0.455 / 0.470 / 0.356 ms**，频域导数平均多用约 **0.101 ms**，四轮计时区间的托管分配均为 0。

## 运行边界

滚动窗口每次从上一张图回溯轨道位移与海流，两个 RGBA16F 历史目标的基本图像载荷合计 **576 KiB**。上游图实际导入为 BC4，含 mip 约 **683 KiB**。出生补给率为 **2.2/s × 出生强度**，消退率 **0.88/s**。每个时间步按指数积分。1× 和 4× 下停止补给 2 环境秒，从同一浓度 0.70166 分别降到 0.11975 和 0.11981。[输运](../../world/weather/offshore_foam_transport.gdshader) · [衰减回归](../../tests/OffshoreFoamReplay.Decay.cs)

镜头转向并滚过 (10, −6) 格后，同海图格的浓度平均差为 0.01434，同屏幕位置为 0.09928。以 3 m/s 连续航行 9 米并转向 100°，窗口跨格 10 次，相邻两个窗口的平均浓度比最低为 0.972。冻结波钟后沿两轴各迁移物理原点 1,024 米，历史逐格一致。完全越界及折返的新窗口，无出生格最大浓度均为 0.00002。读档跳时、异常静海、返回主岛岸效和再次离岸均已通过。[生命周期回归](../../tests/OffshoreFoamReplay.Lifecycle.cs)

Forward+ 水线回归的外海最大 CPU/GPU 高差为 **9.007 mm**，原基线也是 9.007 mm，门槛 10 mm。改后 90° 转风误差 4.153 mm，跨 FFT 接缝的破浪跳变 0.02356，低于 0.05。船底、甲板、倾斜船首、接触泡线、艇尾迹和岸膜回归通过。桩脚两个水位的有效接触像素为 215 和 203，脱离水线的误亮像素均为 0。[共享水线](../../tests/OceanWaterline.cs) · [船壳裁水](../../tests/VoyageHullWaterlineTest.cs) · [桩脚接触](../../tests/OceanContactFoam.cs)

正式游戏 `game/main.tscn` 的驾驶位另外采了三对画面。原版与改版的相机位姿、4 m/s 微风、潮位、岛时和波时逐项一致，均开启油画与 2× MSAA。原版和改版采用同一艘船，波时依次为 34.0、34.5、35.0 秒。暴雨 `voyage-replay probe squall` 跑过主岛、外海和 Kittiwake，最后一段观察到海图原点迁移。岛上 `OceanFoamAB` 以原版材质和当前材质共享 FFT 与岸膜，在沙湾、桩脚、浮标、远眺共抓取 48 对画面，各机位全帧的平均 RGB 差均小于 0.07 个 8 位色阶。[正式驾驶位动态 A/B](../media/offshore-foam-helm.webp)

## GPU 实测

RTX 4060 Laptop、驱动 591.86、Godot 4.7.2 .NET Debug、Forward+ D3D12、原生 1920×1080、2× MSAA，关闭垂直同步。隔离夹具运行正式航行海面，探针位于海图 (12, 820)，镜头高 5 米，俯角 19°，暴雨风速 18 m/s。各轮以相同的海况、预热和模拟步序驱动，使用真实墙钟与渲染设备时间戳。各进程预热 180 帧，查询再预热 24 帧，每轮采集 180 帧。[逐帧时间戳与墙钟数据](../media/offshore-foam-gpu.csv)

| 重测顺序 | 根视口 GPU P50 / P95，ms | 墙钟 P50 / P95，ms | 历史更新 GPU P50 / P95，ms |
| --- | ---: | ---: | ---: |
| A1 原版 | 2.598 / 2.854 | 2.879 / 3.129 | — |
| B1 改版 | 2.630 / 3.039 | 2.906 / 3.274 | 0.0520 / 0.0576 |
| B2 改版 | 2.634 / 2.952 | 2.901 / 3.253 | 0.0517 / 0.0573 |
| A2 原版 | 2.546 / 2.852 | 2.824 / 3.160 | — |

两轮改版合计 360 帧、72 次历史更新，更新 P50 **0.0520 ms**，P95 **0.0573 ms**，按全部采样帧摊算 **0.0103 ms/帧**。根视口和更新按同一 GPU 帧相加，P50 从 **2.578** 到 **2.639 ms**。引擎报告的整场景显存增加约 **5.57 MiB**，其中包括视口附件和渲染器分配。

为单测薄膜着色，冻结这一帧的相机、FFT 和历史，在同一材质交错关／开／开／关，每段丢弃 20 帧后测 64 帧，重复三轮。各 384 帧的根视口 P50 从 **2.512** 到 **2.557 ms**，差 **+0.045 ms**。三轮配对均值差依次为 **+0.093、+0.112、−0.032 ms**。首轮整套实验遇到较大的同机负载波动，原版根视口 P50 从 2.624 变为 6.330 ms。表中采用随后连续复测的完整四轮，复测期间也记录到共享 GPU 活动。当前数据适用于该探针和画质。[冻结材质计时](../../tests/OffshoreFoamReplay.MaterialTiming.cs)

## 复现

复现本页原始两带数值时，从交付提交 `1a1db43` 的 worktree 按仓库说明导入资源、编译 C#，再运行以下命令。图像模式输出海况、相机、波时、画面、遮罩、出生位置与水深对照，生命周期模式另存衰减数据。[构建与验证](../validation.md) · [后续四带实测](four-band-reference-sea.md)

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --resolution 960x540 --fixed-fps 60 --script res://tests/OffshoreFoamReplay.cs '--' capture breeze res://.godot/foam-breeze
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --resolution 960x540 --fixed-fps 60 --script res://tests/OffshoreFoamReplay.cs '--' capture squall res://.godot/foam-squall
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --resolution 640x360 --fixed-fps 60 --script res://tests/OffshoreFoamReplay.cs '--' lifecycle squall res://.godot/foam-lifecycle
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --resolution 1920x1080 --disable-vsync --script res://tests/OffshoreFoamReplay.cs '--' timing squall res://.godot/foam-timing
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --resolution 1920x1080 --disable-vsync --script res://tests/OffshoreFoamReplay.cs '--' material-timing squall res://.godot/foam-material
```

真基线用 `a020120` 的独立 worktree，只带入本次的 `tests/OffshoreFoamReplay*`、`tests/ViewportGpuTimestamps.cs*` 与 `tests/ShortWindDerivativeReference.cs*`，编译后把 `timing` 换成 `timing-baseline`。CSV 每行标记移动海面的 GPU 样本、墙钟样本或冻结材质样本，毫秒为单位。正式微风驾驶位使用现有 `offshore-swell-replay` 的 `--camera=helm --sea=breeze --mode=capture --domain=512 --resolution=960x540 --adaptation-seconds=30`。[驾驶位回放入口](../../tests/OffshoreSwellReplay.cs)

## 素材及算法来源

原图为 Emil Jerkovic 的 `textures/sea_foam.png`，固定版本 `41816f5bd76030cafff51826fb8b44bb042d01e1`，Git blob `b87e43f5dbf8230c86c6d90d32de180fe756988c`。仓库与 Windows Voyage 导出带来源、版权及 MIT 全文。移动历史按 watcher 的海图和输运接口实现。短浪导数依据频域求导和水平形变原理在 watcher 独立实现。[原图](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/textures/sea_foam.png) · [随附许可](../../world/weather/sea_foam.LICENSE.txt) · [频域原理参考版本](https://github.com/ChenHanMK1/FFT-Ocean-Code/tree/a313edfac92370ed82d1459ee66766d8b0719885)
