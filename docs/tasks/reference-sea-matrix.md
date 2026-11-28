# 两份海面参考与 watcher 的逐项差异

基线是 watcher `1a1db43`。Godot 一栏取自 emilje 的 `FoamScene.tscn`、它绑定的材质和实际执行的脚本。Unity 一栏取自 ChenHanMK1 的主 FFT 管线，将导出包内 `Assets/Scenes/Showcase_01.unity` 的实例覆盖叠加到 `Assets/Prefabs/FFT_Ocean.prefab` 上。文中“格距”指相邻求值点的物理距离，“重复周期”指世界坐标走多远会再次采到同一纹理位置。[Godot 固定版本主场景](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/scenes/FoamScene.tscn#L285-L310) · [Unity 固定版本场景包](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOceanPack.unitypackage) · [watcher 海面与航行基线](offshore-foam-history.md)

## 四层 FFT 与参考波组的接入约定

逐项实现、正式入口、同波时照片、数值验收与 GPU 成本见[四带实装记录](four-band-reference-sea.md)。

正式海面采用四层 FFT。每个采样点只应有一组供海面、船体、游泳、水线和白沫读取的位移与导数。Godot 参考的方向小浪、调幅与双尺度相位扭曲可在这组数据上塑造局地波脊。Unity 参考的四层谱、风区、短波衰减和方向扩散决定不同尺度的能量，周期推进、变异遮罩及分层白沫可分别对照。单正弦、解析坡度、分形叠加、指数尖峰和黄金角波列适合作为可复现的波形试验。

下表的 watcher 栏均描述基线。验收新架构时，四层输出可单独熄灭或单带观测，确认高程、坡度、压缩、光学和泡源各自受哪一层影响。厘米位移应同时测试 GPU 与 CPU 水线，变异遮罩应同时观察全层和后两层坡度。不同视距下应比较网格、泡沫交接和材质远距衰减。双向接触在立柱、运动船缘和悬空物上分别检查，波时冻结、原点迁移和读档后复查历史场。上游的示例控制器、未消费参数和调试绘制可通过下面的真实调用路径辨认。

## 小浪如何形成

| 行为 | Godot 主场景 | Unity Showcase | watcher 基线 |
| --- | --- | --- | --- |
| 产生水面高程 | 四列可编辑的定向 Gerstner 波以正弦提供高度，以余弦提供沿各自波向的水平位移。另有实际推动顶点的微小噪声位移。 | 每层两组方向谱求和，给每个波数生成复振幅，再经时间演进和二维 IFFT 得出高度及水平位移。四层按世界坐标重新平铺后相加。 | 两个远涌源合并到长带，长带默认 512 米，可选 384 米。第二个 80 米带提供峰值波长 10 米的局地风浪。两带各 64²，次级近岸波包、特殊浪况与岸床响应再加入表面。 |
| 厘米起伏与细短浪 | 前三列各按自己的方向平移同一张无缝 FastNoiseLite Cellular 标量纹理，UV 空间频率为 0.2 周期/米，纹理每 5 米重复，以 1 米/秒平移。单次高度增量范围为 ±2.5 厘米，三次相加。纹理内部含多个空间尺度，5 米是纹理周期。 | 高频能量来自所在层的波数分布。谱尾用短波截止、高频衰减与风区参数控制，材质近处按各层平铺系数及权重读取。 | 80 米带格距 1.25 米，沿轴的理论最短可辨波长为 2.5 米。材质另外计算 3.85、2.45、1.38 米三列细浪的坡度及包络，并从两种尺度的风纹采样求粗糙度。这三列的微表面坡度只进入光学通道。 |
| 浪群强弱 | 410 米周期噪声经 0.2–1.0 平滑阈值，把正弦振幅从满幅的 60% 调到 100%。水平位移幅度单独取 `steepness`，单位为米。 | 不同波数、方向和相位按频谱干涉，自然形成浪群。还从第一层初始谱实部生成独立空间变异图，用于法线选层。 | 局地风浪有主、斜交两个方向功率分量，风向改变后传递旧谱能量，长带可以同时保留两个涌源。材质细浪的包络按半相速移动，求坡时同时求包络导数。 |
| 波脊弯曲与方向 | 用 40 米、500 米两组噪声拉动采样位置，UV 动速为 0.002/秒，两轴最大偏移为 4、20 米。先弯曲相位坐标，再计算波形。按源码正速度的相位符号，波脊沿方向向量的反方向移动。 | 每个波数按方向扩散取能量。谱峰前后用不同的展宽指数，`swell` 与 `spreadBlend` 可以改变方向集中程度。 | 状态所有者分别维护涌源来向、局地风向、风成短浪的方向历史、岛后挡浪与近岸折射。基线没有与 Godot 同参数的双尺度相位坐标翘曲。 |
| 时间、传播与水深 | 每列直接指定相速。游戏传入从启动起计的秒数，编辑时着色器可用 `TIME`。波组没有输入局地水深。 | 构造谱时依 `g·k·tanh(kh)` 求角频率及导数，并做有限深 TMA 修正。推进时把深水角频率舍入到 200 谱秒循环的整数倍。演示速度系数 0.5，几何约每 400 游戏秒再现一次，泡沫历史有自己的初始状态。 | 开阔海谱按深水色散传播。共享波钟每秒给出 12 组时间端点，显示帧在端点间插值。海床浅化、岛体挡浪、潮池、回水分别在本地坐标生效。 |
| 坡度与横向挤压 | 像素阶段从原点和正 X、正 Z 方向各 0.02 米重新评估完整位移，叉乘得到法线。代码还保留了一段注释状态的解析法线实验。 | 在复频谱上乘 `i·k` 求高度和水平位移导数。每层分别从 X/Z 水平伸缩和交叉导数计算面积压缩。显示坡度用两轴各自的对角伸缩绝对值修正。 | 短风浪自基线起已在共享快照上做两轴频域求导。长带保留周期中心差分。合成带的完整水平映射后，把坡度转到实际表面坐标，并对总映射求雅可比行列式。 |

上述调幅和翘曲读取 Perlin 噪声，控制慢变化的浪群，厘米起伏在相机近处改变局部波纹。Godot 海面绑定的法线噪声图只在已注释的实验代码里出现，正式片元走三点位移采样。Unity 的四层都以 4 作为频谱计算域，四个不同的视觉重复周期来自材质取样坐标。[Gerstner 波组和前三列噪声](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/shaders/g_wave.gdshader#L55-L103) · [邻点法线](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/shaders/g_wave.gdshader#L176-L201) · [方向谱、有限深修正及种子](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Compute.compute#L64-L194) · [相位、导数、变异图](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Compute.compute#L211-L262) · [共享谱](../../world/weather/FftSeaSpectrum.cs) · [风浪细节](../../world/weather/wind_sea_face.gdshaderinc) · [Godot 噪声枚举](https://docs.godotengine.org/en/stable/classes/class_fastnoiselite.html#enum-fastnoiselite-noisetype)

### 可复核的场景参数

Godot 的四个波组从资源发布给水面和泡源。材质可容纳 16 组数组元素，编辑资源限制为 12 组，本场景填入 4 组。[波组资源](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/resources/ocean_settings.tres#L7-L45) · [设置发布](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/resources/OceanSettings.gd#L73-L109) · [材质实际值](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/scenes/FoamScene.tscn#L66-L104)

| 波组 | 输入角度 | 垂向振幅（米） | 波长（米） | 速度（米/秒） | 水平位移振幅（米） |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 | 0° | 2.0 | 120 | 5 | 0.8 |
| 2 | −10° | 1.8 | 80 | 8 | 0.6 |
| 3 | 15° | 0.8 | 26.57 | 3 | 0.8 |
| 4 | −45° | 0.3 | 13 | 5 | 0.2 |

Unity 的脚本根据风速和风区长度计算谱能量系数与谱峰角频率。下表中的速度、风区、谱尺度均是实例序列化输入，尤其前两层的风速字段远超实际海风，应按示例的谱形输入解读，watcher 预设的现场风速见其天气数据。Unity 表中的四个可见周期是从实际采样坐标推算的。场景包内的定位为 `Assets/Prefabs/FFT_Ocean.prefab` 第 56–160 行及 `Assets/Scenes/Showcase_01.unity` 第 633–954 行。[风区换算](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Script.cs#L368-L405) · [四层世界坐标采样](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Shader.shader#L136-L155) · [场景与预制体](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOceanPack.unitypackage)

| 层 | 可见平铺 / 周期 | 贡献 | 两谱尺度 | 两谱风速 / 风区 | 两谱方位 | 展宽混合、涌浪、峰增强、短波衰减（每对相同的值） |
| --- | --- | ---: | --- | --- | --- | --- |
| 0 | 0.04 / 25 米 | 0.4 | 0.4 / 0.4 | 1200 / 600，1000 / 500 | 50° / 0° | 1，0.9，5，0.8 |
| 1 | 0.08 / 12.5 米 | 0.8 | 0.2 / 0.2 | 800 / 400，800 / 350 | 60° / 120° | 0.98，0.9，5，0.4 |
| 2 | 0.12 / 8.33 米 | 0.4 | 0.04 / 0.04 | 100 / 100，50 / 100 | 260° / 280° | 0.95，0.8，3，0.4 |
| 3 | 0.18 / 5.56 米 | 0.2 | 0.1 / 0.1 | 10 / 40，10 / 20 | 0° / 0° | 展宽分别 0.8 / 0.6，涌浪分别 0.6 / 0.4，峰增强 1，衰减 0.2 |

## 水面网格、视距与浮力

| 行为 | Godot | Unity Showcase | watcher 基线 |
| --- | --- | --- | --- |
| 网格覆盖 | 40 米中央块每边 128 段，向外的四圈分别使用 64、32、16、8 段和过渡边，块数分别为 8、16、24、32。另有 8 个 360 米远景块。89 个网格实例随相机按 10 米吸附。远块中心距 340 米，整片最大外缘约 ±520 米。 | 固定 1,200 米正方形平面。建网分辨率参数为 10，实际每边 120 格，共 14,641 个基础顶点。Hull/Domain 阶段根据边长、屏幕高度、视距和目标 20 算整数细分，视锥四侧外三角可归零剔除。 | 航行采用单张每边 254 级细分的映射网格，近处密、远处拉伸。相机跟随中心在海岸坐标中吸附。CPU 用相同拓扑、顶点位移和重心插值查询实际渲染面。 |
| 远距形体和法线 | 环形网格降低几何密度。完整波函数仍进入片元求法线。海面颜色和近镜头边缘光另外随距离衰减。 | 位移和法线向平面回落，衰减用归一化相机深度，场景指数 8。变异图按世界原点距离加权，让法线从四层坡度逐渐偏向最后两层。叠加法线强度为 0.4。 | 依网格跨度筛选几何频带，在像素足迹仍可解析时补回短带坡度。无法解析的坡度方差进入 GGX 粗糙度。航行深水在 36–88 米渐混，浅水通过水深保留岸边光学。 |
| 浮体取样 | 箱体 4 个标记、球体 1 个标记。CPU 对相同 Gerstner 组做一次横向反查，用最近纹素读取调幅和翘曲噪声，未计算渲染路径的前三列厘米扰动。按浸没量和质量分摊浮力，点上施力并按平均浸没量加线性阻尼。 | 生效的 `FFTOcean_Buoyancy.cs` 为演示船布置 3×2×4 体素，异步单纹素 GPU 读回上一轮结果。高度图只含第 0 层高程，物理步按体素浸没深度施力并改变线性和角阻尼。源码构造了 XZ 向量，但实际 UV 表达式将世界 Vector3 转为 Vector2，取的是 X/Y。 | 工作艇各浮力点同步取同一海面，另有船首和舷侧水位预判、倾斜船壳裁水、甲板进水。玩家、游泳和镜头近水线按实际三角形取样，避免视觉波浪与玩法水位分离。 |
| 观测坐标与长航程 | 波函数用世界 XZ。网格和两级泡源有各自吸附步长，示例以自由相机和近处示范浮体运行。 | 片元以未位移的世界 XZ 取四张纹理。演示用固定原点、自由移动相机和反射环境。 | 海图相位独立于局部物理原点，物理原点可在离原点超过 1,024 米时迁移。岸区可暂停和恢复，新增离岸历史按海图格滚动。 |

[网格和相机步进](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/scripts/main.gd#L123-L149) · [网格资源](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/scenes/FoamScene.tscn#L40-L129) · [CPU 反查和标记浮力](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/scripts/buoyancy.gd#L33-L105) · [基础网格](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Script.cs#L302-L350) · [屏幕细分与剔除](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Shader.shader#L14-L32) · [细分和顶点位移](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Shader.shader#L136-L223) · [演示船与浮力脚本](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOceanPack.unitypackage) · [航行水面查询](../../world/weather/Ocean.VoyageSurface.cs) · [艇体浮力](../../game/voyage/boat/BoatBuoyancy.cs)

## 白沫、接触与历史

| 行为 | Godot | Unity Showcase | watcher 基线 |
| --- | --- | --- | --- |
| 浪峰起沫 | 每个泡源纹素对三个波面点求变形后的格元面积。雅可比从 0 到 0.7 平滑压低注入，另乘世界噪声获得破碎形状。泡源用每列波的噪声给 X/Z 加相反偏移，场景强度约 +0.06/−0.06 米，渲染水面只对前三列加垂向噪声。 | 每层独立求面积、压到 0–1 后取幂，场景幂 2。低于偏置 0.2 时，以 0.15 乘缺口写入该层位移图的 Alpha。两轴挤压系数均 0.4。 | 合成浪高、迎浪坡、面积压缩和局地深度判断破浪，卷浪追踪场补充真实尖峰。泡源在位移后的格子上反查水面质点，岸区和离岸共用破浪判据。 |
| 记忆、侵蚀、漂移 | 近、远源图各 2048²，各配两张同尺寸历史图。R 是压缩白沫，G 是体积接触沫。源与旧值逐通道取高值。R 按 0.2/秒指数衰减，G 按一半速率。两者另受空间噪声侵蚀，G 仅在高于 0.7 时侵蚀。旧图按中心偏移重投影。 | 四层各保留周期格上一步的白沫。每次更新旧值乘 exp(−0.05)，再加新生量，最终着色按层权重求和并饱和。按更新次数积分，寿命随显示帧率变化。 | 离岸窗口 240 米、192²、12 Hz，浓度按秒积分，回溯上一张图的水平轨道和局部流。主岛另有 256 米、192² 岸区场，保存气泡、膜、岸沫和湿度，沿拉伸方向扩散。 |
| 近远覆盖和泡孔 | 25 / 200 米窗口同中心，位置约每 0.989 米吸附。半径 8.75–12.5 米混近远，90–100 米将远沫淡出。`sea_foam.png` 的 R 通道每 7.5 米重复一次形成新沫，每 1.25 米重复一次形成细残泡，按 R/G 强度分别合成。 | 四个周期遮罩随世界坐标平铺，泡沫距离衰减的指数为 40，片元合成还受阴影调制。运行时计算覆盖图。 | 单一离岸历史按窗口边缘和水深淡出，岸膜与外海膜取较高覆盖。参考纹理可在残泡上与现用纹样对照，两者平均覆盖率已校准，低分辨细节转成像素平均值。 |
| 浮物接触、水线 | 可从上、下两台相机取物体世界高度，浪面在其中时注入 G。相机各 1024²，读取渲染层位掩码 2，从 ±20 米覆盖约 40 米高的区间。根场景显式关闭 `depth_foam`，主材质的屏幕深度瞬时窄接触线仍会绘制。 | 取相机的深度法线图比较水面与后方表面的正深差，用接触量放大已有白沫。场景 `EdgeFoamPower=0.2`。零起沫处乘积仍为零。 | 屏幕深度和前后遮挡约束桩脚接触线，船壳按真实截面裁切，加贴舷沫和甲板进水。螺旋桨有独立 128 米尾迹，转弯后留在海图上。主岛另有岩壁切片、退水湿带与岸浪注入。 |
| 空间和时间边界 | 历史 UV 超出覆盖区时旧值从零起。两级可分别启停，主循环累计实耗时，达到 40 Hz 阈值后做一次并清零。底图的世界坐标与日常游戏存档、快进之间没有协议。 | 周期地址重复，第一层等所有层都在显示帧更新。四层历史随各层采样地址循环。相机没有单独的随动历史。 | 冻结、寻时、恢复存档、场景退出、异常静海和不相交的窗口移动有明确处理。航行简化水面与详细水面共同使用离岸浓度，艇尾迹有单独归属。 |

[压缩与上下交集](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/shaders/foam_calc.gdshader#L84-L134) · [两通道历史](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/shaders/history.gdshader#L13-L38) · [历史窗口及分辨率同步](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/scripts/foam_sub_viewport.gd#L24-L101) · [新旧泡孔与近远混合](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/shaders/g_wave.gdshader#L203-L227) · [上、下相机与源图](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/scenes/FoamScene.tscn#L806-L870) · [逐层面积变化和历史](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Compute.compute#L343-L378) · [接触量与屏幕白沫](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Shader.shader#L278-L295) · [离岸输运](../../world/weather/offshore_foam_transport.gdshader) · [岸区输运](../../world/weather/foam_transport.gdshader) · [贴船水线](../../world/weather/launch_waterline.gdshaderinc)

## 海水颜色、光照与视距

| 行为 | Godot | Unity Showcase | watcher 基线 |
| --- | --- | --- | --- |
| 水色与深度 | 按实际世界高度 0–6 米从底色转到浪峰色，两种泡源再覆盖一层青白。屏幕颜色经折射后按光程和 RGB 吸收系数衰减，场景吸收强度 1.25，通道系数 1.3/0.4/0.6。 | ForwardBase 不透明通道，输出由波峰散射、视角相关的水体项、受光/阴影散射与环境项组成。第一层正位移乘强度 4，形成背光峰顶的散射权重。 | 从近景有效的屏幕与海床深度求光程，按海况、太阳、云影和天空做解析单次散射、透射和吸收。另把夹气、岸水透床和薄峰透光加入同一水面。 |
| 反射和高光 | 标准空间材质以环境天空和灯照完成受光。粗糙度固定 0.01，近处使用边缘光，4–20 米衰减，远处逐渐减弱高光。 | 显式 Beckmann 微表面分布、Smith 遮蔽、折射率 1.33 及粗糙度修正的 Fresnel。粗糙度采用 0.1 加上泡量乘 0.2，最终混色时将泡量限到 0–1。用 SH 环境光和 HDR 反射探针。 | GGX 粗糙度汇入不可分辨短浪的斜率方差，泡核、薄膜和水面使用不同反射权重。96² 动态天空缓存、静态遮挡图、云影和船灯进入实景反射或光照。 |
| 折射与边界 | 视空间法线偏移屏幕 UV，近距离偏移随视距衰减，检查一次失真位置的深度后收缩偏移并重采。窄接触线以噪声和正弦改变宽度。 | 深度法线纹理用于接触，主海面不采背景颜色作折射。 | 用屏幕深度验证邻域和遮挡，结合局地水线、海床、岸边透明度与潮池连通性，避免近景船体投进水面。水下镜头另行处理半浸没、湿膜和雾。 |
| 地平线、空气与阴影 | 300–500 米把表面色、高光和发光项过渡到指定地平线色，场景有静态全景天空与一盏方向光。 | 着色器内指数雾使用归一化视深、场景密度 6 及雾色。方向光阴影分别调制高光、反射、散射和泡沫。 | 地平线水色与当前天气、光照、体积云同步，海面可接收地标和岛体遮挡，风暴能见度、日夜、暴雨和海雾由天气系统驱动。 |

[深度重建](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/shaders/g_wave.gdshader#L163-L173) · [吸收、交线和地平线](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/shaders/g_wave.gdshader#L229-L273) · [Beckmann、散射、环境与雾](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Shader.shader#L246-L365) · [光学主体](../../world/weather/ocean.gdshader) · [折射验证](../../world/weather/ocean_refraction.gdshaderinc) · [水体散射](../../world/weather/sea_scattering.gdshaderinc) · [天空反射](../../world/weather/SeaSkyReflection.cs)

## 资源、运行负载与示例边界

- Godot 项目配置的渲染方法为 Mobile，Windows 指定 D3D12。中心海面运行时使用外置和场景内网格资源。默认主场景有箱体、球体、相机、全景天空和 FPS 显示。两级泡源加四个历史目标都以相应源图分辨率运行，双向深度是另外两张目标。watcher 的 GPU 开销由其实际 D3D12 回放测得。[项目入口及渲染方法](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/project.godot#L13-L16) · [渲染后端](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/project.godot#L52-L64) · [浮体及相机](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/scenes/FoamScene.tscn#L938-L954)
- Unity 每帧重新上传八组谱参数，并依次运行初始化谱、共轭配对、相位演进、横向和纵向 IFFT、贴图组装。1024² 的初始谱、频域工作层、位移、坡度、浮力与变异图六类基本层按格式合计 154 MiB。这个数值只计基础层的像素载荷。数组开启 mip 配置、关闭自动生成，主材质的位移和坡度显式采 LOD 0。watcher 原有两带在 CPU 后台生成共享快照，渲染与水线查询可读取相同端点。[纹理创建](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Script.cs#L408-L435) · [六类贴图及逐帧派发](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Script.cs#L507-L588) · [watcher 快照调度](../../world/weather/FftSea.cs)
- Unity 根目录另有四个教学着色器，分别演示单正弦抬高顶点后沿用原法线、正交两正弦的解析坡度、带确定性伪随机方向的多倍频正弦、黄金角分向的多列 Gerstner。导出包还含 `Assets/Shaders/Legacy/1_4_SharpWave.shader` 的指数整形尖峰实验。这五个着色器是单独演示，Showcase 通过主 FFT 材质渲染。[单轴正弦](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/1_0_NormalUpdate.shader#L41-L68) · [两轴坡度](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/1_2_PartialDerivative.shader#L39-L64) · [分形叠加](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/1_3_FractionBrownianMotion.shader#L74-L108) · [黄金角 Gerstner](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/2_1_GerstnerWave.shader#L80-L108) · [包内尖峰实验](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOceanPack.unitypackage)
- Unity 包中 `References/FFTWater.cs`、`References/Buoyancy.cs` 和 `References/Atmosphere.cs` 是另外的参考脚本，Showcase 的脚本 GUID 没有绑定它们。实际绑定的是主 FFT、`FFTOcean_Buoyancy`、`CameraDepth` 和自由相机。场景的 `FoamThreshold`、`LayerMaskIntensity` 等旧序列化项在当前主脚本中没有对应字段。几何阶段输出的重心坐标也没有用于最终着色。Godot 的 `flat_point` 坐标由脚本发布，实际压平浪面的代码处于注释中。[当前主脚本参数](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Script.cs#L25-L163) · [几何阶段](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOcean_Shader.shader#L225-L244) · [被注释的压平区域](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/shaders/g_wave.gdshader#L89-L103)
- watcher 还含地形测深、潮位与潮池蓄排、岛体挡浪、拍岩飞沫、卷浪水唇、持续船尾迹、甲板进水、游泳、水下镜头、特殊浪况、海图迁移及存档。这些调用方决定了浪形实验的物理边界。例如修改 GPU 波峰位置后，船边裁水必须用同一位置，冻住或还原波钟时泡沫与波形也必须同步。[海岸行为与回归](../guides/coast.md) · [航行与船体](../guides/voyage.md) · [原点连续性回归](../../tests/VoyageSeaContinuity.cs)
- Godot 的 `sea_foam.png` 是可重复的 RGB 密度图，基线已随文件保留作者、固定版本和 MIT 全文。Unity 的 221 个包内路径中，7 张 PNG 属于六张天空盒面和一张船模纹理，还包括船模 JPG 与反射 EXR。两份参考均未提供透明泡沫切片或逐帧泡沫图集。Unity 根目录和导出包中未发现项目级源码许可，应依据数学和行为独立实现。[上游 MIT](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/LICENSE) · [随附版权声明](../../world/weather/sea_foam.LICENSE.txt) · [包内资源入口](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOceanPack.unitypackage)

## 核对方法

Unity 的场景覆盖可用标准库逐项复核。读取 gzip 压缩 tar 的各 GUID 目录，以 `pathname` 找到上述场景、预制体和四个生效脚本，再读同目录的 `asset`。以预制体字段为底，按场景 `m_Modifications` 的 `target`、`propertyPath`、`value` 覆盖。根目录主 C#、海面 shader 各自与包内副本逐字节一致，计算 shader 的差异为注释、空白以及独立计算语句的顺序。该表记录源码和序列化资源行为。不同机器的播放帧时、默认海面最终画面及水线误差需要各自的运行证据。[固定导出提交](https://github.com/ChenHanMK1/FFT-Ocean-Code/blob/a313edfac92370ed82d1459ee66766d8b0719885/FFTOceanPack.unitypackage) · [watcher 既有同波时和 GPU 验证](offshore-foam-history.md)
