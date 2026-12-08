# 技术架构与制作

[返回游戏设计文档](README.md) · [工程概况](../project.md) · [代码目录索引](../index.md)

## 启动与会话

F5 与 Windows Release 均进入 `startup.tscn`，由 `game/startup.gd` 异步预载资源，在主线程实例化 `main.tscn`，启用分区流送与撤离战役。有存档时，航程按存档落点选择岸区、灯塔或外海落位。无存档时，`VoyageOpeningPlan.CreateEvacuationOpening` 选择 `Offshore`，让玩家在海图 `(-420, 680)` 从工作艇驾驶位接手，初速 `4.5 m/s`，测向 `WATCH`。`PlayerStart` 是主场景初始标记，也是 `PlayerPatrol` 等无战役内港夹具的入口。撤离开局由 `VoyageRuntime` 接管落位。[启动脚本](../../game/startup.gd) · [开局计划](../../game/voyage/VoyageOpeningPlan.cs) · [主场景](../../game/main.tscn)

`IslandVisit` 装配 `WatchStation` 和基础合成器。继承它的 `Main` 持有会话与输入控制权，并绑定玩家、设置、风暴交互和航程。落位、辅助视口和主视口准备完成后撤下加载罩，将输入交给玩家，睁眼效果并行播放。Windows Voyage 的原生启动状态栏覆盖发行包的 D3D12 着色器与管线准备阶段。[会话](../../game/Main.cs) · [开局交接](../../game/Main.Opening.cs) · [访问装配](../../game/IslandVisit.cs) · [发行开场](../guides/performance.md#release-正式开场)

```mermaid
flowchart TD
    Startup["startup.tscn · 撤离开局或续档"] --> Main["Main / IslandVisit · 会话、站点与合成器"]
    Main --> Player["PatrolPlayer · 移动、接触、交互与视点"]
    Main --> Voyage["VoyageRuntime · 船艇、航行与续玩"]
    Main --> Station["WatchStation · 设备与环境装配"]
    Station --> Weather["IslandClock / Weather · 时钟、天气和位置采样"]
    Weather --> Ocean["Ocean · 潮位、波场与水线"]
    Ocean --> Player
    Ocean --> Boat["SurveyBoat · Jolt 刚体与浮力"]
    Voyage --> Boat
    Voyage --> Stream["VoyageChart / Streaming · 海图、分区和测深"]
    Voyage --> Save["VoyageStorage · 航程和备份"]
    Stream --> Ocean
    Weather --> Feedback["天空、灯塔、岸效与声场"]
```

## 站点装配与生命周期

`WatchStation` 是站点实例根。`StationCoastBindings` 绑定海岸、风障测绘、遮蔽、声场及设施。站点通过 `fixture_id` 建立本地索引，向玩家和设备提供天气、风、遮蔽和水位。场景资源可以共享，时钟、设备索引、区域分批装配、事件句柄、订阅和缓存按实例持有。加入或移出接收者时更新本站点。退出场景树时解绑订阅并释放对应视口或渲染资源。[站点根](../../world/WatchStation.cs) · [场景绑定](../../world/StationCoastBindings.cs) · [站点详情流送](../../world/StationDetailStreaming.cs) · [装配决策](../decisions/2026-11-25-station-composition.md)

**验收场景**。在同一场景树装两个具有相同设备 ID 的站点，平移和旋转其中一个，再卸载另一个，核对设备、局地风雨、海岸和订阅各归其站。[双站点回归](../../tests/StationConfigurationTest.cs) · [站点冒烟](../../tests/StationSmoke.cs)

## 领域规则与引擎边界

工程使用 Godot 4.7.2 .NET、C# 和少量 GDScript，目标为 .NET 8。Forward+ 提供渲染资源，Windows 默认 D3D12，Jolt 负责三维刚体与碰撞。`watcher.csproj` 引用纯 .NET 的 `Watcher.Domain`。Godot 节点、物理命中、资源、材质和播放状态由运行层持有，运行层在调用规则时转换坐标或事件数据。[工程配置](../../watcher.csproj) · [Godot 项目](../../project.godot) · [领域项目](../../architecture/Watcher.Domain/Watcher.Domain.csproj)

| 领域模块 | 规则与接入位置 |
| --- | --- |
| `Acoustics` | 声部选择与波前传播，由声场和声音调度使用。[声学规则](../../architecture/Watcher.Domain/Acoustics/) |
| `Bridges` | 桥板和扶栏条件，供桥体配置与接触使用。[桥梁规则](../../architecture/Watcher.Domain/Bridges/) |
| `Coast` | 浅水环流、运行水域、潮池、岸边水量与坐标规则，由海岸和海面模块使用。[海岸规则](../../architecture/Watcher.Domain/Coast/) |
| `Environment` | 剧情时钟、表面饱和及海鸥飞行规则，由时钟、环境和鸟群模块使用。[环境规则](../../architecture/Watcher.Domain/Environment/) |
| `Equipment` | 海况对应的设备响应，由站点设备配置使用。[设备规则](../../architecture/Watcher.Domain/Equipment/) |
| `Investigation` | 叙事目录、目标表、事实前置与日志快照校验。航程校验通过 `InvestigationJournal.ValidateSnapshot(..., enforcePrerequisites: true)` 检查前置是否齐备。[调查规则](../../architecture/Watcher.Domain/Investigation/) |
| `Keeper` | 生命、伤害、自然回血和紧张度，由角色、会话和表现层读取。[守望员规则](../../architecture/Watcher.Domain/Keeper/) |
| `Locomotion` | 输入、步态、步泳状态和承托判断，由角色控制器及身体姿态读取。[移动规则](../../architecture/Watcher.Domain/Locomotion/) |
| `Magnetic` | 磁场累积、磁针、万向架和方位圈计算，供船载及手持仪表使用。[磁场规则](../../architecture/Watcher.Domain/Magnetic/) |
| `Routes` | 路线剖面、交会测点和栏杆净空，为烘焙与场景装配提供规则。[路线规则](../../architecture/Watcher.Domain/Routes/) |
| `Stations` | 设施 ID 与塔灯复明时序，由站点索引和供电演出使用。[站点规则](../../architecture/Watcher.Domain/Stations/) |
| `Voyage` | 驾驶输入与操舵、船海状态和海险数学，`HazardLifecycle` 负责海险强度随起势、持续和衰减的变化。[航程规则](../../architecture/Watcher.Domain/Voyage/) |
| `Weather` | 阶段时间线、大气演化和锋面采样，由天气调度驱动。[天气规则](../../architecture/Watcher.Domain/Weather/) |

纯规则用单元测试检查，运行层用正式入口与场景夹具确认节点装配、碰撞、生命周期和共享状态。[领域测试项目](../../architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj) · [构建与验证](../validation.md)

## 跨模块契约

| 数据或事件 | 所有者与用法 |
| --- | --- |
| `fixture_id`、`RequireFixture<T>` | `WatchStation` 管理。站点内唯一，运行时成组增删后重建索引。错误 ID 或类型会在查找时暴露。[设备契约](../guides/runtime.md#设备索引与位置约定) |
| 海图、本地物理与烘焙测绘坐标 | `VoyageFrame` 转换持久海图位置和本地物理位置。`Ocean` 把世界 X/Z 查询送入各岸区测绘。灯塔、岸效和相机保留跨迁移的空间对齐。[流送与坐标](voyage.md#海图流送与坐标) |
| 时钟、海况与实际天气 | `IslandClock` 管模拟与剧情时间，`WeatherDirector` 管过程，`Weather.SampleAt` 供局地受体查询。目标海况变更信号与逐步过渡的环境采样均可使用。[天气分发](../guides/weather-runtime.md#天气如何传到场景) |
| 水面与承托 | `Ocean` 提供水高、测深与相关采样，`PlayerContact` 发布实际脚底接触，船艇与桥梁处理自身承载。镜头可独立判定浸没。[海面专题](../guides/coast.md) · [接触和脚步](patrol.md#接触和脚步) |
| 场景组、材质和反馈事件 | `wave_barrier` 登记挡浪实体，`sea_reflection_occluder` 登记静态反射遮挡，`IWindReceiver` 接风。浸没和放电的发布者驱动音频、灯光与设施反馈。[接口总索引](../index.md#二跨模块契约节点组与运行配置速查) |

## 调试、观测与白盒

Debug 控制台服务同一巡视会话，可选择天气、天光和海况，调油画与比较视图，召回观测机位或将玩家切到自由飞行。地点目录随海图及场景装卸更新，帧间隔与近期日志用于复现问题。白盒 Gym 独立度量阶梯、扶手、楼段与接触。`prototypes/` 保留双岛灰盒、浪形和守望员模型研究及其对照素材。[调试控制台](../guides/runtime.md#运行时调试控制台) · [相机工具](../../game/debug/camera/) · [3C 白盒](../../game/gym/3C_Metrics_Gym.tscn) · [原型](../../prototypes/)

**验收场景**。切换正式输入、调试视角和暂停，核对鼠标、手柄、镜头和模拟状态的交接。用 Gym 复核楼梯与扶手改动。[控制台回归](../../tests/RuntimeDebugConsoleTest.cs) · [白盒路线回归](../../tests/PatrolGymRoute.cs)

## 资产制作与烘焙

地形、碰撞、测深、风障、潮池门槛与植被分布从共享布局或场景派生。修改岩岸、桥台或建筑剪影时，同时检查相关碰撞、环境采样、阴影和近远景代理。灯塔、港口、工作艇和工位有程序化建模入口，守望员身体与道具由建模脚本生成。设备资源需要满足实尺、原点、握点、碰撞、动画净空和材质的制作契约。导入的静态资产按近景可触达、远景代理或重复实例的需求选择网格和贴图成本。[烘焙入口](../index.md#三场景入口与离线烘焙脚本速查) · [岛体资产](../guides/assets.md) · [建模制作与验收](../guides/asset-pipeline.md) · [守望员制作](../guides/runtime.md#手持物品)

## 导出、性能与验收

`Windows Voyage` 使用定制发行模板和资源清单，保留海图按路径加载的正式开局、外岛及船舶依赖，显式纳入 WATCH 布局、叙事表与油画默认配置。C# 使用 `ExportRelease`，制作和测试代码默认排除，显式留用仍被运行时引用的地形和管线类型及发行审计夹具。资源保留与 C# 编译由各自配置管理。[导出预设](../../export_presets.cfg) · [编译与资源边界](../project.md#资源与版本控制) · [航行导出](../guides/voyage.md#导出预设)

运行以分帧流送、有限缓存、远景代理、近场特效分档和按需视口控制负载。画质和性能验收使用同场景、机位、分辨率、天气、时钟与设置。帧时间用墙钟测量，像素对照使用固定模拟步进。[性能复测](../guides/performance.md)

按改动选领域规则、无头场景、Forward+ 图像或性能回放。撤离集成由 `EvacuationRunTest` 覆盖正式外海开局到尾声，`PlayerPatrol` 覆盖无战役内港走查。登船、仪表、跨岛、原点迁移、存读与暴雨水线另有专项。文档校验使用 `tools/check_docs.ps1`。[巡视回归](../guides/runtime.md#回归) · [验证矩阵](../validation.md#按改动选用例)
