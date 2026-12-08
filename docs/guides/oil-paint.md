# 厚涂材质、屏幕油画和显示

材质层决定物体表面的颜料和受光，屏幕油画在三维透明绘制后处理场景，显示层再处理辉光、色调映射与暗部颗粒。整体顺序见[渲染链路](../rendering.md)。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [BakeImpasto](../../world/materials/BakeImpasto.cs) · [OilPaintEffect](../../world/materials/oil_paint/OilPaintEffect.cs) · [OilPaintProfile](../../world/materials/oil_paint/OilPaintProfile.cs) · [MaritimeDisplayCurve](../../world/lighting/hdr/MaritimeDisplayCurve.cs) |
| 主要代码目录 | `world/materials/` · `world/materials/oil_paint/` · `world/lighting/hdr/` · `game/debug/render/OilPaintPanel.cs` |
| 关联专题 | [渲染链路](../rendering.md) · [灯塔与体积光](lighting.md) · [岛体与资产](assets.md) |
| 任务与决策索引 | [画面、灯塔与镜头任务](../tasks/index/rendering.md) · [昼夜与油画材质](../tasks/nordic-light.md) · [锚定笔触与高光保护](../tasks/daylight-paint.md) |

## 随物体受光的厚涂材质

普通模型随场景入树时由 `ModelPaint` 自动接入。直接运行一个新建的模型场景也会经过同一入口。实体的粗笔和短笔改变底色及法线，太阳、点光源与投影阴影决定各笔面的明暗；转动模型时，笔触跟随表面。用模型局部坐标投影未蒙皮的表面，有蒙皮和 UV 的表面则用 UV 锚定笔触。巡视的 `F4` 开关控制屏幕油画，关掉后可以单看材质受光。[运行入口](../../world/materials/model_paint/ModelPaint.cs) · [笔触算法](../../world/materials/model_paint/brush_planes.gdshaderinc)

美术需要手动指定笔宽或在材质检查器中预览时，新建 ShaderMaterial 并选择 `model_paint.gdshader`。可设置底色、色图、粗糙度、金属度、笔触大小和强度。特殊材质可以在自己的 spatial shader 中声明 `MODEL_SURFACE_PAINT` 后自行调用同一套笔触程序；石拱、雨衣等已调好的材质以 `PAINTED_FORM_LIGHT` 标识已有受光。自动接入识别这两个标志。自发光图标、折射和屏幕读回等特效沿用自己的着色。[可直接使用的 Shader](../../world/materials/model_paint/model_paint.gdshader) · [着色程序组合](../../world/materials/model_paint/ModelPaintShaderSource.cs)

自动接入覆盖 MeshInstance3D 的空材质槽、原网格材质、逐面覆盖，以及 MultiMeshInstance3D。材质对象保留原有身份，可以在游戏里继续换贴图、调颜色和改变粗糙度。同配置共享着色程序。依赖独立透明合成的水幕或飞沫可在自己的空间着色程序中声明 `MODEL_PAINT_OPTICAL` 以保留原光学计算。标准材质的高级光学和特殊绘制组合由适配器检查。[运行时绑定](../../world/materials/model_paint/ModelPaintBinding.cs) · [标准材质适配和边界](../../world/materials/model_paint/ModelPaintStandard.cs)

`ModelPaint` 每帧最多处理 32 项初绑、轮询 32 项已跟踪几何，并回收 1 项待退役材质。已在场景树中可见的几何优先进入初绑队列。[分帧处理](../../world/materials/model_paint/ModelPaint.cs)

未开启模板测试的标准材质在退出彩绘时，通过两个共用着色代码的模板比较键恢复原生着色器。场景流送可以沿用原剔除方向的原生缓存。 [运行时恢复](../../world/materials/model_paint/ModelPaintBinding.cs)

当前供 D3D12 导出烘焙的二进制清单中，`runtime_shader_programs.scn` 从 150 个源着色器登记 205 项程序，`voyage_shader_programs.scn` 登记 22 项。[运行时清单](../../world/materials/runtime_shader_programs.scn) · [航行清单](../../world/voyage/pipeline_preparation/voyage_shader_programs.scn) · [烘焙自检](d3d12-shader-baking.md)

- **纹理烘焙**：`BakeImpasto` 用固定种子生成 512² 可平铺的 `impasto.png`。R、G 储存两方向颜料坡度，B 储存堆积高度权重，A 储存相邻笔触冷暖权重。烘焙起伏尺度 3.2 mm，材质默认每 1.6 m 平铺一次。着色器按表面朝向在三坐标平面采样加权，把坡度变换为受光法线扰动，并用颜料权重形成冷暖并置；部分材质按笔触高度调节粗糙度、腐蚀或盐层。[纹理烘焙](../../world/materials/BakeImpasto.cs) · [三平面采样](../../world/materials/impasto.gdshaderinc)
- 塔墙以 5.4 m、玄武岩以 13.6 m 平铺粗笔触，WATCH 石灰岩结合沿倾斜沉积层的非周期色块和 18 m、3.8 m 两档矿物色图。导入的混凝土、金属、胡桃木和织物按模型局部尺度取色。船体和舵轮用自身坐标，守塔人的皮革用模型记录的手套静止姿态坐标。纹理通过 mipmap 在远处逐步合并。[石灰岩](../../world/island/window_station/limestone_surface.gdshaderinc) · [颜料母版](../../world/materials/painted_finish.gdshader) · [船艇笔触](../../game/voyage/boat/launch_brush.gdshaderinc) · [衣物与手套](../../game/keeper/keeper_finish.gdshader)
- 实体材质在引入 `solar_land_light` 前声明 `PAINTED_FORM_LIGHT`，在 fragment 内、调用 `land_sky_fill` 前赋值 `painted_form_strength`（0–1）。该权重控制直射漫反射的明暗分组和日间天光的冷色。金属与湿面继续按各自的粗糙度计算高光和清漆反射，石拱的天空可见度进一步限制洞内照度。正式巡视内的陆地、船和玩家共用所属站点的云影投影。[材质受光](../../world/materials/painted_form.gdshaderinc) · [光源和云影](../../world/weather/solar_land_light.gdshaderinc) · [实机验收](../tasks/painted-coastal-forms.md)

## 透明绘制后的油画合成

`OilPaintEffect` 请求已解析的场景颜色和深度，按内部渲染尺寸运行 GPU compute。它保留一张 RGBA16F 原始场景颜色防止邻域采样读到已处理像素，用逆投影从 Reverse-Z 恢复视空间深度，以 `sqrt` 变换非负线性 RGB 后做颜料计算，最后平方回线性空间并按保护权重混回原色。边缘判断依赖当帧构图、画面亮度和深度缓冲。[合成回调](../../world/materials/oil_paint/OilPaintEffect.cs) · [主着色器](../../world/materials/oil_paint/oil_paint.glsl)

合成器在首次需要四象限统计时，根据实际半径创建对应的计算管线。小半径融合核和大半径横纵核各自创建并复用，首次切换到对应半径时包含管线创建时间。管线和采样器随合成器在渲染线程释放。[管线所有者](../../world/materials/oil_paint/OilPaintGpu.cs)

每个视口按当前算法保留画面快照、粗笔统计、细笔统计和横向中间纹理。关闭滤镜或切换算法、笔刷半径后，下一次合成释放停用的纹理。灯塔远光和夜间明暗适配继续使用自己的合成资源。[合成纹理生命周期](../../world/materials/oil_paint/OilPaintEffect.cs)

### 三种算法路径

| 算法 | 采样与选色 | 画面表现与计算路径 |
| --- | --- | --- |
| 四象限色块，`Kuwahara` | 以像素为公共角构造四个矩形，统计 RGB 均值、RGB 总方差和深度区间。轮廓保护先估计中心像素所在斜面的深度范围，象限越界越多可信度越低；用方差倒数幂与深度可信度连续加权，归一化总覆盖取四象限最高可信度，剩余权重保留中心色，形体明暗仍按深度可信度混合。[四色块计算](../../world/materials/oil_paint/oil_paint.glsl) | 参考半径乘内部高度除以 1,080 四舍五入为实际像素（最大 96）。实际半径 **≤ 10 px** 时一个共享内存计算同时生成原始快照和统计量（覆盖 4K 日常薄涂）；**> 10 px** 时先复制画面再分横、纵两步求统计。[像素半径](../../world/materials/oil_paint/OilPaintEffect.cs) · [小半径核](../../world/materials/oil_paint/quadrant_tile.glsl) · [大半径核](../../world/materials/oil_paint/quadrant_moments.glsl) |
| 随形笔触，`Directional` | 用邻域明度梯度估计轮廓切线，和指定铺笔角混合。沿拉长笔触轴围绕中心取 12 个对称样点，色差越大或深度越不连续权重越低，按 `fusion` 混合中心色和加权均值。[随形采样](../../world/materials/oil_paint/oil_paint.glsl) | 长宽比、循边和跨色容差直接决定笔刷形状。半径随内部高度相对 1,080 px 连续缩放，画布刀痕也用此尺度。[像素缩放](../../world/materials/oil_paint/oil_paint.glsl) |
| 随形色块，`SurfacePigment` | 沿明暗轮廓取色，用深度重建表面位置和切面；三个世界投影按切面方向混合，以颜料笔触切分明暗交界。 | 天空用四个低采样区域概括云形并跳过实体；海面色块沿浪面深度和已有反光形成。[表面和天空取色](../../world/materials/oil_paint/oil_paint.glsl) |

三种算法共用对数明度分阶、亮度梯度暗边、饱和和冷暖调节。Kuwahara 以象限均色为底，按表面颜料纹理错开色阶交界，在有深度支持的中亮调布置冷暖色和刀痕起伏。实体笔触按世界位置和深度求得的表面方向投影，天空笔触按观察的世界方向投影。远雾控制作用于远处实体，在天空随离地平线角度渐退。三套 Kuwahara 预设 `ProjectDefault`、`Everyday`、`Landscape` 的亚麻布纹默认均为 0，已有配置可指定其他值。形体权重保留明暗，距离和高光限制混入量。分屏左侧显示场景材质、光照及后续显示处理。[预设参数](../../world/materials/oil_paint/OilPaintProfile.cs) · [颜色、纹理与保护](../../world/materials/oil_paint/oil_paint.glsl)

四象限天空路径复用轮廓梯度的四个对称取样，在中心亮度与邻域都支持时，把小尺度的亮度差补入颜料色块。天空路径采用更收紧的象限柔化与融合系数（`SKY_QUADRANT_SOFTNESS = 0.12`、`SKY_QUADRANT_FUSION = 0.42`），避免在云缘叠加二次盒状模糊；全象限的深度可信度限制补偿，较强的分色设置会平滑天空象限权重和色阶过渡。方向锚定的笔触、颜料色彩和近地平线的远雾共同保留绘画感。[天空明暗](../../world/materials/oil_paint/oil_paint.glsl) · [实机画质与慢转镜](../tasks/cloud-render-replay.md#巡视机位的四象限远云清晰度)

### 油画预设

`高光保护` 会在细笔和粗笔结果合成后恢复被削弱的窄亮纹。合成器只对亮度确有下降的候选像素检查相邻颜色和深度，依照两侧亮度及深度连续性将原始 HDR 色混回。船边碎光、近岸白沫和星点可共享此路径。随包的 Release 预设使用饱和度 1.20、中性冷暖和 0.85 的高光保护。[高光保留](../../world/materials/oil_paint/paint_finish.gdshaderinc) · [Release 预设](../../world/materials/oil_paint/release-default.cfg)

每次进入巡视时，`IslandVisit` 在首帧前读取 `user://oil-paint.cfg`。成功读取后使用其中的算法和参数，面板显示「自定义」。本机配置缺失或损坏时，编辑器与 Debug 恢复到内置 `ProjectDefault`，Release 读取包内四象限预设，采用 1080p 参考高度下固定 6 px 的笔触。损坏时显式记录路径和错误后恢复。Release 包内预设读取失败则抛出异常。[访问初始化](../../game/IslandVisit.cs) · [Release 预设](../../world/materials/oil_paint/release-default.cfg) · [Windows 导出](voyage.md#导出预设)

Debug 巡视按 `F3` 打开控制台渲染页，可在该页切换灰阶。按 `F4` 开关滤镜，分屏可拖动分界线。面板提供 6 套预设、3 种算法与 24 个标量参数。「保存此组」把算法和参数写入本机，供下次进入时自动加载。「读回」载入上次保存的配置，「恢复项目默认」将当前参数切回内置四象限预设，再次保存后更新本机配置。[参数与存档](../../world/materials/oil_paint/OilPaintProfile.cs) · [控制面板](../../game/debug/render/OilPaintPanel.cs)

| 预设 | 算法 | 强度 / 1080p 参考半径 | 定位与特点 |
| --- | --- | --- | --- |
| **项目默认** `ProjectDefault` | `Kuwahara` | `1.00` / `2–5 px` | 镜头深度 2 m 内用细笔触，2–11 m 平滑过渡到 5 px。饱和度 1.22，色温偏移 0，保留岩面明暗、轮廓、云缘高光和远雾层次。 |
| **日常薄涂** `Everyday` | `Kuwahara` | `0.44` / `5 px` | 10 px 融合统计核覆盖至 4K；默认关闭布纹 |
| **随形厚涂** `PaintedForm` | `SurfacePigment` | 参考半径 36 px | 近景保护 2 m、随后 9 m 渐入；沿表面切面切分明暗与云海色块 |
| **参考图 · 空间色块** `Landscape` | `Kuwahara` | `0.88` / `12 px` | 启用 10 阶明度、较高分色与并置色差，开启「绘画空间层次」`0.90` |
| **干刷厚涂** `Bristle` | `Directional` | `0.81` / `9 px` | 随形方向性笔刷 |
| **宽刮刀** `Knife` | `Directional` | `0.96` / `21 px` | 宽大硬朗刀触 |

项目默认按镜头深度在两套四象限结果之间做线性光混合。两套实际半径都在 10 px 以内时，共用一次场景取样和工作组内的行统计空间。细笔触统计覆盖含有 11 m 内像素的工作组及其采样边缘，开启轮廓深度保护时才计算两套深度区间。该预设的「笔触半径」调节远端半径，远端换算后不大于细笔触半径时使用单一窗口。保存此预设会写入 `depth_brush` 标记，缺少标记的本机配置按原有的固定半径加载。[统计派发](../../world/materials/oil_paint/OilPaintEffect.cs) · [双半径统计](../../world/materials/oil_paint/quadrant_windows.gdshaderinc) · [深度混合](../../world/materials/oil_paint/oil_paint.glsl)

| 参数组 | 日常薄涂参数 | 主要影响 |
| --- | --- | --- |
| 总强度 | `0.44` | 从原始三维场景颜色混入处理结果的全局权重。设为 0 时跳过绘制派发。 |
| 笔触 | 1080p 参考半径 `5 px`，长宽比 `3`，角度 `−26°`，循边 `0.80`，融合 `0.65`，色差容差 `0.07` | 参考半径允许 0–48。长宽比、循边和色差容差用于随形模式；Kuwahara 下铺笔角转动表面及天空笔触，方块采样方向固定。 |
| 颜料 | 暗边 `0.23`、明度色阶 `22`、分色 `0.20`、饱和 `1.03`、冷暖 `0.00` | 调整体分色和轮廓刻画。明度色阶允许 2–128。 |
| 表面 | 纹理尺度 `155`、刀痕 `0.48`、并置色差 `0.18`、布纹 `0` | Kuwahara 纹理尺度控制空间笔触大小，并置色差影响色阶边缘及同色带冷暖。 |
| 空间与高光保护 | 前 `5 m` 保护，其后 `18 m` 渐入；深度轮廓 `0.88`、形体 `0.48`、高光 `0.78`、远雾 `0.64`、远雾距离 `220 m` | 近处设备、细柱、强光和远雾因保护权重保持层次；透明层判断受底层深度及深度写入方式影响。 |

- **绘画空间层次（`Landscape` 0.90）**：缺少该项的旧配置按 `0` 加载。实体在 5–19 m 过渡区更早归色并逐步加强色阶切分与厚涂；连续表面暗部用较软方差权重，深度断层仍以可信度排除越界象限；笔脊和冷暖并置偏向亮面转折，孤立碎光柔混回原色；空气透视在 24–115 m 渐入，天空沿用方向锚定的宽淡笔触，全部复用象限统计与合成派发。[空间调色与笔触](../../world/materials/oil_paint/oil_paint.glsl) · [深度与笔触回归](../../tests/OilPaint.cs)

[同一机位的原画与空间色块预设](../media/oil-paint-comparison.jpg)

## 景深、色调映射和暗部颗粒

- **镜头远焦与局部环境**。远焦虚化从 300 m 开始，在接下来的 300 m 内渐入，虚化量为 0.003（减轻远处云缘的额外景深软化）。空气透视承担岸崖、塔身和港口近中景的距离层次。SSAO 半径 0.78、强度 1.15、幂 1.25、直射影响 0.18，SSR 参与屏幕空间反射。 [环境参数](../../world/weather/sky.tscn)
- 查看胸挂、驾驶台或抬起望远镜时，玩家相机在原生景深中短暂把焦点移向手边。望远镜贴眼后拓宽清晰范围，使近浮标和远岛均可观察。结束查看后恢复环境的远焦。玩家离开遮蔽处时较快降低曝光，进入暗处后较慢恢复增益。近距离直视转动的菲涅尔透镜也影响曝光。镜头稳定模式恢复环境属性，闪光减弱关闭直视灯口的附加曝光响应。[玩家镜头曝光与景深](../../game/PatrolPlayer.LensPresentation.cs)
- **高亮输出与 SDR/HDR**：场景线性多尺度 Glow（Mix 0.08，Bloom 0.30，开启归一化，输入亮度上限 128）之后进入色调映射，保留灯塔光晕同时避免明亮云缘起雾晕散。SDR 使用 ACES 与一维 `PigmentLUT`（暗部偏冷、高端略暖）；窗口实际启用 HDR 时切 AgX 并关闭 SDR 颜色校正；HDR 2D 提供线性高动态范围 Canvas 缓冲，实际输出由窗口、系统与屏幕协商。[显示曲线](../../world/lighting/hdr/MaritimeDisplayCurve.cs) · [环境参数](../../world/weather/sky.tscn) · [HDR 回归](../tasks/beacon-hdr.md)
- **暗部颗粒与灰阶**：`ShadowGrain` 读当前屏幕图像，用固定像素哈希生成细颗粒并折回线性缓冲，主要覆盖显示值约 0.012–0.40 的暗区。灰阶模式用 Rec.709 权重计算亮度，可原位对照海面、崖壁、远雾和灯芯的明度关系。[暗部颗粒](../../world/materials/shadow_grain.gdshader) · [明度参考帧](../tasks/nordic-light.md#画面验收)

## 回归

固定机位、岛时和环境倍率，用分屏、`F4` 和渲染页的灰阶开关分别比较同帧油画、原始受光及灰阶。测试需要 Forward+，运行方式见[构建与验证](../validation.md)。

| 现象 | 用例与记录 |
| --- | --- |
| 混合、近景保护、深度笔触、实体剪影、存档 | [OilPaint](../../tests/OilPaint.cs) · [软权重与参考尺度](../tasks/oil-paint-soft-scale.md) |
| 本机油画配置损坏后的默认预设恢复 | [Wave1BRegressionTest](../../tests/Wave1BRegressionTest.cs) |
| 模型厚涂初绑预算、流送后共享材质回收与预绘程序驻留 | [Wave2DIslandLightingTest](../../tests/Wave2DIslandLightingTest.cs) · [VoyageModelPaintRetentionTest](../../tests/VoyageModelPaintRetentionTest.cs) |
| 不同分辨率、10 px 融合边界 | [OilPaintTile](../../tests/OilPaintTile.gd) · [画面与计时对照](../tasks/oil-paint-tile-10.md) |
| 带黑心的模型边缘白闪 | [MsaaEdgeRadiance](../../tests/MsaaEdgeRadiance.gd) 读回辉光前场景颜色。旧故障在油画前已产生非有限值，检查[屋檐径流材质](../../world/weather/rain_surfaces/runoff_curtain.gdshader)与林地、羽毛颜料处理。[修复记录](../tasks/msaa-edge-radiance.md) |
| 线性亮度和 SDR/HDR 切换 | [BeaconHdr](../../tests/BeaconHdr.cs) · [实测口径](../tasks/beacon-hdr.md) |

其它验证见[画面任务索引](../tasks/index/rendering.md)。

在远景和混合景深测试板上可用 [OilPaintDepthTiming](../../tests/OilPaintDepthTiming.gd) 复测固定 4 px、固定 5 px 和深度过渡的 GPU 开销。三种配置使用同一份合成器与预设参数，时间戳包住整个油画合成回调。

2026-11-27 在 RTX 4060 Laptop、D3D12 Forward+、原生 1920×1080、2× MSAA 下复测两轮。每个场景和配置合计 576 帧，表中为 P50 / P95，单位 ms。

| 测试板 | 固定 4 px | 固定 5 px | 深度过渡 |
| --- | ---: | ---: | ---: |
| 远景 | 2.03 / 2.97 | 2.04 / 2.97 | 2.09 / 3.03 |
| 混合景深 | 2.07 / 3.13 | 2.12 / 3.08 | 3.11 / 4.45 |

双半径统计优化沿用同一硬件、渲染参数和测试板。在同一进程按初版、优化版、优化版、初版交替采样，每个场景和配置各 576 帧。相对固定 5 px 的增量按各版本的 P50 对照计算。

| 测试板 | 初版 P50 / P95 | 优化版 P50 / P95 | 相对固定 5 px 的 P50 增量 |
| --- | ---: | ---: | ---: |
| 远景 | 0.72 / 2.07 ms | 0.65 / 2.66 ms | +0.07 → +0.09 ms |
| 混合景深 | 0.93 / 3.28 ms | 0.79 / 2.68 ms | +0.32 → +0.17 ms |

两组配对中的远景和混合景深冻结帧，RGB16F 像素逐字节一致。分段诊断将初版的写回固定在 5 px，只保留额外细笔触统计，在混合景深下该统计贡献约 0.22 ms。[双半径统计数值回归](../../tests/OilPaintTile.gd)

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 --audio-driver Dummy --fixed-fps 60 --disable-vsync --script res://tests/OilPaintDepthTiming.gd '--' depth_brush 144 timing everyday res://.godot/oil-paint-depth-timing
```
