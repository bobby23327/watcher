# 碎浪前缘与退水后的沙面

岸边水膜使用实时水柱，沙面残丝使用上一股浪留下的湿润记忆，孤礁的碎浪环使用局部撞击事件。三者共用海面的模拟时钟。

## 栈桥旁强浪的逐段破碎与落水

[南湾双机位同帧对照（MP4）](../media/shore-peel-impact.mp4)。先从沿岸侧面、再从岸上斜侧看同一道浪，最后半速重放斜侧机位。左侧采用上一版浪冠，右侧采用本次浪冠和落水白沫。镜头避开栈桥桥面，保留现场船体、岸线和天气。两版共享各自机位的波时、光照和海面。

局部水深决定哪段浪肩先翻。水舌宽窄由沿传播方向回溯的密度纹理调节，相邻网格在交点读取同一截面。每条等相位线按波次和它穿过的测绘边连接，真正开放的末端沿弧长在 0.68 米内收窄。即使末端刚跨过一个很小的网格片，收窄也会延续到上一片。[浪脊连接](../../world/weather/ShoreCrestEnds.cs) · [浪冠截面](../../world/weather/plunging_crown.gdshaderinc)

翻下的水舌和接水点使用同一条轨迹。只有前缘进入下落段并接近当地水面，落点才会隆起一小股白水，短促扬沫。轻薄的泡沫沿接触处的局部水面向前摊开、压低，宽度按实际米数计算。在陡浪处，这能避免相邻泡沫点被水面的水平位移拉成长三角。落点与空中的浪冠可单独隐藏，普通小浪继续使用原有浪身和上冲参数。[材质与落点](../../world/weather/beach_roller.gdshader) · [双机位与分层回放](../../tests/PlungingCrownReplay.gd)

岸上斜侧机位单独开关落水白沫时，它在 640 × 360 画面中的可辨面积峰值为 1.628%，连续 14 个 30 Hz 采样高于峰值的 8%。同一道浪的整体浪冠测到 14 个抬升过渡采样和 5 个回落过渡采样，相邻采样的最大面积变化占峰值的 26.3%。普通海风下，同帧切换新旧浪冠的可辨差异峰值为 0.000%。岸浪图另做了 384 帧逐位回放，26,078 段浪脊的数量和泡沫图的 RG8 哈希均通过既有基线。[岸浪图回归与基线](shore-breaker-chart-2026-11-26.md)

影片使用 `--view=berth-side` 和 `--view=berth-oblique`，共同参数为 `--size=800x450 --warmup=370 --frames=128`。单独复测落水可运行以下命令。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --fixed-fps 60 --resolution 640x360 --script res://tests/PlungingCrownReplay.gd '--' --measure=impact --view=berth-oblique --mode=replay --sea=storm --size=640x360 --warmup=358 --frames=148 --output=res://.godot/shore-impact-check
```

## 强浪的连续翻卷与泡沫拉伸

[南湾近水斜侧对照（MP4）](../media/storm-crest-motion.mp4)。左边使用上一次交付的浪冠和水唇，右边使用当前版本。两边共享海面、波相、相机、光照和后处理。第一段按原速，第二段半速重放同一道浪。普通海风的小浪上岸实录在下一节。

强浪的水体由主海面网格承载。浪冠截面连接在同一条等相位浪脊上，随着浪脊进入网格单元逐渐展开。前缘先抛出下落，后侧稍晚供沫。碰到水面后，落点附近的气泡进入已有的海面泡沫输运场，逐渐摊开和衰减。抬离水面的浪冠高度上限为 0.49 米。白沫按海岸空间的实际距离从三个方向采样，受拉部位露出孔隙；水面深度控制落水时交界处的过渡。[截面和轨迹](../../world/weather/plunging_crown.gdshaderinc) · [泡沫材质](../../world/weather/beach_roller.gdshader)

原速连续性回归在玩家侧面机位每隔 1/30 秒冻结海面，依次隐藏、恢复、再次隐藏浪冠。它统计可以重复辨认的变化像素，检查起沫前与退沫后的画面、两端的过渡采样数，以及相邻时刻覆盖面积的最大跳变。[回放与判定](../../tests/PlungingCrownReplay.gd)

在影片的低机位另做一轮隔离测量，比较新旧浪冠各自开关时的像素差。同一道浪中，两次相邻采样之间的最大面积变化，由旧版自身峰值的 32.4% 降到新版自身峰值的 16.6%。另一个玩家侧面机位测得 7 个抬升过渡采样、9 个回落过渡采样。普通海风的低机位同帧对照中，可重复辨认的差异为零，沙面的上冲与退水回归通过。影片镜头可用 `--view=low-side --warmup=322 --frames=196 --size=960x540` 复现。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --fixed-fps 60 --resolution 800x450 --script res://tests/PlungingCrownReplay.gd '--' --measure=lifecycle --view=profile --mode=replay --sea=storm --size=800x450 --warmup=332 --frames=170 --output=res://.godot/crest-lifecycle
```

<details>
<summary>水丝密度贴图与生成提示词</summary>

内置 ImageGen 生成[水丝与孔隙灰度图](../../world/weather/crest_ligaments.png)。运行时以 512 像素导入，带 mipmaps。生图提示词如下。

> Produce one square seamless grayscale scalar density texture for a game shader of real breaking seawater. Edge-to-edge orthographic macro view of a draining aerated water sheet pulled downward. White branching thin liquid ligaments and fine spray grains around irregular elongated black holes, with gently bending flow and a few denser silvery foam ribbons. Holes and strands vary in width and length; there are about ten larger openings across the tile. Keep the same average density and downward flow from top to bottom, seamless on both axes. Matte single-channel density only, bright means foam, black means clear. No lighting, horizon, illustration, embossed bubbles, cloud puffs, hard horizontal bands, text or borders.

</details>

## 普通小浪的水面衔接和沙滩上冲

[南湾同机位近景对照，8.4 秒 MP4](../media/small-breaker-runup.mp4)。左边沿用上一次强浪调整后的小浪材质，右边是本次修改。两边共用同一波相、折射、光照和后处理。先按原速看整道浪，再半速看白水越过水线、摊开和退回的过程。

普通海风下，海面网格同时绘制浪身和破碎浪脊上的白沫。浪身沿用当地海水的高度、法线和折射，浪峰有较实的泡团，边缘仍能透出水色。只有扬起的飞沫离开海面。沙面根据朝岸传播的波包、实际水位和沙床高度决定水舌能冲多远，前缘带上碎沫，水退后露出湿沙。强浪仍使用前翻的厚浪冠。[海面白沫](../../world/weather/ocean.gdshader) · [沙滩冲水](../../world/island/littoral/sediment.gdshader)

在 800 × 450 的玩家侧面近景里，每八帧冻结一次，分别打开、关闭并恢复沙面冲水。33 次采样中，冲水可辨范围从零逐渐增至画面的约 11.9%，随后回落到零。另一个浅水机位单独检查浪脊和飞沫，十二秒内小浪破碎效果的峰值为 1.55%，其中单独的飞沫可辨范围最高为 0.012%。[沙面上冲回归](../../tests/BeachRunupReplay.gd) · [浅水碎浪回归](../../tests/BeachBreakerPatrol.gd)

南湾栈桥建成后，原侧面机位被桥面挡住。当前回归在岸上斜侧机位观察同一段波时，640 × 360 画面的冲水可辨面积达到约 5.71%，随后退回峰值的两成以下。两次拍摄的沙面取景面积不同。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --fixed-fps 60 --resolution 640x360 --script res://tests/BeachRunupReplay.gd '--' --view=berth-oblique --mode=replay --sea=breeze --size=640x360 --warmup=274 --frames=262 --output=res://.godot/runup-review
```

## 上一版强浪的厚浪冠与落水

[南湾侧面近景实录（MP4）](../media/plunging-breaker-side-by-side.mp4)。左边是调整前，右边是调整后。强浪按原速播放，随后将同一股浪半速重放，最后在同一机位看普通海风的小浪。镜头位于南湾海岸坐标 (−5.8, 33.3)，高度为地面以上 1.58 米，垂直视场角为 48°。

强风和局部浪脊能量同时达到门槛时，浪肩前后两排泡团先后从浪脊伸出。两排具有不同的前冲距离和下落时机，前排触水时后排仍在供沫。着色器按视线计算泡团的厚度，用同一张密度图控制边缘缺口和内部明暗，采样坐标随前翻转动。落水时泡团压低、向前和沿岸摊宽，并按接触点的水面与沙床高度收边。它沿用原有波包时钟、海面和水线查询。[浪冠运动与截面](../../world/weather/plunging_crown.gdshaderinc) · [水唇材质](../../world/weather/beach_roller.gdshader)

实录以 60 Hz 推进游戏，每两帧冻结一次，依次绘制调整前与调整后的材质和网格。每十二帧再绘制一次旧版本来排除冻结画面本身的抖动。日后可用下面的命令单独观察浪冠贡献；需要复查完整新旧版本时，传入 `--reference=res://目录`，目录内放置改动前的 `before.gdshader` 和 `before.res`。两种比较都使用当前帧的天气、光照和波相。[回放与判定](../../tests/PlungingCrownReplay.gd)

本次录到 75 对强浪画面和 81 对小浪画面。按 960 × 540 原片逐像素复核，13 个重复采样的强浪时刻中，变化最多的一帧有 48,504 个像素达到可辨阈值。14 个重复采样的小浪时刻中，达到同一阈值的像素数均为零。判据为旧版两次绘制的最大通道差至多为 2 个色阶，新旧差至少为 8 个色阶。影片对两边做了相同的近景裁切。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --fixed-fps 60 --resolution 960x540 --script res://tests/PlungingCrownReplay.gd '--' --view=profile --mode=replay --sea=storm --size=960x540 --warmup=336 --frames=150 --output=res://.godot/crown-review
```

<details>
<summary>泡沫贴图与生图提示词</summary>

使用内置 ImageGen 生成[灰度白沫密度图](../../world/weather/breaker_whitewater_density.png)。Godot 以 512 像素导入并生成 mipmaps。实录里的浪形、光照和运动均由 Godot 绘制。

> Square seamless tileable grayscale density map for a breaking ocean wave crest in a game shader. Orthographic flat full-frame scan of turbulent aerated whitewater. Bright rounded cauliflower-like foam clumps of varied sizes interlocking with dark deep holes, lacy midgray folds and sparse tiny beads. Five to eight broad clumps across the tile, organic fine porosity. Isotropic stationary pattern extending evenly across all four edges. Pure scalar density, white is dense and black is empty, no baked directional light, no perspective, scenery, horizon, text or border.

</details>

## 玩家眼高的近岸碎浪

[南湾实机回放，前半段普通海风，后半段暴雨](../media/shoreline-player-breakers.webp)。两段使用同一玩家机位和上午十点的天气光照，各截取六秒，按原速播放。可以沿着白水前缘观察水唇翻起、浪头局部扬沫，以及水线退去时露出的清水和湿沙。

每个波包按含潮水深与剩余岸距决定何时翻卷。相邻截面在共享端点读取同一波相梯度，水唇朝局部浪脊的行进方向伸出。浪面和飞沫共用一次 MultiMesh 绘制。强浪倾覆时，第二条网带从浪冠扬起，飞沫随风偏移并在上缘散开。弱浪的飞沫网带收回到浪唇上。退水时浅水泡膜沿气泡之间的孔隙打开。[浪脊方向和浪龄](../../world/weather/ShoreBreakerChart.cs) · [水唇与飞沫着色](../../world/weather/beach_roller.gdshader) · [截面网格烘焙器](../../world/weather/authoring/bake_beach_roller.gd)

近景回归在同一帧冻结波相，分别隐藏整条浪唇与飞沫网带，只统计恢复绘制后能重复出现的像素。800 × 450 的十二秒实测中，普通海风、暴雨的整条浪唇最高分别影响画面 1.59%、4.23%，其中单独隐藏飞沫最高影响 0.147%、0.409%。原沿岸机位前后对照的 180 个采样中，波钟、首次入水位置和固定测点水位均逐项相同。将以下命令的 `breeze` 改为 `storm` 可在同一位置检查强浪。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --fixed-fps 60 --resolution 800x450 --script res://tests/BeachBreakerPatrol.gd '--' --view=shallows --mode=replay --sea=breeze --size=800x450 --warmup=180 --frames=720 --output=res://.godot/shallows-review
```

## 同一个浪峰在向岸移动时长高

[18 秒沙滩朝海实录，左为上一版，右为逐步抬升](../media/beach-swell-approach.webp)。南湾这条测线上，离岸约 8 米处的有效水深已经超过 6 米。旧的碎浪水深门限也截掉了这一段外侧的来浪。现在向沙岸传播的水脊有独立的适用范围。它沿原波包的传播时钟从最远 58 米处以零增幅平滑进入海面，向浅水移动时渐渐长高、缩短峰距并加陡前脸。卷唇和白水仍然由当地水深、坡度和破碎状态决定。挡住沙岸的防波结构会切断对应的来浪路径。[波形和增长曲线](../../world/weather/ShoreBreakerTrain.cs)

普通海风下沿南湾放置了 14 个相距 2 米的测点，以 24 Hz 记录近岸波包的水位。每次从外侧正峰开始，只在紧邻的下一测点寻找一秒内到达的正峰。在这段 35.2 秒的实测里，6 道完整跟踪的浪都在离岸 30、16、8 米处依次增高。第一道完整通过的浪如下。高度为近岸波包对当地平均水面的抬升。[逐峰跟踪](../../tests/ShoreApproachTrace.cs)

| 离岸约 | 30 米 | 22 米 | 16 米 | 8 米 | 4 米 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 到达时刻，相对外侧测点 | 0 秒 | 1.33 秒 | 2.54 秒 | 4.50 秒 | 5.62 秒 |
| 这道浪的峰高 | 9 厘米 | 14 厘米 | 19 厘米 | 25 厘米 | 33 厘米 |

复现上方对照的朝海机位，可给下文的玩家回放命令加上 `--view=approach` 并设置 `--frames=1080`。

转风水线回归有一个独立的岩岸测点仍超出 1 厘米门槛。关闭整个局部波包场后仍能复现。在原始波面坐标 (−63, 35) 处，GPU 高度为 0.33228 米，在同一原始坐标计算的 CPU 高度为 0.33221 米，从水平位置反查的 CPU 高度为 0.34685 米。该处的水平轨道映射发生折叠，反查选中了另一处波面坐标。这项偏差单独保留。[水线回归](../../tests/OceanWaterline.cs)

## 沙湾各岸段的来浪与退水

[24 秒普通海风实录，左为上一版，右为独立岸段来浪](../media/beach-profile-patrol.webp)。两边使用同一座岛、上午十点的光照和眼高 1.58 米的玩家镜头。观察右侧近景水舌及其与远侧白水之间的空水。录像按 60 Hz 推进，每三帧取一张，原速播放。

岸线有符号距离的梯度把每个水面测点投到相应岸段。相邻岸段的波包有各自的起始相位、平均周期和逐浪强弱，空间权重在边界平滑交叠。每个波包都沿自己的到达相位提取卷浪网格。遇到背风、陡坡、防波结构或弱浪，水面仍可起伏，浪唇会收细或留出缺口。世界坐标噪声控制局部浪脊的前后错位、破碎时机和浪舌宽度。玩家、浮体和水下判定查询这些波包合成的承载波面。[逐浪时序](../../world/weather/ShoreWaveSequence.cs) · [传播波形](../../world/weather/ShoreBreakerTrain.cs) · [分段浪脊](../../world/weather/ShoreBreakerChart.cs)

两张 64 × 128 的贴图记录前向和垂向位移、截面切线、泡沫源强和光学厚度。截面有较窄的浪肩和向下折的前唇。着色器按最终水平位置回查承载波面，沿浪脚的离水高度逐渐混合法线和透明度。落水后的浪趾回到海面，泡沫进入输运历史。沙滩水边的白沫亮度同时取决于当下的涨落和历史场里尚未散去的岸沫。悬空的水舌是视觉几何。[浪唇材质](../../world/weather/beach_roller.gdshader) · [截面烘焙器](../../prototypes/wave_profile/bake_profile.gd)

在 35.2 秒的普通海风波包测试中，南湾测点的五个相邻到浪间隔为 3.88～6.75 秒。相距 10 米的两个沙底测点各自出现单侧起浪，判据为一侧高出平均水位至少 18 厘米，同时另一侧至多高出 2 厘米。两种情况分别累计 2.79 秒和 3.38 秒。同一股浪上升穿过平均水位的时刻，从外侧测点到向岸 2 米的测点相隔 0.62 秒。实景中另冻结 32 个波相开关浪唇，最高可重复像素变化占画面 2.20%。[波高回归](../../tests/CoastalBathymetryTest.cs) · [玩家镜头回归](../../tests/BeachBreakerPatrol.gd)

另从斜向岸线的玩家机位连续读取 300 帧。浅水带每帧都能看到移动水缘，泡沫占采样浅水面积至少 65% 的最长一段持续 67 帧，降到一半以下的最长一段持续 160 帧。回归分别要求涨水时铺开和退水时露出水面各至少持续半秒，并继续检查深水对照区。[岸边水膜回归](../../tests/BeachSwashReplay.gd)

在工作区根目录可用正式玩家相机复测几何浪唇的可见面积。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --script res://tests/BeachBreakerPatrol.gd '--' --mode=replay --sea=breeze --size=640x360 --warmup=180 --frames=1440 --output=res://.godot/beach-breaker-review
```

上一版卷浪在 20× 暴雨实测中暴露出两个慢帧边界。唯一存活的风浪尖可能漂出泡沫图，刚实测到的孤立破点也可能处于零浪龄。泡沫图现在按整数纹素平移以覆盖最近的活跃浪尖。孤立破点从实测强度和初始短截面起步，亚纹素截面的覆盖率按四点采样。修正这两个边界后，当时的不限帧与上限 30 FPS 测试各采 300 帧，每帧都有风浪唇及其对应的非零 R8 源，最弱一帧的浪尖峰值分别为 49/255、101/255。此项沿用原有风浪尖门禁。沙湾整道浪唇的实际像素单独由玩家镜头核对。

## 背风与侧风崖脚

海面原有的 `shore_distance` 是基准海平面的一米单通道距离图。玄武岩拍岸另用 `rock_waterlines.res`。烘焙器切过主岛岩柱、外岛岩柱和散落岩块的可见三角面，以 25 厘米格距保存水平有符号距离和指向外海的二维法向。从 −4.5 米到 22.5 米共有 28 个高度切片，运行时组合为一张三维纹理，海面、泡沫输运和岩石材质按局部水位对切片做三线性采样。岩内外按垂直穿过岩冠的交点计算，避免岩柱侧面开缝把整行外海误判成岩内。全图边界必须位于开阔水域，烘焙时会检查每一层。

崖脚白唇按局部波高、短波活动和沿岸错开的节奏伸缩。水纹沿岩壁法向向海侧反射，侧风则沿切线拉开表层泡丝。退浪时仍能看到水下气泡和岩面上的湿线。波高上升时向原有 24 Hz 历史缓冲注入少量气泡，强浪的喷溅与撞击事件独立触发。异常静海会收掉这一层。海面贴壁抬升使用同一份距离数据参与 CPU 水位查询。

水线图的岸距在水平面上测量。遇到陡浪时，同样的水平宽度会在实际浪面上拉成长条。崖脚材质按变形后网格的实际倾角衰减这层贴岸泡沫。浪面从约 30° 到 60° 逐步淡出，独立的撞击喷溅仍按原有事件绘制。

[东侧玄武岩崖脚普通海风实录](../media/basalt-rock-lapping.webp) 在固定掠射机位记录了四秒。D3D12 在 384 × 216 画面中每隔三帧采样一次。低潮背风和高潮侧风各 48 次采样均能看到崖脚白沫，独立外海控制区的 9,683 和 151,926 个采样均未出现岩岸白沫。异常静海的 48 次采样均无白唇。

单独重烘岩岸图可运行 `& .\tools\godot.ps1 --headless --script res://world/weather/authoring/BakeRockWaterlines.cs`。完整测深烘焙也会更新它。运行 `tests/RockLappingReplay.gd` 并指定 `--mode=sources` 可复测岩脚和外海遮罩，`--wind=lee --tide=low`、`--tide=high`、`--calm=true` 分别覆盖上述三种条件。

同一崖脚近景在 RTX 4060、D3D12、1920 × 1080、2× MSAA 下，开启岩岸拍浪的 GPU 增量约为 **0.20 ms/帧**。用 `tests/RockLappingTiming.gd` 在固定海况和机位下采集八组启闭对照，每组 120 帧。相邻四对的主视口中位耗时差为 0.187–0.216 ms。历史缓冲以 24 Hz 更新，折算到 60 Hz 后约增加 0.002 ms/帧。这个数值只覆盖该机位和海况。

## 沙湾的小浪与湿沙

沙底近岸的小浪写入现有局部波高场。浪峰沿测绘岸距向浅水传播，水深减小时峰距缩短，沿岸不同位置先后涌上沙坡。浪峰高度相对当地水深达到破碎条件时，海面出现断续白沫，残泡进入现有输运场。玩家涉水和漂浮物查询同一份波面。对着防波墙的封闭来浪路径、岩面和深水航道均有回归对照。

在普通海风的独立波高测试中，同一股小浪先经过外侧测点，再经过向岸 2 米的测点，用时 0.75 秒。沙坡上最后一层薄水在细沟间分股退开。湿沙材质按相邻潮汐格点连续重建含水量，并随局部沙纹轻微偏移。GPU 剖面中，25 厘米网格上的干湿分界从 10% 到 90% 跨过 28 厘米。潮池水深、连通性和调试视图仍逐格读取原始状态。

[普通海风下的小浪实录](../media/beach-shore-breakers.webp) 使用正式玩家镜头，先朝下观察沙水交界，再从浅水沿岸看浪峰。[湿痕同机位局部对照](../media/beach-wet-sand-comparison.webp) 左侧为调整前，右侧为调整后。

从工作区根目录用 `tools/godot.ps1` 运行 `tests/CoastalBathymetryTest.cs` 检查传播方向，用 D3D12 运行 `tests/SwashRelief.gd` 和 `tests/TidePoolRendering.cs` 检查湿沙过渡、实际潮坑退水与涨落潮交接。

## 水膜、退水泡丝与岩岸

在缓坡，深度重建将可见床面切平面投影到水面像素下方，以垂直水柱控制最外侧 8 厘米水膜。陡壁和木桩使用接触间距。前 4.2 厘米在水侧留窄暗影。沙岸的亮泡带跟随实时水线。浪向岸上推时，亮带变宽，后方的网状泡沫最远延伸到水深 0.65 米处。浪面回落时亮带收窄。礁石和岩壁受浪时，反冲前缘上原先容易消失的暗部也会带出少量白沫。

泡沫输运贴图的 alpha 保存每个沙床格点最近被浅浪淹过的程度，以 24 Hz 连续充入和排出。海面和沙床材质共享前后两份纹理及插值时钟。退水后，刚淹过的沙面颜色加深，随存水消退。距当前水面垂直 0.38 米以内的湿沙还会留下断续的亮泡丝。低光和夜间也计算真实波高。显卡回读的湿润量由第一步 0.084 升至 0.662，退浪第一步为 0.641，再过 6 秒降至 0.005。

CPU 在水线改变时对实际测深图的露出连通区做有界搜索。长宽均不超过五个一米格点的独立硬岩共用一个撞击写入点。原查找图的空闲编码范围同时存下岩心。环状碎浪先出现在迎浪侧，再向背浪侧推进。狭桩仍用其低溅水环，大陆架岩壁继续使用壁面拍击。

Godot 4.7.2 .NET 无图形运行 `tests/CoastalImpactCellsTest.cs` 通过。实际 18 米外海设置下有 19 个孤礁事件和 6 个码头桩脚，岩心编解码误差均低于 5 厘米。该工作区 .NET 8 构建零警告、零错误。D3D12 和 Vulkan 均通过掠射及水下 4 厘米浅水剖面测试。[水陆交界同机位对照与 GPU 耗时](storm-sea-rendering.md)

## 玩家沿沙岸观察

[六秒巡岛镜头对比](../media/beach-foam-band.webp) 使用正式玩家相机和游戏后处理。左右两幅均为上午十点的普通海风，固定浪况和观察方向，每四个模拟帧记录一次，原速播放。

另用下午三点的侧向机位读回泡沫遮罩。在五秒内，两版画面共同识别出 104,391 个水深 0.05～0.40 米、近期没有局部撞击的沙底浅水采样。泡沫覆盖值超过 0.20 的采样从 48.9% 增至 87.5%。新版普通海风的 300 帧和暴风的 240 帧均检出前缘，水深超过 0.75 米的沙底对照区均无前缘命中。暴风测试退出时，雨声节点报告了清理错误，画面和采样均已写出。

以下命令在 Windows 工作区根目录复测普通海风的侧向机位。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --fixed-fps 60 --script res://tests/BeachSwashReplay.gd '--' --mode=sources --sea=breeze --camera=alongshore --size=384x216 --warmup=180 --frames=300 --output=res://.godot/alongshore-check
```
