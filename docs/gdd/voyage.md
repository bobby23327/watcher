# 群岛航行

[返回游戏设计文档](README.md) · [群岛航行专题](../guides/voyage.md)

## 北海区海图

北海区使用 **16 × 16 km** 海图，+X 向东，+Z 向南。各岸的 `Center` 标记岛心，`Landing` 标记上岸点，`Mooring` 给出艇的泊位参考。航道口门由 `north_reach_buoy_routes.json` 单独登记。六岸均有 HLOD profile。驶近海图外缘最后 **40 m** 时，能量屏障逐渐显现，接触会激起局部涟漪。[海图资源](../../world/voyage/north_reach.tres) · [航标口门](../../world/voyage/authoring/north_reach_buoy_routes.json) · [边界](../guides/voyage.md#海图边界)

| 呼号 | `Center`（X, Z，m） | 识别地标 |
| --- | --- | --- |
| `WATCH` | `(0, 0)` | 守望主岛的穿空巨壁、峰顶 04 号灯塔与内港 |
| `KITTIWAKE` | `(0, 1660)` | Kittiwake 岛北岸码头、西侧沙岸与信号瞭望站 |
| `LEGACY` | `(-1120, 860)` | 旧双岛的玄武岩巡检路、塔桥和副岛瞭望坪 |
| `SPIT` | `(860, 140)` | 浅潮沙嘴的双沙嘴和搁浅浮标，涨潮会淹没低处 |
| `WRACK` | `(1580, -340)` | 浮木礁湾的月牙沙湾、浮木防波堤和旧浮标 |
| `SHOAL` | `(560, -1480)` | 残标环礁的潟湖、西北岩角与低潮露出的南沙洲 |

战役期间测向开放前四岸，已采集的任务站会标记。自由巡航和无战役模式开放全部六岸。驾驶时按 `B`、手柄左肩键或测向图标切换目标。WATCH 至 Kittiwake 和 WATCH 至 LEGACY 两条浮标支线共用琥珀灯口门，Kittiwake 为绿灯单闪，LEGACY 为红灯双闪。雾钟提供方位参考，气笛立柱提示险边并以尾板示流。钻井平台、堡垒、断桥、坝口和倾覆巨轮可用于辨位，礁区的拱门、潮汐浅脊、磁扰动和喷孔会改变进近判断。[测向筛选](../../game/narrative/EvacuationDirector.cs) · [灯质](../guides/voyage.md#watch-航标网) · [巨构与礁险](../guides/voyage.md#北海区巨构与礁险)

## 工作艇与驾驶台

从 WATCH 码头可沿梯下水，再从任一侧船尾舷梯登艇。右舷前甲板的锚机以红灯表示锚已下放、绿灯表示已收回。点按交互键（默认 `F` 或手柄 `X`），或在驾驶位打开驾驶台点按左列锚图标。确认后锚机自动完成 **1.25 s** 行程。启用外海仪表时，水听器在锚键下方。按交互键入座，驾驶时按住 `Tab` 或手柄 Back 并点按顶部离舵键可起身。[锚机控制](../../game/voyage/VoyageRuntime.Anchor.cs) · [驾驶台](../guides/voyage.md#驾驶台)

测向以船首为零度报目标相对方位。黄铜双轴万向节针式罗经指向磁北，受黑礁与极光磁暴影响时产生偏向、磁倾和微抖。测深仪提示潮位与外海抬升共同决定的水深。遇流送故障提示时，用当前交互键重试，默认 `F / X`。默认键盘绑定下，未另占的 `E` 兼容。[船载罗经](../../game/voyage/instruments/cabin/CabinCompass.cs) · [流送重试](../guides/voyage.md#流送缓存与原点迁移)

**验收场景**。从 WATCH 码头登艇，点按锚机后移开准星，观察链条和灯态。起锚后回中、转舵和倒车，低速下锚后观察艇随浪升沉与回旋。[正式交互回归](../../tests/WatchPlayerInteractionTest.cs) · [船艇回归](../../tests/SurveyBoatTest.cs)

## 船体、水线与航行反馈

Jolt 刚体的八个浮力点取样共享海面，海流改变对水速度，横风施加侧向力。加速抬首沉尾，进入滑行后逐步压平。深水平水无风全油门约 **12 m/s**，骑浪附加推力在 **16.2 m/s** 退至零，实际航速继续由刚体积分。滑行混合把船首预判水头从 **0.70 m** 提至 **0.78 m**，采样柱另向前延长最多 **2.55 m**。正式配置启用迎浪阻力与桨盘通气，暂停船损、缠藻、舱底积水与发动机临时失灵。[航行配置](../../game/voyage/dynamics/voyage_dynamics.tres) · [船首预判](../../game/voyage/boat/BoatWavePreview.cs) · [骑浪推力](../../architecture/Watcher.Domain/Voyage/WaveRhythmSolver.cs)

艇体大幅倾覆时，湿态储备浮力施加自扶正力矩，完全倒扣时仍可启动回正。锚张力限制水平纠偏速度 **4 m/s** 和加速度 **30 m/s²**，保留艇体随浪升沉和转动。船在每物理步最多用 **16 个预测细分**扫描平移与转向中的触浅。拍浪冲量传给船体、仪表、视听和玻璃，海水越过舷缘沿入口漫上甲板，退去后留下薄水与湿痕。[刚体与触浅](../../game/voyage/boat/SurveyBoat.cs) · [浮力](../../game/voyage/boat/BoatBuoyancy.cs) · [甲板进退水](../../game/voyage/boat/BoatDeckFlood.cs)

**验收场景**。驾驶、在甲板站立或在水中观察正向和斜向迎浪，确认操纵、船壳水线、进水和镜头浸没与实际水面相符。检查湿态倒扣回正、锚泊和触浅约束。[过浪](../../tests/SurveyBoatTest.WaterContact.cs) · [船壳水线](../../tests/VoyageHullWaterlineTest.cs) · [船体恢复](../../tests/VoyageBoatRecoveryTest.cs)

## 海险与外海抬升

| 现象 | 玩家可观察的行为 |
| --- | --- |
| 漩涡 | 小、中、大、超大四档的漏斗深度分别为 **2–3.5 / 5.2–8.5 / 12.5–19 / 22–32 m**，最小选址水深为 **7 / 14 / 24 / 36 m**。正式配置最多 **6 个活动槽**，最多 **1 个大或超大涡**，发布硬上限 **8 槽**。水流会卷带艇和人，大涡可顺切向驶离。[漩涡参数](../guides/voyage.md#海面随机漩涡) |
| 疯狗浪 | 自然生成限于自由驾驶航行，硬上限 **2 槽**。先行深谷、陡前壁和长后坡帮助判断斜切避让或顺浪驶离。[疯狗浪调度](../../game/voyage/rogue_waves/VoyageRogueWaveDirector.cs) |
| 深海巨兽 | 点亮灯塔解锁首演，安全深水路径就绪后才跃海。最多 **3 只**，以 **16 关节** Bishop 标架和 GPU 样条蒙皮表现。单体跃海间隔从早期 **16–26 s** 缩至后期 **9–14 s**，全局间隔从 **9.5 s** 缩至 **5 s**。落水形成 **20–26 m** 水柱和最多 **3 槽** 360° 环浪。用实体 `SpotLight3D` 的三维锥体（**65 m**、半角 **26°**）照向巨兽，归一化照度达到 **0.55** 并持续 **1.35 s** 可打断跃海蓄势或冲锋。[巨兽规则](../../architecture/Watcher.Domain/Voyage/LeviathanSimulation.cs) · [灯束取样](../../game/voyage/leviathan/VoyageLeviathanDirector.cs) |
| 夜间荧光浮游带 | 默认有 **7 条固定潮带**，以 **45 m** 滞回和 **1.2 s** 渐变切换，夜暗或云墙黑暴下照亮浪缘和尾迹。启用 `offshore-encounters` 后由外海遭遇接管荧光槽。普通白天无活跃效果。控制器仍每物理步评估，重复发布直接早退。[荧光调度](../../game/voyage/bioluminescence/VoyageBioluminescenceDirector.cs) |
| 全海图外海抬升 | 战役随环境时钟在 **18 分钟**内以 **1.45 次幂**从 **0 m** 增至 **24 m**。外海水位和测深逐步上升，未受保护的礁石会没水。**18 个**归零保护区让岛岸和巨构附近回到当地潮位基准，坡度上限 **9°**。调试控制台「海况」可覆盖或恢复自动抬升。[抬升与归零细则](../guides/coast.md#全海图外海抬升与自适应归零) |

漩涡、疯狗浪和深海巨兽在读档落位时清场，随后按当前条件重新生成。[落位重置](../../game/voyage/VoyageRuntime.Persistence.cs)

## 海图流送与坐标

海图持有稳定坐标，`VoyageFrame` 在本地物理空间与海图之间转换。玩家离局部原点达到 **1,024 m** 时迁移至 **512 m** 网格对齐的新原点。分区按当前位置和预测位置预读并分帧装配。**72 m** 近岸通行门禁等到碰撞经过物理步、Near 地形和已登记的设施均可见后开放。远处由 HLOD 代理维持岛形，驶离后卸载近景节点并缓存部分场景资源。船位、波相、泡沫历史和破网的风相跨区连续。[坐标框架](../../game/voyage/VoyageFrame.cs) · [流送契约](../guides/voyage.md#流送缓存与原点迁移)

**验收场景**。折返、穿越原点迁移阈值并重新进港，核对代理、碰撞、测深、水线和尾迹。分别沿航标线抵达 Kittiwake 和 LEGACY，再切回 WATCH，检查呼号、相对方位和上岸通路。[航线回归](../../tests/VoyagePatrol.cs) · [海面连续性](../../tests/VoyageSeaContinuity.cs) · [海图资源回归](../../world/voyage/authoring/VoyageContentTest.cs)

## 存档续玩与回泊

| 路径 | 玩家落位 |
| --- | --- |
| 正式空档 | F5 与 Windows Release 由 `startup.gd` 启用撤离战役。`CreateEvacuationOpening` 在海图 `(-420, 680)` 创建 `Offshore` 开局。守望员已入座，艇已起锚，以 **4.5 m/s** 朝 `WATCH` 自由航行，测向指向 `WATCH`。开场建立内存检查点，第一项任务是驶回内港。[正式入口](../../game/startup.gd) · [开场快照](../../game/voyage/VoyageOpeningPlan.cs) · [撤离战役回归](../../tests/EvacuationRunTest.cs) |
| 有效存档续玩 | 先准备落点，再恢复驾驶、步行或游泳，沿用船体运动、已调测向与环境。续玩油门回空挡，符合条件的外海档可先操船再装配远景。 |
| 主动回泊或落点受阻恢复 | 人上 WATCH 码头，艇在安全泊位下锚。读档恢复保留原航程进度，安全泊位仍受阻时等待重试。主动回泊可取消，受阻或超时时可从原处继续。 |
| 无战役内港夹具 | `PlayerPatrol` 关闭战役，空档从 WATCH 内港 `Harbour` 开始，艇已下锚，默认测向 `KITTIWAKE`。 |

WATCH 值班台打卡成功时扣一张卡，更新续玩与检查点。暂停菜单或关窗可以免费保存当前位置并退出。锚泊航程使用 v19 快照，记录人艇、锚与设备状态、天气、调查和补给。主档以原子替换写入，受保护版本保留原文件。[航程字段与失败路径](../guides/voyage.md#航程存档) · [落位与回泊](../../game/voyage/VoyageRuntime.Persistence.cs) · [内港夹具](../../tests/PlayerPatrol.cs)

**验收场景**。分别在岸上、驾驶中和锚泊时存读，覆盖旧岸迁移、损坏主档、阻挡落点、取消回泊和外海续航。[存档恢复](../../tests/VoyageStorageRecoveryTest.cs) · [旧岸迁移](../../tests/WatchCoastMigrationTest.cs) · [外海续接](../../tests/VoyageResumeContinuationTest.cs)
