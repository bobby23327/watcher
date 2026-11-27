# 四层岩岸浪击

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 岩岸渲染集成、离线 FLIP 烘焙、GPU 飞沫、海面泡沫输运 |
| 分支与起始提交 | 从 `b12155e` 派生 `codex/shore-flip`、`codex/surge-drops` 和 `codex/surge-foam`，着色与巡视回放在 `main` 集成 |
| 可写范围 | 岸击与泡沫运行时代码、离线素材、岩岸专项回归和专题说明 |
| 依赖 | 同一 GPU 撞击历史提供起喷时刻和入射方向，浪冠选择表提供近景名额，落水记录给回溅和海面白沫定位 |
| 状态 | 已落地 |

## 目标与验收

上冲的水量要连续转移到浪尖。越过峰顶后，浪舌边缘继续翻卷、分股并回落。玩家绕到侧面仍能看出飞沫的前后层次。水束落回实时海面后，白沫应随流移动，薄处先露出水面，粗泡壁最后断开。

## 贴图来源

水柱动画来自 Blender 液体解算。水核沿用项目的三维粒子截面重建。两片近景碎浪共用一张透明边缘贴图，运行时按各自的浪唇位置、观察方向和浪龄变形。[近景纹理](../../world/weather/shore_impact/art/crest_lace.png)

在本次烘焙的 Blender 5.3.0 中，每个入射角按 24 FPS 实算 55 帧，模拟域最长边 84 格。从接触岩面开始每隔三帧取样，共 16 帧。投影保留连续液面的水膜与周围离散水珠。六个方向的入射可见度打包进两张 RGB 数据图。重烘时先用 Blender 后台运行解算脚本，再用装有 NumPy 和 Pillow 的 Python 从同一缓存投影。两个入口的首段注释给出了参数顺序。[FLIP 解算脚本](../../world/weather/shore_impact/authoring/bake_flip_strikes.py) · [图集投影脚本](../../world/weather/shore_impact/authoring/render_flip_strikes.py)

碎浪静态纹理由内置 ImageGen 生成，使用以下提示词。

> Photorealistic VFX sprite on transparent RGBA. A single torn lip of sea spray from a breaking rock-shore wave. Wide irregular salt-white fan of aerated water, translucent gray-green folds low down, open lace holes, thin falling strands, scattered sharp droplets. Soft overcast light, high-speed coastal photography. Isolate only the airborne fragment, fully inside the frame with transparent margins, no sea surface, rocks, horizon, text or shadow.

## 交接记录

按[构建与验证](../validation.md)编译后，用 Forward+ 和固定 60 FPS 运行 [ShoreVolumeRender](../../tests/ShoreVolumeRender.gd)、[ShoreImpactDroplets](../../tests/ShoreImpactDroplets.gd)、[ShoreFroxelRender](../../tests/ShoreFroxelRender.cs) 和 [ShoreRockFilmTest](../../tests/ShoreRockFilmTest.cs)。它们分别检验浪冠回落时仍在变形、两片碎浪的间距、细水丝的弹道、岸雾遮挡和泡网侵蚀。

正式巡视入口的 [ShoreSprayViewTest](../../tests/ShoreSprayViewTest.cs) 接受 `--capture-cycle`，从风暴中选择刚撞岸、冲量至少 3 m 的实际事件，录制 6 秒。本次 D3D12 录到的撞击位于岛岸局部坐标（−42.76，47.86），冲量为 3.27 m。[巡视实景动图](../media/rock-shore-strike-cycle.webp) · [全分与半分交接回归](../../tests/ShoreCrestHandoffTest.cs)

| 测项 | 实测结果 |
| --- | --- |
| 浪冠回落 | 同一水体在 3.05、3.45、3.85、4.25 秒时，浪尖高度依次为 8.0、6.85、4.40、0.50 m。在 480² 画面保持相同位移、仅冻结峰值网格，3.85 秒时与正常渲染相差 14,697 个像素。 |
| FLIP 插帧 | 对照四组撞击的 120 个实际中间帧。宏观密度用 65% 光流回溯时，加权绝对误差为 0.160，直接混帧为 0.207，全流回溯为 0.186。细水丝使用按求解时钟校准的完整速度。 |
| 入水时机 | 同一浪冠遇较高水位时在 4.70 秒触水，遇较低水位时在 4.85 秒触水，低水位的落点距岩脚朝海 2.79 m。 |
| 高速飞沫 | 固定机位中，出生前可见 0 像素，喷出后 72 像素，回落时 51 像素。横风改变了 108 个像素。 |
| 落水后的白沫 | 在双缓冲的测试水域中，回溅额外注入的泡膜量为 11.339，11 秒后仍余 1.969。 |
| 泡孔侵蚀 | 固定纹理位置，密度从 0.90 降至 0.45、0.08，泡壁覆盖由 100% 降至 80.1%、26.6%。 |
| 逐帧输运开销 | RTX 4060 Laptop、D3D12、800 × 450 主窗口、60 FPS 固定步进，360 帧交替写入两个 192² 目标，各 180 次。仅泡沫输运的 GPU 中位耗时为 0.085 ms，P95 为 0.091 ms。[计时夹具](../../tests/ShoreFoamGpuTiming.gd) |

Vulkan 与 D3D12 的全分、半分像素回归均通过。Vulkan 夹具退出时仍报告一个未释放的 StorageBuffer，之前的岩岸回归日志已有同样的告警。
