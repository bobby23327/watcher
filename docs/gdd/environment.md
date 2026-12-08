# 天气与海岸

[返回游戏设计文档](README.md) · [天气过程专题](../guides/weather-runtime.md) · [海面、海岸与潮池专题](../guides/coast.md)

## 天气过程与局地采样

独立站点以自动海风开场，之后按种子和阶段资源推进海风、风暴登陆、风暴擦过、乳状云、沿岸阵雨和异常静海等过程。正式 F5 / Windows Voyage Release 新档由撤离战役接管，播放专用撤离天气。阶段定义区域风雨、海况、远海涌源和对流云走向。玩家在干燥海岸可以看见外海雨柱，也能从露天走进风雨较弱的遮蔽处。自然天气叠加单体和云墙，手动风雨接管对应的基础通道，玩法影响最后按测点叠加，供人物、湿面、声源和设备使用。普通零风保留远涌和交叉中浪，异常静海压低海浪、风纹和雨滴运动。[开场入口](../guides/weather-runtime.md#场景入口与状态所有者) · [局地采样](../guides/weather-runtime.md#雷暴与局地影响) · [遮蔽场](../../world/ExposureField.cs)

**验收场景**。在岸上观察风暴擦过及登陆，用同一时刻的不同测点核对雨区。外部、背风侧和室内的雨声、湿面及动作应反映各自读数。[阶段回归](../../tests/WeatherDirectorTest.cs) · [天气集成](../../tests/WeatherProcessIntegration.cs)

## 剧情时钟与天气事件

模拟岛时、环境秒与浪钟负责连续的昼夜、潮汐、天气、波浪和设备运转。剧情时钟可由事件临时持有，让墙上钟表和天光停在指定时间，同时保留风雨、浪与角色活动。事件完成时从锁定时点继续，取消时接回原有时间线。已提交的剧情时差可随航程保存。进行中的锁需要由发起事件的玩法进度重建。[岛时](../../world/weather/IslandClock.cs) · [剧情时间句柄](../../world/weather/IslandClock.Daylight.cs) · [剧情时钟决策](../decisions/2026-11-27-story-time.md)

正式撤离开场，成熟云墙从西南方距站 15 km 处以 15 m/s 推进，依各点位置改变遮光、局地风雨和浪尖表现。收齐三站气候数据折返 WATCH 后，靠站或近站云墙遮盖会触发停电。玩家合上应急旁路并连续发报 8 秒，发送撤离警报并进入结局。调试入口另可从默认 8 km、8 m/s 回放云墙的成形过程，活动锋面随航程恢复。普通天气事件也可生成默认逐步成形的独立雷暴，或添加局地风雨影响。[撤离导演](../../game/narrative/EvacuationDirector.cs) · [事件与续播](../guides/weather-runtime.md#终局云墙)

**验收场景**。在锁定午夜时观察天光、钟表和海浪，分别完成、取消和读回已提交时刻。在不同岸区看同一云墙，再跨原点和存读，核对锋面相对位置。[巡视中的时钟交接](../../tests/PlayerPatrol.cs) · [云墙航线回放](../../tests/VoyageRouteReplay.CloudWall.cs)

## 共享海面与远海涌浪

`Ocean` 组织潮位、四带 FFT 海谱与近岸波形。长涌来自天气阶段配置，本地风控制风浪及短浪细节。发布的波场通过不同水面采样入口服务角色浸水、船体浮力、岸物、浮标与画面。玩家在海上读到的浪坡、水线和载具起伏应能相互解释。泡沫记录生成、输运和衰减，船迹与近岸浪也向相应历史场写入各自的泡沫。远处压缩几何和小尺度细节时保留浪相。[海面入口](../../world/weather/Ocean.cs) · [四带快照](../../world/weather/FftSea.cs) · [泡沫输运](../../world/weather/FoamTransport.cs)

**验收场景**。同一波相从低视点、水中和驾驶位对照可见浪形与物理采样，改风后确认旧浪衰减、新浪逐渐建立。[波场回归](../../tests/FftSeaTransformTest.cs) · [航行水面回归](../../tests/VoyageWaterSurfaceTest.cs)

## 浅岸、挡浪与潮池

测深、海床坡形与码头等实体决定近岸浅化、绕射与背侧浪况。沙湾以连续碎浪、上冲、滞水及退水呈现岸边变化。岩岸依实际岩壁水线决定激浪、贴岩泡沫和飞沫，架空通道也可被越浪扫过。潮池随潮位和浪峰越槛连通外海，浪谷期间仍可露出留存池水，脚位、镜头和画面沿同一可见界面交接。潮洞、水位、步泳切换与船深读取共同构成岸边通行条件。WATCH 和各外岛按各自测深与岸区配置应用岸效。[测深](../../world/weather/CoastalBathymetry.cs) · [挡浪](../../world/weather/SwellShelterField.cs) · [碎浪](../../world/weather/ShoreBreakerChart.cs) · [潮池](../../world/weather/TidePoolStateController.cs) · [越浪](../../world/weather/overtopping/)

**验收场景**。从防波设施迎浪侧驶到背浪处，随后观察沙面退水、岩壁飞沫和低潮留下的潮池。用潮位差复核涉水路线与画面一致。[挡浪回归](../../tests/SwellShelterTest.cs) · [越浪回归](../../tests/OvertoppingTest.cs) · [潮池渲染回归](../../tests/TidePoolRendering.cs)

## 岸物、异常海况与设施响应

普通岸物和投放来物读取水高、水速、材料浮性及承托面，可能漂动、搁浅、复漂与漂出。风暴提高部分来物出现机会。投放器保留活动实例并提供种类、运行内编号和状态变化事件，已记录的后续设计可据此接入调查与持久化。[漂流物模块](../../world/island/flotsam/) · [漂浮物与后续玩法](../decisions/2026-11-24-shore-flotsam.md)

远处地平线和悬停雨滴随异常静海改变。站点设备可按离散海况调整响应。风暴设施用放电预报驱动电晕，实际放电可造成暖灯压降，压力波传到现场后触发索具和声响。这些世界响应给玩家提供局部海况提示。[海面与海岸](../guides/coast.md) · [设备海况资源](../../world/weather/equipment/) · [风暴设施](../../world/storm_fixtures/StormFixtures.cs)

**验收场景**。观察来物随浪上岸并复漂，核对同一物件的编号。回放暴雨和近雷，检查浪面、灯和索具反馈的时序。[漂流物回归](../../tests/OffshoreFlotsamTest.cs) · [巡岛风暴回归](../../tests/PatrolStormTest.cs) · [风暴设施回归](../../tests/StormFixtureTest.cs)
