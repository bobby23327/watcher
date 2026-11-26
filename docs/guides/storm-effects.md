# 风雨、飞沫与镜头

正式站点用风向深度图处理屋檐遮雨，近处雨墙与旋转灯束共享密度。玩家逆风、近雷声压、海面波纹和码头越顶的触发条件与观察点见[风暴反馈与港口通行](../tasks/storm-feedback-integration.md)。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [LayeredRain](../../world/weather/LayeredRain.cs) · [SurfaceRain](../../world/weather/rain_surfaces/SurfaceRain.cs) · [Surf](../../world/weather/Surf.cs) · [WindEffects](../../world/weather/wind/WindEffects.cs) · [CoastalSubmersion](../../world/weather/submersion/CoastalSubmersion.cs) · [PatrolStormOptics](../../game/storm_optics/PatrolStormOptics.cs) |
| 主要代码目录 | `world/weather/`（`rain_surfaces/`、`shore_impact/`、`wind/`、`submersion/`、`Spindrift.cs`）· `game/storm/` · `game/storm_optics/` · `game/breath_vapor/` |
| 关联专题 | [天气过程与采样](weather-runtime.md) · [海面、海岸与潮池](coast.md) · [渲染链路](../rendering.md) |
| 任务与决策索引 | [天气任务](../tasks/index/weather.md) · [海岸飞沫任务](../tasks/index/coast.md#飞沫) |

## 降雨、湿面与可见风

| 系统 | 触发、遮挡与画面结果 |
| --- | --- |
| 空中雨和远处雨带 | 中景及近景雨滴用 `GPUParticles3D`，下落速度叠加区域风，发射密度和对比随降雨量改变；近滴为世界坐标并随主镜头调整发射位置。远处以雾体雨幕和天空降水柱形成雨带，局部雷雨可只覆盖一段海岸。塔体及登记遮蔽区域限制雨的可见范围；异常静海另有悬停/倒向雨滴绘制路径。[雨层控制](../../world/weather/LayeredRain.cs) · [雨滴与远帘](../../world/weather/rain.tscn) · [静海雨粒子](../../world/weather/inverted_rain.tscn) |
| 落地雨与湿材质 | `SurfaceRain` 按受雨区域与站点遮蔽采样，驱动岩面、砖、金属、木、帆布等外表含水状态；材质按表面朝向、纹理、吸水性和湿度调颜色与粗糙度。雨溅实例与固定水洼环纹分开绘制，屋顶、檐口、墙面和脚边有不同响应。[雨面响应](../../world/weather/rain_surfaces/SurfaceRain.cs) · [半干湿材质](../../world/weather/rain_surfaces/rain_surface.gdshaderinc) · [雨溅](../../world/weather/rain_surfaces/RainSplashes.cs) |
| 可见风与环境动作 | `WindEffects` 绘制近处干刷状风线、远处风雾、草屑及羽片，受 5 × 5 局部风网格、地形障碍高度图、塔身和实时海面约束；近远默认 8–32 m 与 20–52 m，依当前镜头裁剪发射范围。草叶、树冠、绳索和布带通过各自的风接收器或着色器变形。[风线与风场](../../world/weather/wind/WindEffects.cs) · [地物风响应](../../world/weather/wind/SceneWind.cs) · [风线实景验证](../tasks/wind-ribbon-full-validation.md) |

## 拍岸飞沫与浪尖飞沫

| 系统 | 触发、计算与分辨率路径 |
| --- | --- |
| 拍岸体积感 | 测绘出的候选位置经 GPU 拍岸场判断时机，水柱、白沫补给和湿润共享撞击数据。水柱使用烘焙流体帧与受光法线，近岩处加尾流、遮挡和软边，风把水珠及薄雾拉向下风；沙湾白沫平推，陡礁更显垂直水柱，细桩偏低矮绕流。[GPU 拍岸](../../world/weather/shore_impact/coastal_impact.glsl) · [水柱材质](../../world/weather/shore_impact/coastal_spray_surface.gdshaderinc) |
| 浪尖飞沫 | `Spindrift` 从实时破浪面释放水珠和细雾。风暴中强风将部分雾沫沿风向拉成长尾；下坠够快的水珠碰到海面后，原槽位短暂续绘随浪升降的小溅花。两种效果共用原有粒子池和场景深度遮挡。[飞沫与回落](../../world/weather/spindrift_process.gdshader) · [渲染回归](../../tests/SpindriftRender.gd) |
| 飞沫分辨率 | 默认全分辨率直接画入主三维场景。半分辨率路径按观察相机汇集飞沫，在子视口取 HDR 和深度，用主场景深度感知合成后再进入油画。D3D12 使用固定 MultiMesh 绘制路径，其他支持后端可用 indirect；高覆盖与远景低覆盖耗时分布见专项记录。[模式入口](../../world/weather/Surf.cs) · [GPU 绘制](../../world/weather/shore_impact/CoastalSprayDraw.cs) · [半分辨率合成](../../world/weather/shore_impact/ShoreSprayResolveEffect.cs) · [画质回归](../tasks/shared-shore-spray.md) |

## 水线、湿膜与玩家风暴镜头

| 系统 | 触发、分辨率与相机交互 |
| --- | --- |
| 半浸没与水下镜头 | `CoastalSubmersion` 以实际水面高度判断浸没，水线附近在镜头近裁面四角取渲染波形；跨水线时用独立水下视图按四角深度合成。水下视图采用随深度和天气变化的散射背景与指数消光，排除空气粒子；捕获通常按源视口 0.75 缩放（上限 1,280 × 720）并复用镜头合成器。完全浸没时减少水上视口刷新，保留出水所需的雾状态。[浸没条件](../../world/weather/submersion/CoastalSubmersion.cs) · [水线捕获](../../world/weather/submersion/WaterlineView.cs) · [水下环境](../../world/weather/submersion/CoastalWaterOptics.cs) |
| 入水、出水湿膜 | `WetLens` 按近裁面四角深度绘制弯月和局部退水痕迹，入水速度控制卷入的气泡；160 × 90 历史图保存水膜、拖尾、珠头和入水扫线，局部厚度决定模糊半径。风速影响排干时间，切换相机清除残膜。[湿膜](../../world/weather/submersion/WetLens.cs) · [湿膜着色器](../../world/weather/submersion/wet_lens.gdshader) |
| 玩家暴雨镜头 | `PatrolStormOptics` 是正式巡视的 Canvas 叠层。GPU 维护上限 1,536 水珠和 4,096 水痕段，按雨量、重力和投影风向驱动附着、合并、下滑、再润湿和干燥；屏幕拷贝用于折射，薄膜、散射、径流与水珠批次分别渲染。水下或切换控制状态时由正式玩家控制路径重置这层水。[镜头控制](../../game/storm_optics/PatrolStormOptics.cs) · [水膜 compute](../../game/storm_optics/WetGlassGpu.cs) · [折射与水痕](../tasks/storm-optics.md) |
| 呼吸白汽与镜头运动 | 寒冷暴露产生贴近玩家的三维白汽，每次呼吸发出多团并随局部风、角色移动和环境采光扩散。走跑蹲伏改变视点，步态摆动、风压偏头、阵风 FOV 和望远镜缩放（全开约基础组合 FOV 的 0.40 倍）改变构图。相同机位对照应固定镜头姿态及运动状态。[呼吸白汽](../../game/breath_vapor/PatrolBreathVapor.cs) · [玩家视点](../../game/locomotion/PatrolView.cs) · [风暴镜头](../../game/storm/PatrolStorm.cs) |

## 回归

| 现象 | 用例 |
| --- | --- |
| 近中远雨、遮蔽、湿面与声场 | [LayeredRainTest](../../tests/LayeredRainTest.cs) · [RainSurfacePatrol](../../tests/RainSurfacePatrol.cs) · [StormRainIntegrationTest](../../tests/StormRainIntegrationTest.cs) · [StormAcousticsTest](../../tests/StormAcousticsTest.cs) |
| 放电、声压抵达与掠过镜头 | [StormLightningTest](../../tests/StormLightningTest.cs) · [ThunderPropagationTest](../../tests/ThunderPropagationTest.cs) · [StormFlashRendering](../../tests/StormFlashRendering.cs) |
| 风线、飞沫、码头越顶与遮挡边缘 | [WindRibbonRender](../../tests/WindRibbonRender.cs) · [SpindriftRender](../../tests/SpindriftRender.gd) · [OvertoppingTest](../../tests/OvertoppingTest.cs) · [ShoreSpraySharedViewTest](../../tests/ShoreSpraySharedViewTest.cs) · [ShoreSprayEdges](../../tests/ShoreSprayEdges.cs) |
| 雨镜、呼气白雾、贴水与快速进出水 | [PatrolStormOpticsRender](../../tests/PatrolStormOpticsRender.cs) · [BreathVaporRender](../../tests/BreathVaporRender.cs) · [WetLensRender](../../tests/WetLensRender.cs) |

图像用例需要 Forward+。复测雨层时保留原机位、风向和雨率，复测水线时对照进出水及相机切换。[构建与验证](../validation.md) · [天气任务索引](../tasks/index/weather.md)
