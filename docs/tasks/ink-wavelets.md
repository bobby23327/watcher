# 更密的风成小浪与水墨笔触

本轮从 `8881fbb` 的正式四带海面出发，增密短风浪与细浪，在能分辨这些波脊的近景加入水墨勾线和淡染。两种处理可以分别对照。[正式海谱](../../world/weather/processes/swell/four_band_sea.tres) · [海面专题](../guides/coast.md#航行外海的短浪与残泡)

## 波形与实际峰数

| 正式参数 | 短风浪 | 细浪 |
| --- | ---: | ---: |
| 周期域宽 | 20.5 m | 6.75 m |
| 参考波长 | 3.05 m | 1.18 m |
| 有效风区 | 2,000 m | 340 m |
| 波带贡献 | 1.12 | 1.17 |
| 成组强度 | 0.44 | 0.52 |
| 交叉成分占比与来向 | 0.24，+39° | 0.29，−32° |

在约 24 m 见方的水面上固定四个波时，沿两个方向的剖面数峰。先以 0.125 m 间距读取连续 FFT 表面，再按 0.35 m 格距过滤和取顶点，检查航行网格实际能呈现多少起伏。微风使用 8 mm 突起门槛，暴雨使用 12 mm。两条较长波带的位移和速度在同点读回时逐值一致。[计峰方法与回归](../../tests/SmallWaveShapeTest.cs)

| 实测 | 微风 4 m/s，原来 → 本次 | 暴雨 18 m/s，原来 → 本次 |
| --- | ---: | ---: |
| 完整表面每米浪峰 | 0.3285 → 0.5705 | 0.2868 → 0.4113 |
| 0.35 m 网格每米浪峰 | 0.2532 → 0.3307（+31%） | 0.2306 → 0.2676（+16%） |
| 两短带合计高度 RMS | 5.19 → 5.60 cm | 8.19 → 8.87 cm |
| 两短带合计二维坡度 RMS | 0.134 → 0.205 | 0.182 → 0.255 |

将短带高度统一归一化后再计峰，微风与暴雨仍分别增加 48% 和 23%。2 m 小片之间保留强弱，短带局部高度 RMS 的第 90 与第 10 百分位之比为 2.68 和 2.45。整个水面的高度 RMS 变化小于 0.5%。这些数值使用四个固定波时的物理采样，下面的屏幕对照使用单独的一组波时。

## 两张透明切图怎样贴合波面

内置 ImageGen 生成了两张 1254×1254 的透明原图。每张为 2×2 四格，勾线图有细锋、飞白和断开的平行脊，淡染图有更宽的水痕。两张原图均可单独裁用。[细笔勾线 PNG](../../world/weather/ink_wavelets/brush_lines.png) · [淡墨水痕 PNG](../../world/weather/ink_wavelets/dilute_wash.png)

Godot 烘焙器以原图 alpha 乘以颜料暗度，先取得实际着墨量，再为每格裁去上下空白并缩放。四格共用 1024×512 的线性纹理，R 为勾线，G 为淡染。两通道和 mip 在正式海面共用一次各向异性采样，D3D12 导入纹理文件为 699,140 B。[烘焙器](../../world/weather/authoring/BakeWaveletInk.cs) · [双通道数据图](../../world/weather/ink_wavelets/pigment_masks.png)

实机读回的格式为 BC5（Godot `RgtcRg`），包含 10 级 mip。最高分辨率有 22,806 个纹素只有勾线达到三个 8 位码值，54,226 个只有淡染达到该值。按原图重新烘焙，产物 SHA-256 仍为 `81bda2eeca63f22fa58b87cb8e6259a02720325defa3427467104bcdb1010ccf`。[两张切图的四格预览](../media/ink-wavelet-atlas.webp)

两条短带在既有 FFT 求值中给出自己的坡度和高度。笔锋随真实浪坡偏移，图案在海图水质点上错行布置，按来风方向转向。高处的细笔略提清水的自然反光，淡染略加深水色，深浅沿原图墨量连续变化。厚白沫、薄水边和镜头下方的水面会抑制笔触。14–34 m 视距与 0.035–0.14 m 像素足迹逐渐收起细节。强度在正式海面材质的 `wavelet_ink_strength` 调整，默认 0.82，0 可直接拍摄纯波形。[海面材质](../../world/weather/swell_spectrum.tres) · [笔触采样](../../world/weather/wavelet_ink.gdshaderinc)

## 同帧实录

三栏依次为原四带海面、本次加密波形、本次加密波形与水墨。海图点 (12, 820) m、种子 40352、潮位 0 m。近景、过渡和远景相机高度为 5、19、26 m。固定 60 Hz 下在 34.375、34.775、35.175 波秒采样。每个新画面都冻结姿态、图集和波时再切换墨迹。局部放大图和未筛选的中央取样框分别保留，图上标明取样口径。[三种海面同帧对照](../media/ink-wavelets.webp) · [笔触局部原像素](../media/ink-wavelet-detail.webp) · [连续 2.4 秒实录](../media/ink-wavelet-motion.webp)

| 波时 34.775 秒的水面 | 微风 | 暴雨 |
| --- | ---: | ---: |
| 开关墨迹后变化至少 2 个 RGB 码值的像素，近 / 中 / 远 | 9,722 / 765 / 0 | 9,996 / 536 / 0 |
| 中央固定 352×142 像素框内的变化比例 | 1.58% | 2.41% |
| 中央框亮度相邻梯度 RMS，原来 → 加密 → 加密加墨 | 1.152 → 1.520 → 1.572 | 2.272 → 2.632 → 2.697 |

微风和暴雨下，额外的脊线主要来自真实波形，水墨给其中一部分近处波脊补上勾线与明暗。普通零风、异常静海的三个波时、三档机位，开关墨迹的全部 RGB 字节一致。连续回放的 37 帧也核对了波时、风速、潮位和相机。正式驾驶位另选前后姿态逐字段相同的实录帧，可以看见玻璃、雨和游戏油画后处理下的水面。[正式驾驶位](../media/ink-wavelet-helm.webp) · [逐帧测量](../media/ink-wavelet-measurements.json.gz)

在相同三个波时另读回 240 m 外海历史的整张浓度图。三次平均残泡浓度在微风由 0.12475 变为 0.12473，暴雨由 0.14197 变为 0.14207。对应的浪峰停止起沫后仍留有泡膜的格次分别为 3,637 和 4,966。墨色进入水面光学，残泡输运继续读取真实破浪源。[残泡夹具](../../tests/OffshoreFoamReplay.cs)

## 水线与 GPU

在 224² 正交实景中，开关墨迹时 2,612 个像素变化至少两个色阶。沿 (1,024, −512) m 迁移局部原点后，所有 50,176 个水高采样一致，整幅笔触有符号 RGB 的绝对改变量合计 2 个码值，原笔触信号合计 42,325。49 个船舷采样点对 GPU 实际三角水面的最大高度差为 **1.427 mm**。停止风、将相机升至 52 m、关掉两条短波带时，开关水墨的最大色差均为 0。另经完整远海水线、甲板船壳裁切、转风、浅滩和岸击、随动残泡回归。[墨迹与水线](../../tests/WaveletInkWaterlineTest.cs) · [外海水线](../../tests/OceanWaterline.cs) · [原点与残泡](../../tests/OffshoreFoamReplay.Lifecycle.cs)

原生 1920×1080，2× MSAA，Windows D3D12 Forward+，RTX 4060 Laptop、i9-13900H。暴雨水面依次运行原版、加密关墨、加密开墨、加密开墨、加密关墨、原版。每轮预热 180+24 帧，再采 180 帧真实 GPU 时间戳。下表取每种配置两次分位数的中位数。[逐帧 GPU、主机占用与整场景日志](../media/ink-wavelet-measurements.json.gz)

| 水面 | 主视口 GPU P50 | 主视口 GPU P95 |
| --- | ---: | ---: |
| 原四带 | 4.100 ms | 4.626 ms |
| 加密，关闭水墨 | 4.200 ms | 4.700 ms |
| 加密，开启水墨 | 4.337 ms | 4.746 ms |

在同一套加密浪形上开启水墨，GPU P50 增加 **0.137 ms**，P95 增加 **0.046 ms**。相较原版，场景报告显存增加 **0.688 MiB**。完整游戏另以真实时钟跑每机位 240 帧，主站港外、深海外航、Kittiwake 岸外的 GPU P95 分别为 **17.36、12.65、13.23 ms**。这次主站仍超过 60 FPS 的 16.67 ms 单帧预算。

## 复现

从目标工作树按[验证入口](../validation.md)导入并构建，再执行以下命令。捕获与计时共用场景，截图固定 60 Hz，计时使用实际墙钟。

```powershell
& .\tools\godot.ps1 --headless --script res://world/weather/authoring/BakeWaveletInk.cs
& .\tools\godot.ps1 --headless --script res://tests/SmallWaveShapeTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --disable-vsync --resolution 320x240 --fixed-fps 60 --script res://tests/WaveletInkWaterlineTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --disable-vsync --resolution 960x540 --fixed-fps 60 --script res://tests/ReferenceSeaReplay.cs '--' capture breeze 4 res://.godot/ink-final/breeze --ink-pair
& .\tools\godot.ps1 --rendering-driver d3d12 --disable-vsync --resolution 1920x1080 --script res://tests/ReferenceSeaReplay.cs '--' timing squall 4 res://.godot/ink-final/timing-on1 --ink-on
```

其余天气为 `squall`、`no-wind`、`dead-calm`。连续实录使用 `motion breeze` 和 640×360，关闭水墨计时用 `--ink-off`。向比较工具传入原四带和改版的输出目录、报告目录、`--motion --timing`、两张原图的 `--atlas` 和运行时图的 `--masks`。[比对工具](../../tools/compare_ink_wavelets.py)

## 切图原始提示词

<details>
<summary>细笔勾线</summary>

> Game VFX asset, one square RGBA sprite sheet of four exquisite Chinese ink-brush water ripple accents (水墨勾水纹、飞白) in a precise 2 × 2 grid on true transparent alpha. Each quadrant contains a DIFFERENT open cluster of 4 to 9 extremely slender, mostly horizontal, slightly wavy brush filaments, the kind a painter uses when looking straight down at the top of lightly wind-rippled water. A fine dark stroke thins into tiny dry-brush splits, sometimes forks, skips, then resurfaces as a fainter gray capillary echo. All of the space between all strokes is completely clear. Lines are expressively tapered and slightly irregular, silky, with minute bristle variation and restrained ink bleed on individual lines only. One long low S-curve with fine broken echoes; one pair of crossing short wavetrains; one staggered row of small fleeting ripples; one interrupted arcing crest with a few parallel flicks. Each cluster occupies about 80% of its cell width and 32–40% of its cell height. Vary line weight, make each cluster asymmetrical with open transparent channels. Crisp readable hand-painted gestural marks. Think an engraved map of the shimmering surface expressed with a brush: entire illustration consists of flat thin marks, no filled-in forms, no broad wash across a group, no rocks, mountains, hills, islands, stylized breaking waves, clouds, landscapes, or side elevations. High resolution square, complete generous transparent gutters around cells, no outlines around clusters, no paper grain, text or guides. Black and dilute cool-gray ink in partial alpha.

</details>

<details>
<summary>淡墨水痕</summary>

> 制作一张可直接用于游戏海面着色的水墨小浪透明切片图集。正方形，严格 2×2 等宽等高的四格，每格只有一簇独立的水平浪纹，四周留约十二个百分点的完全透明边距，格子本身不可见。视角垂直俯看风掠水面，波脊总体从左到右缓弧延伸。左上为单道收细的长折纹和偏侧断续的伴纹，右上为窄双脊在一端错开合拢，左下为短碎脊和三两笔细尾，右下为错落的弧形交叉小浪群。每簇横向展开，几道笔痕疏密不等，留出能透见海水的净空。采用有控制的中国水墨勾水笔法，细劲的中锋和飞白、湿锋洇开的灰墨、起落收锋、局部淡墨过渡，有真实手工笔毫纤维，大小层次清楚，掠光般轻盈，适合游戏内一两米长的细风浪。黑灰单色墨迹本身带柔和半透明，背景和笔画间隙是真正的透明 alpha。无纸张底色、无实心大浪形、无卷浪侧视、无泡沫圆圈、无水滴、无落影、无字无格线无印章。只交付这张可裁切的 RGBA 纹理。

</details>
