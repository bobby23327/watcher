# 《灯塔守望》画面渲染机制

灯塔岛的画面先由三维场景、天气模拟与实际受光的材质形成，再经过深度感知油画合成、显示映射和镜头叠层。油画观感由物体表面的厚涂纹理、整幅三维画面的色块与笔触、输出端的暗部细颗粒共同形成。天空着色器绘制远云，Godot 的局部体积雾承接近处光源，灯塔光束有远距散射着色器，雨和飞沫提供可见的近场运动。

本文对应 2026-11-25 的 `main` 工作区，基线 `4641376`，包括当时已接线的未提交实现。讨论范围为正式巡视及其共用场景，设置预览、导览和专项夹具在影响观察结果时一并说明。

## 1. 从场景到显示器

| 入口或阶段 | 当前配置和职责 |
| --- | --- |
| 正式巡视 | F5 从 `game/main.tscn` 启动 `IslandPatrol`，复用 `IslandVisit` 并装配玩家、风暴镜头效果、暂停菜单和设置预览。默认玩家镜头 FOV 74°，近裁面 0.06 m。玩家和导览的远裁面为 8,000 m，可显示公里级扫光照到的远海网格。[主场景](../game/main.tscn) · [玩家](../game/player.tscn) |
| 共用世界 | `IslandVisit` 装配 `WatchStation`、局部于场景实例的 `LensFinish` 合成器和 `ShadowGrain`。`WatchStation` 装配天气、岛体、灯塔、二处水洼、体素反弹光、海岸、水下视图及雨面响应。[访问场景](../game/island_visit.tscn) · [站点](../world/watch_station.tscn) |
| 导览和设置预览 | F5 的开发导览在 Debug 构建按需加载，沿用同一座岛与同一油画参数。F6 的 `survey/island_survey.tscn` 直接装配同一导览模块。设置预览复制观测点构图及玩家镜头属性，独立 `SubViewport` 复用世界和合成器，仅在预览开启时持续绘制。[主控](../game/Main.cs) · [导览控制](../survey/SurveyControls.cs) · [设置预览](../game/settings/LighthousePreview.cs) |
| 引擎及画质 | Godot 4.7.2 .NET，Forward+，Windows 走 D3D12。工程视口基准 1,440 × 810，窗口覆盖值 1,280 × 720，实际内部 3D 尺寸随窗口和渲染缩放而变。启用 HDR 2D，向系统请求窗口 HDR，项目默认 3D MSAA 2×，GI 半分辨率，方向阴影 Soft Ultra。[工程设置](../project.godot) · [画质应用](../game/settings/RenderQuality.cs) |

```mermaid
flowchart TD
    A[岛时与天气过程] --> B[天空 日月 闪电与雾]
    A --> C[海况 风雨 湿度与潮位]
    D[灯塔转子 供电与滤色] --> E[聚光 体积散射 反弹光与发光面]
    B --> F[三维场景颜色与深度]
    C --> F
    E --> F
    G[表面厚涂与材质] --> F
    H[反射与云影子视口] --> F
    F --> I[透明绘制后 飞沫可选合成与油画]
    I --> J[远焦 辉光 色调映射与颜色校正]
    J --> K[水线合成 暗部颗粒 潜水湿膜 风雨镜头与界面]
```

油画在 `PostTransparent` 回调中工作，此时三维透明物已进入场景颜色。引擎随后做镜头和色彩后处理。开启半分辨率飞沫时，飞沫合成排在原有油画效果之前。水线、暗部颗粒、离水湿膜与风雨镜头为独立 Canvas 层，场景中的层级分别为 −2、−1、0、1，暂停和设置分别在 2、8。水线捕获相机沿用观察相机的合成器，因此水下侧和水上侧都可经过油画。屏幕上的文字和按钮由各自的界面层绘制。[Godot 合成器阶段](https://docs.godotengine.org/en/stable/classes/class_compositoreffect.html) · [环境后处理顺序](https://docs.godotengine.org/en/stable/classes/class_environment.html) · [飞沫合成](../world/weather/shore_impact/ShoreSprayHalfView.cs) · [水线分层](../world/weather/submersion/submersion.tscn)

## 2. 油画如何形成

### 2.1 随物体受光的厚涂材质

`BakeImpasto` 用固定种子生成 512² 可平铺的 `impasto.png`。R、G 储存两个方向的颜料坡度，B 储存堆积高度权重，A 储存相邻笔触的冷暖权重。烘焙起伏尺度是 3.2 mm，材质默认每 1.6 m 平铺一次。着色器按表面朝向在三个坐标平面采样并加权，将坡度变换为受光法线的扰动，并用颜料权重形成冷暖并置。有些材质还按笔触高度调节粗糙度、腐蚀或盐层。几何轮廓仍由模型决定，侧光下的微起伏来自材质法线。[纹理烘焙](../world/materials/BakeImpasto.cs) · [三平面采样](../world/materials/impasto.gdshaderinc)

塔身石灰、铜绿、玄武岩、砌石与接地过渡材质都能叠加厚涂。`painted_finish` 在原有色图、法线和 ORM 上叠加混凝土、铁、黄铜、胡桃木、油布和帆布的差异。固定外墙与岩面常用世界坐标，油布与帆布使用模型局部坐标，摆动时笔触跟着物体走。关闭屏幕油画后，这些材质的法线、颜色和粗糙度仍参与照明。[颜料母版](../world/materials/painted_finish.gdshader) · [导入映射](../world/materials/FinishImport.cs) · [塔墙](../world/lighthouse/plaster.gdshader) · [玄武岩](../world/island/materials/basalt.gdshader)

### 2.2 透明绘制后的油画合成

`OilPaintEffect` 请求已解析的场景颜色和深度，按内部渲染尺寸运行 GPU compute。它保留一张 RGBA16F 的原始场景颜色，防止邻域采样读到已处理的像素。着色器用逆投影从 Reverse-Z 恢复视空间深度，以 `sqrt` 变换非负线性 RGB 后做颜料计算，最后平方回到线性空间并按保护权重混回原色。输入是已受光的画面颜色和深度，边缘判断因而依赖当帧构图、画面亮度和深度缓冲。[合成回调](../world/materials/oil_paint/OilPaintEffect.cs) · [主着色器](../world/materials/oil_paint/oil_paint.glsl)

| 算法 | 采样与选色 | 画面表现与计算路径 |
| --- | --- | --- |
| 四象限色块，Kuwahara | 半径取整。以像素为公共角构造四个矩形，统计 RGB 均值、RGB 总方差和深度区间。先剔除深度跨度超限的象限，再取方差最低的象限均色。候选全部被剔除时，聚合阶段使用中心颜色。可用象限的平均明度还用于保留大平面的形体。[四色块计算](../world/materials/oil_paint/oil_paint.glsl) | 倾向于把相近颜色并为平面，并保住有深度落差的剪影。半径 ≤8 时一个共享内存 tile pass 同时生成原始快照和统计量。半径 >8 时复制画面，再分横、纵两步求统计。两条路径最后均有统一的绘制 compute。[小半径核](../world/materials/oil_paint/quadrant_tile.glsl) · [大半径核](../world/materials/oil_paint/quadrant_moments.glsl) |
| 随形笔触，Directional | 用邻域明度梯度估计轮廓切线，和指定铺笔角混合。沿拉长的笔触轴围绕中心取 12 个对称样点，色差越大或深度越不连续，采样权重越低。按 `fusion` 混合中心色和加权均值。[随形采样](../world/materials/oil_paint/oil_paint.glsl) | 长宽比、循边和跨色容差直接决定笔刷形状。半径随内部高度相对 1,080 像素缩放，画布刀痕也使用此尺度。Kuwahara 半径按实际内部渲染像素取整，改 3D 缩放时色块尺寸会随之改变。[像素缩放](../world/materials/oil_paint/oil_paint.glsl) |

两种算法共用调色与表面合成。对数明度分阶控制色块色阶，亮度梯度控制暗边，独立参数调饱和和冷暖。屏幕空间的 `impasto.png` 提供刀痕坡度和冷暖并置，周期纹理模拟亚麻布，mipmap 和频率衰减抑制细纹闪烁。这层纹理坐标来自屏幕像素，因此移动镜头时和物体表面的厚涂有不同的相对运动。颜色处理之后，先按形体权重找回明暗，再按距离、远雾和高光削减混合强度。分屏左侧直接跳过这次 compute 混合，仍可看到场景材质、光照及后续显示处理。[颜色、纹理与保护](../world/materials/oil_paint/oil_paint.glsl)

| 参数组 | 日常薄涂默认值 | 主要影响 |
| --- | --- | --- |
| 总强度 | `0.44` | 从原始三维场景颜色混入处理结果的全局权重。设为 0 时跳过绘制派发。 |
| 笔触 | 半径 `5 px`，长宽比 `3`，角度 `−26°`，循边 `0.80`，融合 `0.65`，色差容差 `0.07` | 半径允许 0–48。长宽比、循边和色差容差用于随形模式，Kuwahara 下铺笔角仍会转动画布刀痕。 |
| 颜料 | 暗边 `0.23`、明度色阶 `22`、分色 `0.20`、饱和 `1.03`、冷暖 `0.00` | 调整体分色和轮廓刻画。明度色阶允许 2–128。 |
| 表面 | 纹理尺度 `155 px`、刀痕 `0.48`、并置色差 `0.18`、布纹 `0.09` | 控制叠在屏幕色块上的笔痕与织物尺度。 |
| 空间与高光保护 | 前 `5 m` 保护，其后 `18 m` 渐入。深度轮廓 `0.88`、形体 `0.48`、高光 `0.78`、远雾 `0.64`、远雾距离 `220 m` | 近处设备、细柱、强光和远雾因保护权重仍能保持层次。距离取自渲染深度，透明层的判断受底层深度及其深度写入方式影响。 |

四套预设为 `Everyday`、`Bristle`、`Knife` 和 `Landscape`。日常及空间色块使用 Kuwahara，默认强度和半径分别为 0.44/5 与 0.88/12。鬃刷及刮刀使用随形笔触，分别为 0.81/9 与 0.96/21。导览按 F3 开调参、F4 开关滤镜、F2 看灰阶、H 隐藏导览界面。分屏可移动分界线。「保存此组」把算法和 23 个参数写入 `user://oil-paint.cfg`，「读回」加载该文件。新场景实例初始化为日常薄涂。[参数与存档](../world/materials/oil_paint/OilPaintProfile.cs) · [控制面板](../survey/OilPaintPanel.cs) · [操作](../README.md)

![同一机位的原画与空间色块预设](media/oil-paint-comparison.jpg)

### 2.3 景深、色调映射和暗部颗粒

- **镜头远焦**从 65 m 开始，经过 180 m 过渡，虚化量 0.028。远景轻微融合和油画的深度渐入各有自己的计算阶段。SSAO 的半径 0.78、强度 1.15、幂 1.25、直射影响 0.18，负责接触暗部。SSR 参与可见表面的屏幕空间反射。[环境参数](../world/weather/sky.tscn)
- **高亮输出**先通过场景线性多尺度 Glow，再进行色调映射。辉光用 Mix 0.085，开启归一化，并把辉光输入亮度上限设为 128。SDR 使用 ACES 与一维 `PigmentLUT`，让暗部偏冷、高端略暖。实际窗口启用 HDR 时切 AgX，并关闭 SDR 的颜色校正。HDR 2D 使 Canvas 有线性高动态范围缓冲，实际显示输出由窗口、系统与屏幕协商。[显示曲线](../world/lighting/hdr/MaritimeDisplayCurve.cs) · [环境参数](../world/weather/sky.tscn) · [HDR 回归](tasks/beacon-hdr.md)
- **暗部颗粒**由 `ShadowGrain` 读取当前屏幕图像，用固定像素哈希生成细颗粒，按显示编码幅度标定并折回线性缓冲。它主要覆盖显示值约 0.012–0.40 的暗区。灰阶模式用 Rec.709 权重计算亮度，同一层可用于看海面、崖壁、远雾和灯芯的明度关系。[暗部颗粒](../world/materials/shadow_grain.gdshader) · [明度参考帧](tasks/nordic-light.md#画面验收)

## 3. 昼夜、天气、天空与光影

| 输入 | 如何进入画面 |
| --- | --- |
| 岛时与太阳轨迹 | 岛时从当地太阳时 12:00 开始，纬度 61°、太阳赤纬 −8°。1× 下 20 分钟为一昼夜，0× 暂停站点环境，20× 下一分钟为一昼夜。太阳高度和东西方向同时控制直射、暮色和海雾，月亮采用对日方向并在越过海平线后渐亮。角色和镜头输入另用正常帧时间。[岛时](../world/weather/IslandClock.cs) · [日月和天空补光](../world/weather/MaritimeLight.cs) |
| 天气过程与局地采样 | `WeatherDirector` 推进过程及阶段，正式巡视默认自动运行。海风、风暴登陆、外海风暴、全域乳状云、小雷雨及异常静海由场景资源配置。海况把 `squall/anomaly` 混合权重送给天空、海面等消费者。风向、风速、雨量可另外覆盖，风雨体和云团也会按地点采样。雨量改变会进入镜头、飞沫、湿面和雨滴分层，实际画面由当地条件和阶段共同决定。[天气接线](../world/weather/weather.tscn) · [天气更新](../world/weather/Weather.cs) · [过程与空间事件](decisions/2026-11-24-weather-programs.md) |
| 真实方向光 | 太阳、月亮和片状闪电各有方向光与阴影。太阳角径 0.53°，日/月/闪电的阴影距离约为 170/100/135 m。日月近级联约 6 m，太阳与月亮关闭级联混合。直射之上叠加同一时刻的环境光、天空贡献和海雾底色，黄昏与暴雨白天各有不同的暖冷过渡。[方向光节点](../world/weather/sky.tscn) · [昼夜控制](../world/weather/MaritimeLight.cs) |
| 天空背景与体积云 | Forward+ 在 `PostSky` 积分可见云和远雨。半宽、半高的 2×2 棋盘格每帧更新一个相位，其余像素按相机视点与云平流重投影。遮挡变化时重采样，最后用全分辨率深度和 MSAA 样本做双边合成。立方图和海面方向倒影使用同一套云函数。 [合成器](../world/weather/cloud_rendering/CloudRenderEffect.cs) · [云层积分](../world/weather/maritime_sky.gdshaderinc) · [相函数](../world/weather/cloud_scattering.gdshaderinc) |
| 云影落海和落岛 | 近场 1,024 m 与外海 8,192 m 各有一套 96² 双缓冲投影。常规刷新交替进行，要求经过 0.30 环境秒与至少 50 ms 未缩放时间。水面、浪冠和陆地按位置查图，近级边缘过渡到远级。岛心方向光异步读取近级，低空云隙光沿视线积分同一透射场。 [投影](../world/weather/SeaCloudShadows.cs) · [接收着色器](../world/weather/solar_cloud_projection.gdshaderinc) · [云隙光](../world/weather/cloud_rendering/cloud_trace.gdshaderinc) |
| 雷电 | `StormDischarges` 产出云内脉冲与到海通道。当同一次闪电传到不同位置，天空里的云内亮斑、照地 `SheetLightning`、海面附近的 `ChannelLight`、发光闪电网格和天空反射都有相应变化。耀斑交给线性辉光处理。[放电调度](../world/weather/StormDischarges.cs) · [灯光耦合](../world/weather/MaritimeLight.cs) · [闪电通道](../world/lighting/hdr/LightningChannel.cs) |

普通雾给陆地远景、海平线和物体之间建立距离层次。`MaritimeLight` 在运行时改变雾色、消光、亮度和天空影响值，`horizon_light` 给天空和水面共用方向渐变与日轮附近的空气亮度。`Horizon` 装配防波墩、大陆灯窗和随异常静海显现的晶墙。天空盘面、实际方向光和波面反射共享太阳方向，局部遮挡与各自的执行阶段继续决定可见性。[远雾控制](../world/weather/MaritimeLight.cs) · [地平线光](../world/weather/horizon_light.gdshaderinc) · [远景场景](../world/weather/horizon.tscn)

导览中的 `1` 海风用于观察日轨、云隙、细波与浅水。`2` 暴雨同时推进云底、雨带、风纹、卷浪和飞沫。`3` 异常静海压低浪峰和风，逐步显露悬雨、静海镜像与远处晶墙。`4` 超级单体和 `6` 小雷雨云团允许在海风背景上观察局部云团、雨柱与雷电。`5` 乳状云预览从干背景的云袋形成推进到阵风暴雨。自动天气由过程资源决定这些现象何时出现及如何交接。[导览预设](../world/weather/processes/previews/standard.tres) · [乳状云两段预览](../world/weather/processes/previews/mammatus.tres) · [天气过程](decisions/2026-11-24-weather-programs.md)

## 4. 灯塔聚光、体积光和局部间接光

`LighthouseBeacon` 统一管理供电、滤色、主灯转速与天气散射混合。默认 2.2 RPM，旋转按站点环境秒推进。棱镜、灯芯发光、方向性灯口、高低聚光和海雾光束拿到同一组光学状态。昼光增强时向下扫光与灯口的额外闪光逐渐收敛。[灯塔联动](../world/lighthouse/LighthouseBeacon.cs) · [菲涅耳灯口](../world/lighthouse/lens_aperture.gdshader) · [灯芯](../world/lighting/hdr/arc_filament.gdshader)

| 灯源或光路 | 作用范围和职责 |
| --- | --- |
| `Projector` 主聚光 | 射程 165 m，锥角参数 5°，场景能量 10，体积注入 0.95。带场景阴影，照亮近外部实际网格，并提供原生雾中的主方向光。[灯塔场景](../world/lighthouse/lighthouse.tscn) |
| `LowerSpill` 向下扫光 | 相对主轴下倾约 31.5°，射程 245 m，锥角 28°，能量 7.8 随日照降低。带投影纹理和阴影，扫过岛岩、浪峰及海面，间接能量 1.85，体积注入 0.20。[灯塔场景](../world/lighthouse/lighthouse.tscn) · [扫海对照](tasks/beacon-sea-visual.md) |
| `LensExit` 与 `ChamberLight` | 灯口聚光射程 5.8 m、锥角 39°、能量 4.4、体积注入 4.5，负责近处强雾光及窗框遮挡。灯室点光射程 7.2 m、能量 2.1，补室内暖基底。[灯塔场景](../world/lighthouse/lighthouse.tscn) |
| 灯口与玻璃 | 方向性发光面模拟菲涅耳瞳孔，亮度随观察方向、太阳高度和滤色变化。玻璃透射随转子相对窗格的位置变化。自发光灯丝、晶体及窗格共同给出可见发光主体与高亮边缘。[灯口模型](../world/lighthouse/lens_aperture.gdshader) · [窗格透射](../world/lighthouse/LanternWindowTransmission.cs) · [灯室玻璃](../world/lighthouse/lantern_glass.gdshader) |
| 常驻辅助灯 | 门廊、书房窗、值班桌、炉火、前室与机房门使用各自的点光或补光。港口作业灯、针塔信号灯、气象掩体荧光和浮标自发光另外提供局部视觉锚点。[灯塔](../world/lighthouse/lighthouse.tscn) · [值班室](../world/quarters/watch_room.tscn) · [前室](../world/quarters/service_room.tscn) · [港口](../world/harbour/harbour.tscn) · [针塔](../world/instruments/calibration_needle.tscn) |

### 4.1 四类空气与散射效果

| 可见现象 | 当前实现 |
| --- | --- |
| 全景空气透视 | `Environment.fog` 始终提供远景消光和整体色层，参数按日夜、暮光、风暴和静海动态改变。该分支主要塑造前后景的对比度。[环境场景](../world/weather/sky.tscn) · [雾色驱动](../world/weather/MaritimeLight.cs) |
| 原生体积雾 | `volumetric_fog_enabled` 开启，全局体积密度为 0，局部雾体可注入密度。主视口默认雾长为 112 m，各向异性 0.32，环境注入 0.22，GI 注入为 0，时间重投影关闭。灯塔 `MarineFog` 是 200 × 72 × 200 m 的 `FogVolume`，三维噪声、风相位、距塔与海面高度共同决定雾团密度。雨的远帘也有独立 `FogVolume`。真实聚光的阴影让窗框及障碍物能挡住体积光。[环境参数](../world/weather/sky.tscn) · [Godot 局部体积雾](https://docs.godotengine.org/en/stable/tutorials/3d/volumetric_fog.html) · [海雾节点](../world/weather/fog/marine_fog.tscn) · [密度场](../world/weather/fog/marine_density.gdshaderinc) · [雨帘](../world/weather/rain.tscn) |
| 灯室局部雾流与侧散射 | 灯室雾在 24 × 16 × 24 的格点推进，每格 0.5 m，标称 20 Hz 并做两个通量子步。门允许海雾交换，玻璃、屋面和楼板划为障碍。密度格以三维纹理提供给局部雾着色器。`LanternMistScatter` 沿灯口采样雾密度、遮挡和透过率，再以局部 `OmniLight3D` 近似雾向墙面和顶棚的侧向散射。[雾流域](../world/lighting/lantern_flow/LanternFlowDomain.cs) · [输运](../world/lighting/lantern_flow/LanternFogTransport.cs) · [侧散射](../world/lighting/mist_bounce/LanternMistScatter.cs) |
| 近海与远光交接 | 近场沿光锥做三点雾密度积分，保留窗框透射和主灯实体遮挡。主灯阴影随观察距离从 80 m 开始渐退。正式巡视和导览在距灯 100–240 m 之间将近场散射渐交给远束。画质中关闭「灯塔远光」可切回原有 1,248 m 光束包络。[灯塔场景](../world/lighthouse/lighthouse.tscn) · [近场散射](../world/lighthouse/beacon_beam.gdshader) |
| 公里级光束 | 截锥延伸至 6.5 km，按风雨消光、海平面及场景深度裁剪。高档以半宽半高积分 14 步，沿光轴观察时降至 12 步。省耗档以四分之一宽高积分 12 步。油画末次写回完成双边上采样，关闭油画也能看到远光。海面浪峰与云雨的可见前缘根据同一转子、滤镜及天气受光。[远场积分](../world/lighthouse/offshore_trace.gdshaderinc) · [海面与云雨共用光型](../world/lighthouse/offshore_profile.gdshaderinc) · [复测方法](tasks/beacon-lighting.md#公里级远光) |

合成器中的体积云与云隙光积分、上述 FogVolume、光锥积分和空气中的雨／飞沫各有自己的取样域。同一轮扫光同时出现近处窗框投影、远处雾中的光柱和水面上的亮带，分别由聚光阴影、空气散射和接收表面的照明与反射产生。[天空云](../world/weather/sky.gdshader) · [雾光与复测](tasks/beacon-lighting.md)

### 4.2 体素反弹光与项目边界

站点挂载 `ColumnarCliffs` 和 `LanternChamber` 两个 `VoxelGI`，包围盒分别为 68 × 32 × 54 m 和 10 × 8 × 10 m。烘焙资源存入岩壁和楼层等静态表面几何及颜料反射率，聚光转向、换色或断电时，运行时光照在烘焙体素内更新。场景全局配置采用 GI 半分辨率采样。从直接阴影里看到的岩崖与室内暖色，来自这些局部体素和各自的补光路径。[体素节点](../world/lighting/bounce/bounce_volumes.tscn) · [烘焙数据实例](../world/lighting/bounce/beacon_bounce.tscn) · [表面烘焙](../world/lighting/bounce/BakeBeaconBounce.cs)

正式环境可确认的全局项是天空环境光、SSAO 与 SSR。反弹光由两个 VoxelGI 局部体积承担。全岛 SDFGI、硬件光线追踪 GI、实时多次体积散射等属于设计讨论。灯塔玻璃和灯口使用方向性透射及发光近似，已接入的浅水焦散在沙床和水体回路中。[正式环境](../world/weather/sky.tscn) · [光照设计提案](decisions/2026-11-23-lighthouse-lighting.md) · [浅水焦散](../world/weather/shallow_caustics.gdshaderinc)

![灯塔体积光、室内反弹光、静海与积水的项目参考帧](media/beacon-lighting.jpg)

## 5. 海洋、潮池、湿岸和反射

### 5.1 从波形到浪面明暗

| 视觉来源 | 数据与画法 |
| --- | --- |
| 开阔海面形体 | CPU FFT 计算两套 64² 频带，384 m 域负责长涌，80 m 域负责短风浪。按波时 12 Hz 生成快照，上下端点插值，海面顶点与 CPU 水位查询读同源数据。风浪能量、转向惯性和静海权重决定幅度、坡度和移动节奏。岸外抬升默认 18 m，依据离岸距离平滑弯起地平线前的水面。地形和波形共同决定海平线、远处波脊与灯光掠过哪一侧。[FFT 海谱](../world/weather/FftSea.cs) · [海面运行更新](../world/weather/Ocean.cs) · [海面顶点](../world/weather/ocean_surface.gdshaderinc) |
| 岛近处波形 | 烘焙海床深度、岸坡与模型挡浪场控制浅化、折射、背侧波幅和反射。面向沙湾的水脊在向岸传播时逐步增高、缩短峰距，各岸段的波包有独立的到达时序。`ShoreBreakerChart` 沿每个波包的相位连接局部浪脊，以侧写动画贴图绘制前倾水唇、落水和滚沫。风浪的局部卷尖沿用 `CrestFronts` 追踪，岩壁使用切片水线。[测深](../world/weather/CoastalBathymetry.cs) · [挡浪](../world/weather/SwellShelterField.cs) · [波包](../world/weather/WaveParticles.cs) · [沙岸卷浪实录与回归](tasks/storm-shore.md) |
| 波面细节及散射 | 海面材质合成宏观坡度、局地风纹与毛细波。粗糙度随微坡和泡沫变化，正面用真实光源、Fresnel、天空反光和海水色层，背光薄浪峰有方向性次表面散射近似。水色随水深、沙床颜色、悬浮气泡和静海权重变化。海面正反面分别计算，远距逐步并入地平线色和空气透视。[主海面着色器](../world/weather/ocean.gdshader) · [风纹法线](../world/weather/wind_sea_face.gdshaderinc) · [浪峰透光](../world/weather/sea_scattering.gdshaderinc) |
| 白沫与泡沫保存 | 新生破浪白核、溶入水体的气泡、表面薄膜、轨迹残泡、风列白沫和回流细丝有各自贡献。`FoamTransport` 的历史场使白沫随水漂移和衰减，局部岸浪追加源项。近处保留泡核遮阳、溶解泡视差和细丝，远处用像素覆盖近似抑制闪烁。异常静海逐步压低破浪、风纹和泡沫。[海面光学](../world/weather/ocean.gdshader) · [泡沫历史](../world/weather/FoamTransport.cs) · [风浪白沫细节](tasks/storm-foam-optics.md) |
| 实际水线与岸面 | 利用屏幕深度及烘焙测深共同识别沙床和前后遮挡。极薄水边有羽化和窄接触影，退水后沙床保留湿带及短时断丝。岩石用不同水位的断面场确定贴岩泡沫和近岸回冲。拍岸、持续浸水、排干与降雨可同时改动岸面色泽、粗糙度和反射。[沙面材质](../world/island/littoral/sediment.gdshader) · [岸涌着色](../world/weather/shore_impact/coastal_swash.gdshaderinc) · [岩壁水线](../world/weather/shore_impact/rock_waterline.gdshaderinc) · [岸线像素回放](tasks/storm-sea-rendering.md) |
| 浅水焦散与潮池 | 沙床接收器从实际波面的坡度变化近似折射聚光，按日照透射、水深和像素尺寸渐退。潮池以 0.25 m 网格烘焙海床和外海连通门槛，运行时更新积水高度与湿度。当涌浪越过门槛，外海浪形、破浪和飞沫重新接入。退潮后独立池面保留折射、吸收、波纹和湿边。默认宏潮振幅 0.9 m，周期为岛时 12 小时。[浅水焦散](../world/weather/shallow_caustics.gdshaderinc) · [潮池着色](../world/island/littoral/tide_pool_surface.gdshader) · [潮池与外海交接](tasks/tide-pools.md) |

### 5.2 光源与环境如何进入反射

| 反射来源 | 触发与可见范围 |
| --- | --- |
| 海面天空缓存 | `SeaSkyReflection` 为水面生成两张 96² HDR 天空图。云钟推进时按约 0.20 真实秒刷新并插值，太阳转向、观察点移动超过 60 m、闪电和预设跳转可触发重取。场景天空与缓存用同一组云和闪电参数，水面另计算太阳、粗糙度、Fresnel 和泡沫对反射的影响。[天空缓存](../world/weather/SeaSkyReflection.cs) · [天空反射采样](../world/weather/sea_sky_reflection.gdshaderinc) |
| 异常静海镜像 | `Ocean` 依据异常权重、观察者高度、实际水位和画面地面覆盖决定是否绘制镜像。平面反射用半尺寸 HDR 子视口和镜像投影取得画外场景，风纹和泡沫再扰动采样。镜头被干岸遮住时可以暂停，短期保留最近一次捕获。[静海反射条件](../world/weather/Ocean.cs) · [反射视口](../world/weather/PlanarReflection.cs) |
| 石阶与桥头积水 | 门廊和副岛桥头各有水洼。按视角、中心距离与积水量启用，15–18 m 渐退，256² HDR 捕获可反出主镜头外的塔灯。湿润程度和雨滴圈改变水洼镜像。反射捕获同步天空、环境光与适用的雾，并关闭捕获自身的 SSR、SSAO、SSIL、辉光和颜色校正。[站点水洼](../world/watch_station.tscn) · [积水行为](../world/lighting/reflections/PorchPuddle.cs) · [捕获环境](../world/lighting/CaptureLighting.cs) |
| 普通湿岩和湿砂 | 低粗糙度强化天空与屏幕空间反射。湿石按海岸地形高度图检查掠射反光方向的遮挡，近岸白浪额外为湿岩水膜提供局部反射辐亮度。湿沙同时有本体吸收变暗、薄水镜面、潮池湿度和干沙残泡。因此同一个亮斑可能来自真实扫光、反射天空、镜像灯口或泡沫反光。[石面遮挡](../world/island/materials/stone_reflection.gdshaderinc) · [泡沫反光](../world/island/materials/foam_reflection.gdshaderinc) · [湿面和静海](tasks/beacon-reflections.md) |

## 6. 风雨、飞沫和视线中的水

正式站点现在用风向深度图处理屋檐遮雨，近处雨墙与旋转灯束共享密度。玩家迎风镜片、近雷声压、局部水面波纹和码头越顶冲刷的触发条件、观察点与实测记录见[风暴反馈与港口通行](tasks/storm-feedback-integration.md)。

| 系统 | 触发、遮挡与画面结果 |
| --- | --- |
| 空中雨和远处雨带 | 世界中的中景及近景雨滴用 `GPUParticles3D`。下落速度叠加区域风，发射密度和对比随降雨量改变。近处雨滴为世界坐标，发射位置随当前主镜头调整。远处以雾体雨幕和天空降水柱形成雨带，局部雷雨可以只盖住一段海岸。塔体及登记遮蔽区域限制雨的可见范围。异常静海另有悬停／倒向雨滴的绘制路径。[雨层控制](../world/weather/LayeredRain.cs) · [雨滴与远帘](../world/weather/rain.tscn) · [静海雨粒子](../world/weather/inverted_rain.tscn) |
| 落地雨与湿材质 | `SurfaceRain` 按受雨区域与站点遮蔽采样，驱动岩面、砖、金属、木、帆布等外表的含水状态。材质用表面朝向、纹理、吸水性和湿度调颜色与粗糙度。雨溅实例与一些固定水洼的环纹分开绘制，屋顶、檐口、墙面和脚边会有不同响应。[雨面响应](../world/weather/rain_surfaces/SurfaceRain.cs) · [半干湿材质](../world/weather/rain_surfaces/rain_surface.gdshaderinc) · [雨溅](../world/weather/rain_surfaces/RainSplashes.cs) |
| 拍岸体积感 | 测绘出的候选位置经 GPU 拍岸场判断时机，水柱、白沫补给和湿润使用相关撞击数据。水柱使用烘焙流体帧与受光法线，近岩处加尾流、遮挡和软边，风把水珠及薄雾拉向下风。沙湾白沫平推，陡礁更显垂直水柱，细桩偏低矮绕流。浪尖 `Spindrift` 另取风、陡度等条件生成风扯浪花。[GPU 拍岸](../world/weather/shore_impact/coastal_impact.glsl) · [水柱材质](../world/weather/shore_impact/coastal_spray_surface.gdshaderinc) · [浪尖飞散](../world/weather/Spindrift.cs) |
| 飞沫分辨率 | 默认全分辨率直接画入主三维场景。半分辨率路径按观察相机汇集飞沫，在子视口取 HDR 和深度，用主场景深度感知合成，再进入油画。D3D12 使用固定 MultiMesh 绘制路径，支持的其他路径可用 indirect。高覆盖与远景低覆盖的耗时分布分别见专项记录。[模式入口](../world/weather/Surf.cs) · [GPU 绘制](../world/weather/shore_impact/CoastalSprayDraw.cs) · [半分辨率合成](../world/weather/shore_impact/ShoreSprayResolveEffect.cs) · [画质回归](tasks/shared-shore-spray.md) |
| 可见风与环境动作 | `WindEffects` 绘制近处干刷状风线、远处风雾、草屑及羽片。5 × 5 局部风网格、地形障碍高度图、塔身和实时海面约束运动。近远默认 8–32 m 与 20–52 m，依当前镜头裁剪发射范围。草叶、树冠、绳索和布带另外通过各自的风接收器或着色器变形。[风线与风场](../world/weather/wind/WindEffects.cs) · [地物风响应](../world/weather/wind/SceneWind.cs) · [风线实景验证](tasks/wind-ribbon-full-validation.md) |
| 半浸没与水下镜头 | `CoastalSubmersion` 以实际水面高度判断浸没，水线附近在镜头近裁面四角取渲染波形。跨水线时用独立水下视图按四角深度合成。水下视图采用随深度和天气变化的散射背景与指数消光，排除空气粒子。捕获通常按源视口 0.75 缩放，像素上限 1,280 × 720，可复用镜头合成器。完全浸没时减少被遮住的水上视口刷新，保留出水所需的雾状态。[浸没条件](../world/weather/submersion/CoastalSubmersion.cs) · [水线捕获](../world/weather/submersion/WaterlineView.cs) · [水下环境](../world/weather/submersion/CoastalWaterOptics.cs) |
| 入水、出水湿膜 | `WetLens` 按近裁面四角深度绘制弯月和局部退水痕迹。入水速度控制卷入的气泡。160 × 90 的历史图保存水膜、拖尾、珠头和入水扫线，局部厚度决定画面的模糊半径。风速影响排干时间，切换相机清除残膜。[湿膜](../world/weather/submersion/WetLens.cs) · [湿膜着色器](../world/weather/submersion/wet_lens.gdshader) |
| 玩家暴雨镜头 | `PatrolStormOptics` 是正式巡视的 Canvas 叠层。GPU 维护上限 1,536 水珠和 4,096 水痕段，按雨量、重力和投影风向驱动附着、合并、下滑、再润湿和干燥。屏幕拷贝用于折射，薄膜、散射、径流与水珠批次分别渲染。水下、切换控制状态等时机由正式玩家控制路径重置这层水。[镜头控制](../game/storm_optics/PatrolStormOptics.cs) · [水膜 compute](../game/storm_optics/WetGlassGpu.cs) · [折射与水痕](tasks/storm-optics.md) |
| 呼吸白汽与镜头运动 | 寒冷暴露产生贴近玩家的三维白汽，每次呼吸发出多团，随局部风、角色移动和环境采光扩散。玩家走跑与蹲伏改变视点，步态摆动、风压偏头、阵风 FOV 和望远镜缩放改变构图。望远镜全开时使用基础组合 FOV 的约 0.40 倍。相同机位对照应固定镜头姿态及运动状态。[呼吸白汽](../game/breath_vapor/PatrolBreathVapor.cs) · [玩家视点](../game/locomotion/PatrolView.cs) · [风暴镜头](../game/storm/PatrolStorm.cs) |

## 7. 会改变剪影、接触和材质细节的场景层

| 画面层 | 当前实现与入口 |
| --- | --- |
| 岛体与人工设施 | 主副岛岩体、玄武岩柱、沙湾、石阶和巡检线、灯塔和内装、港口、声学镜与针塔提供基本构图及遮挡。局部碎砾、桩脚附着、焊道、墙脚湿痕与剥蚀铜绿共同提供接地和年代感。真实几何更改会同时改变投影，局部 GI 烘焙与海床／风场所需重烘由资源职责决定。[岛体与资产入口](project.md#组件与编辑入口) · [接地细节](tasks/coastal-details.md) · [塔和窗](tasks/tower.md) |
| 地被与远处风剪树 | 草皮、草丛、枝叶和松树采用专门材质、风摆与湿润处理。成批植被和地表细节按位置铺设，叶片和法线扰动保留侧光层次。[林地场景](../world/island/woodland/woodland.tscn) · [林地实现](tasks/coastal-woodland.md) |
| 吊桥、链条和带状物 | 桥板随风和玩家接触载荷下沉、扭转，损伤配置决定脱开的木板、断开扶索与磨损网格。绳索、流苏和绑布批量实例化，近远细节按距离变化。栏杆链条用批次绘制并跟随相应的绑定点。门、窗、转子、风标等交互与动画也改变局部遮挡和取景。[吊桥](../world/island/rope_bridge/CoastalRopeBridge.cs) · [桥体视觉批次](../world/island/rope_bridge/BridgeRigVisuals.cs) · [损伤](tasks/bridge-condition-profile.md) · [链条](../world/island/routes/ChainVisualBatch.cs) |
| 足印、近岸小物和浮体 | 玩家实际着地触发草地或沙地变形场，材质贴入颜色与凹陷，经过时间和水淹逐步恢复。搁浅物和风暴漂浮物由各自生成规则决定出现范围，随后随波与潮水移动，浮标等采样同一水面。漂木、岸沫和阴影的位置会随这些模型状态变化。[足印场](../world/island/tracks/GroundTracks.cs) · [浮标](../world/harbour/Buoy.cs) · [岸边小物与漂浮物](decisions/2026-11-24-shore-flotsam.md) |
| 海鸥、仪表和室内道具 | 海鸥随气流滑翔、拍翼、落栖与风暴撤离，按距离和视锥调节姿态更新与投影。针塔、浮标灯、玻璃与各设施的活动件提供近景运动，部分家具和仪表沿用原贴图。门廊、工作间与住舱的明暗还能受人工灯、开口与当前日照影响。[海鸥与表现](project.md#海鸥飞行与表现) · [仪表](tasks/instruments.md) · [值班设施](tasks/quarters.md) |

设备也能直接响应海况。异常静海开启港口盐层、听音碗盐霜和针塔间歇电晕，改变针塔传动并将机房排汽速度降至常态的 0.25 倍。海风和暴雨为索具和杯式风速计配置不同的运动权重。这些局部变化与海面、天空和后处理共用天气状态。[海况设备配置](../world/weather/equipment/sea_equipment.tres) · [针塔](../world/instruments/NeedleMotion.cs) · [港口](../world/harbour/Harbour.cs)

## 8. 调整入口、视觉回归与性能读法

| 要查看的现象 | 取景及入口 |
| --- | --- |
| 区分厚涂材质、屏幕油画和显示层 | 进开发导览，固定太阳时及环境倍率为 0×。F3 打开面板，用分屏看同帧、F4 看混合关闭、F2 看灰阶。近处观察塔墙斜光和细木纹，中景看岩柱剪影和水面，远处看雾和灯口。[油画像素回归](../tests/OilPaint.cs) · [材质与灰阶参考](tasks/nordic-light.md) |
| 区分近雾、远光锥、反弹光和倒影 | 灯室南门侧望窗框测近处体积影，外海低机位侧看过雾光束，黄昏走上副岛桥头看灯口和画外积水倒影，近崖看扫光扫过直接阴影。固定灯塔角度进行通电、遮挡与滤色对比。[灯塔实景](tasks/beacon-lighting.md) · [原生雾与投影](../tests/BeaconVolume.cs) · [反弹光](../tests/BeaconBounce.cs) · [画外反射](../tests/BeaconReflections.cs) |
| 分辨云影、天空反射与出入水变化 | 固定日间时刻看塔墙、崖面与海面同一团云影，黄昏朝日轮看近地平线色差。沙湾退涨时用正面与掠射两个角度比较同一波相的水线、浅水焦散、湿砂和泡沫。测试另覆盖镜头贴水、半浸没、快速出水和相机切换。[陆地云影](../tests/LandCloudShadowTest.cs) · [焦散](../tests/ShallowCausticsTest.cs) · [潮池像素](../tests/TidePoolRendering.cs) · [水线湿膜](../tests/WetLensRender.cs) |
| 画质开关和窗口设置 | 正式游戏释放鼠标后进设置。画质项包括 3D 渲染比例、MSAA、太阳软阴影、SSAO 品质、雾网格档位和拍岸飞沫分辨率。雾档为 `32 / 32`、`64 / 64`、`96 / 96`、`128 / 128`，分别对应横向体积尺寸参数与深度层数。环境中的 112 m 雾视距独立配置。窗口项有窗口模式、VSync 和帧率上限。设置写入 `user://settings.cfg`。[设置画质](../game/settings/QualitySettingsPage.cs) · [窗口显示](../game/settings/DisplaySettingsPage.cs) · [设置持久化](../game/settings/SettingsPanel.cs) |

对照帧应记录 F5／F6 入口、观察相机、窗口及内部尺寸、MSAA、飞沫模式、天气过程或预设、种子、太阳时、环境倍率、波相、灯塔相位和 HDR／SDR 输出状态。固定步进适合像素回归，墙钟采样适合玩家实际帧率。局部体积雾、半分辨率飞沫、镜像子视口和全屏油画都可能使画质开关或构图改变 GPU 负载。场景跟拍还会引入岸物、鸟群、FFT 及物理的 CPU 开销。[帧时间审计](tasks/performance-audit-2026-11-25.md) · [拍岸专项](tasks/shared-shore-spray.md)

项目档案中的 RTX 4060、原生 1080p、2× MSAA 正式巡视基线，海风行走的整帧 Avg/P95 为 13.77/17.16 ms，1× 暴雨是 15.57/18.95 ms，20× 暴雨为 31.02/37.31 ms。对应根视口 GPU 平均分别是 9.42、8.91、9.23 ms。整帧和根视口计时范围不同，同一画面持续运行还会经历天气推进、着色管线首次出现和子视口开合。[性能采样口径](tasks/performance-audit-2026-11-25.md#实机基线)

FFT 快照复用已通过数值一致性检查。随后卷浪更新区分连续高倍速推进、显式跳时及观察点重置，长步可从当前波面找回已经破碎的浪脊。项目最新卷浪专项记录了 20× 暴雨三轮共 900 帧，每帧均有卷浪水唇提交及对应的非零 GPU 泡沫源，并用冻结波相抽查实际像素贡献。同期整机性能样本受其他 Godot 会话占用 GPU 等因素影响。[FFT 数值验收](tasks/fft-snapshot-buffer-2026-11-25.md) · [卷浪连续性与抽帧](tasks/crest-continuity-2026-11-25.md)

### 本次梳理时复跑的验证

在 Windows 上使用仓库的 Godot 启动脚本。无界面导入及 .NET 构建退出 0，图形专项使用 RTX 4060、D3D12 Forward+ 和固定 60 Hz。

| 专项 | 本次结果 |
| --- | --- |
| 油画 | `OilPaint` 退出 0，控制器和像素检查零失败，覆盖原画分屏、2 m 近景保护、17 m 柱体剪影、45 m 背景及配置保存读取。[测试](../tests/OilPaint.cs) |
| 灯塔体积光 | `BeaconVolume` 退出 0。原生雾的 60 个采样点中，无遮挡显示亮度均值 0.1050，遮挡后 0.0026，断电为 0。附加整束光验证琥珀、插入遮挡和紫色滤光。[测试](../tests/BeaconVolume.cs) |
| 水线湿膜 | `WetLensRender` 退出 0。在首次分层、跨水线和直接入水取样中均无新增白像素，另覆盖弯月、排水、重入和镜头跳转。[测试](../tests/WetLensRender.cs) |
| 半分辨率拍岸飞沫 | `ShoreSpraySharedViewTest` 退出 0，两个独立飞沫源共享稳定的捕获视口，各自水柱均合成一次。[测试](../tests/ShoreSpraySharedViewTest.cs) |
| HDR 缓冲与辉光 | `BeaconHdr` 退出 0，浮点缓冲保留高于 1.0 的灯芯和闪电亮度，辉光随距离衰减。水下环境的 AgX／ACES 切换也通过。测试窗口报告实际显示为 SDR。[测试](../tests/BeaconHdr.cs) |

对应命令可从仓库根目录运行。HDR 实屏峰值和完整天气路线的最新整机性能沿用各自专项范围，本次验证针对渲染机制和像素行为。

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/OilPaint.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/BeaconVolume.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/WetLensRender.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/ShoreSpraySharedViewTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/BeaconHdr.cs
```
