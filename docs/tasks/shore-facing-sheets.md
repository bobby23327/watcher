# 岩岸水帘的观察方向与碎浪素材

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 浪击渲染集成、碎浪素材、巡视环绕回归 |
| 分支与起始提交 | `915d329`。素材在 `codex/shore-spray-library` 制作，机位与回归在 `codex/shore-view-regression` 开发，在 `main` 集成。 |
| 可写范围 | 岩岸飞沫材质、数组纹理、浪击专项回归和专题说明 |
| 依赖 | 使用原有 FLIP 水柱、动态浪舌轮廓、六向照明和撞击历史 |
| 状态 | 已验收 |

## 目标与验收

从岸边移到浪击点侧面时，玩家仍能看见水帘上卷和撕裂的轮廓。透视相机按浪内锚点朝向镜头，正交相机使用视轴。宽水帘以烘焙浪唇内的一点为转轴，仰俯和侧看时按厚度收短投影。撞岩位置、水核运动与落水时刻沿用原来的海岸坐标。[朝向计算](../../world/weather/shore_impact/coastal_spray_facing.gdshaderinc)

## 六种碎浪

数组层从 0 到 5 依次是碎浪扇、迎浪白冠、侧风长羽、低薄碎舌、穿孔水帘和回落断丝。首层沿用原图，后五层用内置 ImageGen 分别生成。每张保留独立透明边缘，两片浪冠飞沫按撞击选取不同层，观察方向和浪龄不参与选层。[材质预览](../media/shore-spray-shapes.jpg) · [运行时纹理](../../world/weather/shore_impact/art/crest_lace_variants.png)

五种新增形态共用以下提示词，按形态分别补入三束高度不同的上冲白冠、单侧剥离的长风羽、宽约高三倍的薄浪唇、带大开孔的拱形水帘、从泡脊垂落的分岔液丝。风羽重制时另指定水滴之间完全透明。

> Photorealistic high-speed coastal photograph of one isolated fragment of a breaking seawater crest, a 3:2 landscape RGBA VFX sprite for a realistic ocean game. True transparent background through holes and between drops. Soft flat overcast daylight, salt-white aerated foam, subtle translucent cool grey-green water, detailed liquid surface, realistic surface tension, fine individual droplets. Show the whole airborne form centered and occupying the middle 80 percent of frame with breathing room on every side. No ocean surface, waterline, rocks, horizon, labels or shadow.

## 交接记录

[ShoreSheetOrbit](../../tests/ShoreSheetOrbit.gd) 在透视相机前冻结同一层主帘，水平每 5° 采一帧、绕行 360°，另沿垂直半圆越过天顶。覆盖面积按相对背景的亮度差计算。相邻轮廓使用交集像素除以并集像素来检查连续性。[ShoreVolumeRender](../../tests/ShoreVolumeRender.gd) 另查两档分辨率的岩壁遮挡、贴水根部和同一击的飞沫选层。

在 D3D12 环境运行 `ShoreSprayViewTest.cs '--' --capture-orbit` 可从正式巡视场景选取强浪，冻结波钟，录制 120 帧。水平角从正面到左右各 78°，最高俯角 58°。对照两次都取岛岸局部坐标（−42.76，47.86）处的同一击，冲量 3.27 m，浪龄 1.667 秒。[四秒实景对照](../media/shore-spray-facing-orbit.webp) · [实景机位](../../tests/ShoreSprayViewTest.cs)

下表是独立主帘的实测，帧宽 256、高 192。全分与半分分别使用各自的生产材质。两种图形后端均通过绕行、光照、贴水和岩壁遮挡回归。

| 指标 | 旧版全分 | 本次全分 | 旧版半分 | 本次半分 |
| --- | ---: | ---: | ---: | ---: |
| 正侧面可见面积 / 正面可见面积 | 3.8% | 80.0% | 3.7% | 79.6% |
| 水平绕行相邻轮廓最小交并比 | 0.133 | 0.897 | 0.133 | 0.896 |
| 穿越天顶相邻轮廓最小交并比 | 0.355 | 0.562 | 0.355 | 0.562 |
