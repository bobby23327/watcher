# 体积云、云影与天空倒影

本页说明 `PostSky` 的体积云、极光和远雨，以及两级直射云影、海面天空倒影和三层海雾的衔接。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [CloudRenderEffect](../../world/weather/cloud_rendering/CloudRenderEffect.cs) · [CloudRenderGpu](../../world/weather/cloud_rendering/CloudRenderGpu.cs) · [CloudWind](../../world/weather/CloudWind.cs) · [SeaCloudShadows](../../world/weather/SeaCloudShadows.cs) · [SeaSkyReflection](../../world/weather/SeaSkyReflection.cs) |
| 主要代码目录 | `world/weather/cloud_rendering/` · `world/weather/`（`sky.gdshader`、`maritime_*.gdshaderinc`、`Cloud*.cs`、`SeaCloudShadows.cs`、`SeaSkyReflection.cs`） |
| 关联专题 | [天气过程与采样](weather-runtime.md) · [海面、海岸与潮池](coast.md) · [灯塔与体积光](lighting.md) |
| 任务与配置索引 | [天气任务](../tasks/index/weather.md) · [历史渲染回归](../tasks/visual-regression-2026-11-25.md) · [昼夜光照与大气配置](weather-runtime.md#昼夜光照与大气配置) |

## 统一雨场实验

使用共享雨场时，`PostSky` 在 70–110 m 与雨雾体交接，并在 1 km 内采用至多四个区间样本。更远雨幕也从同一场取得消光，雨贡献按深度与云体排序。紧凑历史额外标记含雨的积分终点，合成时用各 MSAA 样本自身的场景深度筛选。海面天空方向图读取相同的天气参数，遇动态局地覆盖时整图更新。[雨幕积分](../../world/weather/cloud_rendering/cloud_rain.gdshaderinc) · [历史编码](../../world/weather/cloud_rendering/cloud_history.gdshaderinc) · [雨场配置](weather-runtime.md#统一雨场实验)

## 普通云带、碎云与卷云

- **时域重投影与紧凑历史**：Forward+ 在 `PostSky` 用半宽、半高计算网格积分云和远雨，以 2×2 相位分帧更新。历史按相机变换、主云带平流或对流中心位移重投影，落回同一历史纹素时复用深度；遮挡变化与天气跳变触发重采样，整帧重追在同一计算管线中按视图常量改用连续像素，减少首次驱动编译。支持紧凑格式的设备将云深度、遮挡深度及三位云体类型/龄期写入同一张 `R32_UINT` 纹理（保留双方 FP16 位模式），云隙光用 `R16_SFLOAT`（平面倒影相机关闭云隙光并绑定 1×1 占位纹理），HDR 颜色与不透明度用 `RGBA16F`；缺少紧凑格式时退回 `RGBA16F` 几何纹理。每个视图按历史读写相位复用提交绑定，仅在尺寸、附件、视图类型变化或设备缓存失效时重建。[天空入口](../../world/weather/sky.gdshader) · [时域合成器](../../world/weather/cloud_rendering/CloudRenderEffect.cs) · [历史编码](../../world/weather/cloud_rendering/cloud_history.gdshaderinc) · [资源分配](../../world/weather/cloud_rendering/CloudRenderGpu.cs) · [生命周期与分配对照](../tasks/perf-render-nov26.md)

| 云层 | 云底和云顶 | 视线范围与计算 |
| --- | --- | --- |
| 主积云带 | 常态 0.70–2.65 km，暴雨 0.65–4.25 km | 上限 40 km。晴天以 6 × 5 km 的网格分布云团，湿度场的水平尺度为暴雨时的 65%。基准区间 16–44 个（晴天掠射扩至 62 个），按晴雨在 1.25–2× 细化栅格上自适应步进：表层以细步长（晴天约 90 m）积分，未拉伸空域与中段切 `stride = 2`、深部不透明核切 `stride = 3`、深晴空按 `bank <= 0.02` 快速跨步。 |
| 低碎云 | 常态 0.32–0.62 km，暴雨 0.28–0.61 km | 上限 12 km。基准区间 6–24 个，按晴雨在 1.15–1.65× 细化栅格上自适应步进（晴天表层约 61 m），依赖上方云带的湿度分布。 |
| 高卷云 | 约 8 km | 上限 40 km。射线落到高空球壳后采样纤维状遮罩，在晴空合成阶段绘制。 |

- **MSAA 剪影与开放天空上采样**。半分辨率格沿用固定射线，追踪深度从对应 2×2 全分辨率范围的所有 MSAA 样本取最远值。合成按每个 MSAA 样本的深度拒绝被近景截短的远侧候选，并检查云前缘是否在可见范围内；云隙光从颜色通道解耦为独立累加项以减少每次采样算术开销，开放天空像素的上采样权重轻微收紧插值曲线以在不增加采样的前提下恢复云缘锐度。[追踪深度](../../world/weather/cloud_rendering/cloud_trace.gdshaderinc) · [上采样](../../world/weather/cloud_rendering/cloud_resolve.gdshaderinc)

- **历史累积与放电**。相机切换或天气跳变后，每帧重建一个棋盘格相位，合成从当帧相位补齐待重建像素。首次绘制、视图停绘后的恢复、反射类型切换和半分辨率任一维小于两格的视图在一帧追完。运动中的新云样本按前缘加权光学深度（前 65% 不透明度）计算重投影锚点，仅和前缘距离、类别及场景遮挡相符的历史混合（静止混合权重 0.14），开放天空在四邻域有效时叠加受局部包围盒约束的 Catmull–Rom 锐化，并在薄云边缘发生抖动漏采时保留经邻域裁剪的历史以消除边缘点状闪烁。放电只写当帧的独立附件，穿过与对应云体和雨层相同的雾，脉冲变化时可继续复用背景云历史。双缓冲共用该附件，每个 1080p 视图约增加 3.96 MiB 显存。[追踪与累积](../../world/weather/cloud_rendering/cloud_trace.gdshaderinc) · [放电重建](../../world/weather/cloud_rendering/cloud_resolve.gdshaderinc) · [视图附件](../../world/weather/cloud_rendering/CloudRenderGpu.cs)

- **球壳曲率、噪声与视线积分**：主积云、碎云与卷云共享 **300 km** 视觉曲率半径（使岸上平视可见低处云岸），海面遮挡与上方约 150 m 贴海薄雾使用 **6,371 km** 半径。384² 可平铺 `marine_noise.tres` 给出大尺度湿度与空洞；144³ `cloud_billows.res` 在 RG8 保存云团形状（R）与细节侵蚀（G）。暴雨权重提升云带覆盖，对流单体入流侧在背景云带上留出空隙。每条射线裁出有效区间后按路径长分配采样（掠射偏前景），以 `1 − exp(−密度 × 消光系数 × 步长)` 累积至不透明度超约 `0.992` 提前退出；云缘侵蚀拉伸细节对比并在云缘带宽内轻度增强云瓣起伏，且在抖动后的实际采样点评估湿度 `sample_bank(p)` 以保持平移不变性并避免分层波纹。三阶散射复用日月方向光学厚度，结合 Draine–HG 定向散射与 Beer–Powder 褶皱厚度，闪电沿云体步进积分并被背景云与乳状云吸收散射。[云层边界](../../world/weather/maritime_cloud_density.gdshaderinc) · [球壳与衰减](../../world/weather/cloud_volume.gdshaderinc) · [视线积分与卷云](../../world/weather/maritime_sky.gdshaderinc) · [相函数](../../world/weather/cloud_scattering.gdshaderinc) · [湿度资源](../../world/weather/marine_noise.tres) · [烘焙入口](../../world/weather/authoring/BakeCloudBillows.cs)
- **普通云自阴影**。光向 150 m 的近探针读取 144³ 原始层并以解析近似替代第二次三维侵蚀查询，460 m 与 1,080 m 的探针分别读取 72³ 与 36³。迎光侧与背光侧的密度差控制云肩的明暗，背日方向的海平线提供漫射补光。乳状云继续使用云囊的自阴影路径，且在纯云囊区间跳过无效的普通湿度查询。[光向样本](../../world/weather/maritime_sky.gdshaderinc) · [三维 mip 烘焙](../../world/weather/authoring/BakeCloudBillows.cs)
- **远云采样稳定性**。主视口用时空蓝噪声分散云步进的偏移。四个棋盘格相位在同一周期内共享相同的时空蓝噪声切片以保持 2×2 解析滤波中的空间蓝噪声反相关抵消，各相位仍循环访问全部 32 个切片，同一云时钟值重复绘制时保持采样位置。主视口在距相机 6–13 km 以上才将远景拉伸步长的随机偏移渐收至 35%（近中景保留全幅抖动），无历史的天空和倒影使用固定像素散列并在 6–13 km 将偏移从 32% 渐收至 12%。侵蚀 mip 按像素角足迹与步长下限 `max(distance_km * cloud_pixel_rad, step_km * 0.40)` 共同决定：近景细步长保持 Mip 0 细节，远景拉伸步长维持沿光线奈奎斯特抗锯齿；且拉伸的远景步长不做空域跨步以避免漏采薄云缘。天空、云影与倒影共用这份密度场。[视线采样](../../world/weather/maritime_sky.gdshaderinc) · [积云密度](../../world/weather/maritime_cloud_density.gdshaderinc) · [蓝噪声回归](../../tests/CloudBlueNoiseTest.cs) · [云缘实机对照](../tasks/coastal-daylight.md)

## 云如何移动和翻卷

- **独立漂移与翻卷时钟**：`CloudWind` 随风积分位移——主云带约以低层风 1.55 倍平流，碎云相对滞后，卷云跟高层风。低层风响应时间常数 18 秒，高层 100 秒；高层目标在地面下风顺转约 25° 并随地面风速附加最多约 22 m/s 高空风切。背景云翻卷使用独立 `cloud_clock`（基础周期 48 云时钟秒，暴雨 2.2×，静海 0.12×），切换海况累计位移连续。[云移动](../../world/weather/CloudWind.cs) · [翻卷时钟](../../world/weather/Weather.cs) · [形变与碎云滞后](../../world/weather/cloud_volume.gdshaderinc)
- **导向风源**：自动和剧情过程用阶段配置设定导向风（叠加手动覆盖和全域影响），控制台的天气预览使用实时区域风以便观察手动转风后云团逐步转向；`InitialCourseWind` 控制生成时新建还是沿用已有气流。[生成风源](../../world/weather/processes/WeatherProcess.cs)

## 乳状云

- **云囊场生成**：使用独立 512 × 512 HDR 子视口生成平铺云囊场，按云时钟最多每 0.05 秒请求绘制。场中保存云底高度、下垂程度及凝结形态，主云体再用三维噪声塑造细云瓣；云底基准下压约 550 m，地面风为零时仍可在自身时钟下变形。[云囊材质](../../world/weather/mammatus_flow.gdshader) · [绘制节流](../../world/weather/MaritimeLight.cs) · [密度形状](../../world/weather/mammatus.gdshaderinc)
- **覆盖区与射线采样**。全域云锋从上风越过天顶，以海图原点为基准，前缘随云带平流起伏。局部圆形覆盖保留放置时的海图位置，或跟随过程单体。航行原点迁移后，云体、观察点光照、直射云影与天空倒影继续按海图位置采样覆盖。射线遇覆盖区时将低碎云与下垂云囊放进同一采样区间（近处步长可缩至 ~42 m，远处趋近 85 m），计算侧光、邻囊遮挡与地平线填充。观察点及夜间月光射线路径上的覆盖同步调暗环境光、月光与雾：白昼沿用原有衰减，夜间全覆盖时月光保留 10% 并同步压低清夜月盘高光，夜间云囊着色、海面天空倒影与航行距离雾同步压暗为深墨蓝以保留云囊立体轮廓。[覆盖与射线](../../world/weather/mammatus.gdshaderinc) · [覆盖采样](../../world/weather/MammatusCoverage.cs) · [云囊着色](../../world/weather/maritime_sky.gdshaderinc) · [光照衰减](../../world/weather/MaritimeLight.cs)

## HP 超级单体与小雷雨云团

对流单体使用局部坐标下的程序距离场和自适应光线步进。高降水型（HP）超级单体由两道翻卷低中层云带、上升云柱和厚云砧组成（高空风与单体平移差使云砧偏移）。前部雨核、后侧雨区和回钩雨带随单体转动，GPU 沿视线积分远雨（112 km 距离参数，近侧云体裁剪雨带并按深度合成），CPU 用同组雨瓣参数按世界点返回实际雨率。[对流距离场](../../world/weather/supercell.gdshaderinc) · [云砧光照](../../world/weather/maritime_sky.gdshaderinc) · [CPU 雨区](../../world/weather/CloudWind.cs)

过程和预览以 `mature: false` 放置新单体，玩法单体默认 `Forming`，可用 `StormCellStart.Mature` 显式进入成熟态。成形时云体从低空长高，超级单体稍后展开云带和云砧。衰减先削弱雨区和云柱，残余云砧与附着的乳状云覆盖随单体移动并淡去。天空、云影和倒影使用相同的形态参数。[单体形态](../../world/weather/supercell.gdshaderinc) · [乳状云覆盖](../../world/weather/mammatus.gdshaderinc) · [成形和衰减时序](weather-runtime.md#自动过程与剧情接管)

| 项目 | HP 超级单体 | 小雷雨云团 |
| --- | --- | --- |
| 移动 | 低层／高层风混合，额外向垂直切变右侧偏移 | 低层／高层风混合，高层权重 0.36 |
| 局地峰值 | 72 mm/h，按宽阔雨瓣和高度衰减，4.6 km 以上为零 | 24 mm/h，云底约 1.2 km，雨核半径 0.5 km，软边截止 1.65 km，雨柱随风倾斜 |
| 生成与远离 | 正常退场上限 72 km（通常 60–72 km 渐隐）后在新上风侧再生 | 正常退场上限 18 km，其后同样再生 |

成形默认需 90 环境秒（超级单体）或 45 环境秒（小雷雨），短寿命单体受三分之一寿命上限约束。再生时重新从成形开始。退场半径至少为初始水平距离的 1.5 倍。[单体运动与生命周期](../../world/weather/CloudWind.cs)

## 终局云墙

正式撤离新档用距站 15 km、速度 15 m/s 的成熟云墙。调试控制台默认从 8 km、8 m/s 开始形成，可沿环境时间观察云架逐步长出。原点迁移后仍用海图公里坐标定位云体和雨带，并同步云影和倒影的重新采样。[开场与调试入口](weather-runtime.md#终局云墙) · [原点迁移](../../world/weather/Weather.Voyage.cs)

沿推进法线和沿锋方向建立以公里为单位的坐标。平面在横向贯穿海图，弯曲前缘之后的云区持续延伸。厚云主体从锋面后退，前侧分布大小不一的隆起和凹口。主底面约在海拔 185 m，局部碎云可逼近 30 m。高处云塔向后收拢并继续向上延伸。晴侧仰望时，天空射线以锋后的云体为终点，高处采用较疏的采样，每条射线最多步进 36 次。贴海雨幕按沿锋位置形成稀疏和浓密的区域。[共享前锋](../../world/weather/cloud_wall_field.gdshaderinc) · [体积与雨幕](../../world/weather/cloud_wall_volume.gdshaderinc)

云墙高塔与普通积云共用三维形状纹理的取样尺度和通道权重。大尺度凝结将云瓣连成厚云团，细部侵蚀留在云缘和凹处（塔身与云棚降低距离 mip 偏置以保留近中景边缘细节）。沿视线较早积累的消光权重用于取样表面光照，法线以较收紧的 60–190 m 邻域与低 mip 偏置估计，使亮面和暗部在保留立体褶皱的同时跨过微噪保持连贯。日月方向的近探针和较粗的远探针读取同一密度场，积云的多阶散射函数据此计算亮边和自阴影。[云墙密度与光照](../../world/weather/cloud_wall_volume.gdshaderinc)

同一道锋面沿海图延展，种子和沿锋海图坐标决定高塔的起伏。前后两列云冠错开，密实的塔身长至约 10–20 km，向后过渡为稀薄上扬的冰砧。云冠之间留出可见蓝天的缺口。近远段共用云冠轮廓和噪声相位，12–24 km 逐渐淡出细密的凝结和侵蚀，24 km 以外以较粗的采样延续云体。

主天空和海面天空方向图共用相同的云体、透射与云内放电。视线按弯曲锋面的保守边界、最低云底和最高冰砧裁剪，并受场景深度和 112 km 上限约束。云墙每条视线最多 36 步，同时覆盖近远段时前段最多 28 步、远段最多 8 步。从内缘向外看时，视线能穿出弯曲锋面便可接到晴空，云体和雨幕决定实际露出的范围。普通云、独立雨柱和云墙按深度合成，时域历史随前锋位移。[云层排序](../../world/weather/storm_cell_layers.gdshaderinc) · [回放与采帧](../tasks/cloud-wall-replay.md)

锋前到锋后约 11.5 km 的湿霾带自海面向高空渐薄，最高到 16 km。陆地、海面、云体与天空共享湿霾的光程积分，锋面湿霾受较冷较暗的天光照亮。夜间天空穿过锋面时逐渐衰减星光，远处云墙从约 65 km 到 112 km 渐隐。被锋面卷入的普通云随局部云高和曲折前缘逐步减少密度和直射光，保留较冷的散射光与闪电响应。[湿霾积分](../../world/weather/atmosphere/maritime_visibility_math.gdshaderinc) · [锋缘积云过渡](../../world/weather/maritime_sky.gdshaderinc)

低空湿雾带完全位于广域湿霾带内。视线与广域湿霾无交集时，两层的消光都为零，可以直接结束裁剪与积分。

航行中，云墙云体按四分之一光学厚度接收距离雾，保留暗部和云层轮廓。云墙内置雨幕按遮挡占比过渡到完整雾化。手动雨率设为 0 时，传统暴雨远幕、单体雨层和海面雨图停绘，海况仍驱动云色，传统云墙内置雨幕仍走自身分支。使用共享雨场时，云墙降雨随快照进入同一套远雨积分。主天空与海面天空方向图共用云墙着色路径。[云体与内置雨幕](../../world/weather/cloud_wall_volume.gdshaderinc) · [传统雨层](../../world/weather/storm_cell_layers.gdshaderinc) · [雨率覆写与采样](weather-runtime.md#雷暴与局地影响)

运行 `CloudWallRayReplay` 可在固定的近墙、远墙、掠视和遮挡光路记录首次遇云距离、末端透射率与退出原因。夹具还验证距离雾下的云墙暗部、高处湿霾、积云卷入、远端渐隐、夜间接缝连续性及低云囊运动和稀疏触海，将光路记录写入指定目录的 `cloud-wall-rays.csv`。[光路诊断](../../tests/CloudWallRayReplay.cs)

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --script res://tests/CloudWallRayReplay.cs '--' '.godot/cloud-wall-rays'
```

GPU 回放使用接近水平的夜间掠视和白天混合云层两种机位。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --script res://tests/CloudRenderReplay.cs '--' '.godot/cloud-wall-visibility' all wall-visibility
```

正式航行场景也支持在 `wall-study rim-only` 后追加 `night`，以 22 时天光拍摄云墙与海面。

成熟云墙的漫射天光从弯曲锋线处开始降低，向内 500 m 平滑降至背景天光的 20%。观察点的环境光及海陆材质各自按位置计算。灯塔、作业灯和云内放电可以照亮雨雾和海面。[环境天光](../../world/weather/Weather.CloudWallLighting.cs) · [海陆遮光](../../world/weather/cloud_wall_lighting.gdshaderinc)

日月光沿各自方向检查锋后覆盖，用约 5 km 高的厚云核心和 26 km 的雨幕视距估算遮挡。夕阳位于云墙背后时，锋前的近水平光线也会被截住，太阳盘、前景云的暖边和海面高光随光路衰减。云墙背日一侧的冷色天光仍能照到海面。[光路遮挡](../../world/weather/cloud_wall_lighting.gdshaderinc) · [暮光与日月盘](../../world/weather/maritime_sky.gdshaderinc)

云内闪电沿实际通道移动。云墙分别保留近处碎云、后方云体和雨幕对视线的贡献，再沿各自到光源的路径估算透光量。小雷暴、超级单体和普通云也按局部光源位置受光。云内放电漏到近海的光有世界空间范围，落海回击保留清晰的通道、片状地面照明和落点光。并发放电变化会刷新天空及海面倒影。[光源与密度](../../world/weather/storm_flash.gdshaderinc) · [前云遮挡与正式航行实录](../tasks/cloud-lightning-depth.md)

进入弯曲锋线后约 220–920 m，主云底逐渐过渡到贴海的乳状云囊。云囊大小和深度随位置变化，横滚、膨胀及回缩采用不同周期。大多数云囊保留海面间隙，少数云囊在伸长的峰值阶段将细尖垂到潮面。近处云囊随视距在 12–24 km 淡入粗轮廓。断续碎云可下探至潮面上方约 30 m。贴水的雾舌、约 4–14 m 的雾带和局部抬高到约 28 m 的雾卷进入既有近景体积雾，在灯塔、船灯和雷闪中沿海图坐标横移。[下垂云底](../../world/weather/cloud_wall_volume.gdshaderinc) · [低雾密度](../../world/weather/fog/shelf_mist_density.gdshaderinc) · [同机位对照](../tasks/cloud-wall-refinement.md)

陆架雾按每个世界采样点的局地水位裁掉水下密度，`FogVolume` 随外海抬升加高，覆盖从受保护近岸到抬升 24 m 的正式外海。传统远雨带与共享雨场都用观察点所在区域的平均水位裁切雨层。该水位同时包含潮位与局部外海抬升。[雾体位置与高度](../../world/weather/Weather.CloudWallMist.cs) · [局地水位裁切](../../world/weather/fog/shelf_mist_density.gdshaderinc) · [共享雨场发布](../../world/weather/Weather.RainField.cs) · [外海抬升](coast.md#全海图外海抬升与自适应归零)

晴空、云墙和雷暴共用一处低云采样调用。按距离遍历雷暴与云墙之间的各段，普通云、碎云和乳状云在同一采样循环内选择各自的步长。这减少了着色器编译器内联时重复生成的密度与照明代码，采样位置和遮挡仍按各段的位置计算。[云带采样](../../world/weather/maritime_sky.gdshaderinc) · [雷暴与云墙排序](../../world/weather/storm_cell_layers.gdshaderinc) · [启动复测](../tasks/startup-shader-compilation-2026-11-28.md)

## 云与极光着色器烘焙

`cloud_programs.res` 共发布 **8 个 SPIR-V 版本**。云追踪按两种历史纹理格式各烘焙 1 个，云合成按历史格式与 MSAA 开关组合烘焙 4 个，另有 1 个极光追踪与 1 个 `prepare_depth_msaa`。MSAA 先准备深度，再与单采样视口共用对应历史格式的追踪管线。修改包含文件后，从同一份源码和绑定布局重新烘焙，再用 `validate.ps1 -Step CloudShaders` 校验源码指纹与各阶段。D3D12 开发机可用 `--cache-d3d12` 在 `user://` 生成按驱动标识、引擎版本与源码指纹索引的字节码。[烘焙器](../../world/weather/cloud_rendering/authoring/BakeCloudShaders.cs) · [编译产物](../../world/weather/cloud_rendering/cloud_programs.res)

正式开场在读取场景依赖时准备本机历史格式的云追踪、极光追踪、MSAA 深度预处理，以及与当前启动画质附件匹配的云合成管线。实际视口可接管已准备的资源，其他附件格式按需创建合成管线。直接打开场景时按实际视口准备。开场审计的 `--render-stages` 分别记录原生字节码、着色器对象、计算和合成管线耗时。[启动预备](../../world/weather/cloud_rendering/CloudStartupWarmup.cs) · [合成预备](../../world/weather/cloud_rendering/CloudResolveWarmup.cs) · [视口接管](../../world/weather/cloud_rendering/CloudRenderGpu.cs)

D3D12 正式开场在首张加载画面后提交一次岸边泡沫和海面天空方向图绘制，与后台场景读取并行。两次离屏绘制共用正式画面的着色器资源和 HDR 视口配置。加载阶段完成后释放这两个临时目标，由实时天气和海浪继续发布正式纹理。[Canvas 管线准备](../../world/weather/OpeningWeatherWarmup.cs) · [正式首用管线回归](../../tests/OpeningWeatherWarmupTest.cs)

```powershell
& .\tools\godot.ps1 --rendering-driver vulkan --resolution 320x180 --audio-driver Dummy --script res://world/weather/cloud_rendering/authoring/BakeCloudShaders.cs
& .\tools\validate.ps1 -Step CloudShaders
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 320x180 --audio-driver Dummy --script res://world/weather/cloud_rendering/authoring/BakeCloudShaders.cs '--' --cache-d3d12
```

## 天空、云影和倒影的关系

| 输出 | 输入与更新 | 影响范围 |
| --- | --- | --- |
| 主天空 | 实际观察方向，读取云密度、漂移、单体、乳状云范围、日月与闪电。 | 可见云、远景雨幕、天空、日月与星点。 |
| 直射云影与海面雨足 | 两级各自双缓冲，近级 1,024 m / 96²，以站点为中心。远级 16,384 m / 256²，正式天气把远级中心吸附到观察点所在的 64 m 网格。常规刷新至少间隔 0.30 环境秒与 50 ms 未缩放时间，白天两级轮流更新并插值，夜间有雨源时远级仍更新。 | 海面、浪冠、接入的陆地材质、岛心方向光与低空云隙光。 |
| 海面天空倒影 | 正式天气持有三组 96 × 96 线性 HDR 方向图和 48 × 90 GGX 预滤波图。两者分帧绘制完成后成组发布。常规发布在两份完整图集间过渡 0.20 真实秒，急刷发布时直接切换完整图集。 | 海水和浪尖按反射方向及粗糙度采样。副岛观测台积水使用平面捕获。 |

- 红通道存普通云层、对流单体和远雨的总透射率，绿通道存单体与雨核透射率，供月光计算。B 通道存海面雨足，夜间可继续发布该通道而停算太阳投影。岛心方向光取 2×2 纹素异步读回均值，增益至少 `1/1024`，部分被遮日光按 14% 权重补入漫射。海陆材质按世界位置反投影到投影平面，近级边缘过渡到远级，远级边缘回到默认直射。[云影缓存](../../world/weather/SeaCloudShadows.cs) · [投影通道](../../world/weather/sea_cloud_projection.gdshader) · [高度修正](../../world/weather/solar_cloud_projection.gdshaderinc)
- `CloudShadowReceivers` 按 `solar_land_light.gdshaderinc` 识别接入的陆地材质，共享材质按站点复制，场景本地材质沿用原实例。几何退树时归还原覆盖材质，最后一个接收者解绑时恢复原参数。观测台 `PorchPuddle` 随树暂停或视口停绘时挂起平面倒影，恢复绘制后重新采样。[陆地直射](../../world/weather/solar_land_light.gdshaderinc) · [接收材质归属](../../world/weather/CloudShadowReceivers.cs) · [倒影挂起](../../world/lighting/reflections/PorchPuddle.cs)
- **水体入水光程**。直接光照使用相对岛心的亮度倍数，海床的入水光程则使用局地 0–1 的太阳透过率，在漫射天光与直射太阳的入水方向间插值。岛心落入阴影时，同一片水体仍按其实际透过率计算吸收。[海面光照](../../world/weather/sea_cloud_light.gdshaderinc) · [水体吸收](../../world/weather/sea_scattering.gdshaderinc)
- **低空云隙光与天空倒影**。合成器沿视线在海面以上 0–240 m 介质内做 8 次采样，最长 2.5 km（由不透明深度截断）读取混合后透射率。倒影缓存复用可见天空函数并保留大尺度天光、云与雨（日月紧凑亮斑由水面 BRDF 承担）。移动超 60 m、天气预览变化、天光跳变、太阳显著转动或闪电突变请求急刷。急刷启动间隔至少 50 ms，绘制期间合并请求，并保留等待期间的主闪电峰值供下一轮采集。天光跳变也会更新陆海云影、云合成历史及方向天空光。等待新方向天空光采样期间使用常规补光，过期结果按代次丢弃。[云隙光积分](../../world/weather/cloud_rendering/cloud_trace.gdshaderinc) · [倒影缓存](../../world/weather/SeaSkyReflection.cs) · [方向天空光](../../world/weather/SkyDiffuseIrradiance.cs)
- **三层雾区分与跨剪影灯晕**：

| 雾层 | 作用域与配置入口 |
| --- | --- |
| 天空贴海薄雾 | 着色器内融合远云与地平线（球壳 6,371 km）。[海雾与地平线](../../world/weather/maritime_sky.gdshaderinc) |
| `WorldEnvironment` 距离雾 | 随海况与日照平滑改变全局色层与消光。[天气光照](../../world/weather/MaritimeLight.cs) |
| Forward+ 局部体积雾 | 全局基础密度 0、启用长度 112 m；`MarineFog` 与雨带 `FogVolume` 注入局部散射。[体积配置](../../world/weather/sky.tscn) · [灯塔局地海雾](../../world/weather/fog/marine_fog.tscn) |

云层在天空之后合成：半分辨率通道绘黑底（前景散射）、四分之一分辨率通道绘白底，两者之差给出穿雾天空亮度，据此衰减远云并保留近处灯雾，使桥头灯光晕连续跨过岸崖剪影与云背景。正式 Forward+ 天空在编译时选择合成路径，保留环境立方体贴图的云层积分和原生云预览。[合成天空](../../world/weather/sky_composited.gdshader) · [天空通道](../../world/weather/atmosphere/sky_passes.gdshaderinc) · [云层合成](../../world/weather/cloud_rendering/cloud_resolve.gdshaderinc)

## 日月、雾与雷电

航行背景的透射率以海平面目标衰减到 10% 对比度为基准，晴天 10 km，区域阵风 4 km。远处消光随海拔减弱，云墙锋后另有一条低空湿雾带，沿视线经过它才有贡献。海面、远海、陆地代理、云层与雨层共用该积分。近场约 112 m 由原生体积雾承接，接续段使用实际体积雾范围。局部雾团、降雨和灯雾保留自身空间分布。物理天空从 18 km 的清空气象消光基准叠加天气增量，地平线雾带宽度随阵风权重变化。[能见度发布](../../world/weather/MaritimeLight.Visibility.cs) · [沿海消光积分](../../world/weather/atmosphere/maritime_visibility_math.gdshaderinc) · [近雾与远景合成](../../world/weather/atmosphere/opaque_aerial.glsl)

航行手绘天空的远景雾以同一消光曲线输运暖色迎光散射和冷色背光散射。色偏在低太阳角最明显，随高日照、雨雾和入夜收敛。低空云墙湿霾保留自己的冷色底，水平雾带与远景几何共用天空散射色。 [远景散射色](../../world/weather/atmosphere/maritime_visibility_math.gdshaderinc)

海岛沿用北纬 61°、赤纬 −8° 的日出日落时刻与岸线方位，正午太阳高度为 35°。晴天低角度太阳经过更长的大气路径，在东西海岸投下暖色掠射光。地形可见天空的范围约束石拱内侧的方向天光，地平线颜色进入远雾、云层和倒影。[日月轨迹](../../world/weather/IslandClock.cs) · [昼夜配置](weather-runtime.md#昼夜光照与大气配置) · [日照实机对照](../tasks/coastal-daylight.md)

太阳、月亮和片状闪电的阴影距离约为 170、100、135 m。`StormDischarges` 发布云内脉冲和落海通道，驱动可见云、地面片状光、海面局部光、发光闪电网格和天空反射。[灯光场景](../../world/weather/sky.tscn) · [放电调度](../../world/weather/StormDischarges.cs) · [闪电通道](../../world/lighting/hdr/LightningChannel.cs)

## 北向极光

极光默认按 `WeatherSeed` 和环境时钟运行，随入夜渐显并周期性增强。主视口在地球球壳上积分四层光幕，按不透明深度与云层透射合成。海面天空倒影和方向天光用简化积分。极光熄灭时释放 GPU 极光历史，云渲染器销毁时在渲染线程清理体积云和极光两类上下文。航程存档续接极光动画时钟。[极光状态](../../world/weather/AuroraState.cs) · [光幕积分](../../world/weather/aurora_curtain.gdshaderinc) · [渲染生命周期](../../world/weather/cloud_rendering/CloudRenderEffect.cs) · [天气续播](weather-runtime.md#自动过程与剧情接管)

## 回归

用 Forward+ 图形设备运行，保持分辨率、相机、天气与岛时一致；主天空、云影纹理与倒影方向图各自读回。

云合成、岛心云影读回和倒影缓存通过节点方法名连接绘制信号，在退树和 C# 程序集热重载前解绑。热重载成功后，树内脚本恢复相应连接。若引擎报告程序集卸载失败，重启编辑器可重新加载 C# 脚本。[Godot 程序集卸载问题记录](https://github.com/godotengine/godot/issues/78513)

| 改动 | 用例 |
| --- | --- |
| 云相机视差、天气权重、乳状云、对流单体 | [CloudVolume](../../tests/CloudVolume.cs) · [CloudWeatherTest](../../tests/CloudWeatherTest.cs) · [MammatusCoverageTest](../../tests/MammatusCoverageTest.cs) · [SupercellTest](../../tests/SupercellTest.cs) |
| 乳状云覆盖随航行原点迁移保持连续，及夜间月光 10% 保留、离岛与月光射线遮光 | [VoyageMammatusContinuity](../../tests/VoyageMammatusContinuity.cs)，可无图形检查光照与覆盖，也可用 D3D12 同时读回 GPU 覆盖与射线区间。 |
| 附件重建、MSAA 切换、进出树，及 `--cloud-warmup` / `--cancel-cloud-warmup` 的管线准备和退出 | [CloudBindingReplay](../../tests/CloudBindingReplay.gd) |
| 绘制连接的重载前解绑、退树重进、分帧倒影发布 | [SeaSkyCachePipelineTest](../../tests/SeaSkyCachePipelineTest.cs) |
| 海图原点迁移、雨层与局地海平面、暂停积水倒影和极光时钟连续性 | [Wave2BWeatherRebaseTest](../../tests/Wave2BWeatherRebaseTest.cs) · [AuroraRenderTest](../../tests/AuroraRenderTest.cs) |
| 云追踪、全屏合成、MSAA 解析与剪影画面对照 | [CloudRenderReplay](../../tests/CloudRenderReplay.cs) · [复测命令与数据](../tasks/cloud-render-replay.md) |
| 8 km 外仰视云塔、内缘望出、墙内云峰的 12 秒变化 | [CloudRenderReplay 的 `all wall` 工况](../../tests/CloudRenderReplay.cs) · [1080p 云通道预算与命令](../tasks/cloud-wall-replay.md#测量云通道) |
| 低角度夕阳与锋前的天空、海面暖光 | [CloudWallSunsetTest](../../tests/CloudWallSunsetTest.cs) |
| 桥头灯雾跨过远处剪影与厚云时的亮度连续性 | [BridgeLampCloudFog](../../tests/BridgeLampCloudFog.gd) |
| 陆海云影、低太阳角的水体吸收、灯光连续性与倒影 | [SeaCloudShadowTest](../../tests/SeaCloudShadowTest.cs) · [LandCloudShadowTest](../../tests/LandCloudShadowTest.cs) · [WeatherLightContinuity](../../tests/WeatherLightContinuity.cs) · [SeaSkyReflectionTest](../../tests/SeaSkyReflectionTest.cs) |

实景对照：[晴云与暴雨对照](../media/volumetric-clouds.webp) · [云带翻卷实录](../media/cloud-bank-motion.webp) · [超级单体逼近](../media/supercell-approach.webp) · [云影日照对照](../media/solar-cloud-passage.jpg) · [构建与验证](../validation.md) · [天气任务索引](../tasks/index/weather.md) · [历史像素与 GPU 数据](../tasks/visual-regression-2026-11-25.md)
