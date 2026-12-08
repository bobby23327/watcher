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
| 屋檐径流雨幕 | `RunoffCurtain` 统一驱动灯塔圆檐（`LanternEave`）、柴油房直檐（`ShedEave`）与补给栈桥边缘（`JettyEdge`）。单网格单次绘制合批多股离散 3D 椭圆柱水股（檐口收束、下落自然展开，按非均匀集群与接缝权重布置，粗中细三级流股差异化下坠深度，小雨仅启主水股并顶点坍缩闲置流股）；迎风侧按 `KeepOutRadius`（灯塔 3.45 m，避开 3.36 m 玻璃）或 `WallClearanceMeters` 绕流防穿模，背风侧沿重力受风弯折。着色器复用两张 512² BC7 mipmap 贴图（稀疏辫状水股/拉伸落珠/微斜率 `runoff_streams.png` 与多模糊喷雾/扰动/涌动断裂波 `runoff_veil.png`），以轮廓零边保护彻底消除管壁边界，在 4 次核心采样内完成重力加速双层视差、涌动断裂与多级模糊水雾、提前丢弃透明像素后的深度软裁与撞底微雾、近镜柔化以及自定义前向背光透射与水脊高光（适配油画高光保护与 MSAA 有限辐射），并带停雨余滴排干滞后。[屋檐雨幕](../../world/weather/rain_surfaces/RunoffCurtain.cs) · [雨幕着色器](../../world/weather/rain_surfaces/runoff_curtain.gdshader) · [贴图烘焙](../../world/weather/rain_surfaces/authoring/BakeRunoffMaps.cs) |
| 可见风与环境动作 | `WindEffects` 绘制近处干刷状风线、远处风雾、草屑及羽片，受 5 × 5 局部风网格、地形障碍高度图、塔身和实时海面约束；近远默认 8–32 m 与 20–52 m，依当前镜头裁剪发射范围。草叶、树冠、绳索和布带通过各自的风接收器或着色器变形。[风线与风场](../../world/weather/wind/WindEffects.cs) · [地物风响应](../../world/weather/wind/SceneWind.cs) · [风线实景验证](../tasks/wind-ribbon-full-validation.md) |

松树落叶由 `WindEffects` 按发射源位置分别采样局地风，每个粒子保存源索引并沿该源的风积分。`WatchStation` 为同一场景树中的流送海湾显式绑定 `SceneWind`，卸载或退树时解除订阅，接收器按归属站点与自身位置更新。[落叶风场](../../world/weather/wind/WindEffects.cs) · [粒子积分](../../world/weather/wind/island_particles.gdshader) · [流送绑定](../../world/WatchStation.cs) · [接收器生命周期](../../world/weather/wind/SceneWind.cs)

默认体积雨帘在近处保留低密度底层，随视距在 12–48 米间渐浓，在 90–111 米间淡出。阵风在这个底层上增加密度，峰值降低，已有风带噪声调制阵风内部的疏密。局地零雨率及屋檐遮挡继续控制体积密度。用固定雨相的灯塔侧视比较扫入、扫中和扫出，并单独读回强雨中的近物轮廓。[体积雨帘](../../world/weather/rain_curtain.gdshader) · [图形回归](../../tests/LayeredRainTest.cs) · [灯塔扫光配对](../../tests/RainCurtainSweep.cs)

补给栈桥的锈箱盖以 `rain_moving_occluder` 标记登记到移动雨深。打开或落回时，即使观察点和风向固定，也会刷新盖板的遮蔽；箱身继续使用静态雨深。[箱盖标记](../../world/interaction/rusted_box/rusted_box.tscn) · [雨深注册](../../world/weather/RainDepthLayers.cs) · [定机位回归](../../tests/LayeredRainTest.cs)

### 降雨实验开关

雨丝受光分支将云影透射乘到近、中景雨丝已有的太阳直射项，岩壁和雨丝各按自身世界位置查同一份云影。完全不可见的雨丝可提前退出。[雨丝着色器](../../world/weather/rain.gdshader) · [受光回归](../../tests/RainStreakSolarTest.cs)

WATCH 门槛与相邻铺面的实验湿度图覆盖 4 × 4 m，格距 0.25 m。固定拱顶和实际门扇位姿决定直接降雨是否落地，环境时钟驱动水膜排干，站点坐标保证切镜和原点迁移后的位置连续。开关与启动命令集中在天气专题。[门廊湿度](../../world/weather/rain_surfaces/PorchRainWetness.cs) · [门廊回归](../../tests/PorchRainWetnessTest.cs) · [统一雨场实验](weather-runtime.md#统一雨场实验)

## 拍岸飞沫与浪尖飞沫

| 系统 | 触发、计算与分辨率路径 |
| --- | --- |
| 拍岸水柱与余雾 | GPU 按测绘候选位置决定撞击时机，水柱、白沫补给和湿润共享撞击数据。近景水片的细丝按图集光流移动，水核呈现微法线高光和逆光透色。启用 Froxel 时，连续浪头的薄雾与余雾累加到局部三维密度场，接收崖壁阴影、天光和近处聚光。沙湾白沫平推，陡礁更显垂直水柱，细桩偏低矮绕流。[GPU 拍岸](../../world/weather/shore_impact/coastal_impact.glsl) · [液丝与水核](../../world/weather/shore_impact/coastal_spray_detail.gdshaderinc) · [岸雾](../../world/weather/shore_impact/coastal_froxel_mist.gdshader) |
| 浪尖飞沫 | `Spindrift` 从实时破浪面释放水珠、细雾与风撕泡絮（`Spume`），近岸聚焦 53 m 碎浪带，远海航行时随物理风速（10–24 m/s）连续开放发射比例（0.18–0.85）、延展采样射程至 116 m（并同步扩展水平包围盒至 176 m）且启用开阔海域游离泡絮。强风将部分雾沫沿风向拉成长尾，下坠够快的水珠碰到海面后在原槽位短暂续绘随浪升降的小溅花。每槽用双三角面覆盖原粒子包围盒的投影，逐像素解析其体积和场景遮挡。[飞沫控制](../../world/weather/Spindrift.cs) · [飞沫与回落](../../world/weather/spindrift_process.gdshader) · [绘制代理](../../world/weather/spindrift_draw.gdshader) · [渲染回归](../../tests/SpindriftRender.gd) |
| 交叉小浪溅花 | 普通海风下，短浪和细浪的凸脊在两个方向同时收紧、横向压缩刚越过门槛时，可以用浪尖粒子的空余槽位生成一簇低矮碎滴。强一点的交汇会带起短暂的薄水舌。水膜在弯曲表面采样现有碎浪图集，根部随实时水面升降，侧看逐渐变薄。相机前 24 m 内分格稀疏采样，接近距离边界时渐隐，共用原有粒子网格和深度遮挡。[发射判据](../../world/weather/spindrift_wavelets.gdshaderinc) · [水膜着色](../../world/weather/spindrift_wavelet_shape.gdshaderinc) |
| 飞沫分辨率 | 默认全分辨率，半分模式在共享子视口捕获岸边水帘和工作艇大水束的 HDR 与深度，按同帧主场景深度合成。船边水束根部和细水珠保持全分辨率。D3D12 用 MultiMesh 提交水帘，其他支持后端由 GPU 填充 indirect 批次。[模式入口](../../world/weather/Surf.cs) · [固定批次](../../world/weather/shore_impact/CoastalSprayDrawFixed.cs) · [半分合成](../../world/weather/shore_impact/ShoreSprayResolveEffect.cs) |

启用 Froxel 时，岸雾在主视口体积网格中受光和积分。半分水帘额外用 3 个密度样本近似水帘前方的雾。`Ellipsoid` 模式下，半分水帘仍由离屏捕获取样，椭球浪雾单独送入主视口 `PrimaryMist`，以主视口不透明场景深度截断光程后积分。水下捕获排除 `PrimaryMist`。[雾模式选择](../../world/weather/Surf.cs) · [Froxel 取样](../../world/weather/shore_impact/shore_spray_capture.glsl) · [半分图层分发](../../world/weather/shore_impact/ShoreSprayEmitter.cs) · [椭球深度裁切](../../world/weather/shore_impact/coastal_spray_surface.gdshaderinc) · [水下捕获](../../world/weather/submersion/WaterlineView.cs)

同类飞沫的公开层有冲突，或同一世界里的另一个视口也需要可见捕获时，该帧回到全分辨率原生绘制。若前后两层水片之间有实体，半分辨率捕获在合成前已混色，仍可能留出后层颜色。[飞沫视口与可见层](../../world/weather/shore_impact/ShoreSprayViewLayers.cs)

拍岸 Compute 直接读三个 GPU 历史槽。初次撞岩时记录水线，雾体从这个高度上冲并随风漂移。高喷水舌和雾冠的上部沿这次撞击的轨迹运动，只有连着海面的根部随退水拉长。后续浪峰可遮住低处的水雾。中等浪的薄雾在水舌回落前展开，强浪保留较长的雾尾。浪冠回落时记录水束与实时波面的接触点，回溅水雾从那里扬起并顺风扩散。密度用定点累加器合并，再将当前和上一轮有变化的格块写入 `R16F`。密度格为 144 × 36 × 144，对应 216 × 21.6 × 216 m。窗口按 12 m 沿岸对齐，外缘淡出，常规更新按实时时钟限制在 30 Hz，窗口换位和浪钟回退时立即刷新。静海和离岸时暂停注入。海面用与水帘相同的 FFT 和波包高度裁切岸雾，岩石切片距离场约束贴壁处。较浓的雾核沿主光方向取两个样本来近似自遮蔽。`Surf.MistMode` 可切到 `Ellipsoid` 做同波相对照，观察环境关闭原生体积雾时也使用椭球积分路径。[密度注入](../../world/weather/shore_impact/inject_coastal_mist.glsl) · [格块收束](../../world/weather/shore_impact/resolve_coastal_mist.glsl) · [局部窗口](../../world/weather/shore_impact/CoastalMistVolume.cs) · [椭球积分](../../world/weather/shore_impact/coastal_spray_mist.gdshaderinc)

近处的水帘用 512² BC7 纹理分别保存液丝、水珠和两个表面斜率。细节随图集光流移动，按屏幕像素覆盖的世界范围渐退。密度图的 G、B 通道分别记录体素质量 10% 到 90% 之间的厚度和朝海侧的前深度。25 m 内斜看时，白水核相对外轮廓产生视差。全分辨率水帘贴近波面时逐片元重采样浪高，半分辨率水帘在合成时按场景深度渐隐。80 m 外只混合宏观密度帧。[图集采样](../../world/weather/shore_impact/coastal_spray_profile.gdshaderinc) · [水帘着色](../../world/weather/shore_impact/coastal_spray_surface.gdshaderinc)

晴天和风暴使用同一条岩岸水花曲线。先用波面上升、来向以及湿岩脚外侧的两个测点判断浪是否撞上岩面。每次撞击单独保存水面高出当地静水位的米数，潮位与固定海面抬升只移动起喷点。岩脚起喷后，GPU 继续跟踪这一段上升，浪顶明显高于首喷时可追加一次主喷。近岸波包和特殊涌浪也参与检测。风改变水滴与余雾的去向，太阳和天光改变水花的颜色。[来浪检测](../../world/weather/shore_impact/coastal_impact.glsl) · [同尺度实测](../tasks/shore-strike-detail.md)

主体水柱有四组 Blender Mantaflow FLIP 解算，分别为正面、右偏 12°、左偏 26° 和右偏 32°。每组从接触岩面起逐帧投影 48 帧。密度、光流和六向光照为每帧 192²，法线为 96²。运行时以入射方向选序列，宽浪拍到同一岩格内的相邻岩面时可换用邻近角度的实算形态。相邻帧之间沿光流取样，镜像时同步交换左右照明。八种浪帘和闭合水体也各有 48 个独立烘焙姿态，水帘的光流按参考间隔 0.15 秒解码，水柱的光流按相邻求解帧的实际时间解码。[液体解算](../../world/weather/shore_impact/authoring/bake_flip_strikes.py) · [序列帧投影](../../world/weather/shore_impact/authoring/render_flip_strikes.py)

每道入选近景浪击最多使用 36 个粒子槽。随岸脚浪高增加，更多水珠从岩脚飞出，末一枚水珠渐显，较强的撞击还能拉出液丝和受风细沫。三类粒径合计覆盖 7–34 毫米。GPU 粒子按浪钟积分重力、粒径阻力和局地风，水珠沿速度方向拉长，高光随灯光和视角变化。细水丝在 30 m 外淡出。撞击雾延迟 0.18 秒起势，随海风扩散，贴崖处受岩壁距离场约束。[飞沫弹道](../../world/weather/shore_impact/impact_droplets_process.gdshader) · [水珠着色](../../world/weather/shore_impact/impact_droplets.gdshader) · [岸雾注入](../../world/weather/shore_impact/inject_coastal_mist.glsl)

近景浪击的水核是闭合网格。离线从三维粒子质量场取 23 道沿岸截面，每道沿 24 个方向重建水体边界，每个水体的源网格共 554 个顶点、1,104 个三角形。D3D12 从同一图集采样 14 道截面和 14 个方向，闭合水核使用 392 个三角形。水帘保留原有八个外缘顶点和两处内部控制点，每片提交 12 个三角形。水核与白沫图集从上冲到回落使用同一浪龄。顶点与浪唇锚点按烘焙采样的实际时间平滑变速，回落时按场景尺度补足烘焙轨迹与重力下坠的差值。水核越靠近浪唇越薄，密度和光流贴图控制夹气泡沫与液丝。两片朝向观察者的飞沫分别取浪脊两侧的局部纹理，随各自的浪唇移动，沿海侧错开深度并先后扬起。退浪时根部按实时波面向下延伸，留出 0.24 m 的水下搭接余量。伸长的水膜按拉伸距离减薄，在实时波面附近逐渐透出海面颜色。[三维水体重建](../../world/weather/shore_impact/authoring/bake_surge_body.py) · [上冲和下落轨迹](../../world/weather/shore_impact/coastal_surge_fall.gdshaderinc) · [水体顶点与着色](../../world/weather/shore_impact/coastal_spray_body.gdshaderinc)

FLIP 水柱、主水帘、侧帘与浪冠飞沫分别绕自己的水体锚点朝向观察相机，各自保留少量朝海及沿岸偏角。侧看时水帘收窄，俯看时露出浪冠厚度。海面回沫仍沿水面运动。十二种透明碎浪存在同一张数组纹理里。浪形决定适用的薄唇、高柱、斜舌或宽扇素材，撞击格点和出生时间决定具体选层，同一道浪的两片飞沫使用不同层。近景的细泡随光流移动，像素分辨不出的细节逐渐淡出。[朝向与锚点](../../world/weather/shore_impact/coastal_spray_facing.gdshaderinc) · [碎浪素材](../media/shore-spray-shapes.jpg) · [环绕对照](../tasks/shore-facing-sheets.md)

相机周围 5 × 5 个 32 m 方格各选最多两道浪击，按能量、距离和波龄排序。只有包含候选触点且进入 64 m 水平距离的格子会提交浪体网格。状态按固定岸区保存，每格另留两个位置给换出中的浪。换位时用约 0.20 秒的实际显示时间交接，三维水体和水帘使用同一权重。相机折返时从当前权重反向过渡，连续换位时等待空位的浪仍绘制水帘。40–64 m 的距离渐变和名额渐变相乘。波钟冻结时相机仍可完成交接，回拨时重新选择浪击。[近景选择](../../world/weather/shore_impact/select_coastal_crests.glsl) · [三维与水帘的混合](../../world/weather/shore_impact/coastal_spray_surface.gdshaderinc) · [名额交接回归](../../tests/ShoreCrestHandoffTest.cs)

风从浪头卷起的游离泡絮从六种真实碎浪取样，靠近镜头时按距离淡出。已经附着在玻璃或岩面的泡絮保留更近的观察范围。[风卷泡絮](../../world/weather/spume_surface.gdshader)

三维浪体与水帘按来浪驱动在 1.6 × 1.3 m 到 13 × 6.6 m 的标称宽高之间取值，再按浪型、单次撞击差异和图集的实际轮廓塑形。普通水柱的标称宽高为 0.89 × 0.65 m 到 3.65 × 3.85 m。低水舌在上冲时沿来浪方向铺开，三个侧翼分别从约 0.075、0.23 和 0.46 m 的浪高开始渐显。高扬水舌在 0.65–2.60 m 渐入，较厚的雾冠在 0.95–2.90 m 渐入。弱浪的水柱通常不足一秒，强浪可接近两秒半。40 m 内的浪冠和侧翼碎滴继承浪唇速度并按粒径受风。D3D12 与 Vulkan 共用近景选择表和三个撞击历史槽。[近景批次](../../world/weather/shore_impact/CoastalSurgeCrests.cs) · [尺寸与形态](../../world/weather/shore_impact/coastal_surge_fall.gdshaderinc) · [持续时间](../../world/weather/shore_impact/coastal_surge.gdshaderinc) · [碎滴运动](../../world/weather/shore_impact/coastal_spray_rim.gdshaderinc)

岩壁反冲的白沫在相邻撞击点之间按覆盖率过渡。海面着色和输运场都在当前水面位置计算每一道浪的反冲强度，再混合结果，使退水的泡丝自然跨过采样格界。[回流水线同帧对照](../tasks/shore-return-edge.md)

主海面在落水点绘制向外扩张并减弱的波纹，泡沫输运场在波纹前缘补充白沫，再随局部水流平流、扩散和衰减。回溅水雾和波纹共用落水记录，两种浪花分辨率都采样同一份海面历史。回溅时序参考倒卷浪水槽实验中水束触水后生成喷溅和飞沫的过程。[回落波纹](../../world/weather/shore_impact/coastal_return.gdshaderinc) · [海面泡沫输运](../../world/weather/foam_transport.gdshader) · [回流水沫回归](../../tests/ShoreRockFilmTest.cs) · [倒卷浪实验](https://doi.org/10.1029/2019GL082831)

局部密度场注入时沿浪向和切向卷曲雾团。椭球路径在视距 34 m 内取 8 个样本，远处取 4 个，复用体积云的时空蓝噪声错开采样点。两次沿光向的密度取样、双瓣相函数和岩面遮蔽共同控制背光亮边与贴壁暗部。`ShoreVolumeRender` 加 `--capture-optics` 可在 `.godot/shore-optics-validation/fixture/` 输出同波相的水体正面、背面、侧面和俯视图，以及碎滴、液丝和余雾照明对照。[椭球积分](../../world/weather/shore_impact/coastal_spray_mist.gdshaderinc) · [图形回归](../../tests/ShoreVolumeRender.gd)

密集拍岸时，同一岩面上位置、高度和浪龄相近的高水舌及雾冠共享覆盖区内的浓度。主水帘与侧帘保留各自的亮部。宽帘朝向相机时，连着岩脚的部分沿海侧展开。全分辨率水帘用烘焙厚度计算岩石前可见水体的比例，半分辨率沿用逐样本深度合成。[相邻浪冠计算](../../world/weather/shore_impact/align_coastal_surge.glsl) · [实景对照](../tasks/shore-spray-cliff-contact.md)

强浪的高水舌回落时，根部先松开，水丝逐渐散成疏密不同的雾团。雾团的轮廓随同一片水移动，四边逐渐透出背景。普通水柱、浪唇碎沫和雾冠也按各自的浪龄过渡；主水帘与侧帘根据离开水面的高度控制雾化。[两种大浪的回落对照](../tasks/shore-falling-spray.md)

## 水线、湿膜与玩家风暴镜头

岩壁、防波堤和码头模型按每道浪实际接触时的水线留下湿痕。水从撞点向两侧和高处传播，先有飞沫，再逐渐吸水变深。贴面的流动水膜先退，残余潮痕按浪钟在 15 秒内干燥。后续低浪只补湿它能抵达的位置，高水痕继续原来的干燥过程。岩点与桩脚使用已起喷的接触记录，沙岸使用实际冲岸事件。[湿痕材质](../../world/weather/shore_impact/coast_wet_surface.gdshaderinc) · [同帧实景对照](../tasks/shore-wet-mark-timing.md)

| 系统 | 触发、分辨率与相机交互 |
| --- | --- |
| 半浸没与水下镜头 | 船上和游泳时都由 `CoastalSubmersion` 查询海面水深，水线附近用渲染波形采样近裁面四角。半浸没捕获随源视口 3D 比例变化，线性尺寸最多为源的 0.75，像素上限为 921,600。眼点在水面下至少 0.85 m 并持续完整覆盖 0.10 秒后，由水下相机直接使用主视口的 3D 缩放、MSAA、颜色与深度缓冲。主视口的当前游戏相机继续负责输入与监听。上浮到距水面 0.60 m 时恢复半浸没目标，主视口恢复空气雾。两条水下路径都排除空气粒子与海雾，画面完全被水覆盖时停绘空气飞沫视口。[浸没条件](../../world/weather/submersion/CoastalSubmersion.cs) · [相机与水线捕获](../../world/weather/submersion/WaterlineView.cs) · [雾历史](../../world/weather/submersion/FogHistoryCamera.cs) |
| 水下吸收与散射 | Forward+ 在 HDR 油画合成前原位处理颜色和反向 Z 深度。垂直入射光按水柱深度衰减，让近处的深礁也会变暗。RGB Beer–Lambert 吸收沿视线消除远物反差，远处景物平滑融入受仰角和折射太阳影响的散射背景。常态绿通道的 10% 反差距离从近水面的 24 m 收到深处的 13 m，暴雨乘 0.72，最远可见距离是该反差距离的 1.7 倍。灯塔空气远光仅在空气视图合成。浪底在斯涅尔窗内按折射方向复用海面天空 HDR 缓存，临界角外呈现全内反射。[水下光学](../../world/weather/submersion/CoastalWaterOptics.cs) · [HDR 合成](../../world/weather/submersion/underwater_optics.glsl) · [浪底界面](../../world/weather/submersion/coastal_optics.gdshaderinc) |
| 浅层天光与悬浮微粒 | 浅层散射随照亮海面的环境天光变色，浪底的全内反射复用海表的海水散射模型。光柱在现有水下合成内按折射太阳方向投影到镜头附近的水面，并随浪钟移动和明灭。水下视图用同一批 256 个微粒提供近处视差，微粒随浪钟缓慢漂移并与海床一样经过深度消光。[光柱与深度衰减](../../world/weather/submersion/underwater_optics.glsl) · [悬浮微粒](../../world/weather/submersion/WaterMotes.cs) |
| 入水、出水湿膜 | `WetLens` 按近裁面四角深度绘制弯月和出水水痕，160 × 90 历史图保存水膜、拖尾、珠头和入水扫线。四角全部覆水时丢弃待处理的空气溅水，浸没期间忽略新溅水。风速影响排干时间，切换相机清除残膜。[湿膜](../../world/weather/submersion/WetLens.cs) · [溅水与历史](../../world/weather/submersion/LensHistory.cs) |
| 玩家暴雨镜头 | `PatrolStormOptics` 是正式巡视的 Canvas 叠层。GPU 维护上限 1,536 水珠和 4,096 水痕段，按雨量、重力和投影风向驱动附着、合并、下滑、再润湿和干燥。强风时雨珠层仍接收至少 55% 的有效雨量，与迎风湿膜叠加。细珠近圆，中大滴撞上镜面时短暂摊开再收拢，滑动越快，珠头越长。薄膜、径流与水珠按折射范围选取同一张屏幕拷贝的 mip 层级，水珠边缘反射周围天光，暗墙前也能看清弧形亮边。中央落点较稀。水下或切换控制状态时由正式玩家控制路径重置这层水。[镜头控制](../../game/storm_optics/PatrolStormOptics.cs) · [水珠形变](../../game/storm_optics/storm_optics.gdshader) · [折射与反射](../../game/storm_optics/wet_water.gdshaderinc) · [水膜 compute](../../game/storm_optics/WetGlassGpu.cs) · [折射与水痕](../tasks/storm-optics.md) |
| 呼吸白汽与镜头运动 | 寒冷处每口呼气发出 7 团三维白汽，随局地风和角色移动扩散并接收环境光。进暖处、切镜或镜头跳转时清退，下潜重置。走跑蹲伏改变视点，步态摆动、风压偏头、阵风 FOV 和手持望远镜缩放改变构图。[呼吸白汽](../../game/breath_vapor/PatrolBreathVapor.cs) · [玩家视点](../../game/locomotion/PatrolView.cs) · [风暴镜头](../../game/storm/PatrolStorm.cs) |
| 风遮蔽与偏头 | 眼点射线和室内遮蔽给出目标透风系数，实际系数每个物理步向目标推进，从 0 到 1 约需 0.18 秒。强风冲击仍用未经平滑的局部风速和暴露强度触发踉跄和偏头。步行和驾驶的偏头均从当前附加角度起势，约 0.12 秒后衰减，附加角度变化限制在每秒 36°。[风遮蔽采样](../../game/storm/PatrolExposure.cs) · [偏头曲线](../../game/storm/StormHeadMotion.cs) |

2× MSAA 的水下合成在同一像素内遇到不同深度时，对各样本的场景颜色和深度分别求水下光学，再平均结果。各样本深度相同时，对已解析的场景颜色走单次积分。[水下合成](../../world/weather/submersion/underwater_optics.glsl) · [异深度样本回归](../../tests/Wave2CShoreSubmersionTest.cs)

雨水画布先绘制清空的水膜、水珠和水痕，准备 Canvas 管线。干态首绘后，`WetGlass` 按落雨与残留水迹显示，连续无雨 25 秒后清空并隐藏。水珠和积水每秒求解 30 次，每帧在最近两次结果间插值，珠头与相连水痕末端用同一位置。薄膜从 48 × 28 积水图采样厚度。`SetControlled(active, preserveStormOptics: true)` 可在交还控制时保留雨镜，主场景在暂停截图交接时使用该参数。[雨镜控制](../../game/storm_optics/PatrolStormOptics.cs) · [水迹显示时钟](../../game/storm_optics/WetGlass.cs) · [玩家控制](../../game/PatrolPlayer.cs) · [暂停交接](../../game/Main.cs)

眼点进入室内或工作艇雨棚时，镜片立即停收新雨珠和连续雨膜，已有水迹继续滑落和干燥。环境风床、阵风导致的镜头运动和视野变化在进入遮蔽时平滑收敛。船前窗用独立的随船几何表现迎雨和雨刮扫过的湿区。[镜头遮蔽](../../game/storm/PatrolExposure.cs) · [船窗](voyage.md#制作与装配)

中大雨滴撞上镜头后，柔焦在头 0.035 秒渐入，中心最强，恢复时间为 0.18–0.55 秒。GPU 在命中时确定模糊范围和持续时间，异步读回最晚撞滴截止时刻，到期前才启用 `ImpactBlur` 与关联的画面拷贝。复位代次会排除旧读回，水滴离开撞点后已有柔焦仍按时消退。[撞击记录](../../game/storm_optics/glass_dynamics.glsl) · [异步读回](../../game/storm_optics/WetGlassGpu.cs) · [局部柔焦](../../game/storm_optics/impact_blur.gdshader)

半浸没目标在眼点距水面 1.25 m 内预绘。深潜或离开预绘带后，目标保留 1 秒的空闲缓冲以供短时出入水复用。超时后把目标缩回 2 × 2 并释放其局部阴影图集。全潜时主视口保留空的体积雾网格，出水首帧即可使用空气雾。[水下视口生命周期](../../world/weather/submersion/WaterlineView.cs) · [重入画面验证](../../tests/WetLensRender.cs)

## 回归

| 现象 | 用例 |
| --- | --- |
| 近中远雨、遮蔽、湿面与声场 | [LayeredRainTest](../../tests/LayeredRainTest.cs) · [RainSurfacePatrol](../../tests/RainSurfacePatrol.cs) · [StormRainIntegrationTest](../../tests/StormRainIntegrationTest.cs) · [RunoffCurtainRender](../../tests/RunoffCurtainRender.cs) · [StormAcousticsTest](../../tests/StormAcousticsTest.cs) |
| 遮雨深度、门扇变化和图层归属 | [RainCoverParity](../../tests/RainCoverParity.cs) 用旧 WATCH 的玄武岩与灯室资源做深度对照，覆盖站点变换前后。 |
| 步行受风、离开遮蔽与偏头速度 | [PatrolStormTest](../../tests/PatrolStormTest.cs)，固定帧率 60 |
| 放电、声压抵达与掠过镜头 | [StormLightningTest](../../tests/StormLightningTest.cs) · [ThunderPropagationTest](../../tests/ThunderPropagationTest.cs) · [StormFlashRendering](../../tests/StormFlashRendering.cs) |
| 风线、飞沫、码头越顶与遮挡边缘 | [WindRibbonRender](../../tests/WindRibbonRender.cs) · [SpindriftRender](../../tests/SpindriftRender.gd) · [OvertoppingTest](../../tests/OvertoppingTest.cs) · [ShoreSpraySharedViewTest](../../tests/ShoreSpraySharedViewTest.cs) · [ShoreSprayEdges](../../tests/ShoreSprayEdges.cs) |
| 普通海风的小浪溅花 | [WaveletSplashReplay](../../tests/WaveletSplashReplay.cs) 在固定低机位以 6 m/s 海风回放。用 `--fixed-fps 60 --resolution 960x540` 和 `'--' probe` 检查两种形态的稀疏度及相邻帧覆盖率，或用 `'--' capture 310 34 <目录>` 输出同浪时开关帧。用墙钟和 `'--' timing on <JSON>`、`'--' timing off <JSON>` 配对测根视口 GPU 与整帧时间。 |
| 岸雾叠加、历史清退、原点迁移、崖壁阴影和两种灯束 | [ShoreFroxelRender](../../tests/ShoreFroxelRender.cs) |
| 雨镜、呼气白雾、贴水与快速进出水 | [PatrolStormOpticsRender](../../tests/PatrolStormOpticsRender.cs) · [BreathVaporRender](../../tests/BreathVaporRender.cs) · [WetLensRender](../../tests/WetLensRender.cs) |
| 水下方向性散射、RGB 消光、等距离景物深度与帧时间 | [UnderwaterOpticsRender](../../tests/UnderwaterOpticsRender.cs) · [WaterlinePerformance](../../tests/WaterlinePerformance.gd) |
| Wave 2-C 岸雾与水下镜头 | [Wave2CShoreSubmersionTest](../../tests/Wave2CShoreSubmersionTest.cs) 检查全盖溅水丢弃、桩脚撞击、暂停的海鸥和流送岸区风接入。Forward+ 另查 2× MSAA 混合深度、椭球雾遮挡、半分附件释放。 |
| Wave 1-B 雨镜 | [Wave1BOpticsTest](../../tests/Wave1BOpticsTest.cs) 用 Forward+ 检查毛毛雨的实际撞滴、拷贝停用和复位后的旧读回。 |

`WaterlinePerformance` 加 `--cold-entry` 时从正式加载页进入空档港湾。在干燥机位确认半浸没目标处于待机，再分别记录首次进入离水 1 m 的预绘带、眼点浸入 0.25 m 的首次水线画面和稳定下潜后主视口的首次水下画面。输出逐帧墙钟、管线新增和绘制调用。发行包配对使用相同视口设置和独立应用缓存。默认回放测量稳态及重复出入水工况。[水线计时](../../tests/WaterlinePerformance.gd)

当前夹具限制。`NativeBeachTiming.gd` 和 `SouthShorePatrolAudit.gd` 的 GDScript 调用仍只向 `SetControlled` 传一参，基线的 C# 签名已增加 `preserveStormOptics`，相关计时路径会在此中断。[沙岸计时](../../tests/NativeBeachTiming.gd) · [南岸审计](../../tests/SouthShorePatrolAudit.gd) · [玩家控制签名](../../game/PatrolPlayer.cs)

图像用例需要 Forward+。复测雨层时保留原机位、风向和雨率，复测水线时对照进出水及相机切换。[构建与验证](../validation.md) · [天气任务索引](../tasks/index/weather.md)

`ShoreFroxelRender` 的 `--profile` 以 2560 × 1440 的内部尺寸分别跑 1、10、50 个岸点，每点三条历史。RD 时间戳记录密度注入及格块写回，场景的体积照明和合成计入主视口。岸线 A/B 固定浪钟和机位，比较 `MistMode` 两条路径，并记录全分辨率与半分辨率两档。[计时夹具](../../tests/ShoreFroxelRender.cs)

`ShoreStormReplay --1440p` 可复拍贴脸水帘和整岛机位。固定浪钟和机位后分别统计主视口水帘及近景批次、半分捕获和深度合成。历史配对数据按归档记录的构建与计时范围解读。[风暴回放](../../tests/ShoreStormReplay.cs) · [配对方法与验收归档](../tasks/shore-spray-resolution.md) · [1440p 历史逐帧数据](../media/shore-breaker-1440p.csv)

在工作树根运行 `& .\tools\godot.ps1 --rendering-driver vulkan --fixed-fps 60 --script res://tests/ShoreSprayViewTest.cs '--' --capture-volume --capture` 可重放实际岩岸。测试从风暴的撞击记录选浪，冻结浪钟并拍摄斜视、俯视及隐藏浪冠的对照，再从同一斜视机位连续拍摄 2.4 秒。[巡岛实录](../media/shore-breaker-return.webp) · [巡岛机位](../../tests/ShoreSprayViewTest.cs)
