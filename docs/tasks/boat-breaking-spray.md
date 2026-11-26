# 巡检艇破浪和越浪水花

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 集成和素材由主 agent 负责，船舷水花、越浪镜头和图形回归各由一位子 agent 负责 |
| 分支与起始提交 | `codex/boat-breaking-spray`、`codex/boat-crest-splash`、`codex/boat-spray-qa` 从 `43c83a4` 开始 |
| 可写范围 | 船只和航行场景、船只特效与图集、专用测试以及对应航行文档 |
| 依赖 | 船舷和驾驶镜头共用海面采样。集成后使用 Godot Forward+ 对照图像 |
| 状态 | 已落地 |

## 目标与验收

- 航行时船舷两侧能看到贴水泡沫和不同高度的水花。靠泊或停车后水花停止发射，已有泡沫自然淡出。
- 浪峰越过视点时白沫短暂掩盖水面交界，先后可见水雾、细水束和大水珠。离开驾驶席或切换镜头后即刻清除。
- 所有图集采用相同的冷灰蓝和淡白色。保留透明度，把每格四边留出 16 像素间距供 GPU 过滤。

## 生图素材

使用内置 ImageGen 分两次生成。每张图分成四格并打包为 1024 × 1024 的透明图集。[船舷图集](../../game/voyage/boat/spray/boat_broadsides.png) · [视点图集](../../game/voyage/boat/spray/boat_crest.png)

```text
Use case stylized-concept. Production game transparent RGBA sprite sheet for a North Atlantic workboat cutting rough water, subtle thick oil-painted realism, physically shaped surf, hand-painted natural sea foam. Square image with EXACT four isolated sprite clusters centered independently in the four quadrants of a 2x2 equal grid, ~12% clear padding at every cell edge, all quadrants separated by pure transparency. TOP LEFT a crisp crest fan of seawater rising from low left and opening diagonally toward upper right like a broken curved sail with individual foam flecks. TOP RIGHT narrow swept outward marine jet and several torn streaks pointing up and right. BOTTOM LEFT a flat oblong patch of lacy churning whitewater foam seen from above, frayed perimeter with translucent holes. BOTTOM RIGHT a loose elongated fan of distinct irregular beads/flecks of water, small closely spaced bright highlights around a direction, separated by transparent pixels. Consistent icy off-white blue-gray palette with soft pewter mids and chalk highlights, foam emissive-looking but no glow, natural tonal detail and some partially transparent thinner edges. Entire background truly transparent alpha. No other objects, no ground, no black backdrop, no checkerboard graphic, no labels, no ocean panorama, no visible grid lines. Maximize usable cropped sprites in each cell independently.

Use case stylized-concept. Production game square transparent RGBA sprite sheet of water spray near the camera during an overtopping North Atlantic storm wave, subtle thick oil-painted maritime realism, crisp natural seawater texture. EXACTLY four sprites centered inside the four equal quadrants of a 2x2 grid, clear transparent gutter about 12% of each cell at all four edges. TOP LEFT big dense asymmetric jagged foamy crest sheet, billowing irregular white foam core substantially covering middle of that quadrant, holes toward torn lacy edges and tendrils. TOP RIGHT subtle broad wispy blast of vapor and tiny droplets like spray lit by overcast sky with soft feathered edges and prismatic-free clean blue-gray palette. BOTTOM LEFT sweeping line of translucent water streaks and tiny bright beads from lower left toward upper right. BOTTOM RIGHT sparse individual curved big and medium drops with sharp edges, translucent cool gray body and uneven silvery highlights, varied droplet shapes. White-blue gray colors with muted slate mids, without glow. Background genuinely fully transparent everywhere outside isolated sprites. No backdrop, checkerboard pattern, cell border, grid lines, text, objects, horizon or scene, no smoke, no splatter paint.
```

## 交接记录

- 远航 D3D12 实测连续行船约 130 米后仍可见分层水花，覆盖倒车、停车和原点迁移。航行破浪最多每秒采样 80 个水柱，以两组 `MultiMesh` 提交贴水泡沫和空中水花。
- `BoatSprayRender` 在 Forward+ D3D12 以 640 × 360 验证两舷、表层与空中覆盖、受浪侧增强、越浪方向、退水和切换相机。越浪遮挡在持续浸没时仍会自行淡出。
- `SurveyBoatTest` 的浮力、操船和碰撞通过，`VoyageHullWaterlineTest` 的水线和贴边泡沫通过。`VoyagePatrol` 有一次在游泳回船时距梯子 2.14 米，超过 2.10 米交互距离。独立复跑通过 1,050 米完整航线和靠泊。

运行方式和代码入口见[群岛航行](../guides/voyage.md#回归)。返回[任务索引](README.md)。

## 船周越浪与水下白水

以 `4ff7cf7` 为起点，船周喷溅与驾驶镜头分别在 `codex/bow-spray-volumes` 和 `codex/crest-waterline-cover` 实现，主工作区负责素材打包、联动和回归。日常水花仍从两舷发出。确认浪峰越过眼点后，按八处的渲染浪高生成卷沫、水雾和贴水泡沫，涵盖整个船周。驾驶镜头的气泡和翻滚白水沿实际水线向下延伸。

内置 ImageGen 分两次生成的八种素材打包为两张 1024 × 1024 透明图集。卷沫和雾层用不同的世界空间位置、速度与高度绘制，以便观察靠近船首或船尾时的前后层次。[船周白水图集](../../game/voyage/boat/spray/boat_bow_volume.png) · [越浪体积图集](../../game/voyage/boat/spray/boat_crest_volume.png)

```text
Use case stylized-concept. Transparent RGBA game atlas of four grounded layered maritime spray elements, matching North Atlantic slate blue/ivory thick oil-painted realism with photographic fluid shapes. Symmetric 2x2 equal cell layout, distinct independent sprite in each cell, separated by ample transparent gutters, no labels. TL a compact curved breaker with a deep blue-gray translucent body and thick chalk white finely laced ridge, bow-view three-quarter profile. TR a torn, tall diagonal spray plume that rolls back, layered white ridges and near/far droplets with dark cool midtone foam. BL low flattened crescent of aged white water viewed from shallow overhead, irregular frothy branching edge with eddies and holes. BR a compact cloud of airborne white spray, soft veil behind sharp little cool white bubble flecks with distinct depths and no gray rectangle. Three-dimensional curl, shading from soft upper-left overcast sky. Four isolated assets on truly transparent alpha. No landscape, boats, checkered backgrounds or other textures.

Use case stylized-concept. Square RGBA game VFX atlas for a small workboat windscreen in a North Atlantic storm, four separated sprites in strict equal 2x2 grid with generous transparent gutters. Thick oil-painted realism, silvery off-white pushed whitewater with blue-gray shadows, rainlit storm diffuse lighting, tactile water with distinct thick ridges and thin translucent lace. TOP LEFT majestic asymmetrical tumbling front of opaque foamy seawater with hanging white filaments and blue-gray shaded cavities, irregular silhouette. TOP RIGHT long roughly horizontal narrow strip of submerged aerated seawater right beneath a breaking crest, with a very ragged milky top edge, blue-gray soft tapered bottom, small swirling bubbles and darker partly translucent gaps. BOTTOM LEFT a soft billowing cloud of cool blue-gray fine mist illuminated by scattered wave light, translucent ragged edges, some tiny near/far specks. BOTTOM RIGHT irregular sparse clusters of underwater bubbles and shattered strands of bright suspended seawater, varying sizes, dark blue-gray translucent bodies, sharp cool white rims. All sprites separated with transparent alpha, no printed checkerboard, no grid lines, no labels, no backdrops.
```

`BoatSprayRender` 在 D3D12 验证只在确认越浪后触发系缆船的船周喷溅，检查船首、两侧前舷、船尾与甲板遮挡。倾斜镜头的像素对照检查水线下约 5–17% 和 22–29% 画面高度的白水，并确认更深处的遮挡消退。浅浪谷之后的下一道浪可以再次触发。船体、船壳水线与 1,050 米完整航线一并通过回归。

## 三维越浪水帘

越浪时打开船体外侧的八边形海面开口。水帘沿边界逐段求取与渲染海面三角形的交点，连接浪顶与视点下方的闭合帘底。帘顶薄层搭接海面，材质复用越浪泡沫图集绘制下流水纹和卷沫。水位退下后关闭开口。常态两舷水花由船舷喷溅系统绘制。

Forward+ D3D12 通过船首、两舷和船尾的近接缝像素对照，检查波形变化、横摇船壳净空和垂直俯视时的帘底封闭。船壳水线、两舷飞沫与 **1,050 米**完整航线通过回归。

## 常驻水帘与浪边卷沫

驾驶中水帘持续贴着真实浪面。正常海面先写入深度，从上方盖住帘身，开口仅裁掉海面背面。常驻追踪复用上一处交点的海浪网格单元。各处卷沫在水帘外沿采样出生高度和外侧坡度，按局部上升速度发射，波谷侧逐渐停发。尺寸收窄的泡沫薄层沿浪边铺展，卷沫贴着帘顶扬起。

Forward+ D3D12 比对普通海况的画面，水下帘身存在时未出现采样像素差异。水线接触镜头时的预览、四向接缝、横摇净空和帘顶喷溅均通过。单侧来浪用例确认背浪侧保持清晰。
