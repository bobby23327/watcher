# 航行四带海面与近远碎泡

本页记录 `8881fbb` 的四带交付。后续正式小浪谱、勾线与淡染切图见[更密的风成小浪与水墨笔触](ink-wavelets.md)。

正式海面在 watcher 原来的长涌和风浪上增加两层有实际高度的短波。海面网格、船、浮标、游泳、船壳水线和破浪源读取同一时刻的位移与形变。两份参考的原始场景、八组方向谱、波组参数及对应源码均列于[固定版本逐项对照](reference-sea-matrix.md)。调参入口为 [Ocean 场景](../../world/weather/ocean.tscn) 与[四带配置](../../world/weather/processes/swell/four_band_sea.tres)。

## 海面差异怎样进入游戏

| 参考行为 | 在 watcher 中的接入方式 | 复核入口 |
| --- | --- | --- |
| 四层复频谱、横向轨道、成对时间端点 | 四个 64² IFFT 独立产生高度及 XZ 位移。四个完成后一次发布，保证所有调用方同相。两个长涌源、风向历史、浅岸和特殊海况继续参与最终水面。 | [FFT 所有者](../../world/weather/FftSea.cs) · [四带物理回归](../../tests/FftFourCascadeTest.cs) |
| 主次方向谱、有限水深、谱峰及短波尾 | 两个新带采用风速与有效风区控制的 JONSWAP，以有限深色散和 TMA 浅水因子求功率。用群速将角频率谱换算到二维波数格。每带有主风与交叉风谱，可独立设置占比、角度、风区、交叉风速和短波截止。 | [短带造谱](../../world/weather/FftSeaSpectrum.Detail.cs) · [方向谱回归](../../tests/WindDetailSpectrumTest.cs) |
| 方向波列、成组振幅、波脊翘曲、漂移细纹 | 在频谱中施加空间调幅及传播的相位扰动。三列不同方向平移的多倍频高度纹理叠入短带。周期边界、导数、水平轨道、实际受水位置一起变化。两个新带保留各自转风时的旧浪和失风后的衰减。 | [波组](../../world/weather/FftSeaSpectrum.Groups.cs) · [漂移细纹](../../world/weather/FftSeaSpectrum.AdvectedNoise.cs) · [风成浪记忆](../../world/weather/WindSeaHistory.cs) |
| 频域斜率、横向挤压、波峰识别 | 四层均用同一位移谱乘 `i·kx`、`i·kz`，各方向的 Nyquist、直流导数为零。每层水平 Jacobian 给出局部面积变化，合成坡度、挤压、岸深与已有卷浪场共同定位白核。 | [频域导数](../../world/weather/FftSeaSpectrum.cs) · [着色器采样](../../world/weather/fft_sampling.gdshaderinc) · [固定图集泡源对照](../../tests/OffshoreFoamReplay.Derivatives.cs) |
| 固定周期回放、可编辑波组 | 四带贡献、水平两轴行程可独立编辑，分层开关同时影响物理、材质及未解析坡度能量。默认连续传播，固定谱力下可启用循环。运行时按天气、风向和环境钟推进。 | [海面配置](../../world/weather/processes/SeaWaveProfile.cs) · [资源读回](../../tests/SeaWaveProfileTest.cs) |
| 两级随镜头海面、屏幕细分和视锥剔除 | 采用 watcher 的连续网格，视野、投影、离水高度和实际渲染像素决定格距。最密 0.22 m，目标 8 像素一格。CPU 反查与 GPU 共享拓扑。只对保守界外的顶点跳过完整波形计算。 | [网格](../../world/weather/OceanSurfaceGrid.cs) · [视锥边界](../../world/weather/ocean_grid_visibility.gdshaderinc) · [投影和剔除回归](../../tests/OceanSurfaceGridTest.cs) |
| 远距几何、法线变异和高光收敛 | 按格距过滤几何、按实际像素足迹补回可解析坡度。原先三列仅用于光照的细浪随真实短带贡献交接，防止重复计能。第一层初始谱独立 IFFT 得到含 mip 的 64² 变异图。在水面局部混合全四层和后两层的光学贡献，未解析方差进入粗糙度。 | [坡度变异](../../world/weather/FftSea.SlopeVariation.cs) · [可见法线与方差回归](../../tests/FftBandAtlasRenderTest.cs) |
| 漂浮标记、体素浸深、长程坐标 | 工作艇浮点以真实共享三角形求浸深并施力。浮标新增四根对称水柱，采在半径的 1/√2 处，同时求吃水中心和两轴倾斜。海图坐标使浮体、卷浪和泡沫在原点迁移后仍相合。 | [浮标](../../world/harbour/Buoy.cs) · [工作艇浮力](../../game/voyage/boat/BoatBuoyancy.cs) · [航行连续性](../../tests/VoyageSeaContinuity.cs) |
| 波源、两级泡膜、分带寿命、近远泡孔 | 48/240 m 双域跟随相机，按整格重投影，沿水流和轨道输运。近域另保留四带彼此独立的薄膜，新的细浪可以在尚未消散的长涌尾部起沫。底纹 `sea_foam.png` 用作密度，近处打开碎孔，远景回归平均覆盖。详细、渐混、简化路径共享同一浓度。 | [滚动历史](../../world/weather/OffshoreFoam.cs) · [逐带响应](../../world/weather/offshore_foam_band_response.gdshaderinc) · [表面泡孔](../../world/weather/offshore_foam_film.gdshaderinc) |
| 物体上下高度捕捉、深度接触、船缘白沫 | 有效对象才创建视口。浮标和齿轮箱各以闭合形体单独投影上下边界。只有水面进入该区间才补给物体接触膜。栈叠、斜置和移动物体保留自己的空隙。主场景的屏幕深度、岩壁水线、湿沙、艇壳剖面和推进尾迹继续各自发挥作用。 | [高度图集](../../world/weather/WaterContactAtlas.cs) · [接触输运](../../world/weather/offshore_contact_transport.gdshader) · [实物回归](../../tests/WaterContactCaptureTest.cs) |
| 清水镜面、视角水色、近处边缘光、薄峰透光 | 清水直射反光混合 58% Beckmann/Smith 和原有 GGX，泡沫及粗糙度调节局部反光。薄峰、泡缘和水体散射读取实际入射光和遮挡。近深水继续读有效折射深度、吸收、影、云灯和天空缓存，远处与天气地平线相接。 | [清水直射](../../world/weather/sea_facet_optics.gdshaderinc) · [折射](../../world/weather/ocean_refraction.gdshaderinc) · [实测光照](../../tests/SeaFacetOpticsTest.gd) |
| 示例波形、发布调度与素材 | 单正弦、正交正弦、随机倍频、黄金角轨道和指数波峰通过 watcher 的真实逆变换单独复现，可导出剖面。正式游戏由后台四带发布，避免船体异步回读单一频带。两库的演示控制器、帧率标牌、包内旧着色器及未执行字段在差异表标出。 | [五种独立波形](../../tests/ReferenceWaveFormsTest.cs) · [调度回放](../../tests/FftForecastReplay.cs) · [素材版权及 MIT 全文](../../world/weather/sea_foam.LICENSE.txt) |

## 参数

| 海谱 | 周期域宽 | 默认峰长 | 主要控制 |
| --- | ---: | ---: | --- |
| 长涌 | 512 m，可选 384 m | 随两个天气涌源 | 远涌方向、能量和天气过渡 |
| 局地风浪 | 80 m | 10 m | 局地风及历史方向分布 |
| 短风浪 | 24 m | 4.0 m | RMS 为风浪带的 0.24，风区 4,200 m，有效水深 3 m，交叉份额 0.18、方向 +36° |
| 细风浪 | 8 m | 1.4 m | RMS 为风浪带的 0.08，风区 880 m，有效水深 1.1 m，交叉份额 0.24、方向 −27° |

短浪和细浪的 `DomainMeters`、`PeakWavelengthMeters` 可逐带修改，填 0 继承表中默认值。物理格距由域长除以 64 得出，着色器和岸击的水文缓冲均从同一配置取值。以 31/11 m 的两个域、6/2.2 m 的参考峰长实测，144 个短浪水线探点和 144 个细浪探点的 CPU/GPU 最大三维偏差分别为 0.565/0.400 mm，八处岸击水位最大偏差为 0.565 mm。指定峰长是频带设计参数，这次两个自定义带实测主能量的波长分别为 3.875 和 1.375 m。[尺度参数](../../world/weather/processes/WindWaveBandProfile.cs) · [非默认尺度水线回归](../../tests/FftBandAtlasRenderTest.Scales.cs)

四层默认贡献各为 1，水平 X/Z 比例均为 1。两条新带的谱峰增强均为 3.3，交叉风区和风速倍率分别为 0.67 和 0.84。短浪/细浪的水平轨道倍率分别为 0.85/0.65、成组强度 0.30/0.36、相位扭曲比例 0.045/0.055、平移高度纹理比例 0.12/0.16。光学变异图的重复域为 160 m，默认强度 0.65。短带有效水深决定频谱。船底和岸边的实际水深来自当地点测深。[短带默认值](../../world/weather/DetailSeaBandSettings.cs) · [坡度遮罩](../../world/weather/sea_slope_variation.gdshaderinc)

同一载波同时受两种坐标扰动。24 米域内两种调制的周期为 16.971 和 7.589 m，8 米域内为 5.657 和 2.530 m，传播方向和速度分别计算。单位幅度单波实测，短浪两主边带相对载波为 0.1190、0.0521，混合项为 0.00620。细浪分别为 0.1535、0.0669、0.01026。与直接计算翘曲余弦相比，高度 RMS 误差为 0.026 和 0.070 mm。每个载波最多 25 个预计算边带，格外频点在 Nyquist 边缘截掉。极短风区采用相对对数功率归一，1 米风区在 4、1.21、0.5 m/s 都通过能量检查。固定谱力时，0.1、2.1、24 和 24.1 秒循环经多轮发布后，端点图集、插值和 CPU 轨道速度均能复现。[调幅与相位](../../world/weather/FftSeaSpectrum.Groups.cs) · [任意周期发布](../../world/weather/FftSea.SnapshotClock.cs) · [短波数值对照](../../tests/WindDetailSpectrumTest.cs)

两级残泡默认均启用。在 48 m 内的 128² 分带图中，每通道按环境秒指数衰减，名义损失率为 0.65、0.95、1.45、2.10/s，空间侵蚀使局地寿命变化约 ±12%。两级 192² 图的格距为 0.25/1.25 m，近远混合从 16.8 m 到 23.52 m。外海历史图的基本像素载荷共 1.375 MiB，动态接触膜激活后增加 576 KiB。单组接触上下高度图另行分配。[分带历史](../../world/weather/OffshoreFoam.Bands.cs) · [接触膜](../../world/weather/OffshoreFoam.Contact.cs)

两份参考均在运行时形成白沫。密度图随项目保留 Emil Jerkovic 的版权、固定版本与 MIT 许可。Unity 仓库和包内均未找到项目级源码许可，本次依据频谱、光学和网格原理独立实现。存档继续保存环境、海图和波钟。瞬态白沫与逐模态风向历史的恢复按游戏已有协议处理。[上游清单与原始场景](reference-sea-matrix.md) · [原图及许可记录](offshore-foam-history.md#素材及算法来源)

## 同一海况、机位和波时的变化

海图固定在 (12, 820) m，种子 40352，潮位 0 m。经过 120 环境秒天气适应，从 31.375 波秒开始预热 180 帧。原两带和正式四带均在 34.375、34.775、35.175 波秒拍摄距水面 5、19、26 m 的三种镜头。每组另在四带版冻结相机、相位和历史，分别关闭新增两带、仅短浪、仅细浪、光学变异和清水直射光。在实景和频带隔离对照之间可以分清波形与着色的贡献。[微风三机位](../media/reference-sea-breeze.webp) · [暴雨三机位](../media/reference-sea-squall.webp) · [2.4 秒连续波形](../media/reference-sea-motion-breeze.webp)

| 海况 | 短浪 / 细浪高度 RMS | 短浪 / 细浪坡度 RMS | 两带增加的近处水面 RMS | CPU 与 GPU 位移最大高度差 |
| --- | ---: | ---: | ---: | ---: |
| 微风，4 m/s | 5.15 / 1.74 cm | 0.103 / 0.104 | 5.25 cm | 1.69 mm |
| 暴雨，18 m/s | 7.93 / 2.74 cm | 0.146 / 0.145 | 8.07 cm | 3.21 mm |
| 普通零风 | 0.030 / 0.010 cm | 0.00060 / 0.00061 | 0.032 cm | 0.56 mm |
| 异常静海 | 0.048 / 0.016 cm | 0.00095 / 0.00095 | 0.047 cm | 0.014 mm |

上表高度、坡度为三相位的频带平均。增加的水面 RMS 由 24 m 范围内的 16² 实机读回点测得，最大高度差另覆盖 0、0.6 和 4 m 的网格跨度。普通零风仍有约 0.649 m RMS 的远涌，异常静海下的长带为 0.00585 m。两种静海在近景关闭新短带后，相差至少两个 RGB 码值的像素均为零。暴雨开启短带时，首个近景相位分别能找到 351,630 和 251,000 个受短浪、细浪影响的像素。两组像素有重叠。[图集采样](../../tests/ReferenceSeaAtlas.cs) · [GPU 与 CPU 配对](../../tests/ReferenceSeaReplay.Parity.cs)

正式驾驶位还各拍了三帧，保留挡风玻璃、船首、仪表、天空、风雨与游戏后处理。比对工具逐帧核对相机位置、朝向、潮位、岛时和波时，六对镜头全部相同。[微风驾驶位](../media/reference-sea-helm-breeze.webp) · [暴雨驾驶位](../media/reference-sea-helm-squall.webp)

## 碎泡在哪里出生，又怎样消散

暴雨在海图 (96.875, 884.375) m 的单格，三个相隔 0.4 波秒的采样中，当前泡源为 **0.824 → 0 → 0**，残泡为 **0.655 → 0.506 → 0.400**。同一时段的微风采样格为 (110.625, 804.375) m，泡源 **0.863 → 0 → 0**，残泡 **0.659 → 0.522 → 0.353**。全远域共有微风 3,672、暴雨 4,979 个从起沫转为无源但仍有膜的格次。[同一海图格、泡孔原像素与起沫位置](../media/reference-sea-foam.webp)

| 相同快照上的检查 | 微风 | 暴雨 |
| --- | ---: | ---: |
| 0–36 / 36–88 / 88 m 以外，参考底纹相对原底纹的覆盖积分 | 99.287 / 99.799 / 100.000% | 99.164 / 99.760 / 99.998% |
| 起沫门槛以上的像素，中心差分 → 频域导数 | 17,106 → 17,806 | 15,149 → 15,956 |
| 原位保留 / 新越线 / 退出门槛的像素 | 16,735 / 1,071 / 371 | 14,926 / 1,030 / 223 |
| 相同近区有膜像素在 2 / 7 / 15 m 水深的平均覆盖 | 0 / 0.00652 / 0.01836 | 0 / 0.00534 / 0.02008 |

上游密度图能在前景把连续、边缘较硬的泡孔拆成大小不一的碎孔。采用同一组九个镜头和波时统计，微风/暴雨近区分别有 22.15%/30.63% 的水面像素覆盖变化超过 0.5 个百分点。88 米外对应比例低于 0.003%。导数对照保留位移、高程、强度和历史，只在三个风浪带换用周期中心差分，计量同一可见水面。[泡源与面积对照](../../tests/OffshoreFoamReplay.Derivatives.cs) · [原图版权与 MIT 许可](../../world/weather/sea_foam.LICENSE.txt)

在 GPU 上先激发长涌，再于同一水点激发细浪，两通道同时留有 0.3113 和 0.3823 的残泡，合成覆盖 0.5747。停供一秒后长涌留下 52.20%，细浪留下 12.24%。1× 和 4× 环境速率各经历相同的两环境秒，主膜均从 0.68896 降到 0.11163。9 m 转弯和 100° 旋转跨过十次整格移动，冻结原点迁移时两域和分带膜逐字节不变。双向捕捉使浸入体近/远膜为 0.7368/0.7363，悬空体均为零，物体移开后仍有 0.6572/0.6563。[残泡生命周期](../../tests/OffshoreFoamReplay.Lifecycle.cs) · [错峰脉冲](../../tests/OffshoreFoamReplay.Bands.cs)

## 实际 GPU 成本

Godot 4.7.2 .NET、Forward+ D3D12、RTX 4060 Laptop、i9-13900H，原生 1920×1080、2× MSAA、无垂直同步。暴雨 18 m/s，镜头在海面上方 5 m。每轮预热 180 帧，打开时间戳再预热 24 帧，再采 180 个真实绘制帧。每绘制一步推进 1/60 波秒以配对模拟相位，耗时来自渲染设备与墙钟。下表为航行水面的独立场景，完整游戏驾驶位另有原像素回放。[真实时间戳夹具](../../tests/ReferenceSeaReplay.Timing.cs) · [逐帧数值、截图条件与显卡活动](../media/reference-sea-measurements.json.gz)

| 顺序 | 主视口 GPU P50 / P95，ms | 同 GPU 帧的主视口加子视口 P50 / P95，ms | 墙钟 P50 / P95，ms | 海面主线程 P50 / P95，ms |
| --- | ---: | ---: | ---: | ---: |
| A1 两带 | 3.457 / 3.547 | 3.462 / 3.559 | 4.229 / 4.848 | 0.515 / 0.896 |
| B1 四带 | 4.049 / 4.184 | 4.068 / 4.263 | 4.928 / 5.575 | 0.493 / 1.901 |
| B2 四带 | 4.038 / 4.180 | 4.071 / 4.265 | 4.908 / 5.857 | 0.504 / 1.965 |
| A2 两带 | 2.870 / 2.971 | 2.886 / 3.010 | 3.696 / 4.510 | 0.502 / 0.877 |

按相邻 A/B 配对，主视口 GPU 中位数增加 **0.592–1.167 ms**，两轮四带的 P95 均约 **4.18 ms**。该机器还在运行其他 GPU 工作。采样时图形时钟为 2655 MHz，其他进程的 SM 占用随时间变化。场景报告显存由 475.258 增至 479.410 MiB。四带每次上传一个 64×1560 RGBA32F 图集，1,597,440 B，连续 12 Hz 为 18.28 MiB/s。[四带发布](../../world/weather/FftSea.cs) · [主视口与子视口计时](../../tests/ViewportGpuTimestamps.cs)

| 暴雨场景 | 开阔水面每次更新 P50 / P95，ms | 有真实警戒浮标每次更新 P50 / P95，ms |
| --- | ---: | ---: |
| 近域与远域基本浪泡合计 | 0.11725 / 0.12134 | 0.11162 / 0.11469 |
| 四带残泡 | 0.01843 / 0.02150 | 0.01741 / 0.01843 |
| 双域接触膜 | 0 次调度 | 0.02048 / 0.02150 |
| 浮标上下高度图合计 | 0 次调度 | 0.03635 / 0.03840 |
| 全部泡膜输运与高度捕捉 | 0.13568 / 0.14080 | 0.18458 / 0.18944 |
| 按全部绘制帧摊算 | **0.02706 ms/帧** | **0.03697 ms/帧** |

两次专项测试各有 180 个绘制帧、36 个更新帧。真实浮标的近/远接触覆盖为 0.7515/0.6533。独立工作艇齿轮箱的两张 64² 捕获还测了 72 帧，合计 GPU P50/P95 为 0.03379/0.03584 ms。[泡膜专项计时](../../tests/OffshoreFoamReplay.Timing.cs) · [闭合形体与计时](../../tests/WaterContactCaptureTest.cs)

完整游戏另以原生 1080p、真实时钟跑暴雨航线，两版各机位采 240 帧。实际波时和船体运动随帧时推进，逐相位的海面差值取前面的固定波步实验。正式场景包含云层、整座岛、船、雨和后处理。该机这轮在主站和外海都出现了超过 16.67 ms 的 GPU 帧。[航线采样入口](../../tests/VoyageReplayAudit.cs) · [两次完整航线日志](../media/reference-sea-measurements.json.gz)

| 完整游戏机位 | 两带 GPU P95，ms | 四带 GPU P95，ms | 两带 / 四带墙钟 P50，ms | 两带 / 四带墙钟 P95，ms |
| --- | ---: | ---: | ---: | ---: |
| 主站港外 | 20.47 | 22.22 | 19.66 / 18.59 | 32.69 / 26.04 |
| 深海外航 | 12.74 | 20.02 | 16.07 / 16.92 | 26.22 / 21.02 |
| Kittiwake 岸外 | 17.38 | 16.41 | 17.65 / 15.01 | 21.25 / 17.28 |

这些成绩覆盖本机 Windows D3D12 的 Debug 构建。其它显卡、Vulkan 与导出模板尚无本轮配对样本。并行功能验证时另有一轮 960×540 的新岛探针记录到 4.90 秒的墙钟峰值。上表单独运行的原生分辨率复测同机位最大墙钟为 18.64 ms，单凭两轮采样无法定位那次停顿的原因。

## 水线、岸区与回归

正式海面水线用渲染后网格的三角形插值对照 CPU。近岸最大差 4.43 mm，18 m/s 转风时 3.86 mm，远海极值 9.01 mm，交叉涌探针 0.83 mm。船壳龙骨、驾驶舱、舷缘、旋转船首、离船释放与甲板进水均通过。镜头横移 125 m、原点重定位 2,048 m 后，飞沫裁水、湿岩反射与贴海风带仍按同一可见水面过滤。岸击模拟继续读取完整风浪。[实际水线](../../tests/OceanWaterline.cs) · [船壳](../../tests/VoyageHullWaterlineTest.cs) · [网格与辅助水位](../../tests/FftBandAtlasRenderTest.VisibleHeights.cs) · [甲板进水](../../tests/BoatDeckFloodRender.cs)

现役 WATCH 洞穴潮池退潮至 −0.7056 m 时两轴漂速都为零。涨潮越槛后有流动，120 组实时与缓存查询逐位一致。旧南湾的两座潮池使用该站自己的岸床、门槛、测深和可见砂面。首次西池涨潮时可达水位从 −0.3498 升到 −0.3472 m，原先会同时绘制湿砂镜面和上层池面。沉水坑格将露天湿膜的光学贡献交给上层池水后，同一 5×5 像素区的亮度跳变由 **0.244 降至 0.0040**。完整涨退潮 350 步经过西、东两道门槛，±12 mm 深度片、干燥湿边及风暴波浪隔绝均通过。[西池原像素对照](../media/reference-sea-tidepool.webp) · [双池实景](../../tests/TidePoolRendering.cs) · [现役潮池水面查询](../../tests/ShoreWaterQueryParity.cs)

渲染回归还覆盖岸浪拍击、栈桥贴水泡、两段船尾迹、潮池排水、三种近远材质、镜头入水和午夜船灯。风浪、资源读回、四带合成、独立开关、快照发布失败恢复、跨边界求导和五组解析波形另作数值校验。72 帧固定回放的 SHA-256 为 `F9F2E20A8BEFF7B5A67994B917A6EBA58469EEC4FA40149D00E26739D5422976`。[回归日志和时间戳](../media/reference-sea-measurements.json.gz) · [真实船灯](../../tests/LaunchSearchlightRender.cs) · [FFT 回放](../../tests/FftForecastReplay.cs)

正式暴雨航行可完成出港、深水和新岛探针。退出时两带基线和四带版都给出一个 ObjectDB 对象释放提示。站点调查的正式无头入口通过。额外用 D3D12 运行同一 `WatchCoastSurveyTest` 时，两版都通过断言后在退出阶段异常。[站点回归](../../tests/WatchCoastSurveyTest.cs) · [正式暴雨航行入口](../guides/voyage.md)

## 复现实机画面与计时

基线为 `1a1db43`。本地提交 `b6b72c9` 已为这版两带海面装好同条件回放夹具，可直接用作 A 的 worktree。两版各从其根目录导入资源、构建后执行。以下以微风举例，另三组使用 `squall`、`no-wind` 和 `dead-calm`。A 参数用 2，B 用 4。[项目入口](../validation.md) · [回放代码](../../tests/ReferenceSeaReplay.cs)

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --resolution 960x540 --fixed-fps 60 --script res://tests/ReferenceSeaReplay.cs '--' capture breeze 4 res://.godot/reference-evidence/breeze
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --resolution 640x360 --fixed-fps 60 --script res://tests/ReferenceSeaReplay.cs '--' motion breeze 4 res://.godot/reference-evidence/motion-breeze
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --resolution 1920x1080 --script res://tests/ReferenceSeaReplay.cs '--' timing squall 4 res://.godot/reference-evidence/timing-pair-B1
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --resolution 960x540 --fixed-fps 60 --script res://tests/OffshoreFoamReplay.cs '--' lifecycle squall res://.godot/reference-evidence/lifecycle
```

纹理与泡源用 `OffshoreFoamReplay` 的 `capture`，2/7/15 米测深用 `shelf`，分别在微风、暴雨运行。驾驶位用 `offshore-swell-replay` 的 `--mode=capture --camera=helm --domain=512 --resolution=960x540 --adaptation-seconds=30` 以及 `--sea=breeze` 或 `--sea=squall`。`--output` 传入新的绝对路径。连续画面用固定 60 Hz，GPU 采样用真实时钟、关闭垂直同步，根视口和各离屏视口按实际 RD 时间戳采样。[驾驶位回放](../../tests/OffshoreSwellReplay.cs) · [逐帧配对与图像输出](../../tools/compare_reference_sea.py)
