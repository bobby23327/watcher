# 破浪飞沫

| 派工项 | 约定 |
| --- | --- |
| 负责人 | spray |
| 分支与起始提交 | `codex/breaking-spindrift`，`ea7586f` |
| 可写范围 | `world/weather/spindrift*`、本记录 |
| 依赖 | 水面高度、水平轨道位移和破浪判定来自海面共享函数。海洋协调者装配节点并传入活动相机、水面材质和遮蔽状态。 |

## 目标与验收

观察者附近的浪尖持续向空气中释放飞沫。水滴在风力、阻力和重力下运动，落回水面时消退。验证三种海况、实例隔离、实际 GPU 发射位置和运行成本。

## 交接记录

`spindrift.tscn` 使用 4096 个 GPU 槽位，在观察者前方约 51 米的扇区内按阵风成簇选择候选点。运动着色器按实际网格分辨率采样当前水体质点，通过水面共用的面积压缩、浪前坡度和浪高判定后，才从位移后的浪冠释放水滴。粒子以水体轨道速度起步，随后受风阻和重力作用，下降时跟踪脚下波面。发射节点的水面输入、遮蔽和可见状态通过 `update_from(observer, water, sheltered)` 更新。

固定 60 Hz 积分，关闭跨帧变换插值。复用槽位时插值会将前一颗水滴的位置混入新水滴的出生位置。D3D12 浮点水面查询和实际可绘制粒子的出生帧对照覆盖黄昏、暴雨、静海和再起暴雨，共观测到 462 次新发射。全部满足破浪阈值，出生点与预设 4.5 厘米水线偏移之差均小于 3.5 厘米。30 帧样本中黄昏每帧平均约 43 个活动粒子，暴雨约 238 至 253 个，静海为零。两个场景实例分别切换海况，遮蔽、高空和远离岛区时停算均通过。整岛冒烟测试零失败。

Godot 4.7.2、RTX 4060，640 × 360 独立视口同步计时。开关飞沫交替三轮，每轮计 300 帧。各轮关闭时整帧均值为 0.95 毫秒，开启时为 0.99 至 1.53 毫秒，三轮中位数相差 0.04 毫秒。这里测量飞沫组件，完整场景的帧耗由集成者复测。

## 浪尖水珠与细雾

[巡视特效实拍对照](../media/patrol-particle-comparison.mp4)依次展示浪尖、木桥和呼气。左右两列分别为调整前后，上方保留原机位，下方放大同一片区域。岸边两次录制使用相同的波况、机位和粒子种子。木桥两次录制中的随机雨点和闪电时刻有所不同。

同一处破浪可以甩出水珠，也可以被横风撕成细雾。水珠继承浪面的速度，沿短弧落回水面。细雾受风阻更大，在浪冠的短暂上升气流中展开，顺着风向拉长、变淡。风速低于 2 m/s 时仅释放水珠；风速达到 12 m/s 时，细雾所占比例从干燥天气的 44% 连续升至暴雨的 53%。局部雨量也提高破浪处的发射概率。两者共用原来的 4096 个 GPU 槽位和水面接触检测。

录制这段历史对照时，水珠的弧面参与实时光照，每缕细雾从 [256 × 80 透明飞沫纹理](../../world/weather/spindrift_mist.png) 中选取不同宽度的片段，两端逐渐变透明。材质根据雾龄改变宽度和透光感。原始轮廓由内置 ImageGen 生成，裁去透明留白，缩小后为远处的浪尖生成 mipmaps。

[飞沫渲染回归](../../tests/SpindriftRender.gd)在真实海面以 18 m/s 横风运行，两次读取同一批冻结粒子，核对正式材质和粒子类别。上述纹理版在 Godot 4.7.2、D3D12 Forward+ 的 960 × 600 诊断机位中，仅属水珠、仅属细雾的可见像素峰值分别为 22 和 7,066。切换到异常静海后停止发射，画面归零。

```shell
godot --rendering-method forward_plus --rendering-driver d3d12 --fixed-fps 60 --path . --script res://tests/SpindriftRender.gd
```

<details>
<summary>细雾原图的生成提示词</summary>

> SQUARE 1:1 format, square texture, 1024 x 1024. Game VFX, one whisper-thin filament of windblown ocean aerosol on actual transparent alpha. A small ragged tuft of extremely fine mist moving from left to right floats in the very center of a square canvas, with empty transparent space for a full quarter of the image above and below and ample margin on the left and right. High-speed macro photography of an almost invisible fragmented wisp of sea spray. The shape is wispy rather than a thick cloud: scattered delicate filaments, organic cracks through the center, just one denser translucent curl on the upwind side, then a thread that dissolves downwind. Tiny atomized specks barely resolved. Globally sparse faded watercolor-like opacity in actual alpha, neutral white density, no background color, no ground, no wave, no splash base, no clouds, no thick white foam, no smoke puffs, no droplets with specular highlights, no text. Only the center area of the square is occupied by the wisp. Square output canvas.

</details>

## 海上飞沫的三维厚度

浪尖飞沫沿用原有的发射判定、飞行和重入水面时机。每团细雾在粒子的三维速度坐标系内扩大，长轴贴着横风。着色器只在局部包围盒覆盖的像素求视线与椭球的交段，遇到岩石或船体时用场景深度截短光程。沿可见段取四个共享三维云噪声样本，通过消光计算水雾的不透明度。雾团中部较厚，掠过外缘时自然变透。[飞沫绘制](../../world/weather/spindrift_draw.gdshader)

一颗弹道粒子承载三颗错开前后、横向和竖向位置的小水珠。着色器解析求最近球面及其法线，采用实际交点做深度测试与光照。远处水珠的投影依据像素足迹平滑，扩大覆盖时按面积降低强度。水珠与水雾共用原有粒子池、日照和本站天光。[粒子场景](../../world/weather/spindrift.tscn)

飞沫渲染回归除检查真实浪尖上的水珠、细雾和静海以外，还将实体遮挡物分别放在单团细雾的后方、中部和前方，从两个角度读回可见散射。在雾团中部的遮挡物只截去后半段光程。[渲染回归](../../tests/SpindriftRender.gd)
