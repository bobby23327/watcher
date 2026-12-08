# 性能复测

本页说明保持玩法与画质前提下的优化筛选原则、内存与帧时间统计口径，以及按工况选用的审计夹具与配对脚本。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [PatrolFrameAudit](../../tests/PatrolFrameAudit.gd) · [StartupTiming](../../tests/StartupTiming.gd) · [StationMemoryProbe](../../tests/StationMemoryProbe.cs) · [measure_patrol_pair.ps1](../../tools/measure_patrol_pair.ps1) |
| 主要代码目录 | `tests/` · `tools/`（`measure_patrol_pair.ps1`、`compare_patrol_frames.ps1`、`*.py`） |
| 关联专题 | [群岛航行](voyage.md) · [海面、海岸与潮池](coast.md) · [构建与验证](../validation.md) |
| 最新基线 | [2026-12-07 通用全量性能基线](../tasks/watcher-general-performance-baseline-2026-12-07.md) · [该轮夹具与观测限制](#2026-12-07-夹具与观测限制) |
| 任务与决策索引 | [性能与验收任务](../tasks/index/performance.md) · [主干原生 1440p 全量复测](../tasks/watcher-1440p-performance-2026-12-01.md) · [北海巨构路线与镜头实测](../tasks/watcher-playthrough-audit-2026-11-29.md) · [全量报告后的优化复测](../tasks/watcher-performance-followup-2026-11-30.md) |

## 保持玩法和画质时怎样选优化点

1. **冻结玩家实际看到的版本**
   - 把当时的工作区、导入资源和材质一起留作 A；用相同的启动入口、镜头路线、天气时钟、内部分辨率、MSAA 和后处理测 B。
   - 每次启动单独预热，按 **A → B → B → A** 次序录制；先列出每轮结果，再合并同工况原始帧算分位数。若两次 A 的差异已大于 A/B 差异，保留波动范围。
2. **用整帧确定要追哪段代码**
   - 固定模拟步（`--fixed-fps 60`）适合可复现 A/B；20× 暴雨等真实追帧必须使用墙钟（不加 `--fixed-fps`）。整帧、根视口 GPU、局部 GPU pass、CPU 采样和数组载荷各自独立报告。
   - 从墙钟平均 FPS、P95、P99 跳到同一帧的海面、物理或根视口 GPU 计时。CPU 帧长而 GPU 接近时优先查高频水面查询、场景更新和渲染提交；工作线程 FFT/波包节省须结合发布频率与主线程等待复测；GPU 偏长时按主视口、反射与后处理逐项计时。[整帧采集与本次对照](../tasks/patrol-performance-2026-11-26.md)
3. **按对象的寿命处理内存**
   - **加载峰值**：看同时存活的最大缓冲（如礁石图集逐层读）。
   - **常驻开销**：看每加一个站点的存活堆增量（如潮池门槛共用、测绘波包表计入净额）。
   - **逐帧分配**：看每帧字节数与 GC 次数（优先查重复构造的材质参数名、绑定数组与渲染描述符）。托管堆、进程工作集与显存分别记录。[站点装卸测量](../../tests/StationMemoryProbe.cs) · [岸线数组与行边界](../tasks/perf-memory-nov26.md)
4. **把复用范围限定在输入有效的期间**
   - 地形和岸段权重在重新测绘时更新；FFT 计划跨波时复用，位移/速度仍取当前快照；云层绑定跟随视口、附件、MSAA 和历史相位。
   - 沿用原始计算与提交顺序，分别测跳时、反向风、空海岸、镜头切换、改尺寸及卸载重入。[FFT 数值与后备路径](../tasks/perf-simulation-nov26.md) · [云层绑定生命周期](../tasks/perf-render-nov26.md)
5. **用能发现该类错误的证据验收**
   - 网格与 FFT 看原始字节，水面另看高度、漂移和跨岸边界；渲染复用同时检查像素与可见效果（含反射与重进场）。
   - 异步海况同版两次运行也可能产生不同浪尖，另用固定输入数值回放和真实时钟逐帧 GPU 遮罩核验；记录局部收益、整帧收益及新旧都能复现的未通过项。[近岸查询](../../tests/ShoreWaterQueryParity.cs) · [真实时钟卷浪](../../tests/RealTimeStormCrestGate.gd)

复测平均和 P99 时，在正式采样区间同步记录其他 Godot 进程的 CPU 占用；同版前后两轮可估计机器波动。局部算法可在同一进程交替处理相同输入，先比提交顺序、实例参数和纹理原始字节再看耗时。[岸浪和海鸥的第二轮实测](../tasks/patrol-algorithms-2026-11-26.md)

## 按工况选夹具

| 排查范围 | 当前工具和证据 |
| --- | --- |
| 启动画面、资源装配和首次绘制 | [StartupTiming.gd](../../tests/StartupTiming.gd) 测工作区，Windows Release 用 [正式开场审计](#release-正式开场)。按落点验证实际走动或驾驶，可追加合成阶段和灯塔机位检查。[启动编译优化与复测](../tasks/startup-shader-compilation-2026-11-28.md) |
| 开场实际可操作和出生岛流送 | [StartupControlTiming.cs](../../tests/StartupControlTiming.cs) 使用关闭撤离篇的 [港湾测试夹具](../../tests/WatchStartupTest.cs)。港湾完成绘制后发送移动和登船输入。用 `-- --idle-harbour` 验证停留港内时的输入和帧间隔。用 `-- --stream-check` 测请求沿岸植被时的接入。[港湾开场复测](../tasks/harbour-first-startup-2026-11-28.md) |
| 站点、岛岸和巨构同时接入 | [共享装配额度](../../tests/RegionalStreamFrameBudgetTest.cs) 检查各入口的同帧互斥、排队顺序和请求失效。用站点细节回归和航行回放检查代理切换、物理注册及长帧。 |
| Release 空档首驾或港湾走动、登船与长帧 | 空档用 `--landing=offshore` 验证实际驾驶。港湾走动、登船和镜头使用独立应用目录中的港档。两边均从首张玩家画面起采集 15 秒。 [正式落点与命令](#release-正式开场) · [Release 输入探针](../../tests/ReleaseStartupControlTiming.cs) |
| 海上读档到油门响应 | [WatchOffshoreResumeTest.cs](../../tests/WatchOffshoreResumeTest.cs) 经正式入口恢复外海驾驶存档，记录落位、首次提交、首个可操作画面和实际 W 油门响应。用 `-- --render-stages --observe-stream` 查看首帧渲染阶段和随后十秒的分批流送，`--quay` 用相同画质采港湾对照。[海上读档实测](../tasks/open-water-startup-2026-11-28.md) |
| 常态走路、静海、暴雨整帧与尾部 | [PatrolFrameAudit.gd](../../tests/PatrolFrameAudit.gd) 保存帧和事件；用 [measure_patrol_pair.ps1](../../tools/measure_patrol_pair.ps1) 做 A1/B1/B2/A2 对照，或用 [compare_patrol_frames.ps1](../../tools/compare_patrol_frames.ps1) 重算样本。[帧时审计](../tasks/performance-audit-2026-11-25.md) · [1× 行走尾部](../tasks/walk-tail-summary-2026-11-25.md) |
| 群岛航行 1080p60 全程与固定机位 | Release 导出包 `-- voyage-replay`（含 `probe`、`look-ashore`、`audit`、`without-paint`），详见[群岛航行回归](voyage.md#回归) · [航行性能实录](../tasks/voyage-north-reach.md) |
| 岛屿 HLOD 的绘制增量、举镜与首次交接 | [三岛 HLOD 回放](#三岛-hlod-回放) 分档记录全局绘制调用、主视口可见与阴影、图元和整帧墙钟。 |
| 384 与 512 米涌浪域 | [外海涌浪域回放](#外海涌浪域回放)覆盖灯塔铁廊与工作艇舵位，记录配对画面和整帧时序。 |
| 20× 暴雨、卷浪提交与物理追帧 | [RealTimeStormCrestGate.gd](../../tests/RealTimeStormCrestGate.gd) 按墙钟验证卷浪与泡沫连续性。[卷浪验收](../tasks/crest-continuity-2026-11-25.md) · [388 件岸物](../tasks/shore-physics-2026-11-25.md) |
| FFT 耗时、托管分配和快照一致性 | [FFT 数值回归](coast.md#回归) · [快照复用验收](../tasks/fft-snapshot-buffer-2026-11-25.md) · [双级海谱分项测量](../tasks/perf-simulation-nov26.md) |
| 云合成提交和视口资源 | [CloudBindingReplay.gd](../../tests/CloudBindingReplay.gd) 验证缓存重建、复入树和图像等价。[分配对照](../tasks/perf-render-nov26.md) |
| 潮池和岩岸常驻内存 | [StationMemoryProbe.cs](../../tests/StationMemoryProbe.cs) 记录装卸并检查两站共享测绘、各自维护潮汐状态。[RockDistanceStorageTest.cs](../../tests/RockDistanceStorageTest.cs) 验证岩壁距离的数组载荷和采样。[数组载荷与采样对照](../tasks/perf-memory-nov26.md) |
| 飞沫、油画与其他局部 GPU 成本 | [粒子与多视口](../tasks/particle-render-parity-2026-11-25.md) · [4K 油画统计核](../tasks/oil-paint-tile-10.md) · [飞沫专项](../tasks/index/coast.md#飞沫) |

## 回归

Forward+ 的每帧 GPU 时间戳查询上限为 2048。渲染设备启动时读取此值，用于容纳主视口与多个辅助视口在同一帧记录的阶段标记，容量沿用降雨 GPU 回放的设置。[项目配置](../../project.godot) · [降雨回放](../../tools/measure_rain_upgrade.ps1)

正式开场后台读取巡视场景、工作艇和航标。启动场景启用撤离篇，无航程存档时直接落到海上驾驶位 `Offshore`。航图和存档决定落点所需的岸区和灯塔资源，近岸落点等待必要的碰撞就绪。Forward+ 预热两种采样的体积云追踪管线。加载层后用灯塔的有效烘焙体积让引擎提前准备 VoxelGI 管线。D3D12 还在工作线程依次创建岸浪冲击、浪涌对齐和浪峰筛选管线，并使用辅助视口准备岸泡和天空方向图的 Canvas 管线。加载层显示资源进度和准备阶段。F5 同时显示项目开局预热的状态和累计用时。 [正式启动](../../game/startup.gd) · [落点计划](../../game/voyage/VoyageOpeningPlan.cs) · [开场资源](../../game/opening_assets.tscn) · [管线准备](../../world/weather/cloud_rendering/CloudStartupWarmup.cs)

玩家落位后，主视口保持暂停，辅助泡沫、实时天空和干燥镜头的水线预绘依次获得绘制帧。浸水时继续按需绘制水线。首张玩家视角仍由加载层遮住，完成绘制后才放开输入。试验原型和其他入口仍可按需创建未预热的管线。[开场落位](../../game/Main.Opening.cs) · [正式入口回归](../../tests/StationDetailStreamingTest.cs)

Debug 测开场时分别记录应用目录和工作区 `.godot/shader_cache` 是否为空。复用缓存时保留上一轮应用目录，记录 ShaderRD 缺项与首绘的起止时间。着色器字节码命中后，D3D12 仍会创建本进程的绘制管线。[开场读取](../../game/startup.gd)

新 worktree 可以用同一项目和引擎版本的 D3D12 Debug `shader_cache` 副本预填本地缓存。运行 `& .\tools\seed_debug_shader_cache.ps1 -ShaderCacheDirectory <缓存目录>` 后，用全新应用目录和 `--verbose` 复跑正式入口，检查 `Shader cache miss`。预填过程校验缓存格式和内容哈希，保留已有条目。ShaderRD 仍按内容哈希匹配当前着色器。 [Debug 缓存预填](../../tools/seed_debug_shader_cache.ps1)

港湾泡沫的 `OffshoreFoam/ContactCapture/UpperContact` 和 `LowerContact` 用 2D 视口生成实体的上下高度。首次接触采集浮标和齿轮箱时不需要 3D 深度预绘。用视口 RID 对齐原生 `vp_begin`、`vp_end` 和内部绘制标记可定位辅助视口的首用等待。[高度图](../../world/weather/WaterContactAtlas.cs) · [视口计时](../../tests/ViewportGpuTimestamps.cs)

海上存档在舵位、未系缆且玩家和艇均处于海岸碰撞预警范围之外时，首帧前恢复航位、艇况和环境时钟。从海上开场可延后本港护舷的区块装配。离主岛较远时，主岛岩体和本地地平线在开船后分批显示，岸景细节到近岸时生成和接入。远岛代理在首帧后分区读取，近岸碰撞可优先触发流送。陆地存档、系泊存档及需要海岸碰撞的存档按落位条件等待。[海上开场](../../game/voyage/OffshoreVoyageOpening.cs) · [航程落位](../../game/voyage/VoyageRuntime.Persistence.cs)

必须在开场可用的轻量设施可放入 `WatchStation/Resident`。现有区块如果需要整块常驻，可将场景里的 `instance_placeholder` 换为普通的 `instance`，保持挂载路径与类型；装配时会直接登记，附近区块仍各自流送。常驻航标依照恢复的岛时与环境秒发布远光、雾光和海面光信号，灯室接入时沿用同一份光学状态与旋转相位。[站点场景](../../world/watch_station.tscn) · [海上读档回归](../../tests/WatchOffshoreResumeTest.cs)

门廊、窗框、方位标牌、钟机外观、控制台外观和室内饰面沿用塔区预读资源，在普通巡视中分批装配。声镜盐霜等细节也走同一队列。镜头 96 米内的模型优先，游玩 5 秒后也可读取远处模型。直接启动巡视场景、需要完整灯塔的落位和站点夹具会同步装配所需模型，以便保持落位和固定机位的完整场景。[细节模型](../../world/StationDetailModel.cs) · [细节队列](../../world/StationDetailStreaming.cs)

### 区块逐帧装配

D3D12 航行开场在遮罩下预绘航线首用的材质。样本取自自然礁石的代理和近景、三岛远中景、旧岛碎石与植被，保留各自的顶点格式、实例类型和投影设置。材质绑定在样本节点上，读取目录时底层网格的材质槽为空。临时视口使用玩家镜头的抗锯齿和合成附件，每次绘制最多八个样本，绘制后释放。航程持有样本资源和实际绘制时绑定的 ModelPaint 着色器，生产模型按同一组合键复用它们。更改相关材质或顶点通道后，用烘焙器重建目录，从离港开始复测首次靠近、热返回及从港湾直接靠近平台。[管线样本烘焙器](../../world/voyage/pipeline_preparation/authoring/BakeVoyagePipelineCatalog.cs) · [正式开场准备](../../world/voyage/pipeline_preparation/VoyageSurfacePreparation.cs)

旧双岛的悬索桥在地形安装队列中分步接入桥板、护索和岸台。更改桥宽、锚点或受损板分布时，重新运行桥体烘焙并核对直接生成和流送生成的显示与碰撞。首次与热返回分别测量每步挂载、整段交接和完成后一物理步的可行走状态。[桥体烘焙器](../../world/island/rope_bridge/BakeLegacyBridgeDeck.cs) · [实际流送测试](../../tests/LegacyBridgeAssemblyTest.cs)

同一 `SceneTree` 的站点建筑、站点细节、航行岛岸和海上巨构共享逐帧装配额度。后台读取可在等待额度时继续。已有等待项在后续进程帧依次获得额度，停止请求的项会退出等待。开场和回泊的同步装配仍用于确保落点齐备；海上开场后按距离逐段显现的本岛海岸也使用运行时额度。[共享额度](../../world/RegionalStreamFrameBudget.cs) · [海上开场](../../game/voyage/OffshoreVoyageOpening.cs)

岛岸离树后，`ModelPaint` 当帧注销网格，每帧最多还原一个已无使用者的材质。材质重新被引用时取消还原。显式关闭模型厚涂时立即还原全部材质。退场采样用 `paint_retire_pending` 核对积压和清空时机。[材质生命周期](../../world/materials/model_paint/ModelPaintMaterials.cs) · [航行逐帧采样](../../tests/VoyageReplayAudit.cs)

返航时，WATCH 泊位在预测位置进入近岸接入范围后开始准备。已有远中景的情况下，泊位完成图形预绘和物理就绪后，近景才接管。旧双岛完成代理交接后停止近景节点处理，借用共享额度，每个获准帧释放一块烘焙网格或一个已装配分支，最后释放近景根。释放途中折返会先完成当前退场，再从准备好的场景资源重装。 [岸区流送](../../world/voyage/VoyageStreaming.cs) · [岛屿接管](../../world/voyage/VoyageStreaming.Hlod.cs) · [场景槽退场](../../world/voyage/VoyageSceneSlot.cs)

D3D12 的后台绘制与计算管线创建使用两个专用工作线程，普通场景剔除和遮挡任务仍使用游戏工作线程。Forward+ 释放着色器时先解除材质引用，编译中的管线由后续渲染更新回收。遮挡场景提交期间，视口沿用视锥和可见距离剔除，提交完成后再使用该帧的遮挡缓冲。Windows Voyage 发行版和自定义 F5 编辑器应用同一个渲染补丁。 [引擎构建](../../tools/native_startup/README.md#正式发行模板)

Forward+ 用隔离视口预绘普通巡视区块、站点细节和航行近景的实际网格与材质。预绘分批使用当前主视口的抗锯齿和所需附件，每批等到绘制提交后再推进。实际视角的光照和特化管线仍需通过首用回放计时。取消尚未发布的灯塔设置预览时，资源可回到预读状态，供玩家接近后继续装配。[区域图形预热](../../world/RegionalGraphicsWarmup.cs) · [设置预览](../../game/settings/LighthousePreview.cs)

按运行时镜头记录区块实例化、接入和首次绘制。分别比较最长整帧、超过 33.33 ms 的帧数和到达就绪的时间。台阶、桥面及船体等碰撞需要保留物理帧确认，远景代理随实体就绪切换。Godot 的单次场景实例化和驱动调用会执行到返回，批次上限依据原生帧时间调小。[原生长帧基线](../tasks/approach-hitches-2026-12-02.md) · [航行回归](voyage.md#回归)

### Release 正式开场

比较 Windows D3D12 热启动时，分别记录应用 ShaderRD 缓存、进程权限和驱动缓存。启动器可隔离游戏配置目录。要确定驱动缓存的实际位置，在同一个可执行文件上采集 ETW 文件 I/O 与 CPU 栈，核对普通进程与沙箱进程访问的系统缓存。对照 Vulkan 时另记其应用 PSO 缓存以及 D3D12 专属预绘阶段。

用 `export_voyage_release.ps1` 生成 Windows Voyage 发布包。图形模式用补丁版 MSVC 编辑器增量烘焙，复用多线程 Shader Baker 与共享缓存。`Auto` 只有在显式提供基线目录和引用、着色器变体输入无变动、并通过四文件清单与指纹检验后，才走无头导出与 PCK v4 ShaderRD 迁移。最终绘制管线由玩家机器上的驱动创建。 [增量导出与缓存复用](d3d12-shader-baking.md#增量导出与缓存复用) · [Godot Shader Baker](https://docs.godotengine.org/en/4.7/tutorials/performance/pipeline_compilations.html#shader-baker)

正式 Windows Release 使用带原生开局状态栏的 Godot .NET 模板。状态栏每 100 ms 检查实际编译和管线创建调用，单独显示这两种活动，空闲时显示当前无编译。它使用独立的 Win32 消息循环，前台游戏首绘阻塞时仍可更新。创建管线期间，驱动可能直接命中缓存。构建一次模板后再图形导出。[模板构建](../../tools/native_startup/README.md#正式发行模板)

```powershell
# 强制增量图形导出，使用新的输出目录
& .\tools\export_voyage_release.ps1 -Mode Graphical -OutputDirectory .godot/voyage-export
```

正式启动启用撤离篇，空档从 `Offshore` 开始。`playthrough_audit.json` 中的 `release-boot-input` 省略 `--landing`，输入探针据此断言 `Harbour`，空档冷跑会报 `Expected Harbour, got Offshore`。`release-boot-harbour-1080p` 和 `release-camera-presentation` 显式断言港湾，`--landing=harbour` 只声明预期落点。港湾走动、登船和镜头验收须显式使用港湾夹具或有效港档。用 Release 审计时，将符合当前航图布局的港档放入独立配置目录的 `APPDATA/Godot/app_userdata/watcher/`，用 `-ReleaseProfileDirectory` 指定配置目录，一次选择一个用例。内置 `-StartupFixtureDirectory` 只装载塔区和外海续档。 [开场用例](../../tests/playthrough_audit.json) · [审计启动器](../../tests/run_playthrough_audit.ps1) · [落点断言](../../tests/ReleaseStartupControlTiming.cs)

纯空档开场可从内置 `release-boot-offshore` 派生临时清单，保留 `--landing=offshore` 并移除 `startupSave`。内置用例自身会装入外海档。以下命令使用 PowerShell 7.2+，用新的输出目录隔离应用缓存。`runs.jsonl` 保存启动参数和退出码，`stdout.log` 和 `first-15s.csv` 保存首绘、真实驾驶输入和从首张玩家画面开始的 15 秒窗口，含跨过终点的长帧。 [游玩审计](../../tests/run_playthrough_audit.ps1) · [输入与帧时探针](../../tests/ReleaseStartupControlTiming.cs)

```powershell
$matrix = Get-Content -LiteralPath .\tests\playthrough_audit.json -Raw -Encoding UTF8 | ConvertFrom-Json
$emptyOffshore = $matrix | Where-Object id -eq 'release-boot-offshore'
$emptyOffshore.id = 'release-boot-empty-offshore'
$emptyOffshore.PSObject.Properties.Remove('startupSave')
$startupManifest = '.godot/startup-empty-offshore.json'
ConvertTo-Json -InputObject @($emptyOffshore) -Depth 5 | Set-Content -LiteralPath $startupManifest -Encoding UTF8
& .\tests\run_playthrough_audit.ps1 -Manifest $startupManifest -Id $emptyOffshore.id `
    -ReleaseExecutable .godot/voyage-export/watcher.exe -OutputDirectory .godot/startup-offshore-cold -ObserveHost
```

需要查看港湾首绘分段时，从发行包目录在已有有效港档的隔离 `APPDATA` 和 `LOCALAPPDATA` 下运行以下命令。`player_draw_ms` 记录首张玩家画面的绘制耗时，`playable_ms` 记录实际走动，`playable_longest_draw_gap_ms` 包含输入响应及随后的塔外和门廊机位。可加 `--observe-harbour`，在首次查看灯塔和门廊地面前连续采集 15 秒，记录最长间隔和新增即时绘制管线数。 [Release 计时探针](../../tests/StartupTimingProbe.gd)

```powershell
& .\watcher.exe --rendering-driver d3d12 --resolution 1280x720 --audio-driver Dummy --disable-vsync --log-file watch-opening.log -- --watch-opening-audit --render-stages --check-control --first-lighthouse-looks | Out-Null
```

开场配对需要 PowerShell 7.2+。现行 `measure_opening_pair.ps1` 会为每轮新建应用目录，默认的港湾用例也会遇到空档落点问题。可以用 `-CaseId release-boot-summit,release-boot-offshore` 复测两个内置续档，港湾用显式港档另采。热启动复用该轮应用目录，保留系统驱动缓存并记录机器负载。加 `-EnforceRenderHandoff` 时，候选包所有选中用例的冷、热样本均检查必需渲染工作完成后到实际输入的 5 秒门槛。`required_ready_ms` 取首帧依赖的最后一次原生编译或管线创建返回，`post_compile_playable_ms` 是到实际走动或操船的差值，`-1` 表示未测到开场所需的编译或管线创建调用。审计跳过首次设置的人工等待，另核对从启动到输入和首 15 秒的帧间隔。 [开场配对](../../tools/measure_opening_pair.ps1)

Shader Baker 扫描导出资源。若正式路线产生新 ShaderRD 容器，从同一个源包逐项生成 `shader-cache-capture.json`，再用 `-CaptureManifest` 一次传入。合包的 `-ReleaseDirectory` 指向产生这些捕获的源包，校验包身份及缓存哈希。`-BaselineReleaseDirectory` 指向已验旧岛交接覆盖的发行包，用于查验覆盖和对照 256 MiB 的发行目录增长门槛。首次引导可让两个参数同指源包，只传一份 `release-legacy-handoff` 捕获。 [捕获工具](../../tools/capture_opening_shader_cache.ps1) · [合包工具](../../tools/bundle_opening_shader_cache.ps1) · [首次旧岛引导](#旧岛接近的发行缓存)

下面在旧岛引导通过后，用原始图形包继续捕获两条续档路线，再合入同一个源包的旧岛捕获。用图形包和正式合包分别做开场配对。补包改写 PCK 后，随源包复制的 `watcher-release-manifest.json` 内 PCK 哈希仍指向原始出包。验收补包时，以新 `opening-shader-cache-manifest.json` 的 `outputBuild` 核签，再用新的空应用缓存复跑各捕获路线。 [D3D12 回归验收](d3d12-shader-baking.md#回归)

```powershell
$release = '.godot/voyage-export'
$baseline = '.godot/voyage-legacy-ready'
$captureManifests = @('.godot/legacy-release-audit/shader-cache-capture.json')
foreach ($case in 'release-boot-offshore', 'release-boot-summit') {
    $captureDir = ".godot/$case-capture"
    & .\tools\capture_opening_shader_cache.ps1 -ReleaseDirectory $release -Id $case -OutputDirectory $captureDir
    $captureManifests += "$captureDir/shader-cache-capture.json"
}
& .\tools\bundle_opening_shader_cache.ps1 -ReleaseDirectory $release `
    -BaselineReleaseDirectory $baseline -CaptureManifest $captureManifests -OutputDirectory .godot/voyage-export-ready
```

### 旧岛接近的发行缓存

在开启 Shader Baker 的图形发布包上运行 `release-legacy-handoff`，让真实舵位经过旧岛地形和设施的首次交接。首次引导只使用这一份捕获清单，`-ReleaseDirectory` 与 `-BaselineReleaseDirectory` 同指图形包。用空应用缓存复跑通过后，输出包可作为后续多路线合包的体积与旧岛覆盖基线。每次构建选择新的采样、输出和复查目录。 [旧岛复测与成本](../tasks/approach-hitches-2026-12-02.md#main-发布包的旧岛修复)

```powershell
$release = '.godot/voyage-export'
$audit = '.godot/legacy-release-audit'
$ready = '.godot/voyage-legacy-ready'
& .\tools\capture_opening_shader_cache.ps1 -ReleaseDirectory $release `
    -Id release-legacy-handoff -OutputDirectory $audit -ObserveHost
& .\tools\bundle_opening_shader_cache.ps1 -ReleaseDirectory $release -BaselineReleaseDirectory $release `
    -CaptureManifest "$audit/shader-cache-capture.json" -OutputDirectory $ready
& .\tools\capture_opening_shader_cache.ps1 -ReleaseDirectory $ready `
    -Id release-legacy-handoff -OutputDirectory .godot/legacy-release-verify -ObserveHost -RequireBaked
```

### 三岛 HLOD 回放

使用 PowerShell 7.2+，在 Windows Voyage Release、Forward+ D3D12 和默认画质下，以原生 1080p 和 1440p 复查三岛的 1×、6× 固定机位。回望 WATCH 的机位在旧双岛岸外。脚本保存原始逐帧数据、截图、相机与画质元数据。稳态计时之后，用同一机位成对隐藏单岛代理的画面网格和标记，测该岛对 F2 全局绘制调用的增量。稳定的反射遮挡继续参与渲染。远景预算 25 次，中景 80 次，中远交接 105 次。 [回放脚本](../../tests/run_island_hlod_audit.ps1)

```powershell
& .\tests\run_island_hlod_audit.ps1 -Executable .godot/voyage-export/watcher.exe -OutputDirectory .godot/hlod-1080 -ObserveHost
& .\tests\run_island_hlod_audit.ps1 -Executable .godot/voyage-export/watcher.exe -OutputDirectory .godot/hlod-1440 -Resolution 2560x1440 -ObserveHost
& .\tests\run_island_hlod_audit.ps1 -Executable .godot/voyage-export/watcher.exe -OutputDirectory .godot/hlod-handoff -Suite handoff
& .\tests\run_island_hlod_audit.ps1 -Executable .godot/voyage-export/watcher.exe -OutputDirectory .godot/hlod-weather -Suite weather
```

交接回放用固定步进观察覆盖率反转、岸区接近和碰撞就绪。固定镜头直接设置 6× 投影，实际举镜输入另用望远镜回归。对照基线应构建相同回放代码，用 `-BaselineExecutable` 和 `-CandidateExecutable` 按 A1、B1、B2、A2 运行。分开保留冷、热缓存结果。海上续档沿用独立的实际输入回归。[望远镜回归](../../tests/KeeperTelescopeTest.cs) · [海上续档回归](../../tests/WatchOffshoreResumeTest.cs)

### 复测必记口径

每次对外报告或入档性能对照，须并列记录以下环境与采样信息：
- **基线与变更**：两侧提交号或工作区状态、渲染驱动（D3D12 / Vulkan）与显卡型号
- **显示与画质**：窗口尺寸、内部 3D 缩放、MSAA、飞沫分辨率、油画开关与完整画质档位
- **场景与时钟**：运行场景、固定机位或行走路线、天气过程或预设及种子、太阳时、环境倍率、预热帧数与采样帧数
- **等价门禁**：先确认同一视觉层仍被提交、图像/事件一致后再比较耗时或分配；单系统隔离耗时与整机墙钟采样分开报告

`PatrolFrameAudit` 将绘制提交到绘制完成的墙钟记作 `render_wall_ms`，用于区别 CPU 场景回调包络与渲染阶段等待。结合 `render_texture_bytes`、`render_buffer_bytes` 检查长帧附近的显存变化。Godot 在绘制完成信号之后刷新内存监控值，分配可能反映在后一个样本。

巡岛审计和航行回放的 `audit` 都记录 `nodes`、`draw_calls` 和 `primitives`，对应 F2 浮层的全局计数。`root_visible_primitives`、`root_shadow_primitives` 和各自的绘制调用列用于复核主视口。保留两类计数可判断变化来自可见几何、阴影还是其他视口。

固定南岸暴雨使用 [SouthShorePatrolAudit](../../tests/SouthShorePatrolAudit.gd)。配对脚本加 `-SouthShore` 可采用同一落地眼位和原生 1080p 设置，`-RenderingDriver vulkan` 可选 Vulkan。巡岛夹具阻止窗口焦点改变测试玩家的控制状态，配对时检查实际眼位和时钟。配对脚本的 `-Case fast` 使用真实墙钟，以保留物理追帧压力。[南岸暴雨复核](../tasks/south-shore-storm-followup.md)

Windows 配对采集可用 `-ObserveGpu` 同步记录其他 Godot 进程的 GPU 和 CPU 活动。观察器在游戏启动前就绪，配对工具要求带起止时间的记录覆盖完整采样区间。ABBA 四轮使用相同的回放工况和帧数。`-EnforceBudget` 拒绝采样区间内有重叠活动的轮次。[配对校验](../../tools/compare_patrol_frames.ps1)

Windows Release 的巡视与港湾回望可用 `voyage-replay budget-10ms walk probe look-ashore home-only audit`。回放固定 1080p、太阳时 15:00，运行正式巡视出生点的步行和驾驶位机位。追加 `squall` 进入暴雨。`scale-75-only` 单独测 75% 3D 比例，保留其他画质设置。`quick-75` 在相同比例下关闭 MSAA，使用半分辨率岸涌、低太阳软阴影和 32×32 雾网格。回放汇总包含超过 10 ms 的帧数，逐帧 CSV 另有渲染提交包络、根视口 CPU 和管线累计计数。[航行回放与导出](voyage.md#release-性能复测与回放参数)

用 `--gpu-profile` 启动 D3D12，并在 `audit` 后追加 `post-sky-timing`，可记录根视口的太阳接触阴影、物体远景、MSAA 深度准备、云追踪、极光、云混合和 MSAA 色彩解析时间。使用独立一轮回放测墙钟帧时。用 `--fixed-fps 60` 启动并追加 `capture-reference` 可在采样后保存线性 FP16 与 sRGB 参考帧。

直接进入无遮罩巡视时，背景预绘处理工作艇驾驶台和探照灯。旧 WATCH 的近岸场景随流送预绘，渲染与碰撞就绪后显示。正式开场在遮罩内预绘完整目录。 [巡视预绘](../../world/voyage/pipeline_preparation/VoyageSurfacePreparation.cs) · [近岸场景流送](../../world/voyage/VoyageSceneSlot.cs)

### 2026-12-07 夹具与观测限制

| 工况 | 已知限制 |
| --- | --- |
| Debug D3D12 启动阶段 | `marine_fog.gdshader` 和 `rain_curtain.gdshader` 编译报错，`dbg-startup-stages-1` 在退出时挂起并超时。该轮烘焙 Release 包未见同样错误。 |
| 巡岛与南岸 | `NativeBeachTiming.gd` 和 `SouthShorePatrolAudit.gd` 以单参调用 `PatrolPlayer.SetControlled`，与现行 C# 双参绑定失配。六组仍退出 0 并写出遥测，固定南岸暴雨轮因相机未对准而失败。 [控制接口](../../game/PatrolPlayer.cs) |
| 近岸固定机位 | `IslandHlodAudit` 在 `watch_station` 检出约 11 cm 镜头漂移并挂起。`SwellShelterPerformance` 的镜头离开防波堤机位并退出 1。 [HLOD 夹具](../../tests/IslandHlodAudit.cs) · [挡浪夹具](../../tests/SwellShelterPerformance.cs) |
| 利维坦满载 | `VoyageRouteReplay.Leviathan` 的首现和第 1 轮满载有样本。第 2 轮满载只有 3 兽 2 环，低于断言要求的 3 兽 3 环，配对失败。 [满载断言](../../tests/VoyageRouteReplay.Leviathan.cs) |

Debug 启动内存门禁完整输出峰值并达到内存阈值要求，进程清理阶段仍挂起至 360 秒超时。部分 Debug 巡岛和启动轮经包装脚本拉起引擎，`host-process.csv` 可能跟踪父壳层，CPU/GPU 计数为 0 或空值时缺少实际引擎负载证据。26 组 Release 直接监测 `watcher.exe`。保留运行退出码和错误数，按实际触发窗口解读有效遥测。 [基线原始记录与异常汇总](../tasks/watcher-general-performance-baseline-2026-12-07.md)

### 海风场景尖峰

从工作区根目录编译 Debug 程序集，再用管理员 PowerShell 7 运行 Windows ETW 回放。回放固定南岸眼位、海风预设、种子和原生 1080p 画质，使用真实时钟。省略 `-Trace` 可采集同工况的帧窗口。[采帧脚本](../../tools/measure_patrol_spike.ps1)

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\measure_patrol_spike.ps1 -Trace -Trigger Scene -DetailedCallbacks -Frames 12000 -OutputDirectory .godot/patrol-spike
```

`Scene` 在三个旧回调以外的场景墙钟达到 25 ms 且全帧托管暂停增量为零时触发。`GC` 以全帧托管暂停 10 ms 触发，`Outside` 以场景包络外 40 ms 触发，`Wall` 以整帧 100 ms 触发。`-SpikeMilliseconds` 覆盖阈值，`Observe` 采满指定帧数。命中后固定该帧，保留最多 16 帧前情，采完随后的 8 帧即从游戏进程请求 WPR 停录。WPR 保存时请求 CLR 结束枚举，游戏收到停录结果后写出 `audit.json`。[巡视尖峰夹具](../../tests/PatrolSpikeAudit.gd)

`FrameDrawEnd` 的两个相邻标记夹住完整帧，`SceneProcessBegin` 和 `SceneProcessEnd` 夹住场景回调。用匹配进程和主线程的 `CPU Usage (Precise)` 拆分运行、就绪和等待，用 `CPU Usage (Sampled)` 核对执行栈。CLR 暂停、分配采样和 DXGI Present 位于同一 ETL。确认内核调度记录覆盖目标窗口后再做归因，环形会话的保留时长取决于事件速率。[WPR 配置](../../tools/patrol_spike.wprp) · [WPA 线程分析](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/cpu-analysis)

`-DetailedCallbacks` 在暖机后为活跃的主线程场景回调记录相对于场景起点的微秒偏移和持续时间。逐帧记录还包括物理步骤、窗口焦点、托管分配增量、错误数和上帧探针用时。`-PerformanceCores` 只对诊断进程禁用执行速度节流，按 Windows 核心效率等级选择性能核，并请求窗口前台。`-PhysicsSteps` 用于调整物理追步上限的诊断对照。[Release 原生边界诊断](../../tools/native_startup/README.md#release-海风诊断)

### Windows 启动内存门禁

Windows 游戏进程使用 4 个 Godot 工作线程，低优先级并发上限为 3，限制站点装配期间同时运行的着色器与渲染管线编译。正式入口的 1080p 门禁使用默认画质和独立存档，覆盖首绘、步行与登船，再请求延后装配的沿岸植被并采集 120 帧。进程物理工作集峰值上限为 3,000,000,000 字节。日志同时记录峰值私有提交与 Godot 渲染内存观测值。[引擎工作线程配置](../../project.godot) · [正式入口门禁](../../tests/StartupControlTiming.cs)

复测首次编译压力时，在临时配置中关闭 Godot 的 `rendering/shader_compiler/shader_cache/enabled` 和 `rendering/rendering_device/pipeline_cache/enable`，记录驱动缓存条件与首次可操作时刻。正式构建保留缓存。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --windowed --resolution 1920x1080 --disable-vsync --audio-driver Dummy --script res://tests/StartupControlTiming.cs '--' --stream-check --memory-budget
```

### 外海涌浪域回放

从 worktree 根目录运行 [外海涌浪回放脚本](../../tests/run_offshore_swell_replay.ps1)。默认用原生 1080p、Forward+ D3D12，分别采集灯塔铁廊和工作艇驾驶位下的海风与无风海况。每次指定新的输出目录。

```powershell
& .\tests\run_offshore_swell_replay.ps1 -Mode capture -OutputDirectory .godot/offshore-capture
& .\tests\run_offshore_swell_replay.ps1 -Mode timing -OutputDirectory .godot/offshore-timing -Executable .godot/voyage-export/watcher.exe
```

`-Executable` 选择从同一 worktree 导出的 Windows Voyage 程序。省略该参数时通过 `tools/godot.ps1` 启动工作区版本。两者由正式启动场景识别 `-- offshore-swell-replay`，该参数后接本轮的机位、海况、长度和输出参数。可用 `-Camera lighthouse` 或 `-Camera helm` 选定机位，用 `-Sea breeze` 或 `-Sea no-wind` 选定海况。

截图按 60 Hz 固定模拟步保存三张 PNG 和 `capture.json`，并核对两域的波时、岛时和镜头。帧时按 384 → 512 → 512 → 384 顺序以真实墙钟采集。逐轮 `timing.json` 保存墙钟与根视口 GPU 时间戳，`summary.csv` 列出各轮 P50、P95、P99。每个进程使用独立的设置与存档路径。

### 常用采帧与后处理脚本

- **巡岛整帧配对采帧与重算**：[measure_patrol_pair.ps1](../../tools/measure_patrol_pair.ps1) · [compare_patrol_frames.ps1](../../tools/compare_patrol_frames.ps1)
- **油画与飞沫专项数据归档**：[oil_paint_comparison.py](../../tools/oil_paint_comparison.py) · [oil_paint_tile_report.py](../../tools/oil_paint_tile_report.py) · [shore_spray_edges.py](../../tools/shore_spray_edges.py) · [shore_spray_replay_report.py](../../tools/shore_spray_replay_report.py)

待签收和待审批事项见[性能任务索引](../tasks/index/performance.md)。
