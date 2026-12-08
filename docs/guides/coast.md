# 海面、海岸与潮池

本页说明四层 FFT 海谱、近岸浅化、卷浪、泡沫输运、潮池门槛与海面反射和折射。主海面分块和航行测深见[群岛航行](voyage.md#随玩家移动的海浪细节)。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [Ocean](../../world/weather/Ocean.cs) · [FftSea](../../world/weather/FftSea.cs) · [ShoreBreakerChart](../../world/weather/ShoreBreakerChart.cs) · [SeaSkyReflection](../../world/weather/SeaSkyReflection.cs) |
| 主要代码目录 | `world/weather/`（`Ocean*.cs`、`FftSea*.cs`、`WaveParticles*.cs`、`ShoreBreaker*.cs`、`FoamTransport.cs`、`TidePool*.cs`、`SeaReflection*.cs`）· `world/island/littoral/` |
| 关联专题 | [群岛航行](voyage.md) · [体积云与云影](cloud-rendering.md) · [风雨、飞沫与镜头](storm-effects.md) |
| 任务与决策索引 | [海面与海岸任务](../tasks/index/coast.md) · [岸边来物决策](../decisions/2026-11-24-shore-flotsam.md) |

## 从波形到浪面明暗

脚位、眼点和近裁面四角通过 `SampleVisibleSurfaceHeight` 读取位移后海面三角形和潮池的可见水位。连通潮池在浪谷仍可显露留存池水，来浪越过池面且可见时切回海面。脚位与镜头沿用渲染侧的连通门槛、留存覆盖和交接规则。脚底浸深达到 1.24 m 时开始游泳，浅滩有支撑且浸深低于 0.89 m 时恢复步行。船上由甲板承托脚位，越舷水可单独淹过镜头。[共同水线](../../world/weather/Ocean.VoyageSurface.cs) · [连通池水](../../world/weather/TidePoolStateController.cs) · [池面着色](../../world/island/littoral/tide_pool_surface.gdshader) · [游泳状态](../../architecture/Watcher.Domain/Locomotion/WaterMovement.cs) · [甲板水线回归](../../tests/BoatDeckFloodRender.cs)

| 视觉来源 | 数据与画法 |
| --- | --- |
| 开阔海面形体 | 两个天气涌源共用长涌带（默认域 512 m，可选 384 m），80 m 带提供局地风浪。正式场景以 20.5 m 和 6.75 m 的两个域叠加短风浪和细浪。四带各自做 64² IFFT，按波时 12 Hz 发布同一对快照。船体、浮标、水线及破浪读同一波面。换风时旧浪衰减，新浪按风向和风区增长。[天气涌源](../../world/weather/OffshoreSwellHistory.cs) · [四带发布](../../world/weather/FftSea.cs) · [可编辑波谱](../../world/weather/processes/swell/four_band_sea.tres) |
| 岛近处波形 | 烘焙海床深度、岸坡与模型挡浪场控制浅化、折射、背侧波幅和反射。普通碎浪的浪身、白沫由主海面绘制，沙面材质处理上冲。`ShoreBreakerChart` 沿等相位线生成连续的浪脊条带与着岸泡源；强浪另用 `BeachRollers` MultiMesh 绘制翻卷水唇与落水。风浪卷尖由 `CrestFronts` 追踪，岩壁使用切片水线。[测深](../../world/weather/CoastalBathymetry.cs) · [挡浪](../../world/weather/SwellShelterField.cs) · [卷浪条带](../../world/weather/ShoreBreakerChart.cs) · [翻卷着色](../../world/weather/beach_roller.gdshader) · [实录与回归](../tasks/storm-shore.md) |
| 波面细节及散射 | 主海面用位移后的位置计算入水吸收和出水消光，以天光、太阳和云影驱动解析单次散射。光程来自受校验的屏幕深度或烘焙海床，入水方向按局地太阳透过率插值。泡沫和夹气沿实际波形分布，背光薄浪峰另有透光。FFT 坡度和风纹的未解析方差并入 GGX 粗糙度，粗糙度同时调节掠射菲涅耳。远处深水趋向散射极限并与天空地平线色融合。[主海面着色器](../../world/weather/ocean.gdshader) · [风纹法线](../../world/weather/wind_sea_face.gdshaderinc) · [海面直射光](../../world/weather/sea_cloud_light.gdshaderinc) · [水体散射](../../world/weather/sea_scattering.gdshaderinc) |
| 白沫与泡沫保存 | 新生破浪白核、溶入水体的气泡、表面薄膜、轨迹残泡、风列白沫和回流细丝各有贡献。`FoamTransport` 的历史场使白沫随水漂移和衰减，局部岸浪追加源项。近处保留泡核遮阳、溶解泡视差和细丝，远处用像素覆盖近似抑制闪烁；异常静海压低破浪、风纹和泡沫。[海面光学](../../world/weather/ocean.gdshader) · [泡沫历史](../../world/weather/FoamTransport.cs) · [风浪白沫细节](../tasks/storm-foam-optics.md) |
| 实际水线与岸面 | 利用屏幕深度及烘焙测深共同识别沙床和前后遮挡。极薄水边有羽化和窄接触影，退水后沙床保留湿带及短时断丝。岩石用不同水位的断面场确定贴岩泡沫和近岸回冲。泡粒密处形成白沫，退水时疏处露出水色。拍岸、浸水、排干与降雨共同改动岸面色泽、粗糙度和反射。[沙面材质](../../world/island/littoral/sediment.gdshader) · [岸涌着色](../../world/weather/shore_impact/coastal_swash.gdshaderinc) · [岩壁水线](../../world/weather/shore_impact/rock_waterline.gdshaderinc) · [岸线像素回放](../tasks/storm-sea-rendering.md) |
| 大浪后的退水 | 开敞浅岸按实际海床和来浪记录最近淹过的水层。浪背经过后，浅滩上的存水按水深差和坡度排回海里。主海面、岸床、涉水查询、浪花底部和回落碰水共享这条水线；下一道浪超过它时仍直接使用来浪水位。封闭潮池继续按各自的溢流门槛排水。[岸边水量](../../world/weather/ShoreBackwashField.cs) · [退水实测](../tasks/shore-backwash.md) |
| 岩岸浪击 | GPU 按各湿岩触点的实时波面和来向检测撞击，以当地静水位为零点记录浪高。每点保留三道撞击的水位、入射角和近岸水深，共同驱动退水、贴岸泡膜、飞沫和湿痕。[撞击记录](../../world/weather/shore_impact/coastal_impact.glsl) · [水柱、余雾与绘制](storm-effects.md#拍岸飞沫与浪尖飞沫) |
| 工作艇水线 | 主海面、外海卷浪和沙滩破浪按刚体插值位姿与船壳剖面裁切，在舷侧保留少量水面搭接。主海面以真实浪面距船壳的距离生成贴船泡沫和卷入空气，宽度随海况改变，纹理随波钟和水体轨道位移变化。在有足够水深的船边抑制沙滩羽化，避免贴船水面出现透明缝。[船壳剖面采样](../../world/weather/launch_waterline.gdshaderinc) · [水线回归](../../tests/VoyageHullWaterlineTest.cs) |
| 浅水焦散与潮池 | 沙床接收器从实际波面坡度近似折射聚光，按日照透射、水深和像素尺寸渐退。潮池以 0.25 m 网格烘焙海床和外海连通门槛，运行时更新积水高度与湿度。涌浪越过门槛时重新接入外海浪形与泡沫，退潮后独立池面保留折射、吸收、波纹和湿边。[浅水焦散](../../world/weather/shallow_caustics.gdshaderinc) · [潮池着色](../../world/island/littoral/tide_pool_surface.gdshader) · [潮池与外海交接](../tasks/tide-pools.md) |

浮力和漂移用固定 **0.22 米**采样尺度读取海图波面。渲染在粗格过滤短波，在片元保留像素可分辨的风纹。脚位和镜头水线沿当前三角形插值。[波面查询](../../world/weather/Ocean.cs) · [主海面分块](#主海面分块) · [冻结浪钟移动回归](../../tests/OceanSurfaceGridTest.cs)

常规深水的片元按海图波形源坐标重采 FFT 快照。浪峰高度、曲率和挤压驱动白沫与薄峰透光，反射使用按像素过滤的谱坡度。片元将相邻视线投到局部水平面，并在掠视浪侧时根据波面坡度扩大像素覆盖范围。航行风浪与短风浪的反射坡度按快照的坡度方向和两个覆盖轴过滤，低机位仍能看清横向的碎反光。长涌、最细风纹和白沫细纹按像素覆盖的长边过滤，像素内无法分辨的坡度方差并入微表面粗糙度。冻结浪钟的 D3D12 回归在同一海图点比较连续帧亮度，分别检查分块切换和镜头前后移动。[海面着色](../../world/weather/ocean.gdshader) · [坡度过滤](../../world/weather/offshore_fft_optics.gdshaderinc) · [浪缘亮度回归](../../tests/OceanSurfaceGridTest.Visibility.cs)

WATCH 的渲染测深纹理在创建时将外缘 **14 米**内的海床高程平滑过渡到外海的 **48 米**深度。波浪深度、岩石比例、潮位权重和 CPU 测绘查询继续使用原始数据。海面每帧沿用同一张纹理和原有采样。[测深纹理](../../world/weather/CoastalBathymetry.cs) · [测深回归](../../tests/CoastalBathymetryTest.cs)

普通零风保留长涌，并在 80 m 频带叠加来自多个方向的中型涌浪，参考波长 10 m。正式海谱的 `BackgroundMediumSwellRmsMeters` 为 0.18 m，单计该带相当于约 0.72 m 显著波高。`BackgroundShortSwellRmsMeters` 为 (0.048, 0.016) m，分别控制短浪与细浪的背景高度均方根。所有波段的实际浪高还受各带贡献系数影响。局地风速从 0 增至 4 m/s 时，背景涌浪随局地风浪的增长连续退去。短涌方向响应的时间常数为起风 1.2 环境秒、落风 12 环境秒。较长的既有风浪转向后保留原有能量记忆，近谱峰按 19 环境秒衰减，较高波数可缩短至 7 秒。异常静海权重压低背景涌浪。[海谱配置](../../world/weather/processes/swell/four_band_sea.tres) · [静风涌浪及恢复回归](../../tests/CalmCrossSwellTest.cs) · [风浪历史](../../world/weather/WindSeaHistory.cs)

落水白沫写入覆盖岸区 256 m 见方的 192² HDR 双缓冲。浪钟推进的每个显示帧都沿水面质点的轨道位移与近岸流速回溯，并沿拉伸方向扩散。浓度下降时，粗细两层 Voronoi 泡壁以不同阈值断开，海水先从泡孔中露出，最后剩下零散的粗泡丝。浪钟冻结时保留同一张历史图。[泡沫输运](../../world/weather/foam_transport.gdshader) · [泡壁侵蚀](../../world/weather/shore_impact/coastal_swash.gdshaderinc)

岸区泡沫跨 FFT 一拍时，可用上一对快照的旧下端点回溯位移、面积和贴岩浪高变化。需要回溯且缺少有效旧端点时，最多外推一个快照间隔。输运中的面积浓缩和扩散位移也各自限幅。[历史端点绑定](../../world/weather/FoamTransport.cs) · [跨拍求值](../../world/weather/fft_sampling.gdshaderinc) · [泡沫输运](../../world/weather/foam_transport.gdshader)

### 航行外海的短浪与残泡

航行镜头以潮面为基准，在 2–4 km 将海网格逐渐弯向地球曲面。正式玩家在镜头前向深度约 1.80–2.21 km 将开阔水面的浪纹和镜面反射淡入解析海面。交接按当前透视远裁面的 75%–92% 计算，并检查背景海面交点及不透明遮挡。长裁剪镜头在 6.5–7.5 km 交接。视线在裁剪面外继续与半径 6,371 km 的水面求交，同一交点裁剪近水平方向的云与远雨。[远海着色](../../world/weather/atmosphere/maritime_far_sea.gdshaderinc) · [航行地平线回放](../../tests/VoyageRouteReplay.SeaVisibility.cs)

解析远海的低角度太阳反光从 0.7–1.6 km 渐入，按海面交点复用网格海面的云影透射图。阵风下反光带更宽、更暗，随后和远海底色一起经过空气透视。 [天空中的解析远海](../../world/weather/atmosphere/sky_passes.gdshaderinc)

FFT 选帧、频谱相位和航程存档使用双精度浪钟。CPU 发布当前快照的插值权重和两帧的间隔秒数，GPU 以当前浪相为基准计算附近时刻的浪面和速度。岩岸浪击的 30 Hz 调度也使用双精度，补充测绘与回拨可以触发立即刷新。离开近岸效果范围时释放旧越浪和沿岸推力，水线效果按自己的范围更新。[海面时钟](../../world/weather/Ocean.cs) · [快照时钟](../../world/weather/FftSea.SnapshotClock.cs) · [岸击采样](../../world/weather/shore_impact/CoastalImpactGpu.cs)

外海方形浪使用无遮蔽透过系数，有局地挡浪场时按岸区采样。远岛浪、雷击与水柱查同一海图水深，水下散射和微粒用海图原点保持重定位前后的相位。[航行水面](../../world/weather/Ocean.Voyage.cs) · [航海连续性回归](../../tests/VoyageSeaContinuity.cs) · [水下回归](../../tests/UnderwaterOpticsRender.cs)

四带均从各自的位移频谱乘 `i·kx`、`i·kz` 得到两轴坡度与水平形变。每个时间端点有四个 195 行图块，全图 64×1560，前后端点按共同波时插值。位移层的 A 通道保存有符号的高度曲率近似，单位为 m⁻¹。它取周期网格高度的负拉普拉斯差分，凸脊为正，凹谷为负。岸浪、卷浪和泡沫按合成形变识别破浪。浮标按圆形吃水面上的四根对称水柱取平均高度和倾斜，窄浪从浮标中心经过时两侧受水仍平衡。[FFT 快照](../../world/weather/FftSeaSpectrum.cs) · [浮标](../../world/harbour/Buoy.cs)

FFT 用三个连续缓冲槽分别承载下端点、上端点和预取帧。每槽的四带由工作线程写入不同切片，等待两个当前端点都完成并提交图集后，才公开快照对及其版本。场景线程可直接使用 RenderingDevice 时，连续一拍经独立暂存纹理把旧上端点搬到下端并写入新上端点。跨拍、回拨或重置时提交完整图集。分离渲染线程走 `ImageTexture`，每次提交用独立的 `Image`，供渲染队列持有到上传完成。[快照槽发布](../../world/weather/FftSea.cs) · [图集上传](../../world/weather/FftSea.Atlas.cs)

Forward+ 将当前快照对预混到 64×780 的 RGBA32F 纹理供主海面顶点和片元双线性采样。其他时刻仍从原图集插值。主海面隐藏时停止预混并撤销其材质权重，再次显示时立即预混当前快照对。[快照预混](../../world/weather/FftSurfaceResolve.cs) · [可见性与发布回归](../../tests/Wave2AOceanParityTest.cs)

`WaveProfile.Chop` 和 `Ripple` 的 `DomainMeters` 决定一张 64² 海谱图覆盖的海面宽度，每格为域长除以 64。`PeakWavelengthMeters` 指定选频窗和空间滤波的参考波长。两个参数各自填 0 时沿用该带默认值，短浪为 24 米域、4 米参考波长，细浪为 8 米域、1.4 米参考波长。风区与水深也会影响实际能量峰。水线、白沫和岸击共用这组物理尺度。[短浪参数](../../world/weather/processes/WindWaveBandProfile.cs)

正式场景为短风浪和细浪分别指定 3.05 m、1.18 m 参考波长，风区为 2,000 m、340 m，贡献为 1.12、1.17。短浪在长涌两侧产生更多相互错开的脊线。可在 `WaveProfile` 独立调整各带贡献、交叉来向、成组强弱与空间扭曲。频率循环周期为 0 时连续传播，固定谱力下可用正周期制作回放。[正式海谱](../../world/weather/processes/swell/four_band_sea.tres) · [测得的浪峰数量](../tasks/ink-wavelets.md)

近景细浪用两张透明的四格水墨切图描出勾线与淡染。两层颜料密度烘在同一张纹理里，一次读取即可让细笔跟着真实短浪的高度与坡面变化，淡墨调节水色，亮笔随天光和反光显现。画幅按海图坐标错位分布，随 14–34 m 视距渐退，笔画小到难以占满一个像素时也会淡出。表面材质的 `wavelet_ink_strength` 可从 0 调到 1，正式值为 0.0（默认关闭以保持近景海面干净）。[勾线原图](../../world/weather/ink_wavelets/brush_lines.png) · [淡染原图](../../world/weather/ink_wavelets/dilute_wash.png) · [笔触着色](../../world/weather/wavelet_ink.gdshaderinc)

航行镜头周围有 **48 米**和 **240 米**两张 192² 残泡图，分别按 **0.25 米**和 **1.25 米**海图格滚动。两域按环境时间 12 Hz 读取 FFT 挤压、坡度和卷浪，沿海流与轨道位移回溯。距窗口中心 16.8–23.52 米时由细格过渡到粗格，103.2–120 米时粗格退净。主泡膜在常态海况停止补给后的名义半衰期约 0.79 秒（衰减率 0.88 /s）；随浪高尺度（`wave_scale` 1.30–2.50）增强，深卷气泡上浮滞留将衰减率连续缓降至 0.24 /s，并叠加表层风漂（最高 0.62 m/s）与顺风各向异性拉伸扩散，使高能破浪拖出绵长泡带。近域另用 128² 四通道记录每一频带实际破浪的时间和强度，长涌、风浪、短浪、细浪的名义半衰期分别为 1.07、0.73、0.48、0.33 秒。冻结波钟会保留历史，原点迁移保留海图位置，恢复波时、海图窗口跳出和异常静海各按覆盖范围清空。[窗口与生命周期](../../world/weather/OffshoreFoam.cs) · [逐带残泡](../../world/weather/offshore_band_transport.gdshader)

浮标与工作艇齿轮箱用各自的上下两张正交高度图识别与浪面的交集。封闭实体沿每条竖线最多占一个连续高度区间，因此将朝上和朝下的三角面分别投影到两个 2D 视口，直接插值高度。泡膜沿真实接触处补给，物体离开后仍可暂留，垂直堆叠物体中间的空隙保持开敞。船壳继续按水线剖面裁切，船尾推进器继续写入船尾迹。两级浪泡覆盖和动态接触可分别在海面配置中启停。[高度图](../../world/weather/WaterContactAtlas.cs) · [接触回归](../../tests/WaterContactCaptureTest.cs)

外海接触泡膜的两张历史视口按固定顺序消费近域、远域历史和接触高度图，轮换读写目标时仍先绘制上游数据。浪尖 `Spindrift` 的水滴与雾沫材质分别按水面调制版本更新，复用当前海面的波形参数。[接触泡膜排序](../../world/weather/OffshoreFoam.Contact.cs) · [飞沫绑定](../../world/weather/Spindrift.cs)

详细、渐混和简化深水材质共用位移后海面的残泡浓度，并由 `offshore_surface_foam_layers` 拆分为表层蕾丝网沫与次表层冷灰微气泡云；中远距（像素覆盖至 3.6 m）叠加顺风中尺度脉络打破 1.25 m 历史格块，避免油画滤镜下出现锯齿方格。岸区与外海重合时取较高的覆盖值，浅水与窗口边缘平滑淡出。`offshore_foam_reference_mix` 为 0 时选用项目泡壁，为 1 时选用上游密度图。两种底纹都在漂移的水体坐标中弯曲，局部浓淡使积沫处泡壁连片、排水处露出海面。清水镜面光照使用 Beckmann/Smith，凹谷天光遮蔽沿全部分辨格距（96–220 m 渐隐）压暗波谷反射与深水体色，高能风浪下简化深水继续保留斜交次级碎浪法线、远脊破浪白冠与贴浪低空海雾渐融；低角度看浪峰时可见薄峰透光与近水泡缘亮光。四带的高度与物理坡度保持共享，独立低频遮罩调节局地光学坡度和未解析方差。[材质采样](../../world/weather/offshore_foam_film.gdshaderinc) · [波谷光照](../../world/weather/sea_wave_lighting.gdshaderinc) · [原始底纹对照](../tasks/offshore-foam-history.md) · [四带波形与光学](../tasks/four-band-reference-sea.md) · [白沫重复度与实景](../tasks/calm-cross-swell-and-foam.md)

普通风浪的凸脊按四带尖峰度、高度、风速和像素覆盖渐显薄泡丝，与残泡共用一遍泡壁纹理采样。最短频带的权重较低，让细风纹保留清水质感。清水风纹加强了交叉的细短法线，并用已过滤的风纹坡度调节阴天的表面明暗。白沫处和静海会减弱这层明暗变化。[曲率与白沫覆盖](../../world/weather/ocean.gdshader) · [风纹着色](../../world/weather/wind_sea_face.gdshaderinc)

外海的新生白冠在原有破浪范围内形成长短不一的泡团。详细和简化深水着色都从随水体运动的坐标采样同一米制分布，用两个像素梯度做各向异性过滤。暴雨中的高强度浪峰在少部分浪群中仍可形成长段。分段强度随水深 12–22 米和视距 24–46 米渐入。诊断回放 `OffshoreFoamReplay whitecap-freeze` 在冻结的同机位分别记录起沫强度、新生覆盖和深水混合权重。[外海白冠覆盖](../../world/weather/ocean.gdshader) · [冻结帧诊断](../../tests/OffshoreFoamReplay.Whitecap.cs)

转头和前进复测使用 `OffshoreFoamReplay whitecap-motion` 与 `--fixed-fps 60`，从同一批海图点比较白冠覆盖的帧间变化。`whitecap-timing` 使用真实时钟按 A1/B1/B2/A2 测根视口 GPU 和整帧间隔。两项对照都从 `.godot/whitecap-qa/baseline.gdshader` 读取基线版本的 `world/weather/ocean.gdshader`。[白冠运动与计时回放](../../tests/OffshoreFoamReplay.WhitecapMotion.cs)

实体卷尖和它的起沫遮罩共用同一条浪脊。常速推进时，复测的位置、朝向和强度修正分摊到下一次调查前的 0.10 波秒。浪冠沿脊错开翻滚相位，白沫团、水丝和泡粒在卷尖自身的米制坐标中随浪龄卷动和排水。细水丝与泡粒小于像素可辨范围时，逐渐过渡到平均覆盖率。[浪脊追踪](../../world/weather/CrestFrontTracker.cs) · [卷尖材质](../../world/weather/crest_lip.gdshader) · [同波时复测回归](../../tests/CrestFrontTest.cs)

主海面按观察射线在近裁面处所处的介质选择可见界面。全干镜头显示水面上侧，全湿镜头显示水下侧，半浸没按四角水深逐像素选择。近裁面水深只用于同一眼点。[介质与相机绑定](../../world/weather/submersion/WaterlineView.cs) · [半浸没回归](../../tests/SeaViewMediumRenderTest.cs)

### 半日潮与风暴来物

默认 `LockedFullMoon` 使用 12 岛时小时一轮的半日潮，振幅 0.9 m。`Synodic` 随环境时钟推进月相，以月潮叠加三分之一振幅的太阳潮，产生大小潮。North Reach 的 125 m 二维流场将海图底流与连续涨落潮叠加。风暴结束时记录尾段风，每批来物的风漂随漂泊时间衰减。在固定海图坐标上用 8 环境秒的中点步预演路线，岸线截获后至少留一个半日潮周期，再按水位和离岸流判断复漂。[潮位](../../world/weather/Ocean.Tides.cs) · [月相配置](weather-runtime.md#昼夜光照与大气配置) · [流场](../../world/voyage/north_reach_hydrography.tres) · [漂流轨迹](../../game/voyage/offshore/flotsam/FlotsamDrift.cs)

用 `offshore-encounters` 启用正式航行入口。只有正式风暴阶段结束才能投放，每个源区候选至多四件，每批避开距玩家或工作艇 850 米以内的位置。全海最多保留 36 条源记录，每渲染帧最多积分 40 步。完成的轨迹按经过的 512 米格索引，船周沿用最多 54 组显示、10 个近景对象的外海合批，岸上最多显示四件。海上用挠钩回收，退潮后可在岸上拾取，两者各给一份修补料。存档保存风暴状态和未回收的源记录。 [供给与分帧索引](../../game/voyage/offshore/flotsam/StormDriftField.cs) · [岸上交互](../../game/voyage/VoyageRuntime.StormDrift.cs)

从仓库根目录运行 `& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyageSurfaceCurrentTest.cs`。回归检查每日高潮与低潮次数、北侧潮流反向、四种潮相和四种风向的单日净迁移及各岸到达比例，并验证风暴释放、分帧恢复和领取去重。CPU 查询计时用于诊断。发行版在原生 1440p 下运行 `voyage-replay offshore-probe offshore-pair offshore-case=storm-drift native-1440`，同机对照无风暴流迹与 36 条满载流迹。 [回归](../../tests/VoyageSurfaceCurrentTest.cs) · [航行回放](voyage.md#release-性能复测与回放参数)

运行 `& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/OffshoreEncountersTest.cs '--' offshore-fixture storm-drift-only`，验证岸上准星交互、修补料结算与存档去重。 [岸上实操回归](../../tests/OffshoreEncountersTest.StormDrift.cs)

### 主海面分块

主海面使用海图固定的十二级规则栅格，最近一级格距 0.22 米，格距逐级翻倍。镜头选取一组嵌套覆盖窗口，外级留出内级已覆盖的面积。窗口边界对齐下一级的块边，选块和实例上传只在跨过窗口移动阈值时发生。一套 4×4 单元网格以一个批次绘制最多 1,884 块，共 60,288 个三角形。顶点按各自视图的保守位移范围跳过视锥外的波形计算。[块选择](../../world/weather/OceanTileLayout.cs) · [绘制批次](../../world/weather/OceanTileBatch.cs)

细网格在分级带内逐渐贴合下一级已位移的三角形。细格点使用其自身和两个固定粗格端点取样，切换前完全重合到同一条粗格边或对角线。镜头水线和画面共享分级、位移与三角形，航行原点迁移沿用同一海图格点。地平线的曲面投影仍沿用远海交接。[GPU 分级](../../world/weather/ocean_tiles.gdshaderinc) · [水线三角形](../../world/weather/Ocean.VoyageSurface.cs) · [风暴跨块及接缝回归](../../tests/OceanSurfaceGridTest.cs)

### 驾驶位下的宏观水丘

航行海面在四层 FFT 下叠加连续周期起伏场与顺着海图移动的 12 组丘谷。种子 62417 在 2,048 m 周期域内生成四组非共线长波（波长约 248–497 m，精确零均值，随海图漂移并柔和呼吸），再叠加大规模主脊、两条偏置支脊和邻谷，域扭曲为 4 m；连续起伏场使用精确方向坡度上界、实体丘群使用重叠图团上界，并与临时水丘共享 24° 总坡度上限。满幅海况下全海超过 80% 面积脱离平水面（`|h| ≥ 2 m`），全海高差可达约 45 m。每 12 Hz 浪时快照在 4 m 网格上发布两轴坡度和分成主值、残差的有符号高程，峰权从插值后高程计算。船舷、八个浮力点和材质取同一对时空样本；远距覆盖在格距 56–190 m 平滑淡出，阴天云层下仍保留坡向与峰谷明暗层次。[水丘资源](../../world/weather/hills/offshore_hills.tres) · [丘组布局](../../world/weather/hills/OceanHillSystem.Layout.cs) · [高程纹理](../../world/weather/hills/ocean_hill_bake.glsl)

区域风速同时驱动短风浪、外海丘峦和极端海况下的长涌振幅。丘峦和长涌增幅共用风雨强度包络（干静下限 0.28，风速按 1.15 次幂响应）。**40 m/s 无雨**即可达到满幅，**26 m/s 配 60 mm/h**也能达到同一强度。满幅时已启用的长涌至少达到暴雨谱的均方根浪高，并沿用当前阶段的来向、周期和两源比例。默认暴雨的丘高权重约 0.73。撤离风暴战役下，时间渐强曲线另提供由 0.36 递增至 1.00 的先导涌浪丘高下限（0.72 次幂），使外海丘峦随游玩时间持续放大。强度变化后，升高约 12 环境秒、回落约 30 环境秒走完 90%，暂停时冻结。异常静海压低波幅并将丘峦权重降到零，航程保存风雨响应进度。[风雨响应](../../world/weather/RegionalSeaWeather.cs) · [海谱振幅](../../world/weather/FftSea.cs) · [风速回归](../../tests/WeatherProcessIntegration.cs)

短浪依据坡面高程改变振幅与水平挤压，部分垂直位移沿丘面法线投影，谷底由丘形导致的波高增益至少为 0.95。最终波面驱动船体、临水镜头、碎沫和飞沫。丘峦坡度上限默认 24°。岸区保护使用全航图各岛的浅水、岸缘和泊位，过渡带同时衰减高度与坡度。临时水丘随浪时隆起和消退，沿实际海图位置移动。航行横袭大涌与疯狗浪经同一共享海面链路叠加至多 2 槽解析非对称陡浪与精确坡度，复用海面噪声纹理生成撕裂浪脊白沫与冷翠透光，并在视锥纵向上界中一并计入。[岸线保护](../../world/weather/hills/OceanHillCoast.cs) · [共享浪面](../../world/weather/ocean_surface.gdshaderinc) · [疯狗浪表面](../../world/weather/rogue_wave/rogue_wave_surface.gdshaderinc) · [疯狗浪光学](../../world/weather/rogue_wave/rogue_wave_optics.gdshaderinc) · [海面发布](../../world/weather/rogue_wave/Ocean.RogueWaves.cs)

主海面的 Gerstner 水平位移按长涌、中风浪和细浪三组分带限幅，预算分别为 0.27（拐点 0.18）、0.10（拐点 0.07）和 0.08（拐点 0.05），合计 0.45。外海的前两带有 5.8 m、1.8 m 等效格距下限，到近岸平滑回到实测格距。粗格端点沿用细一级的边长作为位移预算，保持分级混合中的三角形朝向。渲染和 CPU 水线共用限幅，轨道速度对同一受限位移求导，计入限幅系数的变化。破浪强度沿用原始波形的挤压。[CPU 限幅与导数](../../world/weather/OceanSurfaceGrid.cs) · [GPU 限幅](../../world/weather/swell_orbit_limit.gdshaderinc) · [网格回归](../../tests/OceanGridWindingTest.cs)

按反引号打开调试控制台，在「环境／海况 → 外海水丘 → 丘群形状」调整「丘高倍率」。正式航行默认为 1.95×，可在 0～2× 间调整。它同时抬高丘顶、加深谷底，实际幅度受丘峦最大坡度、近岸衰减和区域风雨影响。在固定浪钟下切换完整海面、仅宏观、仅波浪、高程、坡度与等高线，可分别校准船边细浪和远处水墙。坡度热图显示宏观坡角，等高线间距以米计。[海况面板](../../game/debug/DebugSeaPanel.cs) · [水丘回放](../../tests/OceanHillReplay.cs)

### 全海图外海抬升与自适应归零

撤离战役的外海额外抬升随风暴在 18 分钟内由 0 m 增至 24 m（1.45 次幂），作用于整片外海和解析地平线，随航程时钟恢复。CPU 与 GPU 共用 18 处保护区（8 个岛屿胶囊包络和 10 个巨构旋转包络盒），保护区仅把额外抬升归零，实时潮位继续叠加。天然礁石可随外海抬升淹没。过渡带最小宽 90 m，随抬升高度按 9° 坡角上限扩展，24 m 抬升时约宽 284 m。自由航行重置额外抬升，调试「海况」页可在 0–60 m 手动覆盖并恢复自动。[保护区配置](../../world/weather/VoyageOffshoreRiseCoast.cs) · [高程场](../../architecture/Watcher.Domain/Voyage/OffshoreRiseField.cs) · [着色高程](../../world/weather/offshore_rise_surface.gdshaderinc) · [运行时接入](../../world/weather/Ocean.OffshoreRise.cs)

主海面、水线、浮标、巨构、漩涡、疯狗浪、深海巨兽和浪冠追踪共享局地高程。陆架雾按每个世界采样点的水位裁切并随抬升加高，传统与共享雨层采用观察区的平均水位。[局地平均水面](../../world/weather/Ocean.OffshoreRise.cs) · [雾与雨的水位接入](cloud-rendering.md#终局云墙)

## 光源与环境如何进入反射

| 反射或折射来源 | 触发、约束与可见范围 |
| --- | --- |
| 海面天空缓存 | 详细和简化深水共用已发布的天空方向图与 GGX 粗糙度图。上半球直接查图，近地平线按波面位置补算云墙和大气。[天空反射采样](../../world/weather/sea_sky_reflection.gdshaderinc) · [图集规格与发布](cloud-rendering.md#天空云影和倒影的关系) |
| 静态海面反射遮挡 | 海面与浪尖沿反射方向检查静态高度图。先跳过射线未触及的图集或区域组，命中部分按原区域和纹素取样。仅将整棵子树均为固定实体的岩体、墙体或屋顶加入 `sea_reflection_occluder` 组；风动植被、布料、雨衣、玻璃与架空桥面**不得加入**，避免每帧触发全图重建。[遮挡采集](../../world/weather/SeaReflectionOccluders.cs) · [栅格化](../../world/weather/SeaReflectionRaster.cs) · [反射遮挡着色](../../world/weather/sea_sky_occlusion.gdshaderinc) |
| 外海巨构倒影 | 专用低分辨率视口捕获当前可见的近景或轮廓代理。按潮面裁切模型，保留桥面和平台下的透空。清水按波面法线、粗糙度和 Fresnel 混合巨构颜色与天空倒光，泡沫覆盖反射。远离巨构或镜头浸没时停用捕获。[捕获](../../world/voyage/obstacles/surface/VoyageStructureReflection.cs) · [反射采样](../../world/voyage/obstacles/surface/voyage_structure_reflection.gdshaderinc) |
| 异常静海反光 | 静海材质使用动态天空缓存和静态遮挡，静海权重收拢风纹、白沫和浪形。海面在主视口的透明阶段合成。[静海海况](../../world/weather/Ocean.cs) · [天空倒影](../../world/weather/sea_sky_reflection.gdshaderinc) |
| 观测台积水 | 副岛观测台的水洼按视角、中心距离和积水量启用，15–18 m 渐退，256² HDR 捕获可反出主镜头外的设施。捕获同步天空、环境光与雾，关闭自身的 SSR、SSAO、SSIL、辉光和颜色校正。WATCH 灯塔入口用石地湿面表现降雨。[观测台场景](../../world/island/window_facilities/instruments.tscn) · [积水行为](../../world/lighting/reflections/PorchPuddle.cs) · [捕获环境](../../world/lighting/CaptureLighting.cs) |
| 普通湿岩、湿砂与浅水折射 | 湿石按海岸地形高度图检查掠射反光遮挡，近岸白浪额外提供局部反射辐亮度。湿沙同时有本体变暗、薄水镜面、潮池湿度和干沙残泡。主海面浅水折射覆盖南湾、港口及其他近景水域。偏移采样检查颜色足迹内最近深度、局部波面、深度连续性与潮池连通性，遇到出水船舷或桩身等前景时回到原像素。模糊随有效水程与海况的散射量增加，上限 LOD 1。[石面遮挡](../../world/island/materials/stone_reflection.gdshaderinc) · [泡沫反光](../../world/island/materials/foam_reflection.gdshaderinc) · [主海面折射](../../world/weather/ocean_refraction.gdshaderinc) |

流送中的隐藏网格只更新成员清单。可见几何加入、移动、修改或退出时重新发布完整反射图集。重进空场会清空材质上的旧图集。`SeaSkyReflectionTest` 的 `atlas-lifecycle-only` 用例可在无图形模式检查这些变化。[遮挡生命周期](../../world/weather/SeaReflectionOccluders.cs) · [回归](../../tests/SeaSkyReflectionTest.cs)

俯看海水时，近岸与外海的水体散射共用一套天光调色。太阳高度驱动昼夜和晨昏过渡，暴雨权重与局部云影把晴天的蓝绿色逐渐推向灰蓝。阴天调色保留水体对红光的吸收，破浪卷入气泡时也能维持冷色。深水浪面的坡向明暗使用经过云影和前浪遮挡后的局部太阳透射率。低太阳角逐渐减弱投影的调色权重，使日落关闭云影图时的水色保持连续。浅滩仍按实际水深显露沙床，低角度仍能看见天空倒影。[主海面着色器](../../world/weather/ocean.gdshader) · [海面云影传输](../../world/weather/sea_cloud_light.gdshaderinc)

航行主海面在低太阳角沿来光方向用两个高度探针检查前浪。取样沿用同一浪时的长涌、风浪和水丘，结果随海网格分级插值并在距镜头 48–96 m 渐退。遮挡衰减太阳直射与入水光，水柱天光另按凹曲率和水丘坡度调节。清水直接高光沿用宽 GGX 和窄 Beckmann 两个波瓣，两者同时吸收像素内无法分辨的坡度方差。[浪间受光](../../world/weather/sea_wave_lighting.gdshaderinc) · [风纹方差](../../world/weather/wind_sea_face.gdshaderinc) · [微表面高光](../../world/weather/sea_facet_optics.gdshaderinc)

船灯和灯塔扫光使用主海面的 RGB 吸收与散射系数估算入水后返回的光。散射随水深和暴雨权重改变，入水和出水角度控制光穿过界面的比例。工作艇把主探照灯和船首补光的插值灯位传给海面，对应的水体回光保留 42% 亮度和 55% 色度，让灯斑中仍能看见底下的水色。泡沫单独接收漫反射，水面镜面高光沿用灯色。[水体散射](../../world/weather/sea_scattering.gdshaderinc) · [工作艇水面回光](../../world/weather/launch_water_lighting.gdshaderinc) · [局部灯光](../../world/weather/sea_cloud_light.gdshaderinc)

潮池坑格内有蓄水时，沉在水面下的砂床随水膜深度把露天湿面光泽交给上层池水。池岸按 3 cm 过渡，刚出水的砂面继续依原有湿度排干。旧南湾西池首次涨潮越槛的单步亮度变化由 0.244 降到约 0.004。[双池完整涨退潮回归](../../tests/TidePoolRendering.cs) · [海面与岸区实测](../tasks/four-band-reference-sea.md)

运行中的同址站点共用同一份烘焙海床、潮池门槛、波浪支撑和岩壁切片。各站点各自推进潮位、积水和湿度，并维护各自的状态纹理。测绘资源仅以弱引用缓存这些只读数据，最后一片海释放后即可回收。岸边退水固定点在装配时计算潮格索引与波浪支撑，实时衰减继续使用当帧潮位。[测绘数据](../../world/weather/CoastSurveyRuntime.cs) · [潮池状态](../../world/weather/TidePoolStateController.cs) · [驻留探针](../../tests/StationMemoryProbe.cs)

## 编辑与烘焙

WATCH 大陆架由同一份 1 米格距测绘生成完整网格和 16 个渲染区块。完整网格提供可行走碰撞和潮池裁面。渲染区块按高度、法线和沙地遮罩的插值偏差细分，潮线附近采用更细的容差。相邻区块共享边界采样，并按主视锥和阴影视锥分块剔除。更新测绘后运行烘焙器，再检查区块拼接、海图和浅滩物理高度。[大陆架烘焙](../../world/weather/window_coast/BakeWindowShelf.cs) · [测绘回归](../../world/weather/window_coast/verify_survey.gd)

水线接口提供指定水位的湿侧、实地和接触点，接触点包含朝水法线与岸脚坡度。WATCH 主岛从站点测绘读取水线，延用已有的碎浪、岸击、浅水反射和背浪传播。巨构使用实际近景网格烘焙的 0.5 米截面，−6 至 +6 米共 13 层，按相邻层斜率提取真实壁面坡度并在浪顶按实时高度重新求交。Kittiwake 和三处浅滩岛使用近景碰撞烘焙的 1 米高程格。旧双岛的岩壁、大陆架和近岸碎岩使用 0.25 米高程格，保留突出岩柱与窄水隙。自然礁石（玄武岩拱门、呼吸礁、磁铁矿礁与喷潮岩）首次接近时从 `ReefBed` 懒构建 1 米水线高度场并按型变缓存。岛屿资源可指定专用高程路径与网格，或复用已有测深，到达附近才读取高度数据。[水线接口](../../world/weather/IWaterlineSection.cs) · [主岛测绘](../../world/weather/shore_impact/CoastalSurveyWaterline.cs) · [岛岸测绘](../../world/voyage/VoyageIslandWaterline.cs) · [礁石水线](../../world/voyage/obstacles/reefs/VoyageReefWaterline.cs) · [巨构截面](../../world/voyage/obstacles/surface/profiles/)

离岛和巨构共享海图坐标下的 512² 滚动图集。挡浪沿两向涌浪扫描出露截面内的实体段，按涌浪能量合成透过量和迎浪返波；岛岸从迎风内缩 4 米起才进入挡浪且只对背风下游尾流做横向衍射，避免迎风岸线自挡浪。海面位移、卷浪跟踪与外海白沫共用透过量。出露陆体截断漂过来的旧泡沫，背浪侧外海白沫减少。潮水盖过浅滩后该段恢复透浪，实际岩隙、桥洞和巨构开口继续通水。湿侧暗区作用于透射和散射，礁顶高程供测深、海床着色和礁石破浪白沫使用。场景线程只发布后台完成的图集。[挡浪采样](../../world/voyage/obstacles/surface/VoyageStructureWaveLanes.cs) · [图集发布](../../world/voyage/obstacles/surface/VoyageObstacleWaterField.cs) · [残泡输运](../../world/weather/offshore_foam_advection.gdshaderinc)

附近已显示的离岛、巨构与自然礁石统一接入同一套拍岸飞沫系统，近景和轮廓代理都能触发，最多 2 个相邻目标同时活跃，水花在 185 至 340 米渐退，并始终以当前活动相机（含调试飞行相机）为观察基准。相机移动、转向、涌向变化或潮线更新时，按观察方向、距离与迎浪暴露度重选触点。10 Hz 的浪钟采样最多测 64 点，每次最多起 4 道水花，单目标最多并发 24 道；扩展后的多级包围求解可覆盖缓坡浅滩风暴增水，并在同一接触高度校验水线防止波坡误杀。单次 MultiMesh 绘制合批主浪扇（陡壁/巨构采用 48 帧光流 FLIP 水柱与近距丝状细节，缓坡浅滩混合宽浪墙与 FLIP 泡沫）、侧翼次浪、持久风漂 `cliff_spume` 浪雾冠与 12 颗抛体水滴，按场景深度软融合并以实时天空补光着色，静海完全静默。巨构近景保留动态湿面，离岛换潮时由单个后台任务提取新潮线。[离岛接触提取](../../world/voyage/VoyageIslandContacts.cs) · [统一调度](../../world/voyage/obstacles/VoyageObstacleEffects.StructureWater.cs) · [拍岸浪击](../../world/voyage/obstacles/surface/VoyageStructureImpact.cs) · [浪花着色器](../../world/voyage/obstacles/surface/voyage_structure_impact.gdshader) · [岛岸烘焙](../../world/voyage/authoring/bake_island_waterlines.gd)

海面 `voyage_coast_surf_foam` 在 150 至 310 米渐退范围内统一驱动离岛浅滩碎浪带、陡崖贴岸白沫、巨构贴边泡沫与礁石破浪白沫，采用域扭曲泡沫丝网与细微气泡腐蚀（WATCH 主岛与开阔深海直接短路，零额外采样）。巨构近处继续叠加 0.5 米高精度截面泡沫，并保留逐渐排干的动态湿痕。轮廓代理与近景共用潮基准。巨构场在工作线程算完后成片发布，船体查询和海面材质共用发布后的场，原点迁移保留海图位置。更新巨构网格后重新烘焙水线，`--check` 核对源场景和剖面字节。[场发布](../../world/voyage/obstacles/surface/VoyageObstacleWaterField.cs) · [入水轮廓烘焙](../../world/voyage/obstacles/structures/authoring/BakeVoyageStructureWaterlines.cs) · [贴边泡沫](../../world/voyage/obstacles/surface/voyage_structure_contact.gdshaderinc) · [主海面着色器](../../world/weather/ocean.gdshader) · [浪击和湿面](../../world/voyage/obstacles/surface/VoyageStructureImpact.cs)

固定海上障碍用场景组选择水线的用途。将组加在 `StaticBody3D` 上时，水线自动读取其直接子节点中启用的碰撞形状，支持盒体、圆柱、凸多面体和三角网格。复杂的水下开口可用多个形状表达，也可把组加在专用的简化网格上，按可见网格切出水线。登记同一轮廓时选一个来源。

| 场景组 | 用途 |
| --- | --- |
| `coastal_waterline` | 计算水线，供测量和其他取样使用。 |
| `wave_barrier` | 计算水线，供涌浪遮蔽、反射波包和特殊巨浪使用。 |
| `coastal_impact` | 计算水线，供拍岸白沫、飞沫和随撞击留下的湿痕使用。 |

`wave_barrier` 按实时潮位切片，顶点露出水面的自由板高度为 `Elevation - (rise × RiseWeight + tide)`。浪钟推进时每 0.5 s 检查一次，水位变化达 5 cm 或几何变化时在后台重切水线，再发布遮蔽和反射边界。仅变潮位时复用已测的顶点和抬升权重。岸击轮廓相同且额外抬升相同时可复用触点。WATCH 的九座防波墩共享墩身源轮廓，挡浪按各墩的可见网格切片。[水线登记](../../world/weather/WaveBarrierGeometry.cs) · [自由板切片](../../world/weather/WaveBarrierSlice.cs) · [后台更新](../../world/weather/WaveShelterUpdates.cs) · [防波墩](../../world/weather/Horizon.cs)

固定障碍可同时接入挡浪和拍岸。碰撞源与表面网格分开时，用 `coastal_wet_receiver` 登记采用湿膜材质的网格。玩家、刚体和随浪浮动的碰撞体使用各自的水面表现。[站点接入](../../world/weather/WaveBarrierGeometry.cs) · [飞沫与湿痕](storm-effects.md#水线湿膜与玩家风暴镜头)

- **模型挡浪**：给挡浪网格或父节点加 `wave_barrier` 组后，用固定点复测背浪与反射。[挡浪与方形浪](../tasks/swell-runtime.md#导览方形浪)
- **静海冰墙**：修改异常静海的冰墙截面或卷浪形状时，在 [horizon.tscn](../../world/weather/horizon.tscn) 根节点运行 `Bake crystal wall`，保存[烘焙网格](../../world/weather/crystal_wall.res)。[冰墙形状](../../world/weather/Horizon.cs)
- **海床、潮池与岩壁切片**：修改双岛或海岸碰撞后，用 [BakeCoastalBed](../../world/weather/authoring/BakeCoastalBed.cs) / [BakeRockWaterlines](../../world/weather/authoring/BakeRockWaterlines.cs)（读取 `island_bake.tres`）重新烘焙。

## 外海局部调制

航行运行时向共享海面发布四个槽，每槽两个 `vec4`。藻毯和密冰取离船进路最近的两个圆区，通过同一海图位置调低短风浪。CPU 浮力、水线查询、海面顶点和泡沫源共用该权重，长涌继续通过。鲸尾涡在出生后的短时间给出有界环纹，之后仍在 18 米半径内平滑毛细纹和粗糙度。

北海夜间荧光带在 `voyage_dynamics.tres` 中默认启用，由夜暗和云墙遮盖形成的暗度共同门控。主海面仅在 `FRONT_FACING` 侧计算荧光水柱散射、浪脊和尾迹发光，复用原有泡沫、夹气、涌坡和纹理。空槽或暗度为零时早退，物理水线继续使用原有波形缓存。[正式配置](../../game/voyage/dynamics/voyage_dynamics.tres) · [亮度门控](../../architecture/Watcher.Domain/Voyage/BioluminescenceField.cs) · [荧光带调度](../../game/voyage/bioluminescence/VoyageBioluminescenceDirector.cs) · [荧光光学](../../world/weather/bioluminescence_optics.gdshaderinc)

### 海面随机漩涡

正式航行默认启用漩涡和偶发漩涡群。小、中、大、超大四档的漏斗深度分别为 **2–3.5 / 5.2–8.5 / 12.5–19 / 22–32 m**。正式配置最多 6 个活动槽，其中大与超大合计最多 1 个，海面接口硬上限为 8 槽，空槽时早退。[正式配置](../../world/weather/whirlpool/voyage_whirlpools.tres) · [规格与容量](../../architecture/Watcher.Domain/Voyage/WhirlpoolProfile.cs) · [海面发布](../../world/weather/whirlpool/Ocean.Whirlpools.cs) · [航行调度](../../game/voyage/whirlpools/VoyageWhirlpoolDirector.cs)

船体浮力、裁水、甲板进水、漂流物和游泳共用漏斗表面及流场。着色器将叠加后的漩涡增益梯度传入水丘和 FFT 波形，涡心的径向求导和旋流光学均作零半径保护。深水近远路径共用漩涡白沫和自遮蔽，泡沫随三维弧长补偿的流场移动。[CPU 表面与流速](../../architecture/Watcher.Domain/Voyage/WhirlpoolField.cs) · [GPU 表面](../../world/weather/whirlpool/whirlpool_surface.gdshaderinc) · [海面耦合](../../world/weather/ocean_surface.gdshaderinc) · [旋流光学](../../world/weather/whirlpool/whirlpool_optics.gdshaderinc)

## 回归

可以用正式航行场景在原生 1080p、2× MSAA 下复拍地平线。回放捕捉双岛方向、海图四侧、角点、贴水机位和 6× 望远镜，并在切到区域阵风后重拍。输出校验 2.4 km 玩家远裁面、晴天与阵风的 10 km 和 4 km 对比度距离，以及约 112 m 的原生雾范围。追加 `squall night` 复拍暴雨夜的岛影和航标。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 --audio-driver Dummy '--' voyage-replay sea-visibility
```

| 改动 | 用例 |
| --- | --- |
| FFT、风向、快照发布与水线 | 无图形运行 [FftSeaTransformTest](../../tests/FftSeaTransformTest.cs)、[FftSeaWeatherTest](../../tests/FftSeaWeatherTest.cs)、[FftSnapshotFailureTest](../../tests/FftSnapshotFailureTest.cs) 和 [FftForecastReplay](../../tests/FftForecastReplay.cs)。[FftFourCascadeTest](../../tests/FftFourCascadeTest.cs) 检查长浪钟下的不同插值权重、波速与周期接缝。[OceanHillVoyageRestoreTest](../../tests/OceanHillVoyageRestoreTest.cs) 检查浪钟和临时水丘写盘后恢复。Forward+ 运行 [OceanWaterline](../../tests/OceanWaterline.cs) 和 [FftBandAtlasRenderTest](../../tests/FftBandAtlasRenderTest.cs)，核对当前及历史偏移的采样。 |
| 包络、挡浪、方形海、岸物与静态遮挡 | [SwellShelterTest](../../tests/SwellShelterTest.cs) · [SquareSeaTest](../../tests/SquareSeaTest.cs) · [OffshoreFlotsamTest](../../tests/OffshoreFlotsamTest.cs) · [SeaSkyReflectionTest](../../tests/SeaSkyReflectionTest.cs)（`'--' occluders-only` 专测静态遮挡） |
| Wave 2-A 海面一致性 | [Wave2AOceanParityTest](../../tests/Wave2AOceanParityTest.cs) 检查涨潮淹没挡浪体、方形浪背浪区、连通潮池水线、受限轨道速度和 FFT 双端发布。Forward+ 补查上传端点读回与隐藏主海面停预混。 |
| 固定海上障碍和效果接入 | 无图形运行 [OffshoreObstacleTest](../../tests/OffshoreObstacleTest.cs)，检查碰撞水线、挡浪与拍岸独立启用、浮体过滤、墩间扫掠和原点迁移。 |
| 破浪、上冲与贴岩泡膜 | Forward+ 运行 [BeachRunupReplay](../../tests/BeachRunupReplay.gd)、[PlungingCrownReplay](../../tests/PlungingCrownReplay.gd)、[RockLappingReplay](../../tests/RockLappingReplay.gd)、[CrestFrontTest](../../tests/CrestFrontTest.cs)。20× 真实时钟门禁见[卷浪连续性](../tasks/crest-continuity-2026-11-25.md)。 |
| 岩岸浪击起落与接触 | Forward+ 运行 [ShoreImpactTest](../../tests/ShoreImpactTest.cs) 检查连续撞击历史、长浪钟、无效插值参数、回拨与高低水位的落水时间。运行 [ShoreVolumeRender](../../tests/ShoreVolumeRender.gd) 检查根部接水、高宽比、水帘倾角、回落轨迹、退浪羽化、岩壁遮挡、余雾和液丝。运行 [ShoreRockFilmTest](../../tests/ShoreRockFilmTest.cs) 检查泡沫和波纹从落水点扩散。运行 [ShoreCrestHandoffTest](../../tests/ShoreCrestHandoffTest.cs) 验证三道浪竞争时的全分和半分辨率画面、折返和距离渐变。 |
| 折射、焦散、潮池和离水 | Forward+ 运行 [SouthBayRefractionAB](../../tests/SouthBayRefractionAB.gd) 的 [海面光学配对测量](../tasks/ocean-optics.md#验证)、[ShallowCausticsTest](../../tests/ShallowCausticsTest.cs)、[TidePoolRendering](../../tests/TidePoolRendering.cs)、[WetLensRender](../../tests/WetLensRender.cs)。 |
| 低太阳角水体吸收、云影及局部灯光 | Forward+ 运行 [SeaCloudShadowTest](../../tests/SeaCloudShadowTest.cs)，核对早晚水柱的吸收、云影对海面光照的影响，以及固定灯色时水深和海况对灯光散射颜色的影响。 |
| 海面随机漩涡与四档流场 | 无图形与 Forward+ 运行 [VoyageWhirlpoolTest](../../tests/VoyageWhirlpoolTest.cs)（追加 `'--' --capture` 输出俯视、低视角与满载性能采样），纯领域规则运行 `dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj --filter FullyQualifiedName~WhirlpoolFieldTests`。 |
| 全海图抬升与夜间荧光 | [VoyageOffshoreRiseTest](../../tests/VoyageOffshoreRiseTest.cs) · [VoyageBioluminescenceTest](../../tests/VoyageBioluminescenceTest.cs) |

当前夹具限制。`FftGroundedStormAudit.gd` 仍以单参调用 `SetControlled`，基线的 C# 方法已接收第二参，GDScript 构造站岸雷雨工况时会在此中断。`SwellShelterPerformance` 要求整个采样过程保留防波墩参考机位，镜头漂移或切换会中止计时。固定潮位与快照回归可用上表用例。[站岸雷雨夹具](../../tests/FftGroundedStormAudit.gd) · [挡浪计时夹具](../../tests/SwellShelterPerformance.cs) · [玩家控制签名](../../game/PatrolPlayer.cs)

命令形式见[构建与验证](../validation.md)。机位、媒体和历史对照见[海面与海岸任务索引](../tasks/index/coast.md)。
