# 普通静风的交叉小浪与连片白沫

## 普通静风的交叉小浪

海面沿用共享四带 FFT，在 20.5 m 短浪域和 6.75 m 细浪域各加入四组有方向展宽的入射谱。它们有独立的海图相位，零风时仍依照波数与水深传播。正式参数 `BackgroundShortSwellRmsMeters = (0.048, 0.016) m`。加上原有频带贡献后，在固定波时测得高度均方根为 **5.25 cm 和 1.73 cm**。由高度和垂直速度反推传播方向，四个方向扇区各占该带能量的 **16.8%–33.0%**。两个 64×64 周期样本分别有 141、127 个局部峰。[海谱配置](../../world/weather/processes/swell/four_band_sea.tres) · [入射谱](../../world/weather/FftSeaSpectrum.ShortSwell.cs) · [方向测量](../../tests/CalmCrossSwellTest.cs)

局地风速从 0 到 4 m/s 连续改变波群的方向占比。起风按 1.2 秒时间常数逐渐形成风向纹理，落风按 12 秒释放方向记忆。背景短涌与风浪按各自的能量合成，共用原有图集和两组时间端点。背景涌的水平轨道取定向风浪的 30%，以免短涌横过高浪时挤出过多白沫。6,400 个水面点的二维坡度均方根从 0.0464 增至 0.1903，平均破浪源权重从 0.0149 增至 0.0339。对应 CPU/GPU 水面高差最大 1.904 mm。[风速过渡](../../world/weather/FftSea.ShortSwell.cs) · [水面探针](../../tests/CalmCrossSwellRenderTest.cs)

倒影里的亚米级纹理由两组交叉的细法线补足。它们复用风浪纹理已有的坡度及方差，由最短 FFT 带中属于背景涌的能量驱动，在真实短浪的坡面上聚散。像素分辨不出的法线方差进入粗糙度。随风速增强，本地风纹逐渐接过这部分细节。普通零风仍使用真实的 0 m/s 风速输入。[细反光着色](../../world/weather/offshore_fft_optics.gdshaderinc)

### 低角度反光与连续起落风

固定太阳高度 12°、相机高 2.6 m、视线俯角 7°、波时 31.375 s。下表在 640×360 画面的一块 86,346 像素水面中统计直射日光使亮度增加至少 8 个显示色阶的像素。分别拍摄同一帧的正常光照和关闭太阳镜面光照，通过差值隔离直射高光。表中每一档风速都先稳定 420 环境秒，再回到共同波时。[低角度实景与正式驾驶位](../media/calm-cross-swell.webp) · [采集场景](../../tests/ReferenceSeaReplay.Glint.cs)

| 风速 | 改前高光像素 | 改后高光像素 |
| --- | ---: | ---: |
| 0 m/s | 4,493 | 12,989 |
| 0.35 m/s | 5,665 | 13,117 |
| 0.8 m/s | 7,929 | 13,421 |
| 1.6 m/s | 11,607 | 14,607 |
| 3 m/s | 21,163 | 21,071 |
| 4 m/s | 22,557 | 22,735 |
| 剧情异常静海 | 7,724 | 7,724 |

普通零风时，沿图像逐行统计的分立高光亮段从 122 段增至 756 段，逐列从 72 段增至 2,063 段。正式游戏驾驶位在晴天下保留油画、云倒影和 2× MSAA，站点与相机风速都为 0 m/s，三帧的相机变换、海图原点、潮位和波时逐字段相同。对照图取波时 124.501 s 的一组。[实景与逐帧原始记录](../media/calm-cross-swell-measurements.json.gz)

另在连续航行时钟上用 3 秒将风由 0 升至 4 m/s，再用 3 秒回到 0。按 60 Hz 运行 360 步，每步先记录自然行波，再冻结该波相只改风速。后者的最大水位跳变为 0 mm，水面姿态变化小于 0.000002°，水面反光的平均亮度变化最大 0.119/255。计入自然行波后，相邻帧最大水位差 13.37 mm，最大倾角差 0.315°。动图从正式彩色帧每六步取一张，共 61 张。[六秒连续实录](../media/calm-cross-swell-wind.webp) · [逐步验证](../../tests/ReferenceSeaReplay.GlintRamp.cs)

## 白沫形状

原版把同一张外海密度图以 3.2 m 的周期铺在水面，浪峰过后又以 1.28 m 的周期取细泡。整片同时有泡时，同一处网眼沿横、纵两轴一再出现。现在两次连续的剪切沿漂移中的水面弯曲泡壁，一块水体内的粗泡、细泡和排水空隙一起移动。每次剪切保面积，纹理过滤使用合成变形的导数。积沫处的泡壁较宽，排水处先失去细丝，留下一些厚的边缘。过远时沿用平均泡壁密度 0.469。[连续形变](../../world/weather/foam_patch_flow.gdshaderinc) · [密度采样](../../world/weather/offshore_foam_film.gdshaderinc) · [上游原图及 MIT 许可](../../world/weather/sea_foam.LICENSE.txt)

项目自有的风浪纹理也用于新生白冠、退水及船边泡纹。原图在 16×16 格中每格放一个气泡中心。新烘焙先铺开大、中泡孔，再把小泡集中在局部，用周期加权 Voronoi 分界和局部膜宽形成断口。以线性 B 通道小于 0.25 的连通空隙计，泡孔等效直径的第 10–90 百分位从 8.2–14.6 像素扩展到 3.9–28.3 像素。整图平均密度从 0.46897 到 0.46900。含全部九级 mip 的坡度 R、G 与方差 A 逐字节一致。[泡壁烘焙](../../world/weather/authoring/BakeWindSea.cs)

### 同泡量的重复度

实机以 900×900 的线性半浮点视口读取同一块 28.8×28.8 m 的水面。下表取沿 X、Z 各平移原周期的 1、2、3 倍后，共有区域的最大绝对 Pearson 相关系数。等于 1 表示同一纹样可原样叠合。近景每像素覆盖 3.2 cm，远距对照每像素覆盖 0.80 m。[实机探针](../../tests/OffshoreFoamTiling.cs)

| 密度图与泡龄 | 最大相关，原版 → 改版 | 近景平均密度，原版 → 改版 | 近景密度标准差，原版 → 改版 |
| --- | ---: | ---: | ---: |
| 上游图，新沫 | 1.000 → 0.042 | 0.466 → 0.463 | 0.329 → 0.354 |
| 上游图，细残泡 | 1.000 → 0.133 | 0.462 → 0.481 | 0.267 → 0.330 |
| 项目图，新沫 | 1.000 → 0.166 | 0.469 → 0.428 | 0.400 → 0.385 |
| 项目图，细残泡 | 1.000 → 0.025 | 0.470 → 0.447 | 0.293 → 0.372 |

同一视口的四档远景均为 0.468994，空间标准差为零。原版与改版都使用正式材质绑定的密度图，原图仍随项目保留来源及许可证。

等浓度的近景实录在同一浪面上固定两级泡膜浓度，再以正常光照查看成片泡孔。自然回放保留 FFT 实际产生的浓度，分别在微风、暴雨跟拍 19 帧，镜头横移 1.44 m 并缓慢转向。首帧的自然泡膜覆盖为微风 2.177% → 2.217%、暴雨 0.886% → 0.830%。改版的上游新沫在 3.2 m 图块内有明显疏密变化，块均值第 10–90 百分位从 0.466–0.466 展宽到 0.345–0.580。[同画幅实景与密度](../media/offshore-foam-patches.webp) · [两种海况连续录制](../media/offshore-foam-patches-motion.webp) · [逐帧与密度测量](../media/offshore-foam-patches.json)

## 水线、岸区与性能

浮点原点迁移、随航行滚动的两级泡膜、冻时、折返、新旧窗口、读档清空和异常静海的残泡生命周期通过。CPU/GPU 水线回归实测近岸最大偏差 5.45 mm、外海 9.01 mm。船底、舷侧、座舱、旋转船首、贴桩接触、退潮积水和八点岸击水位均通过。满异常退出时，在同一波时重新发布入射短涌的两端图集与下一预测，回到普通静风的位移和速度与未中断基准吻合。[短涌恢复](../../tests/CalmCrossSwellTest.cs) · [水线](../../tests/OceanWaterline.cs) · [航行泡膜](../../tests/OffshoreFoamReplay.Lifecycle.cs)

岸区固定种子、机位和潮相的暴雨回放逐对比较共同可见水面。沙湾和桩脚的岸沫平均覆盖分别从 3.33% 到 3.62%、10.71% 到 11.24%。浮标和远眺的新生白冠分别从 9.80% 到 9.83%、2.765% 到 2.767%。每个机位各有两组遮罩和 12 帧正式着色画面。[岸区遮罩回放](../../tests/OceanFoamAB.gd)

RTX 4060 Laptop、i9-13900H、Godot 4.7.2、Forward+ D3D12、原生 1920×1080、2× MSAA。开阔水面用真实墙钟及 GPU 时间戳，以原版、改版、改版、原版顺序分别测普通零风与暴雨，各条件合并两轮共 360 帧。下表为完整主视口耗时，包含水面绘制。场景显存读数均为零风 479.10 MiB、暴雨 480.10 MiB。[逐帧计时、显存与海况](../media/calm-cross-swell-measurements.json.gz)

| 海况 | GPU P50 原版 → 改版 | GPU P95 原版 → 改版 | 墙钟 P50 原版 → 改版 |
| --- | ---: | ---: | ---: |
| 普通零风 | 3.242 → 3.545 ms | 3.577 → 3.836 ms | 4.335 → 4.378 ms |
| 暴雨 | 4.368 → 4.585 ms | 4.683 → 4.922 ms | 5.244 → 5.522 ms |

## 复现

从目标工作树按构建与验证说明完成导入与编译，岸击计算着色器需随本版重新导入。以下命令分别输出固定波时的反光、连续风速回放、定浓度及自然泡膜、密度相关测量和真实 GPU 时间戳。实景及计时的原版为 `875b83a`，将本版对应的回放夹具带入原版工作树即可采集对照。旧密度探针运行时将 `verify` 换成 `capture`。正式驾驶位用 `offshore-swell-replay` 的 `--mode=capture --camera=helm --sea=no-wind --domain=512 --resolution=960x540 --adaptation-seconds=120`，另传空输出目录的绝对路径。[构建与验证](../validation.md) · [驾驶位回放](../../tests/OffshoreSwellReplay.cs)

```powershell
& .\tools\godot.ps1 --headless --script res://tests/CalmCrossSwellTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --disable-vsync --resolution 640x360 --fixed-fps 60 --script res://tests/ReferenceSeaReplay.cs '--' glint snapshots 4 res://.godot/cross-swell/glints
& .\tools\godot.ps1 --rendering-driver d3d12 --disable-vsync --resolution 640x360 --fixed-fps 60 --script res://tests/ReferenceSeaReplay.cs '--' glint ramp 4 res://.godot/cross-swell/ramp
& .\tools\godot.ps1 --rendering-driver d3d12 --disable-vsync --resolution 960x540 --fixed-fps 60 --script res://tests/OffshoreFoamReplay.cs '--' patches squall res://.godot/cross-swell/foam
& .\tools\godot.ps1 --rendering-driver d3d12 --disable-vsync --resolution 160x120 --fixed-fps 60 --script res://tests/OffshoreFoamTiling.cs '--' verify res://.godot/cross-swell/walls
& .\tools\godot.ps1 --rendering-driver d3d12 --disable-vsync --resolution 1920x1080 --script res://tests/ReferenceSeaReplay.cs '--' timing no-wind 4 res://.godot/cross-swell/gpu
```
