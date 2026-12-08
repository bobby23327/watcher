# 天气过程、时钟与局地采样

本页说明每个 `WatchStation` 如何按环境时钟推进天气过程、处理手动覆盖与局部事件，并将区域与局地 `SampleAt` 读数分发到天空、海面、玩家与声场。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [Weather](../../world/weather/Weather.cs) · [WeatherDirector](../../world/weather/processes/WeatherDirector.cs) · [IslandClock](../../world/weather/IslandClock.cs) · [WeatherTimeline](../../architecture/Watcher.Domain/Weather/WeatherTimeline.cs) |
| 主要代码目录 | `world/weather/`（`Weather*.cs`、`processes/`、`influences/`、`wind/`、`equipment/`）· `architecture/Watcher.Domain/Weather/` |
| 关联专题 | [体积云、云影与天空倒影](cloud-rendering.md) · [风雨、飞沫与镜头](storm-effects.md) · [巡视与站点](runtime.md) |
| 任务与决策索引 | [天气任务](../tasks/index/weather.md) · [天气过程决策](../decisions/2026-11-24-weather-programs.md) |

## 场景入口与状态所有者

```mermaid
flowchart TD
    A["正式巡视与调试控制台"] --> B["WatchStation"]
    B --> C["Weather · 站点天气"]
    D["IslandClock · 环境倍率"] --> C
    C --> E["WeatherDirector · 过程与阶段"]
    C --> F["区域风雨、对流单体与空间影响"]
    E --> F
    F --> G["SampleAt · 按世界位置采样"]
    G --> H["玩家、雨幕、湿面、风效与音频"]
    F --> I["天空材质 · 云形、平流、天气权重"]
    I --> J["相机可见天空"]
    I --> K["陆海直射云影"]
    I --> L["海面天空倒影"]
```

巡视和调试控制台通过 `station.Ocean` 访问 `Weather`，通过 `station.Ocean.Sea` 访问实际海面。每个站点持有自己的调度、局地事件、光照缓存和设备订阅。控制台的天气、岛时和灯塔设置在返回巡视后继续生效。[巡视与站点](runtime.md) · [站点绑定](../../world/WatchStation.cs) · [天气场景](../../world/weather/weather.tscn)

| 入口 | 开场天气 |
| --- | --- |
| 独立站点 | 未配置 `InitialProcess` 或 `InitialPreset` 时，从自动海风开始。[站点初始化](../../world/WatchStation.cs) |
| 正式 F5 / Windows Voyage Release 新档 | `EvacuationDirector` 播放撤离过程并启动从西南 225° 来袭的成熟云墙，初始距站 15 km、速度 15 m/s。返航停电、应急旁路和警报发报接入结局。[撤离导演](../../game/narrative/EvacuationDirector.cs) · [终局云墙](#终局云墙) |
| 调试控制台 | 单独启动云墙，默认从当前区域上风方 8 km 处以 8 m/s 接近，最初 90 环境秒逐渐成形。[调试入口](../../game/debug/DebugWeatherPanel.cs) · [云墙接口](../../world/weather/Weather.CloudWall.cs) |

| 术语 | 当前含义 |
| --- | --- |
| 海况 `SeaState` | 三个离散状态。阶段切换时立即发布目标海况，海面和天空的混合权重仍在随后过渡。 |
| 预览 `WeatherPreset` | 控制台的六种天气快照。每项都有自己的阶段资源，最后一个阶段可一直播放。 |
| 过程 `WeatherProcess` | 一条按环境秒播放的阶段序列。阶段可独立配置海况、风雨、对流单体、乳状云、开场放电和限时影响。 |
| 区域背景风雨 | 来自阶段配置、区域气候、手动风雨通道及全域玩法影响。丘峦和极端海况下的长涌增幅共用区域风雨强度，40 m/s 无雨即可达到满幅。 |
| 远海涌浪 | 阶段的 `Swell` 资源分别指定两个涌源的真北来向、峰值周期、显著波高与峰值方向集中参数。日常海况下，区域气候慢速调整常态远涌。 |
| 实际风雨 `SampleAt(worldPosition)` | 对给定世界位置叠加单体降雨和玩法影响所得的读数。`Conditions` 是天气节点位置的实测值，`TargetConditions` 是大气通道的目标值，两者可以不同。 |
| 渲染天气权重 | `Vector2(X, Y)` 分别表示暴雨和异常静海的强度。用于海面、天空、地平线、海鸥和悬停雨滴。 |

风向表示来向，北为 0°、东为 90°，世界 X/Z 分别朝东、朝南。风速使用 m/s（0–40），雨率使用 mm/h（0–100）。玩法事件、站点和受体使用米，云场及单体位置在进入天空计算时换算成公里。[天气状态与采样](../../world/weather/Weather.cs) · [风雨数据](../../world/weather/WeatherProfile.cs) · [风向约定](../../world/weather/wind/HorizontalWind.cs)

海风阶段使用常态双涌，风暴登陆的接近阶段和乳状云静风前兆使用前兆涌浪。两组资源都能在 Godot Inspector 中编辑，把某个涌源的显著波高设为 0 米即可关闭该源。旧阶段资源按原海况选择默认入射谱。普通零风保留阶段配置的远涌，并由正式海谱叠加来自多个方向的中型背景涌浪和短涌。`DeadCalm` 由异常权重压低波钟、振幅与背景涌浪。[常态双涌](../../world/weather/processes/swell/sea_breeze.tres) · [前兆涌浪](../../world/weather/processes/swell/prefrontal.tres) · [阶段定义](../../world/weather/processes/WeatherStage.cs) · [海面采样](coast.md)

| 海况 | 默认来风 | 默认雨率 | 空间表现 |
| --- | --- | --- | --- |
| 常态海况 `BlueHour` | 234°，4 m/s | 0 | 普通云带与薄碎云。实际日照仍由岛时决定。 |
| 暴雨 `Squall` | 234°，18 m/s | 40 | 云底降低，云带更密，出现背景雨幕，海面与光照进入暴雨权重。 |
| 异常静海 `DeadCalm` | 234°，0 m/s | 0 | 海面和大气进入异常静海权重，云体翻卷减慢，悬停雨滴开启，对流单体的渲染可见度被压低。 |

这些是天气场景的默认背景值。阶段可以提供自己的 `Air` 资源。把手动雨率设为 0 时，传统暴雨远幕、对流单体雨层和海面雨图停绘，云色仍由海况驱动，传统云墙的内置雨幕走独立绘制分支。玩法影响仍可改变最终测点的雨率。[大气权重](../../world/weather/SeaStateAtmosphere.cs) · [降雨发布](../../world/weather/Weather.cs) · [云墙雨幕](../../world/weather/cloud_wall_volume.gdshaderinc) · [测点合成](#雷暴与局地影响)

## 天气如何推进

### 环境时钟与更新顺序

- 独立天气场景的岛时默认 12:00、1× 播放，一昼夜时长由 `IslandClock.DaySeconds` 定义。天气过程、影响寿命、云场运动和潮汐读取模拟时钟。0× 停止环境推进，仍可移动调试相机、切换天气、调风雨或选天光。[岛时](../../world/weather/IslandClock.cs) · [控制台时钟](runtime.md#运行时调试控制台)
- **分段推进与刷新**：每帧用帧时长乘环境倍率，按阶段边界分段推进海况过渡、风雨演化、事件寿命、对流单体、云漂移、乳状云及闪电；跨过玩法单体到期时刻时先把当前单体推进到到期点，再用剩余时间推进背景阶段，随后刷新岛心与镜头采样、光照和倒影。[天气帧循环](../../world/weather/Weather.cs) · [时间线](../../architecture/Watcher.Domain/Weather/WeatherTimeline.cs)
- 普通阶段的海况、风和雨通常在 **5.5 环境秒**内从入场值过渡，风向沿最短角度变化，乳状云覆盖有独立过渡时长。阶段支持稳定配置、入场风速渐归零和阵风锋。`SetWindOverride` 与 `SetRainOverride` 分别接管各自的基础通道。进入新过程、重新选预览或自动过程进下一段时清理覆盖，预览内后续阶段保留覆盖。[阶段定义](../../world/weather/processes/WeatherStage.cs) · [大气演化](../../architecture/Watcher.Domain/Weather/AtmosphericPlayback.cs)

### 自动过程与剧情接管

`WeatherDirector` 把 Godot 资源编译为供 `WeatherTimeline` 使用的阶段定义。自动天气从列表首项开始，后续按 `WeatherSeed`（内置默认 47149）和区域气候调度。独立站点可设置 `InitialProcess` 或 `InitialPreset`，过程优先。导演调用 `PlayProcess(process, seed)` 从首段接管，默认配置播放完回到自动，`ResumeAutomatic()` 可提前交还。相同过程和种子可重走单体配置与阶段时序，既有岛时、背景云漂移、海面状态和独立玩法事件继续沿自身时间推进。[区域气候](#小时级区域气候) · [调度入口](../../world/weather/processes/WeatherDirector.cs) · [播放规则](../../architecture/Watcher.Domain/Weather/WeatherTimeline.cs) · [站点初始化](../../world/WatchStation.cs)

| 自动过程 | 阶段与时长（环境秒） | 风暴路径和实际条件 |
| --- | --- | --- |
| 海风 | 稳定 180 | 自动天气开场，使用常态背景。[资源](../../world/weather/processes/sea_breeze.tres) |
| 风暴登陆 | 生成 260 → 接近 240 → 雨核过岛 380 → 远离 360 → 恢复 90（共 1330） | 从约 18 km 上风方启动超级单体，轨迹穿过岛附近，仅雨核阶段海况为暴雨；中间三段附着局部乳状云。[资源](../../world/weather/processes/storm_landfall.tres) |
| 风暴擦过 | 生成 240 → 掠过 650 → 远离 260 → 恢复 90（共 1240） | 上风距离 18 km、横向偏移 27 km，保留常态海况；掠过与远离两段有局部乳状云。[资源](../../world/weather/processes/storm_offshore.tres) |
| 乳状云压境 | 铺展 75 → 阵风暴雨 120 → 消散 60 → 恢复 60（共 315） | 首段背景风目标 0.7 m/s、全域覆盖铺至 0.85；随后切到暴雨和全盖再退去。[资源](../../world/weather/processes/global_mammatus.tres) |
| 沿岸雷阵雨（关闭气候时可自动选中） | 生成 120 → 过岸 300 → 移出 140 → 恢复 55（共 615） | 小雷雨从上风 4.5 km、横向偏移 0.35 km 出现，前三段 9 m/s 背景风，局部雨率取决于雨幡位置。[资源](../../world/weather/processes/coastal_shower.tres) |
| 异常静海 | 平息 90 → 持续 110 → 恢复 75（共 275） | 前两段为异常静海，末段恢复常态。[资源](../../world/weather/processes/dead_calm.tres) |

同一过程相邻阶段使用同类单体时保留单体位置；新过程首段或单体类型切换时重新设置路线。阶段效果先创建候选描述并校验容量再替换旧句柄，由 `SeaChanged` 或 `ProgramChanged` 触发的后续切换会排队以避免嵌套修改。[阶段安装与事务](../../world/weather/Weather.Programs.cs) · [编译后的阶段](../../world/weather/processes/CompiledWeatherProcess.cs)

过程阶段与天气预览都以 `mature: false` 安装新单体。超级单体与小雷雨默认分别用 90、45 环境秒成形，在连续单体阶段结束前分别以 150、75 环境秒衰减。短寿命单体的成形和衰减各以总寿命的三分之一为上限。衰减期间云团沿原航迹移动，雨核、放电能量和外流先于云体减弱。玩法单体沿用该时序，显式成熟入口为 `StormCellStart.Mature`。[单体时序](../../world/weather/CloudWind.cs) · [连续阶段寿命](../../world/weather/Weather.Programs.cs) · [生成接口](../../world/weather/Weather.ConvectiveCells.cs)

航程存档保存正式天气的过程资源路径、阶段索引、阶段内环境秒、放置种子和自动或编排模式。读档从该过程的开场重建海况过渡、风雨与单体路径，并在保存的阶段时点继续。对流路径采用近似时间步，放电以放置种子重新调度，后续自动选段使用本次会话的随机序列。环境快照另保存云钟、极光钟、上次大风暴结束时刻和活动气候阵雨的租约，以恢复画面相位、风暴冷却和阵雨。云墙沿用独立的海图存档。外海风暴判定和暴雨临近提示的天气输入来自正式过程。[天气恢复](../../world/weather/Weather.Programs.cs) · [阵雨续播](../../world/weather/Weather.Climate.cs) · [航程存档](voyage.md#航程存档)

### 小时级区域气候

`weather.tscn` 的 `RegionalClimate` 绑定 `RegionalClimateConfig`。`RegionalClimateField` 按 `WeatherSeed`、海图坐标和环境时刻计算大尺度气压、主导风、昼夜热力及公里级局地风。`Weather.Climate.cs` 接入风雨采样和阵雨调度。每个游戏小时等于 `IslandClock.DaySeconds / 24.0` 环境秒，剧情时钟锁定期间仍随环境时钟推进。 [北海区气候配置](../../world/weather/climate/north_reach_climate.tres) · [配置定义](../../world/weather/climate/RegionalClimateConfig.cs) · [区域气候场](../../architecture/Watcher.Domain/Weather/RegionalClimateField.cs) · [天气接入](../../world/weather/Weather.Climate.cs)

自动海风阶段以区域气候为基底。气压形势和对流不稳定度影响 `WeatherDirector` 在冷却期后选择重大过程。局部气候阵雨复用独立对流槽，满载时把槽位让给 `SpawnStormCell` 创建的玩法单体。 [自动调度](../../world/weather/processes/WeatherDirector.cs) · [对流槽位](../../world/weather/Weather.ConvectiveCells.cs)

`WeatherStage` 的 `RegionalClimateWindWeight` 与 `RegionalClimateShowerWeight` 分别控制风场和阵雨，`-1` 采用当前模式默认权重，`RegionalClimateTransitionSeconds` 指定过渡时长。导演可调用 `SetDirectorClimateBlend` 平滑调整两路权重，通过 `ClearDirectorClimateBlend` 交还阶段控制。天气快照立即静默气候，手动风雨设置分别接管自己的通道。 [阶段配置](../../world/weather/processes/WeatherStage.cs)

终局云墙使锋前局地风向朝低压入流方向收敛，阵雨选址避开云墙覆盖区，夜间绕开北侧极光视野。撤离前三个阶段的气候权重目标为 0，进入「晴空待风」后将风场、阵雨权重分别渐增至 1 和 0.55。撤离战役运行期间同步启用基于 `IslandClock.PlaybackSeconds` 的时间渐强基础风雨地板（`SetBaselineEscalation(StormEscalationProfile.Evacuation)`），在 18 分钟进程内将基础风速地板由 **5.5 → 26.0 m/s**、基础雨量地板由 **0 → 52.0 mm/h**、大气暴雨权重地板由 **0 → 0.85**、雷击频率倍率由 **1.0× → 2.5×**、外海丘峦强度地板由 **0.36 → 1.00**、全海图外海抬升由 **0 → 24.0 m**（满 18 分钟及云墙压顶后锁定在固定上限）持续单调抬升，并将主导风逐步牵引向西南 225° 锋面来向；同时覆盖常规采样、海面区域天气、统一雨场、远海地平线高度与后期海面落雷，保留手动风雨与外海抬升覆盖优先级，读档自动按已保存的环境时钟无缝衔接，进入自由巡航时自动清除。 [撤离过程](../../world/weather/processes/evacuation_superstorm.tres) · [时间渐强曲线](../../architecture/Watcher.Domain/Weather/StormEscalation.cs) · [天气接入](../../world/weather/Weather.Escalation.cs) · [终局云墙](#终局云墙)

海风开场沿用编排的双涌，常态远涌随大尺度主导风跨小时慢变，近处短浪、细纹、白沫和飞沫随观察者位置的局地风平滑调整。 [海面响应](../../world/weather/Ocean.cs)

`SampleClimateAt` 和 `ForecastClimateAt` 提供任意测点的当前读数及未来气压、趋势和局地风。调试控制台的「天气 → 区域气候」可查看气压趋势、主导风、通道权重和阵雨，开关气候、推进 1 或 3 个气候小时并重置相位。 [天气调试面板](../../game/debug/DebugWeatherPanel.cs)

### 剧情时钟与天光

- 岛上钟表和剧情读 `station.Clock.StoryTime`，按分钟更新的接收方可监听 `StoryMinuteChanged`。默认跟随模拟时钟。剧情事件在主线程调用 `BeginStoryTimeHold(new TimeOnly(0, 0))` 进入午夜，无参数版本锁住当前剧情时间。锁住的月相、月亮位置和亮度一并保留。云遮日月、闪电、风雨、潮汐、海浪及角色仍实时运行。[时钟接口](../../world/weather/IslandClock.Daylight.cs)
- 事件应持有返回的 `StoryTimeHold`。完成目标调用 `Complete()`，剧情时刻与月相从锁定点继续。取消或清理调用 `Cancel()` 或 `Dispose()`，接回该事件开始前的运行时间线。每站点支持一个剧情锁，重复申请抛出异常。站点离树会撤销进行中的锁；旧句柄重复释放没有副作用。[时间规则](../../architecture/Watcher.Domain/Environment/StoryTimeline.cs)
- 控制台「时钟」页的天光预览只覆盖渲染采样。剧情开始会清除预览并接管天光，剧情完成后预览控件恢复可用。航程存档保存已提交的剧情时差；剧情进度负责在加载后重建仍进行中的事件锁。[控制台操作](../../README.md#运行时调试控制台) · [航程存档](voyage.md)

### 六种天气快照

切换到另一种天气时，普通云带和卷云沿已累计的漂移继续移动。当前雷暴沿原有路线逐渐减弱，乳状云同时从当前覆盖进度继续铺展或退去。过程在任一时刻使用一个雷暴槽位。切换为另一种雷暴预览时，原单体消散后新单体开始形成。暂停保留切换时的画面，恢复环境时钟后继续过渡。乳状云预览从有雨天气进入时，背景雨先按常规过渡时长减至零。

控制台从 `PreviewCatalog` 读取天气快照，选择即调用 `ReplayPreview`。六项均保持末段且继续接受环境时钟。处于 `PresetPreview` 时兼容属性 `CurrentProcess` 和 `CurrentStage` 为空，监听 `ProgramChanged` 可更新界面。[预览目录](../../world/weather/processes/previews/standard.tres) · [运行属性](../../world/weather/Weather.Programs.cs)

| 键 | 预览 | 实际编排 |
| --- | --- | --- |
| 1 | 海风 | 常态海况与常态风雨配置。 |
| 2 | 暴雨 | 暴雨海况。首道放电约 4.5 环境秒后，预设海面落点距岛心 280–430 m 并受海面检查约束。 |
| 3 | 异常静海 | 静海配置、悬停雨滴和慢翻卷。 |
| 4 | 超级单体 | 常态海况，外海生成一团 HP 超级单体（上风 40 km、横向偏移 −12 km，初始水平距离约 42 km）。形成约 90 环境秒，提前离开时最长约 150 环境秒消散。 |
| 5 | 乳状云 | 默认 75 秒从上风铺至全盖。地面风前 60 秒平滑减至零并保持 15 秒无雨静风，第二段进入暴雨与阵风（约 5.5 秒达 40 mm/h）。 |
| 6 | 小雷雨云团 | 常态海况，背景雨归零。单体上风 9 km、横向偏移 0.45 km，云下有随风倾斜的局部雨幡。形成约 45 环境秒，提前离开时最长约 75 环境秒消散。 |

在控制台「天气」页独立调来风、风速和雨率。固定云形对照日照先设 `0×`，看移动和阶段切 `1×` 或更高倍率。自动「乳状云压境」与乳状云快照各有独立资源。[控制台操作](../../README.md#运行时调试控制台) · [乳状云预览](../../world/weather/processes/previews/mammatus.tres) · [开场放电示例](../../world/weather/processes/previews/squall.tres)

## 局地风雨、事件与测点

### 终局云墙

在调试控制台的「环境 → 天气 → 海上天气事件」设置起始距站距离并点击「启动云墙」。默认从上风方 8 km 外以 8 m/s 接近，约 16 分 40 秒到站，远海云带在头 90 个环境秒内逐渐形成。较短的起始距离会缩短成形时间，暂停环境时钟会冻结进度。云墙横贯海图，经过的海域持续处在云下。面板显示当前观察点到锋面的距离，「清除云墙」可结束调试事件。[控制台入口](../../game/debug/DebugWeatherPanel.cs) · [成形与推进](../../architecture/Watcher.Domain/Weather/SquallFront.cs)

正式新档由 `EvacuationDirector` 播放 `evacuation_superstorm.tres`，并调用 `StartCloudWallFrom(225f, 15000f, 15f, mature: true)`。搜齐三站气候数据后，返航流程缩短云墙接近距离，靠站或在近站达到云墙遮盖阈值会触发停电。合上应急旁路并连续发报 8 秒后记录 `evac.warning-sent`，由主场景展示尾声。[撤离天气](../../world/weather/processes/evacuation_superstorm.tres) · [撤离导演](../../game/narrative/EvacuationDirector.cs) · [尾声接线](../../game/Main.Narrative.cs)

锋面沿海图推进，切换背景天气时持续运行。塔灯按自身位置的遮光调整灯口和扫光。锋后约每 32 环境秒一组阵风，影响雨线、短风浪和浪峰沫丝。航程保存初始锋面、方向、速度、种子、成形时长和已过的环境秒，早期存档的活动云墙按成熟状态恢复。[云墙状态](../../world/weather/Weather.CloudWall.cs)

以测点处弯曲的锋线为准，云墙风速从锋前 490 米平滑增强，降雨从锋前 50 米渐入。两者在锋后 500 米达到完整强度，深处保持完整强度下的阵风和雨带起伏。成熟云墙自身的风速与雨率分别在 20–36 m/s 和 22–70 mm/h 之间变化。云墙采样保留更强的背景风雨。[风雨采样](../../architecture/Watcher.Domain/Weather/SquallFront.cs) · [降雨渐入曲线](../../world/weather/rain_field/rain_field_math.gdshaderinc)

「外海雷暴」可在观察方向前方交替布置小雷暴和超级单体。两次选择小雷暴即可从同一机位看两处雨区，也可先在天气快照中选超级单体，再增加一团局部小雷暴。

航行原点迁移时，云场继续使用海图公里坐标。`SetVoyageOrigin` 同步过程和独立单体、雨带、乳状云区域、局地影响和闪电的位置或坐标变换，重新发布雨场并使云影、云历史和天空倒影缓存失效。同一海图测点的风雨和闪电位置保持连续。[原点迁移](../../world/weather/Weather.Voyage.cs) · [云与雨带的水位](cloud-rendering.md#终局云墙)

### 雷暴与局地影响

单团雷暴也能产生自身外流，邻团在有效范围内才参与相互作用。单体推进并移除到期对象后再发布风雨变化，监听者可以同步撤销其他单体。云墙阵风使用海图坐标，合成风速在标量输出保持 40 m/s 的上限。[并发和风速回归](../../tests/WeatherProcessIntegration.Cells.cs)

- **最终风雨按三步采样。** 阶段、区域气候、撤离渐强、单体和云墙给出自然天气。自然雨取背景、雨柱和云墙在测点的最大雨率。手动覆写接管对应基础通道，限制该通道的自然贡献。最后依优先级、区域和淡入淡出权重应用 `AddInfluence`，已手动覆盖的通道仍可在此步变化。共享雨场快照也包含有序降雨覆盖层。[采样入口](../../world/weather/Weather.cs) · [风采样](../../world/weather/Weather.ConvectiveCells.cs) · [局地影响](../../world/weather/influences/WeatherInfluenceSet.cs)
- **局地影响 `AddInfluence(...)`。** 可同时影响风、雨和乳状云，范围支持全域或世界 X/Z 圆形软边。影响覆盖与高度无关，单体雨柱另按高度和斜率采样。持续时间含默认各 0.5 环境秒的淡入淡出，句柄 `Cancel()` 或 `Dispose()` 可提前触发剩余淡出。[添加影响](../../world/weather/Weather.Programs.cs) · [区域描述](../../world/weather/influences/WeatherArea.cs)
- **并发单体。** `SpawnStormCell(kind, centerXZ, durationSeconds, seed)` 在当前物理世界的 XZ 米坐标生成小雷暴或超级单体。站点同时支持一个过程云团和四个独立事件。玩法单体默认 `StormCellStart.Forming`，可显式选 `StormCellStart.Mature`。释放句柄立即撤销对应云团。各团推进时统一采样上一步的邻团外流。[并发单体与采样](../../world/weather/Weather.ConvectiveCells.cs) · [放电调度](../../world/weather/Weather.StormDischarges.cs)
- **乳状云区域。** 全域云锋可与四处局部圆形覆盖并存。过程覆盖区随云团移动，半径和局部强度默认用 45 环境秒过渡。全域云锋的阶段过渡默认 30 秒，过程可独立指定。其余三个局部位置供影响系统使用，重叠处取最大覆盖值。[覆盖过渡](../../world/weather/Weather.Programs.cs) · [云区上传](../../world/weather/MammatusCoverage.cs)
- **分清测点**：玩家和近身雨取眼部/镜头位置，表面湿度和局部声源取各自接收点，控制台读数取当前相机位置（约每 0.25 s 刷新）。云层平流用区域量，海面近处风浪采样观察者位置的局地风，静风区也影响区内对象与近场表现。[玩家暴露](../../game/storm/PatrolExposure.cs) · [表面降雨](../../world/weather/rain_surfaces/SurfaceRain.cs) · [雨声](../../world/soundscape/rain/RainSoundscape.cs) · [实时读数](runtime.md#运行时调试控制台)

## 统一雨场实验

默认 `Off`，使用传统降雨。`rain-upgrade=field` 启用统一雨场，`rain-upgrade=sun` 启用雨丝太阳照明，`rain-upgrade=porch` 启用 WATCH 门廊湿度。每次启动传一个 `rain-upgrade` 参数，可用逗号组合。`rain-upgrade=all` 开启三项，`rain-upgrade=off` 显式关闭。[启动参数解析](../../world/weather/rain_field/RainUpgradeFeatures.cs) · [雨丝和门廊消费路径](storm-effects.md#降雨实验开关)

```powershell
& .\tools\godot.ps1 '--' rain-upgrade=field
& .\tools\godot.ps1 '--' rain-upgrade=all
```

实验在天气状态提交时发布站点自己的雨场快照。`SampleAt`、`RainRateAt` 和雨幕取同一组背景雨、对流单体、云墙与有序局地覆盖数据。手动接管雨通道后，快照以手动值为底并停采自然单体和云墙降雨，随后应用局地覆盖。局地影响到期和原点迁移均刷新快照。C# 和着色器公式同源，可用生成脚本同步 C#。[状态发布](../../world/weather/Weather.RainField.cs) · [求值公式](../../world/weather/rain_field/rain_field_math.gdshaderinc) · [生成脚本](../../tools/generate_rain_field.ps1) · [CPU 与 GPU 回归](../../tests/RainFieldParity.cs) · [实验记录](../tasks/rain-field-upgrade.md)

## 天气如何传到场景

同一航程的流送岸区共享主站的环境秒数与倍率。航区装配后，雨深度和太阳遮光分别绑定该范围的接收网格，航区退树时解除。每个独立站点持有自己的时钟和接收范围。[站点绑定](../../world/WatchStation.cs) · [共享时钟回归](../../tests/VoyageEnvironmentClockTest.cs)

| 接收方 | 使用方式 |
| --- | --- |
| 相机周围的降雨 | `LayeredRain` 移动近滴（0.6–8 m）、中景雨丝（3.2–47 m）与远处雨带（约 22–111 m）。小雷雨体积雨带按碎元世界位置查倾斜雨柱，干燥边缘仍可见前方雨；更远雨幡由天空绘制。[雨幕](../../world/weather/LayeredRain.cs) · [雨带 shader](../../world/weather/rain_curtain.gdshader) |
| 湿面与声音 | `SurfaceRain` 以 0.125 环境秒间隔维护地面及分朝向墙面饱和度、洼地蓄水和雨滴落点；空间风雨下按位置取样。雨声依据材质、设备、水洼和树木布置声源，停雨后渐退。[地表降雨](../../world/weather/rain_surfaces/SurfaceRain.cs) · [蓄水模型](../../world/weather/rain_surfaces/RainWater.cs) · [声场](../../world/soundscape/rain/RainSoundscape.cs) |
| 风线、植被和设备 | 区域风驱动海洋风场。存在局部风影响时，场景风接收器按各自位置采样，风线在镜头周围 5 × 5 网格插值并结合站点风障和海面采样。设备可订阅站点 `WeatherChanged(SeaState)` 匹配海况参数。[风效果](../../world/weather/wind/WindEffects.cs) · [接收器分发](../../world/weather/wind/SceneWind.cs) · [站点信号](../../world/WatchStation.cs) |
| 海面、岸浪与海鸥 | 海况权重影响海谱、岸部浪花和海鸥撤离，观察者处的局地风调整短浪、细纹和近岸运动，近镜头降雨输入浪峰表现。潮汐另有随岛时运行的输入。[海面](../../world/weather/Ocean.cs) · [潮汐](../../world/weather/Ocean.Tides.cs) · [天气分发](../../world/weather/Weather.cs) |
| 玩家与遮蔽 | 玩家按眼部位置读风雨，经暴露区与地形射线修正后驱动逆风、镜头雨滴与冷雾等。塔内遮蔽影响近身雨和外部声场，窗外保留降雨表现。潜水镜头切换自己的环境。[玩家暴露](../../game/storm/PatrolExposure.cs) · [遮蔽](../../world/ExposureField.cs) · [水下切换](../../world/weather/submersion/CoastalSubmersion.cs) |
| 闪电与雷声 | 暴雨、超级单体、小雷雨、云墙及撤离后期渐强暴雨可放电，照亮云、雨与波面并连到实时波高。基础间隔为暴雨/雷阵雨 **5–12 s**、超级单体 **3.5–7.5 s**、云墙 **6–13.5 s**（相对早期翻倍频率）；撤离进程与逼近云墙将频率倍率平滑抬升至固定上限 **2.5×**。站内所有放电源共享 **2.5 环境秒**雷击冷却（CD）与先等待优先调度，防止不同雷击重叠闪爆。环境时间调度放电及雷声波前（343 m/环境秒），闪光视觉包络受真实帧步长上限约束以保留快进回击。[放电](../../world/weather/StormDischarges.cs) · [站内协调](../../world/weather/Weather.StormDischarges.cs) · [场景光](../../world/weather/MaritimeLight.cs) · [雷声传播](../../world/soundscape/thunder/StormThunder.cs) |

### 实现边界

风线和风霭分别使用 28 段和 20 段粒子拖尾，每段用一个四边形覆盖笔触。粒子数、寿命、拖尾历史时长及笔触着色沿用原场景参数。复测用固定种子对照微风和大风，并检查暂停、续播和相机跳转。[风场资源](../../world/weather/wind/wind_effects.tscn) · [画面测量](../../tests/WindRibbonRender.cs) · [拖尾回归](../../tests/WindRibbonPlaybackTest.cs)

- 天气的物理量由已编排阶段、风场近似和空间轮廓驱动：高低层风切由区域风估算，云形由噪声与距离场构建，雨幡和表面水量使用各自近似。
- 镜头可在自然干燥的测点看见别处的外海闪光和雨带。局部风区可让码头静下来，背景云层按区域风继续移动。

## 昼夜光照与大气配置

- `MaritimeAir.AtmosphereMode` 默认用手绘的 `Painted`，`Physical` 启用物理天空查找表。`PhysicalOpaqueAerialPerspective` 控制物理大气的不透明远景空气透视，`RefractSolarDisc` 可启用近地平线日盘折射。航行能见度使用自己的距离消光，近场继续由原生体积雾积分。[大气配置](../../world/weather/MaritimeLight.Daylight.cs) · [航行消光](cloud-rendering.md#日月雾与雷电)
- `Weather/Clock.MoonMode` 默认 `LockedFullMoon`，使用固定满月与半日潮。`Synodic` 按环境时钟推进月向、月相和大小潮。[月相时钟](../../world/weather/IslandClock.cs) · [月潮与海流](coast.md#半日潮与风暴来物)
- 正式 `weather.tscn` 用 `StaggeredGgx` 分片刷新天空倒影并作 GGX 粗糙度预滤波。`DirectionalSkyBlend = 0.45` 将方向天空漫射混入接入的海陆材质。最终画面映射和显示模式见渲染链路。[正式配置](../../world/weather/weather.tscn) · [天空、云影和倒影](cloud-rendering.md#天空云影和倒影的关系) · [显示与画质](../rendering.md#画质设置)

## 配置与扩展入口

编辑器重编译 C# 后，当前场景里的天气、海浪和风线预览暂停。重新打开场景即可恢复预览。

| 配置目标 | 编辑位置 |
| --- | --- |
| 自动列表、开场、阶段时长与风暴路线 | [weather.tscn](../../world/weather/weather.tscn) · [过程资源](../../world/weather/processes/) · 站点 `InitialProcess` |
| 区域风场与阵雨、阶段气候权重 | [小时级区域气候](#小时级区域气候) |
| 天气快照、乳状云入场、开场雷击 | [预览目录](../../world/weather/processes/previews/) · `Weather.MammatusBuildSeconds` · [放电配置](../../world/weather/processes/LightningOpeningCue.cs) |
| 局部玩法风雨、云区和单体 | [AddInfluence](../../world/weather/Weather.Programs.cs) · [SpawnStormCell](../../world/weather/Weather.ConvectiveCells.cs) · [阶段区域降雨资源](../../world/weather/processes/WeatherRainAreaEffect.cs) |

## 回归

构建后使用 `--headless --fixed-fps 60` 运行以下脚本。画面读回见[云回归](cloud-rendering.md#回归)和[风雨回归](storm-effects.md#回归)。

| 改动 | 用例 |
| --- | --- |
| 自动列表、显式过程、阶段边界、重演与接管 | [WeatherDirectorTest](../../tests/WeatherDirectorTest.cs) |
| 局地风雨、影响叠加、单体生命周期与清理 | [WeatherInfluenceTest](../../tests/WeatherInfluenceTest.cs) · [WindReceiverTest](../../tests/WindReceiverTest.cs) |
| 正式站点登陆与擦过、快照与自动切换 | [WeatherProcessIntegration](../../tests/WeatherProcessIntegration.cs) |
| 日常风场与远涌、阵雨槽位、导演接管、撤离云墙与原点迁移 | [RegionalClimateTest](../../tests/RegionalClimateTest.cs) |
| 正式开场、成熟云墙、返航停电和发报结局 | [EvacuationRunTest](../../tests/EvacuationRunTest.cs) |
| 云钟、极光钟、冷却及阵雨续播，F5 续航中的水丘与天气强度 | [VoyageResumeContinuationTest](../../tests/VoyageResumeContinuationTest.cs) · [WatchHillWeatherResumeTest](../../tests/WatchHillWeatherResumeTest.cs) |
| 原点迁移、雨场水位、零雨图和闪电连续性 | [Wave2BWeatherRebaseTest](../../tests/Wave2BWeatherRebaseTest.cs)，用 Forward+ 补查着色器、水位及缓存。 |

正式巡视的固定机位画面对照可用 `& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --resolution 1920x1080 --script res://tests/WeatherLifecycleReplay.cs '--' 'res://.godot/weather-lifecycle/replay'`。默认回放采样游戏实际过程的成形、成熟和消散。输出目录后加 `--preview-transition` 可核对从超级单体切到乳状云的画面。加 `--timings` 可记录真实帧时，包括四团独立雷暴同时存在时以 20× 环境倍率预览切换的工况。[图形回放](../../tests/WeatherLifecycleReplay.cs)

[完整命令](../validation.md) · [天气任务索引](../tasks/index/weather.md)
