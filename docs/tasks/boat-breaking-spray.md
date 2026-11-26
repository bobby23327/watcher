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
