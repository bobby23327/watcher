# 巡视、运行时调试与站点装配

本页说明 F5 正式巡视与运行时调试控制台的场景装配、`WatchStation` 站点接口、玩家接触承托和领域层规则边界。玩家操作与开发快捷键见[项目首页](../../README.md)。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [Main](../../game/Main.cs) · [IslandVisit](../../game/IslandVisit.cs) · [WatchStation](../../world/WatchStation.cs) · [RuntimeDebugConsole](../../game/debug/RuntimeDebugConsole.cs) |
| 主要代码目录 | `game/` · `game/debug/` · `world/` · `world/interaction/` · `world/storm_fixtures/` · `architecture/Watcher.Domain/` |
| 关联专题 | [群岛航行](voyage.md) · [岛体与资产](assets.md) · [天气过程与采样](weather-runtime.md) · [渲染链路](../rendering.md) |
| 任务与决策索引 | [巡视与站点任务](../tasks/index/runtime.md) · [运行时调试决策](../decisions/2026-11-27-runtime-debug-console.md) · [站点装配决策](../decisions/2026-11-25-station-composition.md) |

## 入口与状态所有者

| 要改的行为 | 从这里开始 |
| --- | --- |
| 启动画面、异步加载、巡视首帧 | F5 与 Release 从 `startup.tscn` 进入，`game/startup.gd` 默认启用撤离战役。主线程装配 `main.tscn`，落位完成，辅助及主视口就绪后撤去加载罩并开放控制。F5 显示预热进度，Windows D3D12 发行入口另有原生状态栏显示着色器编译、管线创建与耗时。[启动脚本](../../game/startup.gd) · [发行开场](performance.md#release-正式开场) |
| 正式开局与续档落位 | 已有存档按存档落点恢复。无存档时由 `VoyageOpeningPlan.CreateEvacuationOpening` 进入 `Offshore`，玩家在海图 `(-420, 680)` 的工作艇驾驶位，初速 `4.5 m/s`，测向 `WATCH`。航程接管撤离开局落位。主场景 `PlayerStart` 用作初始标记和 `PlayerPatrol` 等无战役内港夹具的入口，局部 −Z 指向初始视线。[开局计划](../../game/voyage/VoyageOpeningPlan.cs) · [主场景](../../game/main.tscn) |
| 输入、暂停和镜头交接 | 步速、快走、灵敏度和基础视野角在 `player.tscn`。`Main` 交接玩家输入、调试相机和鼠标捕获。[玩家场景](../../game/player.tscn) · [会话](../../game/Main.cs) |
| 站点、合成器和控制台 | [IslandVisit](../../game/IslandVisit.cs) 持有 [WatchStation](../../world/watch_station.tscn) 和基础合成器。Debug 控制台与调试相机由当前 `Main` 按需装配。 |
| 调试机位 | [viewpoints.tscn](../../game/debug/camera/viewpoints.tscn) 中的 `Facility` 相对站点，`EyeMarker`、`TargetMarker` 相对设施。显式标记应指向不同的 `Marker3D`。 |
| 站点设备、风雨、暴露区和海岸 | [WatchStation](../../world/WatchStation.cs) 持有设备索引、天气入口和时钟，[站点场景](../../world/watch_station.tscn) 装配接收者。 |
| 纯 .NET 领域规则与边界 | `Watcher.Domain` 的 13 个目录为 `Acoustics`、`Bridges`、`Coast`、`Environment`、`Equipment`、`Investigation`、`Keeper`、`Locomotion`、`Magnetic`、`Routes`、`Stations`、`Voyage` 和 `Weather`。在游戏边界转换 Godot 状态，播放状态、事件订阅和运行缓存按实例持有。[领域项目](../../architecture/Watcher.Domain/) · [各目录职责](../gdd/architecture.md#领域规则与引擎边界) |
| 行走、游泳、脚步与受力 | [玩家接触接口](../../game/PlayerContact.cs) 从实际滑动碰撞取得接触；由形状优先接收，否则交给物理体。表面声学与搁浅承托见 [GroundSurface](../../world/interaction/GroundSurface.cs)，可变形跨度与桥面承托见 [FlexibleSpan](../../world/interaction/FlexibleSpan.cs)、[桥体](../../world/island/rope_bridge/CoastalRopeBridge.cs)。[接触与承托](../tasks/refactor-character-contacts.md) |
| 通行度量白盒（Gym） | [3C_Metrics_Gym.tscn](../../game/gym/3C_Metrics_Gym.tscn) 用于独立度量楼段、阶梯高度与扶手净空，不接入正式岛屿流程。 |
| 画质设置和独立预览 | [画质配置](../../game/settings/RenderQuality.cs) 设置正式场景，[LighthousePreview](../../game/settings/LighthousePreview.cs) 按变动绘制共享世界的子视口。暂停会话锁存完整世界帧后挂起主 3D。画质预览按窗口上限 960×540 分配，重绘后保留画面。 |

`Voyage.HazardLifecycle` 提供海险的起势、持续、衰减和提前退场强度。`InvestigationJournal.ValidateSnapshot(..., enforcePrerequisites)` 校验事实 ID、来源、时刻与重复项，航程存档传 `true` 以同时校验前置齐备。[海险生命周期](../../architecture/Watcher.Domain/Voyage/HazardLifecycle.cs) · [调查快照](../../architecture/Watcher.Domain/Investigation/InvestigationJournal.cs) · [航程校验](../../game/voyage/persistence/VoyageJournalState.cs)

### 正式暂停与安全回泊

巡视或驾驶时按 `Esc` 或手柄 Start，或让游戏窗口失焦，即刻暂停角色、艇刚体、岛时、环境秒、浪钟及设备计时，并将世界音效与配乐平滑渐弱至静音后再暂停声流，恢复巡视时平滑淡回。抓帧前撤销待交接和待放下的输入，背景保留暂停瞬间的世界构图，隐藏挂钩提示与望远镜分划。继续巡视后，用新的按下动作操作物品。独立灯塔预览使用冻结的世界重绘，暂停中打开 Debug 控制台可以实时观察世界。[会话](../../game/Main.cs) · [菜单输入](../../game/PatrolMenu.cs) · [音频淡出](../../world/soundscape/ImmersionAudio.SessionFade.cs)

抓帧失败时以海墨背景打开同一暂停菜单，恢复界面提示并将焦点交给「继续」。渲染线程回收本次失败分配，下一次暂停可以重新抓帧。[暂停会话](../../game/Main.Presentation.cs) · [故障回归](../../tests/PatrolPauseCaptureFailureTest.cs)

撤离 HUD 左上角跟踪当前主目标，目标表含 7 项主目标及三岛取数的 3 项子目标。右上角显示操作提示和新值班簿记录，中心按实际聚焦显示微点、手势或候选。开启「按键提示」时，右下角最多显示 5 行当前可用操作，暂停、胸钩检视、驾驶台面板和临时航行提示会使其让位。[界面装配](../../game/ui/UiPresentationHub.cs) · [叙事目标表](narrative-data.md#objectivescsv)

首次启动可选语言、文字大小、镜头减晕和关键字幕，也可跳过。暂停设置还提供垂直 FOV、镜头稳定、中心点、字幕大小与背景、必要声音字幕和闪光减弱。[首次设置](../../game/StartupSetup.cs)

WATCH 值班台打卡成功后扣一张卡，同时保存航程并更新检查点。正常游玩会话中，暂停菜单的「保存并退出」与关窗都调用 `SaveForExit` 免费保存。加载遮罩仍在、`Session.Opening` 落位未完成，或守望员已倒地或仍在 `Session.KeeperDefeat` 时，关窗直接退出并保留已有存档。进入游玩后若保存受落位过渡或写入错误阻塞，可重试、返回或选择不保存退出。主动回泊需单独确认，超时或落脚处受阻时可继续原航程或重试。[打卡机](../../world/quarters/SavePunchClock.cs) · [退出流程](../../game/Main.VoyageExit.cs) · [航行与回泊](../../game/voyage/VoyageRuntime.Persistence.cs)

Windows 在普通窗口中记录新尺寸，从最大化或全屏切回窗口时恢复该尺寸。设置中的窗口切换需在 15 秒内确认，超时、返回或原显示区域不可用时回退。未提交的设置可保存、放弃或继续编辑。损坏的 `user://settings.cfg` 使用校验通过的 `settings.cfg.bak` 恢复。D3D12 读取旧 `Adaptive` 垂直同步时迁移为 `Enabled`，确认显示设置时写回迁移后的值。[配置读写](../../game/settings/SettingsStorage.cs) · [显示迁移](../../game/settings/DisplaySettingsPage.cs)

损坏或不完整的 `user://oil-paint.cfg` 会记录显式错误并恢复默认油画参数。Debug 使用工程预设，Release 读取包内的 `release-default.cfg`。用户配置文件缺失时直接走同一默认路径。[油画配置加载](../../game/IslandVisit.cs) · [发行默认配置](../../world/materials/oil_paint/release-default.cfg)

设置确认、回泊、重新开始及保存退出受阻使用同一个液态海墨弹窗。弹窗持有鼠标和导航输入，展开到可交互阶段后把焦点交给默认选项。可取消时按 Esc、Start 或 B 返回，关闭会交还原界面的焦点。保存退出等待落位时仍可取消或直接退出，等待结束后才重新启用重试。[画面与着色器](../rendering.md#海墨界面与画质预览) · [输入与界面所有者](../../game/ui/liquid_modal/LiquidPrompt.cs)

「操作」页提供鼠标与手柄视角灵敏度、上下反转、摇杆死区和核心动作绑定。可同时触发的动作才检查冲突。设置捕获和游戏动作共用绑定来源，界面返回入口固定保留。松键后才能在巡视中重新触发已中断的操作。[操作设置](../../game/settings/ControlsSettingsPage.cs)

### 生命值与紧张度

`KeeperVitals` 持有 0 到 100 的生命值。正式巡视步行 2.35 m/s、疾跑 6.16 m/s。陆地落地和浅水触底按接触面的相对速度结算，约 7.78 m/s 起扣血，约 24.78 m/s 可一次扣满。[移动参数](../../game/player.tscn) · [玩家接触](../../game/PlayerContact.cs) · [生命值规则](../../architecture/Watcher.Domain/Keeper/KeeperVitals.cs)

每次受伤重置 30 秒真实游玩时间的自然回血等待。等待结束后按游戏时间每小时静默恢复 5 点（1× 岛时约每真实分钟恢复 10 点）。普通续档沿用 `KeeperSecondsSinceDamage`，缺字段的旧档才从零计时。检查点复活直接恢复满血并重置计时。WATCH 值班室床铺可休息回满，港边旧箱的急救敷料按物品配置恢复 25 点并消耗一件。[玩家状态接入](../../game/PatrolPlayer.Vitals.cs) · [航程恢复](../../game/voyage/VoyageRuntime.Persistence.cs) · [自然回血回归](../../tests/KeeperRegenerationTest.cs)

[KeeperTension](../../architecture/Watcher.Domain/Keeper/KeeperTension.cs) 汇总伤势下限、落水余波和剧情输入，输出归一化强度与主因。伤势在 60% 生命以下逐渐增加紧张度，25% 及以下保持拉满。重复落水刷新短暂余波。剧情可以调用 `SetStoryLevel` 设置持续压力。自语按主因选词并沿用原有冷却，持物动作读取强度。[自语](../../game/narrative/PlayerRemarks.cs) · [手部表现](../../game/keeper/KeeperHandMotion.cs)

`KeeperHealthOverlay` 在受伤时绘制边缘遮罩，短时读数与暂停页采用相同百分比。正式开局撤下加载罩后，`EyeTransition` 保持纯黑 `0.16 s`，再用 `1.05 s` 非线性睁眼，与开放控制并行。失焦时冻结，复焦后继续，暂停或抓帧时隐藏。[伤势界面](../../game/ui/injury/KeeperHealthOverlay.cs) · [睁闭眼过渡](../../game/ui/injury/EyeTransition.cs) · [睁眼回归](../../tests/EyeTransitionTest.cs)

归零后，镜头跟随布娃娃倒地 `0.65 s`，再闭眼 `0.58 s`。镜头沿碰撞扫描避开场景几何，转角限制在 12° 内，减晕模式保持倒地前朝向。世界音效与电台对白淡出，非剧情配乐继续循环。闭眼后恢复最近检查点并回满，落位就绪时睁眼并淡回世界声场。检查点来自撤离外海开局、剧情或配乐阶段的免费保存，以及值班室打卡。落位受阻时允许重试。只有在暂停菜单或尾声主动选择「重新开始」才清空存档并返回 `startup.tscn`。[倒地重生流程](../../game/Main.KeeperVitals.cs) · [检查点存取](../../game/voyage/VoyageRuntime.Persistence.cs) · [倒地回归](../../tests/KeeperDefeatTest.cs)

### 玩家交互

默认 `F`（手柄 `X`）执行首要交互。键盘点按 `F` 确认交互栈首项，按住约 `0.22 s` 后可滚轮切换候选，松键时按物理步复核并执行。手柄 `Y` 抓梯。保留默认 `F` 且 `E` 未被其他动作占用时，`E` 作为直接交互和持键操作的兼容键。发报是持续交互，满足工况时从按下开始计时，松键归零。[交互栈](../../game/PatrolInteraction.Selection.cs) · [默认与兼容绑定](../../game/settings/ControlBindingRuntime.cs)

中心准星按实际聚焦显示手势和候选信息。离开触达范围、目标卸载，或菜单、设置、调试接管时撤销选择，返回后须重新按键。工位、锈箱、拾取物和补给箱使用 `InteractionRay.Cast` 以玩家碰撞遮罩查最近命中，排除玩家自身，墙和其他碰撞体会阻挡视线。手柄断连撤销该设备的等待输入及持键，其他设备仍持键时保留操作，最后一个来源断开则释放工位抓握。[准星](../../game/ui/InteractionStackHud.cs) · [玩家交互](../../game/PatrolInteraction.cs) · [遮挡射线](../../world/interaction/InteractionRay.cs) · [工位触达](../../world/island/window_facilities/FacilityBench.cs)

望远镜从开始使用到完全落镜都暂停世界交互。期间清除等待执行的选择和持键，停止工位拖动，隐藏候选与工位提示。落镜后重新计算聚焦，须新按一次才能操作。打开菜单等失去控制的情况会撤销持物使用。[交互门禁](../../game/PatrolInteraction.Selection.cs) · [持物状态](../../game/PatrolPlayer.HeldItems.cs) · [输入回归](../../tests/KeeperInteractionRegressionTest.cs)

`F` 确认风门后推进，离开范围会停止。锚机经交互或实体面板的船锚按钮触发后自行收放。驾驶时按住 `Tab`（手柄 `Back`）打开面板，按钮由独立的 `voyage_panel_press` 操作（默认鼠标左键 / 手柄 `A`）。在驾驶位用 `B`（手柄 `LB`）或面板按钮切换测向，点顶部离舵键起身。工位接触只占用一只手，越过臂展或腕部角度时松开。[驾驶台输入](../../game/PatrolPlayer.HelmPanel.cs) · [船上交互](../../game/voyage/VoyageRuntime.Interaction.cs)

正式玩家使用已绑骨的 Tripo 守望员。制服、左右手套、头和雨帽各自装配。头和雨帽的可见网格随头骨旋转，使用第一人称镜头排除的第 18 层。头和雨帽共用一个随头骨旋转的低模投影代理，位于世界层，只绘制阴影。正式场景与灰模预览共用骨架和模型。[正式装配](../../game/keeper/keeper.tscn) · [投影烘焙](../../game/keeper/authoring/bake_keeper_shadows.gd) · [阴影回归](../../tests/KeeperHeadShadow.gd) · [分件与制作记录](../../prototypes/keeper_models/README.md)

走跑时在角色插值位置上计算眼位，沿身体朝向略微前移，并给近裁剪面四角留出碰撞余量。低头上限随步态平滑收至巡走 73°、疾跑 67°，深低头时转向由身体及时跟上。胸椎分担横向转头，头骨在动作混合后将低头、抬头、左右转动分别限制在 50°、36°、55° 内，叠加转头和低头时共享活动范围。[行走镜头](../../game/locomotion/PatrolView.cs) · [头骨约束](../../game/keeper/KeeperMotionRig.cs)

常规陆地巡视在默认视野下可低头至 77°，离地时眼位轻微前移并降低，低头上限平滑收至 60°。落地屈膝后恢复地面范围。加宽垂直视野时相应收紧低头角度。制服姿势解算后，低头镜头再按当前胸骨变换检查缓存的衣领包围盒。镜头稳定模式也应用净空约束。[衣领净空](../../game/keeper/KeeperCollarBounds.cs) · [跳落视角回归](../../tests/KeeperAnimationMixTest.cs)

落地弹簧使用相对支撑面的下落速度。重踏沿用步态接触节拍，急坠叠加有界的偏航和侧倾。静止视点随呼吸轻微起伏，疾跑、攀梯和游泳上岸后在约 4 秒内恢复。主动抬头超过 35° 时逐步扩展垂直视野，最多增加 3.2°。查看胸挂时最多收窄 1.8°，并平滑将焦点移向胸挂。镜头稳定模式关闭这些新增变化。[视点惯性](../../game/locomotion/PatrolViewMotion.cs) · [构图](../../game/PatrolPlayer.Framing.cs) · [景深](../../game/PatrolPlayer.LensPresentation.cs)

[基础动作](../../game/keeper/KeeperLocomotionAnimation.cs)按陆地、空中、梯子、水中和驾驶位采样。状态变化时从上一帧实际姿势向新动作过渡，陆上的走、跑和蹲行共用落脚相位。可将新的持物或反应姿态接到[上半身混合](../../game/keeper/KeeperUpperBodyAnimation.cs)，按手分配动作。脚底与掌心由同一轮解算落到地面、梯档或设备握点。新交互继续使用世界空间掌心接口。

#### 手持物品

平时将对讲机和防风灯收在身前两侧的下缘，视野中央留给巡视路线。步行时灯随前臂和提梁摆动，对讲机的前后摆幅较小。站稳或进入巡走、疾跑后，按住对应的键会把对讲机从持物位短举到嘴侧，抵达后压下发射键。松键立即停发，手臂经过聆听姿势回到持物位。疾跑中可以同时举灯和发话，松开 Shift 后持键仍会继续使用。[抬机时序](../../game/keeper/KeeperRadioPlayback.cs) · [混合回归](../../tests/KeeperAnimationMixTest.cs)

起步先移重心，随后按实际速度、转向和地面高度调整步长。巡走有脚跟到前掌的滚动，疾跑加快交替，蹲行缩短步距。减速时回收摆动脚，原地转身以短步重新落脚。攀梯时手脚在梯档上保留承重段，抬起或松手后才移动到下一档。跳下落地时由屈膝和躯干缓冲。[脚底接触](../../game/keeper/KeeperGroundSteps.cs) · [正式泊道回归](../../tests/KeeperPatrolAnimationTest.cs)

脚底绕脚踝滚动所需的高度极值来自正式制服的鞋底轮廓。加载骨架时缓存投影凸包，运行时按当前角度计算最低点。平踩使用已缓存的最低点。脚底用例逐角对照正式网格，传入 `--benchmark` 会按原扫描、凸包、凸包、原扫描的顺序测量局部耗时。[蒙皮与脚底求解](../../game/keeper/KeeperMotionRig.cs) · [脚底用例](../../tests/KeeperSoleOutlineTest.cs)

默认左手持海事对讲机，右手提防风灯。按键盘 `X` 换手，`1`、`2` 分别在左、右手与挂具之间取放。手柄对应十字键上、左、右。鼠标左、右键或手柄 LT、RT 使用对应手中的物品。提灯键切换灯态并带动手腕沿肘部弧线抬灯。防风灯采用双层暖光结构（带阴影 `Wick` 16.5 m、无阴影柔和外溢 `WideSpill` 28 m，举灯探路时分别延展至 19.5 m / 34 m，室内自动平滑收束至 14 m 防穿墙漏光），配合四层煤油光谱动态火苗、清澈吹制光学玻璃罩与贴灯空气暖晕，实时响应风速、雨湿、摆动惯性、昼夜与闪光减弱/镜头稳定设置；熄灭或入水后自动停用每帧光学更新。工位、登艇、操舵或入水时，需要让出的手先停用物品，物品回原挂具或暂存在该手的保管位。让手时熄灯，恢复持握后由玩家重新点亮。[取放与换手](../../game/keeper/KeeperHands.cs) · [举灯姿态](../../game/keeper/KeeperLanternLift.cs) · [防风灯](../../game/keeper/items/hurricane_lantern.tscn) · [光学控制](../../game/keeper/items/HurricaneLanternItem.cs)

掌舵时，左手随轮缘上同一个点转过左右满舵并回正，右手握油门。按住对应手的使用键并水平或纵向拖动鼠标、拨右摇杆，可以直接操作舵或油门。工位支持 `F` 确认检测。够到操纵件时还可按住兼容键 `E` 拖动，跨过机械卡点。推门和单人工位只占操作手。空手遇到阵风或倾斜甲板时会沿近侧墙栏支撑，迎风暴雨时可抬袖遮面。[设备接触](../../game/PatrolPlayer.HandContacts.cs) · [舵轮握点](../../game/voyage/boat/BoatFeedback.cs) · [环境探测](../../game/keeper/KeeperHandSurroundings.cs)

水中静止时踩水。游动时双臂收拢、前伸，双腿收踵翻掌后蹬水，在短暂滑行后再划开。潜泳时身体俯仰跟随升降，头和肩分担转向。水面和水下均可按住 Shift 快游。手柄在游动时按下左摇杆开启快游，摇杆回中恢复常速。水平常速为 2.15 米/秒，快游为 3.8 米/秒，两档共用同一套蛙泳动作和稳定巡游频率。[水中动作](../../game/keeper/KeeperSwimStroke.cs) · [移动速度](../../game/locomotion/SurveyWalker.cs)

左右手套按同一套掌宽、指长和指节位置镜像建模，空手时手腕顺着前臂，四指自然微屈。取放物品时，空手在接近挂具时张开，接触后由指根带动末节合拢。握柄半径决定包握的弯曲程度，按钮的位置决定拇指落点。捏取时握点移到拇指与食指的指垫之间。每只手套的手掌、指蹼和五指共享一张闭合网格。正式蒙皮把腕根封底沿前臂延长到袖管内，搭接区的权重从前臂、扭转骨平滑过渡到手骨。[手指姿态](../../game/keeper/KeeperFingers.cs) · [手套建模](../../game/keeper/authoring/keeper_glove.py) · [正式蒙皮](../../prototypes/keeper_models/authoring/skin_keeper.py)

泳姿沿划臂轨迹调整腕部翻转和五指弯曲。前伸时掌面向下、指尖微屈，抓水时掌面转向外后方，三个指节依次朝掌心弯曲，拇指向食指靠拢。收手时双掌重新相向。

新物品以 `HandheldItem` 为场景根节点，配置 `HeldItemRigProfile` 资源和 `StowGrip` 挂点，用 `LeftGrip`、`RightGrip` 标记可用手位。可选的 `LeftSupportGrip` 或 `RightSupportGrip` 让另一只空手跟随物品。`LeftUsePoint` 和 `RightUsePoint` 标记按钮按到底时拇指软垫的中心。配置资源保存握姿、握柄半径、相对眼高的持物位置、握点上下净空、重量响应、挂具和摆锤参数。PTT、开关等行为由物品处理 `OnUseChanged`，其他系统可订阅 `UseChanged`。[物品基类](../../game/keeper/items/HandheldItem.cs) · [配置资源](../../game/keeper/items/HeldItemRigProfile.cs)

物品系统通过 `PatrolPlayer.Hands` 的 `GetEquipped` 读分配，通过 `GetHeld` 读实际握持。调用 `Equip`、`Unequip`、`SwapHands` 和 `ToggleStowed` 调整装备。替换会先验证握点，替换或卸下的实例交还调用方。新动作可实现 `IKeeperHandAction`，经 `PatrolPlayer.HandActions.Begin(hand, action)` 注册世界空间掌心目标，用 `End` 主动释放。动作结束、暂停取消或被当前设备接管时会收到 `Released`。腰胸挂具与手掌在到达交接点后更换父节点。[动作扩展](../../game/keeper/KeeperHandActions.cs) · [双手集成验收](../../tests/KeeperEquipmentTest.cs)

人物模型按米制作。制服和手套共享 57 骨骼的绑定姿态，手套和袖口保留独立网格。头、帽和手持装备是各自挂点上的独立资产。修改蒙皮后应与真实提梁、对讲机发射键、胸钩和驾驶台接触一起回归。[蒙皮制作](../../prototypes/keeper_models/authoring/skin_keeper.py) · [道具模型源](../../game/keeper/authoring/build_tools.py)

前领里襟隐藏在肩披和衣身之间，随胸骨变形。它在倒车低头时覆盖两层之间的空腔，并和制服共用蒙皮表面及材质。

实机留样见[码头换手](../media/keeper-hand-transfer.webp)、[驾驶与工位](../media/keeper-device-grips.webp)、[水面游泳与潜泳](../media/keeper-swimming.webp)、[行走随动](../media/keeper-walk.webp)、[黄昏持握](../media/keeper-at-dusk.webp)和[全身服装](../media/keeper-uniform.webp)。给手槽回归脚本传入 `--capture --motion` 可在图形设备上重录。

#### 胸前挂钩

取挂只转动原眼位的视线。巡视镜头可抬头 72°、低头 82°，驾驶位左右各可看 85°，角色用胸椎分担回头动作。手从侧前方接近胸钩，摘取后先提起物件越过钩门。[五张动作参考与建模说明](../art-direction/keeper-poses/README.md)

步行时按住 **Tab** 或手柄 Back 低头查看四个弹簧挂钩，隐藏系统指针并显示与[驾驶台](voyage.md#驾驶台)共享的自定义海事光标（支持悬停旋锁、按压卡位与伸手进度弧）。坐在驾驶位时，同一个键在不强转视角的前提下打开[驾驶台](voyage.md#驾驶台)并共享同一光标。键盘和手柄同时按住时，松开两者后退出查看。两处共用「操作」中的「查看随身装备 / 驾驶台」绑定。每个钩旁的提示卡显示物品名、选中描边和交接进度，头部随高亮目标瞥视。空手取下物品，持物遇空钩时挂上，两边都有物品时直接互换。退出检视、暂停或进入登艇、驾驶、游泳、攀梯均取消尚未完成的交接并收起自定义光标。[共享自定义光标](../../game/ui/InspectionCursor.cs)

设置 →「操作」提供两种取放方式，存于 `controls/chest_hook_mode`：

- **按住选择**（默认）：长按鼠标左键或右键，横移指针将对应的手送到挂钩，提示出现「松键」时松开即可交接。两键同时按住时，最后按下的手跟随指针；松开非操控手只收手，松开操控手后另一只仍按着的手重新就位。
- **点选**：指针悬停高亮挂钩，单击让对应的手自行完成取放，伸手途中再次单击取消。

手柄用右摇杆按方向选钩，LT、RT 分别对应左右手，按住或单击的语义随所选方式变化。[操作设置](../../game/settings/ControlPreferences.cs) · [挂钩输入](../../game/PatrolPlayer.ChestHooks.Input.cs) · [提示卡](../../game/keeper/hooks/ChestHookPrompts.cs)

开局四钩从左到右为钥匙环、望远镜、撬扳和指南针。指南针挂在胸钩上时磁针仍实时指北，低头检视即可读数。对讲机的金属环、钥匙环、防风灯提梁、指南针挂环和锈箱物资都能接入胸钩，`1`、`2` 仍操作各手的原装备挂具。新物品可用 `HookGrip` 标记承重时接触钩底的位置和朝向，`ItemLabel` 提供提示用的名称。每个钩始终持有同一个场景实例，交换保留灯态及原有使用行为。[实体挂钩](../../game/keeper/chest_hook.tscn) · [取挂与持物归属](../../game/keeper/KeeperHands.Hooks.cs) · [整场景回归](../../tests/KeeperChestHooksTest.cs)

挂件随身体加速度做摆锤摆动，钩门在交接时张开并回弹，织带随之轻晃。伸手从当前掌心出发，按取下、挂上、互换各走不同路径，沿衣身外侧让开挂钩，先预成握姿，接触时调整手指和腕部再贴到承重位置。交换后先在原挂点重新握住来件，再提起越过钩门；取下后手会短暂掂量物品重量。空手退回时先松指、撤肘。腰挂的快取和收纳同样在实际握点就位后交接。[挂钩物理](../../game/keeper/hooks/ChestHookHardware.cs) · [取挂过渡](../../game/PatrolPlayer.ChestHooks.Reach.cs)

#### 望远镜与撬扳

握持望远镜时按住该手的使用键约 0.3 秒举镜，拉筒伸出，倍率平滑升到 6 倍，环视灵敏度按倍率降低。镜中叠层画出密位分划（每 5 mil 一刻）和只读潮高标尺，量程随站点潮汐配置，分划随镜筒实际指向和呼吸微动。举镜时滚轮或十字键上下转动前环，在清镜与黄色偏振镜之间切换。偏振保留低亮区域的层次，压缩镜中的高光。[望远镜](../../game/keeper/items/TelescopeItem.cs) · [分划](../../game/keeper/items/TelescopeReticle.cs) · [用例](../../tests/KeeperTelescopeTest.cs)

物镜和目镜使用独立光学玻璃材质，曲面嵌在开放的压圈内。贴眼时巡逻相机通过剔除层移开镜筒、手套和袖口，外部机位和影子保留角色姿势。伸筒、落位和对焦复用近身机械音，贴眼收尾轻抬后回正。举镜或切换近远焦时短暂柔焦，举镜期间每约 85 毫秒最多做一次 80 米测距。目镜从一份画面拷贝模拟光阑、出瞳、边缘畸变和色散。冷风或强雨在边缘积成薄雾，举镜时呼气会周期性带走薄雾，寒湿持续时镜缘会重新凝结。镜头稳定模式保留倍率和分划，关闭新增的过冲和动态光学变化。[望远镜光学状态](../../game/keeper/items/TelescopeOptics.cs) · [目镜光路](../../game/keeper/items/telescope_view.gdshader)

主岛港口补给栈桥一侧放着一只锈箱。手持撬扳并站到双手够得到盖沿的位置，用默认交互键楔入盖沿，双手握杆分三次发力。移动、移开视线或失去控制会归还撬扳，封条已弹开时保留开箱结果。开箱后对准可见的物资再交互，物资优先进入空手，双手满时进首个空钩。收起的装备留在原挂具。[锈箱](../../world/interaction/rusted_box/RustedBox.cs) · [取物接入](../../game/PatrolInteraction.Boxes.cs) · [用例](../../tests/KeeperRustedBoxTest.cs)

持有备用阀芯、保险丝盒、活动扳手或压缩饼干罐时，对应手的收纳键长按 0.5 秒再松开即可放下。它们会实际下落并浮在海面。站在地面或甲板上可直接取得近处物资，游在水面时可捞入空胸钩。箱体、装备与掉落物随航程保存。[物资与续档](voyage.md#航程存档)

WATCH 补给栈桥和 Kittiwake 登陆区各有一只可击破木箱。握持撬扳时按对应手的使用键，瞄准无遮挡的箱面。每次按下至多命中一次，第三次命中将箱子打散为四块短时木板。补给掉落依据航程种子、来源 ID 和掉落表生成。初始掉落表有 50% 概率放出一张可拾取的存档卡。[击打](../../game/keeper/items/MarlinspikeStrike.cs) · [补给箱](../../world/interaction/supplies/BreakableSupplyCrate.cs) · [整场景回归](../../tests/WatchSupplyCratesTest.cs)

#### 手持指南针与统一磁场

开局右外侧胸钩（第四钩）默认挂有一枚开放式复古厚黄铜拱玻怀表指南针，属于不可丢弃的核心装备。无论挂在胸钩、自然托持还是举近读数，内部干式高灵敏双色磁针均实时驱动；无任何常驻数字角度 HUD，全凭实体盘面与刻度读向。常规持握时指南针在视野前下方可直接扫读；按住对应手的使用键将其平缓抬至下中视点细读，并叠加轻微 `-2.5°` 视野收窄与景深聚焦（镜头稳定模式下关闭）。举近读数时可用鼠标滚轮或手柄十字键上下连续平滑旋转黄铜方位外圈（带欠阻尼弹簧惯性，不持久化至存档）。复古羊皮纸盘面的关键方位点、北针尖与外圈基准点涂有微弱古镭夜光，夜暗或近处提灯下清晰可读。[手持指南针](../../game/keeper/items/CompassItem.cs) · [场景装配](../../game/keeper/items/compass.tscn) · [盘面烘焙](../../game/keeper/authoring/bake_compass_assets.py) · [整场景回归](../../tests/KeeperCompassTest.cs)

[WatchStation.MagneticField](../../world/magnetic/MagneticFieldService.cs) 统一管理三维磁场向量、水平/垂直磁倾角、紊乱度与电磁干扰，同时驱动手持指南针、船载罗盘、无线电测向仪与对讲机沙声。地磁正常时磁针平滑收敛；一旦存在任意磁场异常（海下黑礁吸引、极光磁暴、异常静海、场景节点 [MagneticAnomalyNode](../../world/magnetic/MagneticAnomalyNode.cs)、随身携带物 [IMagneticEmitter](../../world/magnetic/IMagneticEmitter.cs) 或剧情覆盖 [MagneticStoryOverride](../../world/magnetic/MagneticStoryOverride.cs)），磁针必定叠加高频不规则微幅抖动，并在强烈垂直磁倾角抵触玻璃盖时发出轻微玻璃轻叩声。反引号调试控制台「环境 → 磁场」提供实时场强读数、定点吸引/紊乱/静海/极光测试源与故事覆盖验证。[磁场领域模型](../../architecture/Watcher.Domain/Magnetic/MagneticFieldAccumulator.cs) · [调试面板](../../game/debug/DebugMagneticPanel.cs)

#### 程序化动作层

基础动作采样后，[身体层](../../game/keeper/KeeperBodyLayers.cs)依次叠加站立、步态、天气地形和挂钩瞥视。站立层按体力调节呼吸，偶尔换重心和小动作，起步即淡出。步态起停使用相对支撑面的移动，天气层响应风雨、坡度、台阶与甲板倾角。两层按实际呈现的镜头俯仰判断深低头，并收回躯干偏移。[站立](../../tests/KeeperIdleLayerTest.cs) · [步态](../../tests/KeeperGaitLayerTest.cs) · [天气](../../tests/KeeperWeatherLayerTest.cs)

## 运行时调试控制台

Debug 巡视按反引号打开侧栏，Ctrl+K 聚焦搜索。结果显示分类与页面，回车展开目标分组并定位控件。面板或调试镜头接管玩家和艇的操作输入，角色承托、船艇漂移和环境时钟继续推进。使用玩家镜头时，收起面板会回到原操作界面。航程恢复期间可查看诊断，落位完成后启用镜头和调参。[快捷键和控件](../../README.md#运行时调试控制台) · [会话交接](../../game/Main.Debug.cs)

- **镜头**。F6 从当前视角进入自由飞行，移动玩家本体并隐藏角色模型和随身装备。每次进入时基础速度为 9 m/s，滚轮向上按 1.25 倍提速、向下按同倍率减速，可调范围为 1–2000 m/s。按住 Shift 临时以基础速度的 3.5 倍飞行，最高 2000 m/s。飞行时停用碰撞和重力，海图流送与原点迁移跟随玩家。从驾驶位进入飞行会离开船舵。打开面板或切出窗口时暂停飞行，收起面板后继续。再按 F6、在面板收起时按 Esc，或点「返回玩家镜头」，会在当前位置恢复巡视。预设机位和自定义视角使用随站点重定位的观测镜头，收起面板后仍可保留。[玩家飞行](../../game/PatrolPlayer.DebugFlight.cs) · [观测镜头](../../game/debug/camera/DebugCamera.cs)
- **地点传送**。在「镜头 → 地点传送」点击地点标签。选择岛屿会到达其登陆点上方 24 米，面向岛内继续飞行。地形和设施随玩家的新位置加载，小艇留在原水域。[海图](../../world/voyage/north_reach.tres)
- **机位快捷键**。镜头页的表格包含 F1–F12 的 Shift、Ctrl 和 Ctrl+Shift 三列。每格可绑定预设机位、记录当前镜头的位置、朝向和视野，或清空。配置保存在本机的 `user://debug-camera-shortcuts.cfg`，自定义视角相对站点记录，跨海图原点迁移仍可召回。[快捷槽](../../game/debug/camera/DebugCameraShortcuts.cs)
- **现场调参**。天气页对照目标设置和当前镜头处的局地实测。手动风雨覆盖会在侧栏顶部显示。自动天气处于覆盖状态时，点「恢复自动」会清除覆盖并开始下一段自动过程。剧情锁定期间独占天光。海况页可调整外海抬升、方形海、水丘和漩涡。[天气和时钟](weather-runtime.md) · [海况](coast.md)
- **性能浮层**。巡视和暂停菜单中按 F2 开关左上角读数，鼠标与操作输入继续由当前界面处理。浮层每 250 ms 刷新，隐藏时暂停采样。内存采用进程工作集，显存、渲染图元和绘制调用采用 Godot 渲染计数，P95 使用打开后最近最多 240 个墙钟帧间隔。下方同步显示当前镜头处的实测雨量（mm/h）、风速（m/s 及蒲福风级）、来风与吹向角度（含八方位）、阵风、遮蔽状态、岛时、天气阶段及活动云墙距离。[性能浮层](../../game/debug/RuntimePerformanceOverlay.cs)
- **诊断**。活动页读数每 250 ms 更新。诊断页用单调时钟采集最近最多 240 个帧间隔，切页或关闭即停止并清空采样窗口。日志保留最近 256 条记录，显示时按级别、来源和正文合并连续重复项。[帧间隔采集](../../game/debug/DebugFrameIntervals.cs) · [日志](../../game/debug/RuntimeDebugLog.cs)
- **保存**。手动保存和退出自动保存沿用当前航程协议。天气预设、模拟岛时、环境与波浪进度和剧情续接使用已有字段。风雨覆盖、倍率和天光预览用于当次运行。油画面板单独保存本机配置，进入巡视时自动加载。[航程存档](voyage.md) · [油画参数](oil-paint.md)

新增面板时，提供稳定 ID、分组、恢复期间的可用性、搜索条目和视图工厂，再将定义加入对应分类的注册表。搜索条目用目标控件的节点名，视图第一次选中时创建，随后在当次巡视内复用。采样类面板通过激活回调管理自己的采集生命周期。[面板定义](../../game/debug/DebugPanelDefinition.cs) · [环境注册](../../game/debug/DebugEnvironmentPanels.cs) · [统一主题](../../game/debug/debug_console.tres)

海图上的岛屿自动提供登陆点标签，名称取海岸资源的 `DisplayName`，缺省时用呼号。为地图添加自定义地点时，在地形或设施场景里放置一个 `DebugLocationMarker`，填写本场巡视中唯一的 `LocationId` 和显示用的 `Title`。标记的变换就是传送后的眼位和朝向，沿局部负 Z 轴看向前方。

首次打开镜头面板时，地点目录在后台读取站点及航程近景场景中的标记数据。场景装卸由原有的流送流程处理。已保存的标记在所属场景卸载后仍可传送，使用场景里保存的眼位。场景加载后优先使用标记的实时位置。运行时动态创建的标记随节点进出显示。[地点标记](../../game/debug/DebugLocationMarker.cs) · [场景地点目录](../../game/debug/DebugSceneLocationIndex.cs)

程序生成的地形可导出名为 `TerrainLayout` 的布局资源属性。生成器和地点目录读取该资源指向的同一份 JSON。地点只需在 `debug_locations` 里写 `id`、`title`、路线键 `route` 和从零开始的测点索引 `point`。目录从测点算出眼位，沿相邻线段确定朝向，并在地形实例化前把地点加入同一个传送列表。守望站的潮汐通道入口和登塔步道入口采用这条路径。[布局资源](../../world/island/TerrainLayout.cs) · [守望站布局](../../world/island/window_station/window_layout.json)

## 玩法接入

### 设备索引与位置约定

在站点就绪后用 `RequireFixture<T>(id)` 按类型取得设备。设施节点的 `fixture_id` 元数据在站点内唯一，替换模型时必须保留该标识：
- 常见已登记标识：`lighthouse_beacon`、`emergency_cutoff`、`telegraph`、`hydrophone_winch`、`acoustic_probe`、`gyroscope`、`diesel_engine`、`buoy_bell`、`anemometer`、`telescope`。
- 运行时成组增删设备后调用 `IndexFixtures()`。空标识、重复标识或元数据类型错误时返回 `Error.InvalidData`，保留原索引；查找缺失、已释放或类型错误的设备会抛出异常。
- 成组移动灯塔时调整 `LighthouseSite`。岛体各基坪、岸线和海面以约定的世界坐标生成，涉及岸形与基坪的改动需同步更新关联路线和岸涌。

```csharp
var station = GetNode<WatchStation>("WatchStation");
Error result = station.SetWeather(WatchStation.SeaState.Squall);
if (result != Error.Ok)
    throw new InvalidOperationException($"无法切换海况：{result}");

var beacon = station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
beacon.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Ultraviolet;
float height = station.SeaHeightAt(new Vector2(12, 30));
```

### 预留点的环境读数

`DeviceSite` 保存安装位置、朝向与水平净空。装置可在物理帧按感测部位的世界坐标调用 `WatchStation.SampleTerrainExposure(position)`。返回的 `Air` 保留来风方向和风雨单位，风速与雨率由共享的 8 米迎风、迎雨射线修正。岩檐等显式遮蔽体内，`Sheltered` 为真，风雨读数归零。水位继续通过 `SeaHeightAt` 按世界 X/Z 读取。[地形采样](../../world/ExposureField.cs) · [双岛小区](assets.md#双岛小区与装置预留)

### 天气、风与风暴设施信号

- **海面与天气入口**：海面查询接收世界 X/Z。天气过程、天气预设和位置采样从 `station.Ocean` 进入，实际海面节点是 `station.Ocean.Sea`。[天气时序与接口](weather-runtime.md)
- **海况与遮蔽订阅**：`WeatherChanged` 在目标海况改变时通知设备。`ShelterChanged` 按当前相机与站点暴露区判断。新增订阅时保存发布者并在退出树时解绑。[站点装配决策](../decisions/2026-11-25-station-composition.md)
- **场景风接收器**：实现 `IWindReceiver.SetWind(HorizontalWind)`。玩法风雨取具体世界位置，地面结构变动还要检查相应风场测绘资源。[风接收入口](../../world/weather/wind/SceneWind.cs) · [装配与编辑](assets.md)
- **风暴设施电路与索具**：[StormFixtures](../../world/storm_fixtures/StormFixtures.cs) 监听放电预报与近雷压力波，驱动避雷针/针塔电晕、暖灯压降与 GPU 索具摆动。[风暴设施记录](../tasks/storm-fixtures.md)

## 回归

构建后，场景与状态回归可用 `--headless`。首绘、抓帧、像素读回及图形性能模式需要 Forward+，原生窗口模式需要单独窗口。纯领域规则运行 `dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj`。[构建与验证](../validation.md)

| 改动 | 用例 |
| --- | --- |
| 正式外海冷开局、三岛取数、返航与尾声 | 无头运行 `EvacuationRunTest` 做战役端到端回归，可在图形模式加 `'--' --capture` 留样。[撤离战役回归](../../tests/EvacuationRunTest.cs) |
| 正式加载界面与巡视首帧交接 | Forward+ 运行 `StartupTiming.gd`，检查辅助视口先于主视口绘制、首帧仍被加载层覆盖及随后的撤场。`EyeTransitionTest` 可无头验证过渡状态，纯黑首帧取样需要图形设备。[加载时序](../../tests/StartupTiming.gd) · [开局睁眼](../../tests/EyeTransitionTest.cs) |
| 巡视、设置、控制台与镜头交接 | [RuntimeDebugConsoleTest](../../tests/RuntimeDebugConsoleTest.cs) · [PlayerPatrol](../../tests/PlayerPatrol.cs) · [StationSmoke](../../tests/StationSmoke.cs) · [PatrolSettingsTest](../../tests/PatrolSettingsTest.cs) · [PatrolGymRoute](../../tests/PatrolGymRoute.cs) |
| Wave 1-A 视线、手柄断连与举镜门禁 | 无头验证隔墙不聚焦、断连撤销等待按键与抓握、举镜前已排队输入被取消、落镜后新按可交互。[KeeperInteractionRegressionTest](../../tests/KeeperInteractionRegressionTest.cs) |
| Wave 1-B 开局关窗、设置恢复与镜头水滴 | `Wave1BRegressionTest` 支持无头检查开局关窗与设置恢复。D3D12 原生窗口验证 Adaptive 迁移及确认后写盘，`Wave1BOpticsTest` 需要 Forward+ 检查镜头拷贝。[会话回归](../../tests/Wave1BRegressionTest.cs) · [镜头回归](../../tests/Wave1BOpticsTest.cs) |
| Wave 1-C 领域契约与航程恢复 | 领域单测覆盖海险生命周期、事实快照前置与自然回血等待。无头航程回归验证存档字段、版本和坏档恢复。[领域测试](../../architecture/Watcher.Domain.Tests/) · [VoyageStorageRecoveryTest](../../tests/VoyageStorageRecoveryTest.cs) |
| 镜头惯性、视野与光学交接 | [PatrolCameraMotionTest](../../tests/PatrolCameraMotionTest.cs) · [KeeperChestHooksTest](../../tests/KeeperChestHooksTest.cs) · [KeeperTelescopeTest](../../tests/KeeperTelescopeTest.cs) · 发行用例 `release-camera-presentation` 记录首次举镜、入座、湿窗和驾驶台。[用例清单](../../tests/playthrough_audit.json) |
| 码头梯、艇梯、锚机、门及工位的输入选择 | [WatchPlayerInteractionTest](../../tests/WatchPlayerInteractionTest.cs) · [WatchHarbourPassage](../../tests/WatchHarbourPassage.cs) · [WatchWindowPatrol](../../tests/WatchWindowPatrol.cs) · [ActionHintsHudTest](../../tests/ActionHintsHudTest.cs) |
| 正式暂停、失焦、手柄确认、保存和回泊重试 | [PatrolPauseTest](../../tests/PatrolPauseTest.cs) · [回泊失败及重试](../../tests/PatrolPauseTest.Recovery.cs) · [VoyagePatrol](../../tests/VoyagePatrol.cs) |
| 暂停抓帧失败与重试 | Forward+ 运行 [PatrolPauseCaptureFailureTest](../../tests/PatrolPauseCaptureFailureTest.cs)，验证缺少 HDR 与 GPU 绑定失败后的菜单、继续巡视和下一次抓帧。[PauseFrameCaptureTest](../../tests/PauseFrameCaptureTest.cs) 检查失败与取消后的纹理占用。 |
| 海墨界面、值班室接收机和首次发现存档 | `SeaInkPatrolTest` 与 `StationRadioTest` 可无头验证交互，海墨取样或预览测时使用 Forward+。[界面回归](../../tests/SeaInkPatrolTest.cs) · [接收机回归](../../tests/StationRadioTest.cs) · [图形与性能复测](../rendering.md#海墨界面与画质预览) |
| 双站点设备、时钟、材料、变换及重入 | [StationConfigurationTest](../../tests/StationConfigurationTest.cs) · [集成验收](../tasks/station-architecture-integration.md) |
| 旧 WATCH 潮池首帧与蓄排、现行 WATCH 潮洞测绘和实景对位 | [FormerWatchTidePoolTest](../../tests/FormerWatchTidePoolTest.cs) · [WatchCoastSurveyTest](../../tests/WatchCoastSurveyTest.cs) · [现行测绘校验](../../world/weather/window_coast/verify_survey.gd) |
| 移动、落脚、承托与水陆切换 | [PatrolLocomotionTest](../../tests/PatrolLocomotionTest.cs) · [PlayerContactTest](../../tests/PlayerContactTest.cs) · [SceneContacts](../../tests/SceneContacts.cs) · [CrossingGeometry](../../tests/CrossingGeometry.cs) · [CoastalTraversal](../../tests/CoastalTraversal.cs) · [KeeperImpactTest](../../tests/KeeperImpactTest.cs) · [KeeperRegenerationTest](../../tests/KeeperRegenerationTest.cs) |
| 风压门、手持望远镜、设施响应与风暴反馈 | [PatrolStormTest](../../tests/PatrolStormTest.cs) · [KeeperTelescopeTest](../../tests/KeeperTelescopeTest.cs) · [StormFixtureTest](../../tests/StormFixtureTest.cs) · [实景与声场](storm-effects.md#回归) |
| 挂钩、暂持、锈箱触达、防风灯光学与物资续档 | [KeeperHookHardwareTest](../../tests/KeeperHookHardwareTest.cs) · [KeeperInventoryTest](../../tests/KeeperInventoryTest.cs) · [KeeperLanternTest](../../tests/KeeperLanternTest.cs) · [KeeperRustedBoxTest](../../tests/KeeperRustedBoxTest.cs) · [KeeperSalvageVoyageTest](../../tests/KeeperSalvageVoyageTest.cs) |
| 手持指南针、船载罗盘与统一 3D 磁场 | [KeeperCompassTest](../../tests/KeeperCompassTest.cs) · [BoatCabinReadoutsTest](../../tests/BoatCabinReadoutsTest.cs) · [VoyageMagneticInstrumentsTest](../../tests/VoyageMagneticInstrumentsTest.cs) · 领域单测 [MagneticFieldTests](../../architecture/Watcher.Domain.Tests/MagneticFieldTests.cs) |

`PlayerPatrol` 经启动场景关闭战役并进入内港夹具。完整模式等塔区碰撞就绪后检查门槛、跳步和螺旋楼梯，再验证风暴过桥、水陆切换和四类脚步声。`--daylight-only` 检查剧情时钟与镜头交接。

```powershell
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/Wave1BRegressionTest.cs '--' --close-during-opening
```

背景和专项实测见[巡视与站点任务索引](../tasks/index/runtime.md)。
