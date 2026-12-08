# 灯塔聚光、体积光与局部间接光

本页说明灯塔旋转主灯、空气散射、灯室雾流、`VoxelGI` 反弹光和雾号的现行配置。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [LighthouseBeacon](../../world/lighthouse/LighthouseBeacon.cs) · [LanternFlowDomain](../../world/lighting/lantern_flow/LanternFlowDomain.cs) · [LanternMistScatter](../../world/lighting/mist_bounce/LanternMistScatter.cs) · [MaritimeLight](../../world/weather/MaritimeLight.cs) |
| 主要代码目录 | `world/lighthouse/` · `world/lighting/`（`bounce/`、`hdr/`、`lantern_flow/`、`mist_bounce/`、`reflections/`）· `world/weather/fog/` |
| 关联专题 | [渲染链路](../rendering.md) · [厚涂、油画与显示](oil-paint.md) · [体积云、云影与天空倒影](cloud-rendering.md) |
| 任务与决策索引 | [画面、灯塔与镜头任务](../tasks/index/rendering.md) · [光照设计提案](../decisions/2026-11-23-lighthouse-lighting.md) |

## 灯源与光学职责

灯塔的光学状态包含供电、滤色和主灯转速。默认 **2.2 RPM**，旋转按站点环境秒推进。正式开场的常驻航标通过灯口坐标发布海上信号。灯室接入时继承当前光学状态和相位，再使用实体窗框的透射率。棱镜、灯芯、方向性灯口、高低聚光和海雾光束沿用这组状态。昼光增强时，向下扫光与灯口的额外闪光逐渐收敛。[常驻航标](../../world/lighthouse/ResidentLighthouseBeacon.cs) · [光学状态](../../world/lighthouse/LighthouseSignal.cs) · [菲涅耳灯口](../../world/lighthouse/lens_aperture.gdshader) · [灯芯](../../world/lighting/hdr/arc_filament.gdshader)

撤离主线第 1 幕复明时，`WatchStation` 执行 5.2 s 包络，将灯丝、灯室、光束、色温和转速增益写入 `LighthouseSignal`。码头柴油机点火建压、门灯微闪（0–1.55 s），随后门廊、书房窗和灯室逐层通电（1.45–3.05 s）。炭弧灯丝升温并短时过冲，转子起转向港口扫出第一束光（2.45–5.20 s）。近远光共用这一包络，室外仰望时可见短时曝光变化。常规开关、读档与断电即时切换到相应稳态。[复明包络](../../architecture/Watcher.Domain/Stations/TowerWakeSequence.cs) · [站点复明编排](../../world/WatchStation.Wake.cs)

`LighthouseBeacon.UpdateProjectorEnergy()` 统一写入主聚光能量，按场景标定能量 × `LighthouseSignal.BeamGain` × 窗框透射率计算。复明增益变化与转子掠过窗框时都走这一入口。[主聚光能量](../../world/lighthouse/LighthouseBeacon.cs)

WATCH 新航程从港湾开场时用轻量外观保留灯塔轮廓。靠近塔区后实体灯塔接替外观，碰撞就绪后开放通行。续档开场装入实体灯塔，保留灯室光学表现。岛屿远景由常驻航标按当前转子姿态、供电、滤色与天气发布灯口和扫光。进入近景后恢复实体光路和窗框透射。LEGACY 的塔身和宿舍随对应岸区流送。[开场落位](../../game/Main.Opening.cs) · [WATCH 近景切换](../../game/voyage/WatchIslandVisuals.cs) · [航区流送](voyage.md#流送缓存与原点迁移)

WATCH 副岛仪器区外平台的 `OuterLandingPuddle` 根据当帧插值镜头和积水平面判定是否提交子视口，平面边缘入镜时恢复。远光开启后，近束用与着色器交接距离一致的包围盒参与视锥剔除。[仪器区场景](../../world/island/window_facilities/instruments.tscn) · [积水捕获](../../world/lighting/reflections/PorchPuddle.cs) · [近束包围盒](../../world/lighthouse/LighthouseBeacon.cs) · [反射边缘回归](../../tests/BeaconReflections.cs)

| 灯源或光路 | 作用范围和职责 |
| --- | --- |
| `Projector` 主聚光 | 射程 165 m，锥角参数 5°，场景能量 10，体积注入 0.95。带场景阴影，照亮近外部实际网格，并提供原生雾中的主方向光。[灯口坐标与聚光参数](../../world/lighthouse/lighthouse_lens.tscn) |
| `LowerSpill` 向下扫光 | 相对主轴下倾约 31.5°，射程 245 m，锥角 28°，能量 7.8 随日照降低。带投影纹理和阴影，扫过岛岩、浪峰及海面，间接能量 1.85，体积注入 0.20。[灯塔场景](../../world/lighthouse/lighthouse.tscn) · [扫海对照](../tasks/beacon-sea-visual.md) |
| `LensExit` 与 `ChamberLight` | 灯口聚光射程 5.8 m、锥角 39°、能量 4.4、体积注入 4.5，负责近处强雾光及窗框遮挡。灯室点光射程 7.2 m、能量 2.1，补室内暖基底。[灯塔场景](../../world/lighthouse/lighthouse.tscn) |
| 低照度补光 | 灯塔用 56 m 柔和点光照亮附近岩面、海面和雾，随供电、滤片和灯塔位置的有效日照变化。工作艇远光开关同时控制 15 m 暖色调船首补光（低体积雾注入以防挡风玻璃前向散射泛白，并在 70–90 m 外淡出），让两侧湿面和泊位在云墙下仍可辨认。两路补光均使用现有 Forward+ 照明和雾网格，无独立阴影图。[灯塔](../../world/lighthouse/lighthouse.tscn) · [工作艇](../../game/voyage/boat/survey_boat.tscn) |
| 灯口与玻璃 | 方向性发光面模拟菲涅耳瞳孔，亮度随观察方向、太阳高度和滤色变化。玻璃透射随转子相对窗格的位置变化。自发光灯丝、晶体及窗格共同给出可见发光主体与高亮边缘。[灯口模型](../../world/lighthouse/lens_aperture.gdshader) · [窗格透射](../../world/lighthouse/LanternWindowTransmission.cs) · [灯室玻璃](../../world/lighthouse/lantern_glass.gdshader) |
| 远距灯标 | 灯口投影直径从 1.7 缩至 0.6 像素时，油画写回在色调映射前平滑加入锚定灯室的 HDR 灯芯和柔光晕。灯束扫到镜头时短促增亮，颜色和亮度随滤镜、日照、窗框透射及雨雾变化。高档和省耗档均以主视口内部渲染分辨率绘制，并检查灯室前方的场景深度。[灯标投影](../../world/lighthouse/OffshoreBeamGpu.cs) · [HDR 合成](../../world/materials/oil_paint/oil_paint.glsl) |
| 日月与闪电方向光 | 太阳默认角径 0.53°，方向光阴影默认采用 `SoftUltra` 采样。独立的日光阴影选项「性能（固定半径）」使用角径 0°、固定半径 PCF、模糊系数 2 和 `SoftHigh` 采样。正式航行使用两级日月阴影与单级片状闪电阴影，覆盖距离分别为 **110 / 100 / 135 m**。太阳近级联至少保留 8 m。独立站点与编辑器预览沿用天空场景的级联设置。[天空环境](../../world/weather/sky.tscn) · [航行级联](../../world/weather/MaritimeLight.cs) · [画质设置](../rendering.md#画质设置) |
| 常驻辅助灯 | 门廊、书房窗、值班桌、炉火、前室与机房门使用各自的点光或补光。港口作业灯、针塔信号灯、气象掩体荧光与浮标自发光提供局部视觉锚点。[灯塔](../../world/lighthouse/lighthouse.tscn) · [值班室](../../world/quarters/watch_room.tscn) · [前室](../../world/quarters/service_room.tscn) · [港口](../../world/harbour/harbour.tscn) · [针塔](../../world/instruments/calibration_needle.tscn) |

值班室补光 `WatchRoomBounce` 在观察距离 23–34 m 渐退，5.8 m 射程的 `LensExit` 在 100–112 m 渐退。两盏灯在光照渐退期间保留完整阴影，以免室内照明泄漏到外墙。Godot 分别在 45 m 与 124 m 之外停止提交这两个光源的阴影。[值班室](../../world/quarters/watch_room.tscn) · [灯口](../../world/lighthouse/lighthouse.tscn)

## 四类空气与散射效果

| 可见现象 | 当前实现 |
| --- | --- |
| 全景空气透视 | 开启航行能见度后，由大气合成器处理远景消光与色层，同时关闭原生 `Environment.fog` 距离雾。原生距离雾启用时按日夜、暮光、风暴和静海调整。晴天白昼的指数消光系数为 0.00055 m⁻¹。观察点降雨达 2.5 mm/h 时距离雾消光减弱 25%，更低雨率平滑过渡。[环境场景](../../world/weather/sky.tscn) · [大气合成](../../world/weather/MaritimeLight.Daylight.cs) · [雾色驱动](../../world/weather/MaritimeLight.cs) |
| 原生体积雾 | `volumetric_fog_enabled` 开启，全局体积密度为 0，局部雾体注入密度。主视口默认雾长 112 m，各向异性 0.32，环境注入 0.22，GI 注入 0，时间重投影关闭。灯塔 `MarineFog` 是 200 × 72 × 200 m 的 `FogVolume`，三维噪声、风相位、距塔与海面高度共同决定密度；雨的远帘也有独立 `FogVolume`。真实聚光阴影让窗框及障碍物能挡住体积光。[环境参数](../../world/weather/sky.tscn) · [Godot 局部体积雾](https://docs.godotengine.org/en/stable/tutorials/3d/volumetric_fog.html) · [海雾节点](../../world/weather/fog/marine_fog.tscn) · [密度场](../../world/weather/fog/marine_density.gdshaderinc) · [雨帘](../../world/weather/rain.tscn) |
| 拍岸余雾与近场灯束 | GPU 生成的岸雾密度注入同一张相机 Froxel 网格。太阳和月亮的级联阴影为崖壁后方的水汽遮光。灯塔聚光的转向、滤色和电源，以及工作艇的远光灯，经 Forward+ 作用到密度场。工作艇远光使用 **52° 全锥角（26° 半角）与 65 m 射程**的暖卤素聚光与径向抛物面配光片，在 75 m 外关闭阴影、115–140 m 外淡出；局部 `FogVolume` 仅覆盖核心有效散射锥宽（减少约 29% 无效 Froxel 体积），以零纹理水汽丝纹从暖金光芯过渡到冷灰雾缘，并在近灯口退让、白昼抑制及云墙／暴雨下向真实海雾让位，避免过曝发白。聚光灯阴影同时作用于灯束和岸雾。[岸雾](storm-effects.md#拍岸飞沫与浪尖飞沫) · [工作艇](../../game/voyage/boat/survey_boat.tscn) · [船灯散射](../../game/voyage/boat/searchlight_scatter.gdshader) · [远光调制](../../game/voyage/VoyageRuntime.BoatEffects.cs) |
| 灯室局部雾流与侧散射 | 灯室雾使用 24×16×24 格点和 0.5 m 格距，以标称 20 Hz 更新，每次做两个通量子步。门允许海雾交换，玻璃、屋面和楼板划为障碍。密度格以三维纹理提供给局部雾着色器。`LanternMistScatter` 沿灯口采样雾密度、遮挡和透过率，再用局部 `OmniLight3D` 近似雾向墙面和顶棚的侧散射。[雾流域](../../world/lighting/lantern_flow/LanternFlowDomain.cs) · [输运](../../world/lighting/lantern_flow/LanternFogTransport.cs) · [侧散射](../../world/lighting/mist_bounce/LanternMistScatter.cs) |
| 近海与远光交接 | 可见灯口、近场雾束和远光共用主聚光灯的出光坐标。近场沿光锥做三点雾密度积分，从灯口内开始，保留窗框透射和主灯实体遮挡。主灯阴影随观察距离从 80 m 开始渐退。远光开启且实体灯室接入后，近场散射在 100–240 m 世界光程内渐交给远束。远海相机超出原生聚光灯的绘制距离时，起束段用窗框透射和场景深度保留可见散射。关闭远光时使用完整近束包络。近束网格本地长度为 1,248 m，WATCH 以 1.32× 安装时的几何包络约 1,647.36 m。[灯塔场景](../../world/lighthouse/lighthouse.tscn) · [近场散射](../../world/lighthouse/beacon_beam.gdshader) · [WATCH 安装比例](../../world/island/window_station/WindowTowerAccess.cs) |
| 公里级光束 | 截锥延伸至 6.5 km，按风雨消光。首个可见表面截断空气散射，浪谷中的雾光沿实际波面遮挡。实体灯室流送前，从常驻灯口开始积分，并在穿越起束段的长视线上加密近灯采样。暴雨时，重复纹理随雨带位移调制外晕，按步长滤除细节。贴水 14 m 内的水汽随高度渐隐。满强度暴雨的光源与观察路径分别以每米 0.0012 和 0.00085 消光。高档以半分辨率（半宽、半高）积分 14 步，近轴观察用 12 步。省耗档以四分之一分辨率（宽、高各 ¼）积分 12 步。窄芯、外晕和深度共用 RGBA16F 目标，`offshore_composite.glsl` 在油画前按深度做双边上采样。琥珀滤片将亮芯推向暖白、外晕推向琥珀，随后复用场景辉光和色调映射。[远场积分](../../world/lighthouse/offshore_trace.gdshaderinc) · [散射合成](../../world/lighthouse/offshore_composite.glsl) |
| 远处浪面与云雨受光 | 灯塔按同一帧的转子姿态、滤色与消光照亮云、海及雨丝。云墙用可见云体前部的光学取样位置和法线判断受光，只有光锥命中时沿灯源方向做三次短距探测。旋转光与放电共用当帧云层光照附件。海面接收下射光的浅角外缘，由浪面法线驱动 GGX 高光和白水亮纹。中近景现有雨滴按世界位置与观察角增加受光，沿用原来的雨量和遮蔽。[云墙受光](../../world/weather/cloud_wall_volume.gdshaderinc) · [共用光型](../../world/lighthouse/offshore_profile.gdshaderinc) · [浪面反光](../../world/weather/ocean.gdshader) · [雨丝受光](../../world/weather/rain.gdshader) |

合成器中的体积云与云隙光积分、上述 `FogVolume`、光锥积分和空气中的雨/飞沫各有自己的取样域。同一轮扫光同时出现近处窗框投影、远处雾中光柱和水面亮带，分别由聚光阴影、空气散射和接收表面的照明与反射产生。[天空云](../../world/weather/sky.gdshader) · [雾光与复测](../tasks/beacon-lighting.md)

灯室退树后解除密度纹理绑定，重新入树时为雾体重建密度纹理和上传。离树期间设定的天气用于下次入树的雾与光束。树内切换沿用现有渐变。[灯室复入回归](../../tests/LanternFogFlowTest.cs)

## 体素反弹光与项目边界

- 正式 WATCH 峰顶流送场景挂载 `SummitShoulder`（30×18×25 m）和 `LanternChamber`（10×8×10 m）两个 `VoxelGI`。烘焙数据存入岩壁和楼层等静态表面几何及颜料反射率。聚光转向、换色或断电时实时更新间接光，GI 使用半分辨率采样。正式环境全局项为天空环境光、SSAO 和 SSR，浅水焦散在沙床和水体回路中。[WATCH 峰顶场景](../../world/island/window_station/lighthouse_site.tscn) · [峰顶体素尺寸](../../world/lighting/bounce/summit_volume.tscn) · [浅水焦散](../../world/weather/shallow_caustics.gdshaderinc)
- `BeaconBounce` 夹具显式加载旧场景 `beacon_bounce.tscn`，其中保留 `ColumnarCliffs`（68×32×54 m）和 `LanternChamber`，供原始双体积验收复现。[历史烘焙实例](../../world/lighting/bounce/beacon_bounce.tscn) · [反弹光夹具](../../tests/BeaconBounce.cs) · [表面烘焙](../../world/lighting/bounce/BakeBeaconBounce.cs)
- **设计讨论边界**：全岛 SDFGI、硬件光线追踪 GI、实时多次体积散射等仍属于早期设计讨论；灯塔玻璃和灯口使用方向性透射及发光近似。[正式环境](../../world/weather/sky.tscn) · [光照设计提案](../decisions/2026-11-23-lighthouse-lighting.md)

## 雾号与传播

灯塔从关到开时立即发出雾号，随后从开启时刻起每 240 游戏分钟发出一次。听者距灯口 15 m 内即时听到，其他位置按声速传播，达到 8 km 时停止。直达声之后，从偏转方位分别播放崖壁回声和海面反射尾音。距离、遮蔽与浸没改变响度和滤波。复明路线同时检查柴油机、断路器和炭弧起声与灯光包络的交接。[站点定时](../../world/WatchStation.cs) · [雾号传播](../../world/soundscape/LighthouseFoghorn.cs) · [复明音效](../../world/lighthouse/TowerWakeAudio.cs)

## 回归

用 Forward+ 测图像。灯室窗侧检查体积阴影与遮挡，外海低机位看扫光，黄昏在副岛仪器区外平台观察画外灯口倒影。对照时固定灯塔相位，再切电源、遮挡和滤色。[构建与验证](../validation.md)

远光的油画对照使用 `OffshoreBeaconTest` 输出的 `coast-high.png`。巡视场景在默认自动天气下启动（种子 47149），岛时定在午夜，环境倍率设为 0× 以固定天气和起始浪相。镜头位于灯塔转子世界坐标加 `(190, 18, 80)` m，朝向转子以北 130 m。灯塔固定朝北，使用琥珀滤片和高档远光。以固定 60 FPS 在原生 1920 × 1080、2× MSAA、全分辨率飞沫、SDR 和项目默认油画预设下采帧。[截图夹具](../../tests/OffshoreBeaconTest.cs)

| 现象 | 用例 |
| --- | --- |
| 局部雾、窗框遮挡和远光锥 | [BeaconVolume](../../tests/BeaconVolume.cs) · [BeaconWindowSweep](../../tests/BeaconWindowSweep.cs) · [灯塔回归与机位](../tasks/beacon-lighting.md) |
| 工作艇的 52° 灯束、水面亮度和蓝绿色偏移、云墙下的船首补光和岸雾遮挡 | [LaunchSearchlightRender](../../tests/LaunchSearchlightRender.cs) · [ShoreFroxelRender](../../tests/ShoreFroxelRender.cs) |
| 海上 1.5、3.2、6.5 km 的灯芯和柔光晕、迎面闪光、断电、场景遮挡，以及远光随油画颜料变色 | [OffshoreBeaconTest](../../tests/OffshoreBeaconTest.cs) |
| 成熟云墙下灯口到光束的连续性和塔边补光 | [OffshoreBeaconTest](../../tests/OffshoreBeaconTest.cs) |
| 海上读档后的首个可操作画面、成熟云墙下的灯口和起束段、浮动原点下的光学相位 | [WatchOffshoreResumeTest](../../tests/WatchOffshoreResumeTest.cs) |
| 浪谷中低于平均潮位的空气散射，以及真实水面遮住远束、灯芯和光晕，覆盖单采样与 2× MSAA | [OffshoreBeamSurfaceTest](../../tests/OffshoreBeamSurfaceTest.cs) |
| 远光包围体跨相机平面、视锥外剔除与画面边界 | Headless [OffshoreBeamBoundsTest](../../tests/OffshoreBeamBoundsTest.cs) 检查裁剪后的保守提交范围。 |
| 局部间接光、灯室雾流与侧散射 | [BeaconBounce](../../tests/BeaconBounce.cs) · [LanternFogFlowTest](../../tests/LanternFogFlowTest.cs) · [LanternMistScattering](../../tests/LanternMistScattering.cs) |
| 标准与 WATCH 安装比例下的窗框透射、复明能量，以及 240 m 近束剔除边界 | [Wave2DIslandLightingTest](../../tests/Wave2DIslandLightingTest.cs) |
| 初次开灯、每 240 游戏分钟的雾号周期、距离传播、时钟跳转与关开重置 | [LighthouseFoghornTest](../../tests/LighthouseFoghornTest.cs) |
| 扫海、近岸亮光与积水中的画外倒影 | [BeaconSeaSweep](../../tests/BeaconSeaSweep.cs) · [BeaconReflections](../../tests/BeaconReflections.cs) |
| 夜航中扫光掠过云墙、贴海雾和浪峰 | 正式航行云墙回放，固定斜侧和近轴镜头核对断电、灯束进入和扫离。墙面局部转暗、波面遮挡和滤片颜色在相同天气和时间下对照。[云墙航行回放](cloud-rendering.md#终局云墙) |
| 灯芯和闪电的线性亮度、色调映射 | [BeaconHdr](../../tests/BeaconHdr.cs) · [显示链路](oil-paint.md#景深色调映射和暗部颗粒) |

[灯塔参考帧](../media/beacon-lighting.jpg) · [画面任务索引](../tasks/index/rendering.md)
