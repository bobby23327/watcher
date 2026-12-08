# 群岛航行

| 快速路由 | 入口 |
| --- | --- |
| 开局 | [外海开局、续玩、回泊与内港夹具](#玩法与航线概况) |
| 驾驶 | [驾驶台](#驾驶台) · [船体、锚泊与触浅](#船体水面与听感) |
| 海图流送 | [六岸海图](#北海区六岸) · [流送、缓存与原点迁移](#流送缓存与原点迁移) |
| 海险 | [漩涡](#海面随机漩涡) · [疯狗浪、巨兽、荧光带与外海抬升](#航行浪态与疯狗浪) · [巨构与礁险](#北海区巨构与礁险) |
| 存档 | [v19 航程存档](#航程存档) |
| 发布 | [Windows Voyage 导出](#导出预设) · [回归](#回归) · [Release 回放](#release-性能复测与回放参数) |

`VoyageRuntime` 管理艇、玩家与航程，`VoyageStreaming` 装配岸区，`Ocean.Voyage` 提供共享海面。[航行运行时](../../game/voyage/VoyageRuntime.cs) · [分区流送](../../world/voyage/VoyageStreaming.cs) · [共享海面](../../world/weather/Ocean.Voyage.cs) · [群岛航行任务](../tasks/index/runtime.md#群岛航行)

## 玩法与航线概况

| 入口 | 落位与测向 |
| --- | --- |
| 正式空档冷开局 | F5 与 Windows Release 经 `startup.gd` 启用撤离战役。`CreateEvacuationOpening` 在海图 `(-420, 680)` 创建 `Offshore` 开局。守望员已在驾驶位，艇已起锚，以 **4.5 m/s** 初速朝 `WATCH` 自由航行，测向指向 `WATCH`。[正式入口](../../game/startup.gd) · [开局快照](../../game/voyage/VoyageOpeningPlan.cs) |
| 有效存档续玩 | 先按快照选择外海、沿岸或灯塔路线，确认落点后恢复人艇位置、玩家状态与有效的已调测向目标。符合条件的外海驾驶档可先恢复操船，再分批呈现远景。[续档选路](../../game/voyage/VoyageOpeningPlan.cs) · [落位流程](../../game/voyage/VoyageRuntime.Persistence.cs) |
| 主动回泊或受阻恢复 | 从暂停菜单返回 `WATCH`，或原存档落点受阻时回退到同一安全泊位。人在码头，艇在水中下锚。主动回泊可取消，受阻时回到原位置，存档恢复则继续等待安全泊位就绪。[回泊与续档](#航程存档) |
| 无战役内港夹具 | `PlayerPatrol` 关闭战役，空档从 `Harbour` 的 `WATCH` 内港开始。守望员在码头，艇已下锚，默认测向 `KITTIWAKE`。[内港夹具](../../tests/PlayerPatrol.cs) |

面向码头梯按 `F` 或手柄 `Y` 抓梯，用 `W/S` 或左摇杆攀爬。下水后可从船尾任一侧舷梯登艇，在驾驶座用交互键入座，默认 `F` 或手柄 `X`。在前甲板点按同一交互键收放锚，确认后锚机自动完成 **1.25 s** 的行程。驾驶中用 `W/S` 推拉油门，`A/D` 转舵，手柄用左摇杆两轴。按住 `Tab` 或手柄 Back 可点按驾驶台锚键和顶部离舵键。[交互绑定](../../game/settings/ControlCatalog.cs) · [锚机控制](../../game/voyage/VoyageRuntime.Anchor.cs) · [驾驶台](#驾驶台)

### 北海区六岸

北海区海图为 **16 × 16 km**，+X 向东，+Z 向南。六岸均登记 `VisualLod` HLOD profile。`Center` 是岛心和局部场景的海图基准，`Landing` 是人员上岸点，`Mooring` 是艇的泊位参考。两条航标线路的口门另由 `north_reach_buoy_routes.json` 定义。[海图资源](../../world/voyage/north_reach.tres) · [岸区字段](../../world/voyage/VoyageCoastDefinition.cs) · [口门与线路](../../world/voyage/authoring/north_reach_buoy_routes.json)

| 呼号 | 岸区 | `Center`（X, Z，m） |
| --- | --- | --- |
| `WATCH` | 守望主岛 | `(0, 0)` |
| `KITTIWAKE` | Kittiwake 岛 | `(0, 1660)` |
| `LEGACY` | 旧双岛 | `(-1120, 860)` |
| `SPIT` | 浅潮沙嘴 | `(860, 140)` |
| `WRACK` | 浮木礁湾 | `(1580, -340)` |
| `SHOAL` | 残标环礁 | `(560, -1480)` |

战役测向在表中前四岸轮换，并标记已采集的任务站。自由巡航（`FreeRoam`）和无战役模式开放全部六岸。用 `B`、手柄左肩键或驾驶台测向键切换目标。[战役筛选](../../game/narrative/EvacuationDirector.cs) · [测向切换](../../game/voyage/VoyageRuntime.Interaction.cs)

## 海图边界

北海区 16 × 16 公里海图的四条边均有实体碰撞。镜头进入最后 **40 米**时，能量屏障沿靠近镜头的局部渐显。船身或玩家碰到边界时，涟漪从接触处展开。[碰撞与显示](../../game/voyage/VoyageBoundary.cs) · [屏障材质](../../game/voyage/voyage_boundary.gdshader)

驾驶者接管舵位且船体自由航行时，用实际平面速度预测先到达的边。在 **120 m** 内可发出一次 `VoyageBoundary` 自语，离所有边超过 **180 m** 后可再次触发。自语按类型累计 **90 s** 有效游玩冷却，暂停冻结计时，原点迁移保留接近状态。平静时依次轮转 `voyage-boundary.01` 至 `.03`。紧张度达到 **0.65** 时，受伤选 `.injured`，剧情紧迫选 `.urgent`，入水优先选 `.urgent`。相应台词缺失时回到常规轮播。磁异常自语也用同一套按紧张来源选句的规则。[航行触发](../../game/voyage/VoyageRuntime.Remarks.cs) · [选句规则](../../game/narrative/PlayerRemarks.cs) · [台词目录](../../game/narrative/data/transmissions.json)

## WATCH 航标网

WATCH 至 Kittiwake、WATCH 至 LEGACY 各有一条往返航线，出海口共用一座琥珀灯标。Kittiwake 的暗海绿灯单闪，LEGACY 的褪红灯双闪。颜色表示目的地，WATCH 泊道的呼号牌可以查灯质。桥下航道和各岸口门使用已校准的控制点。外海走廊按 **32 米**格距生成，低潮和障碍检查使用各岸区的测深和岸线。常规标沿航线每 **250–400 米**选点，向两侧偏置 **40–100 米**，险区标和停船筒另验吃水与活动范围。

| 浮标 | 驾驶和作业 |
| --- | --- |
| 雾钟灯浮 | 远处凭灯质辨支线。雾中用随浪鸣响的钟声确认浮标方位，再用驾驶台测向和测深修正航迹。船灯扫过白色条带时反光增强。 |
| 气笛立柱标 | 琥珀灯每 4.5 秒短闪三下，配合黑黄柱和低沉气笛提示浅礁、浅滩边缘或转向处。尾板显示局地水流去向，浪涌使水线在刻度环上起伏。异常静海会让气笛停鸣。 |
| 轮胎浮筒 | 暖白灯每 5 秒亮 0.6 秒。轮胎护舷、编号牌和顶环用于辨认近处浮体。灯质和随浪作响的筒壳可用于航行定位。 |

[航线配置](../../world/voyage/authoring/north_reach_buoy_routes.json)记录岸区局部口门、标志险点、配色与种子。[烘焙结果](../../world/voyage/north_reach_buoys.tres)存海图锚点和中心线。扩展海图时调整边界和岸区位置，登记新 WATCH 支线，重新烘焙并检查 `.godot/north-reach-buoys/` 内的俯视图和报告。

三类基础场景位于 [浮标模型](../../world/voyage/marks/models/)。航标网内的模型、碰撞体、灯位和系泊环以设计水线为基准等比放大到 **2.5 倍**，烘焙按放大后的吃水和横向尺寸检查锚位。气笛立柱标的低潮净水深至少为 **11.5 米**。各实例的塔架、灯相、锈蚀、编号、旗帜、藤壶、轮胎磨损和断缆按烘焙种子变动。钢件保留船坞图集的纹理和粗糙度，在水线以上叠加港区盐纹，并用局部噪声生成剥漆和竖向锈迹。

工作艇或玩家进入浮标 **65 米**内时启用碰撞，离开 **80 米**后释放。排水壳、钟塔支腿与灯壳、气笛标桅杆、浮筒护舷和顶环随同一四点采样姿态移动。浮标与船一起跨原点迁移。[运行时](../../game/voyage/buoys/VoyageBuoys.cs)

每个浮标的锚链用一个 MultiMesh 提交 10 节链环，近距离继续按锚向更新各节姿态。链条整体沿用小件淡出距离。[锚链批次](../../game/voyage/buoys/VoyageBuoyChain.cs)

远近共用浮体、塔架、护舷和灯座的模型。渲染器按屏幕上的大小选择烘焙网格的减面层级，编号牌、藤壶和链条在约 **125–175 米**渐隐。离开 **200 米**和主声源范围中的较大者后，浮态再经过 **160 米**逐渐回到锚位的静止姿态。[网格烘焙](../../world/voyage/marks/models/authoring/pack_buoys.gd)

灯芯按热丝起亮与余辉包络随环境时钟周期闪动，并按光度平衡各支线灯色。近距由共享菲涅耳透镜着色器表现棱镜环纹与热色芯边，并复用最多 **2** 盏 **95 米**内激活的无阴影点光补亮周边部件；中远距由单个 `MultiMesh` 批次提交全部点亮浮标信号，结合距离光通量衰减、海雾／暴雨／云墙／异象消光与白昼适应压制，随距离自然收束为油画质感细芒并在约 **2–2.5 公里**外隐没，同时保留岛体与浪峰深度遮挡。[热丝灯质](../../game/voyage/buoys/BuoyPulse.cs) · [批处理调度](../../game/voyage/buoys/VoyageBuoyLightSystem.cs) · [透镜着色器](../../game/voyage/buoys/buoy_optic.gdshader) · [远距信号](../../game/voyage/buoys/buoy_signal.gdshader)

```powershell
& .\tools\godot.ps1 --headless --script res://world/voyage/authoring/BakeNorthReachBuoys.cs
& .\tools\godot.ps1 --headless --script res://world/voyage/authoring/BakeNorthReachBuoys.cs '--' --check
```

## 外海来物、打捞与船况

外海遭遇默认关闭。从项目根目录运行 `& .\tools\godot.ps1 '--' offshore-encounters` 可启用遭遇和配套船载仪表。原生 1440p 双槽增量的验收记录见[外海来物与奇观](../tasks/north-reach-sea-encounters.md#原生-1440p-发行对照)。

`north_reach_hydrography.tres` 标定锋面、背流、深槽、寒流和露礁。WATCH 至 Kittiwake 东侧有少量可绕行的来物和夜光，其他遭遇主要在两条航线之外。选点避开口门、航线中心线两侧 80 米、各航标和码头附近。来物检查整段漂移范围，雾团和冰排在用完选址预留的漂移距离时淡出。深槽的测深随地理位置变化。鲸影、海豹和荧光都是现场观察线索，净空依测深和航标判断。

| 遭遇 | 现场操作 |
| --- | --- |
| 藻毯 | 深绿褐叶带压低经过的短浪。 |
| 漂木与半沉箱角 | 箱角有实体碰撞。低速靠船头可用挠钩收回漂木和箱边木衬。 |
| 无主挂筒 | 近扫浮子的浅色环，离舵到甲板用实体挠钩对准提环，提起后在船上打开。手绘航标补丁收进驾驶台海图夹。 |
| 雾团与荧光带 | 预判雾缘，决定绕行或对着实体罗盘穿行。夜里观察尾迹和确实破碎的浪缘发光，必要时用远光复查。 |
| 碎冰、鲸影与海豹 | 怠速推开薄冰，绕开厚冰。可慢靠钩一块冰样至甲板。空挡且相对水速不超过 0.7 m/s 时可用驾驶台左列底部的水听器键下放探头，给油或离座会收起。海豹随潮浪、推进和距离改变行为。 |

正式航行暂停船损、船况限速、修船交互与缠藻，硬碰撞仍改变船体运动并触发撞击反馈。启用外海遭遇后可继续打捞木料。旧档中的船况、缠藻值与修补料随航程读写。[正式配置](../../game/voyage/dynamics/voyage_dynamics.tres) · [休眠维修回归](../../tests/OffshoreEncountersTest.cs)

`StormFlotsamManager` 更新艇周 3×3 个 512 米格，60 米升格、75 米退格，近景最多 10 个对象。`SeaPhenomenonDirector` 在航行时每 15 个环境秒检查前向扇区，最多同场一个大型奇观和一个生态／光学奇观。两者通过 `VoyageFrame` 共享海图坐标与原点迁移。

## 海面随机漩涡

默认在深水和宽阔岛间峡道生成漩涡及偶发漩涡群，选址避开岛岸、泊位、巨构、礁石和玩家，岸上也能观察。正式配置最多 **6 个活动槽**，其中最多 **1 个大或超大涡**，海面发布硬上限 **8 槽**。异常静海会加速现有漩涡平息并暂停生成。[正式配置](../../world/weather/whirlpool/voyage_whirlpools.tres) · [选址](../../game/voyage/whirlpools/WhirlpoolPlacement.cs) · [海面发布](../../world/weather/whirlpool/Ocean.Whirlpools.cs)

| 档位 | 直径（m） | 漏斗深度（m） | 最小选址水深（m） |
| --- | ---: | ---: | ---: |
| 小 | 16–26 | 2–3.5 | 7 |
| 中 | 38–60 | 5.2–8.5 | 14 |
| 大 | 85–130 | 12.5–19 | 24 |
| 超大 | 180–280 | 22–32 | 36 |

切向和向心流会带动船艇。大、超大涡可顺切向外驶，入深核会倾侧、打转与越浪，持续受困后艇体得到有界的脱困冲量。游泳者被卷入深核会下潜并受伤。调试控制台「海况 → 海面漩涡」可生成、清除或关闭自动生成。Release 配对用 `voyage-replay whirlpool-probe whirlpool-pair audit`。[操船与游泳](../../game/voyage/whirlpools/VoyageRuntime.Whirlpools.cs) · [浪面与光学](coast.md#海面随机漩涡) · [发行回放](../../tests/VoyageRouteReplay.Whirlpools.cs)

## 航行浪态与疯狗浪

疯狗浪、深海巨兽和荧光浮游带通过 `IVoyageSeaModule` 接入，浪面油门节奏使用 `IBoatHandlingModifier`。`without-voyage-dynamics` 关闭这四项与附加船速修正。漩涡有独立调度。[配置](../../game/voyage/dynamics/voyage_dynamics.tres) · [模块装配](../../game/voyage/dynamics/VoyageRuntime.Dynamics.cs)

| 现象 | 生成与限额 | 航行反馈与入口 |
| --- | --- | --- |
| 浪面油门节奏 | 复用浮力的八点坡度。迎浪有顶撞阻力，28°–55° 斜切减阻。顺浪背坡的骑浪附加推力在 **16.2 m/s** 退至零，船速仍由刚体动力学决定。 | 横浪施加有界横倾和偏航。迎击强浪可震动舵盘、泼湿前窗。[领域求解](../../architecture/Watcher.Domain/Voyage/WaveRhythmSolver.cs) · [节奏配置](../../game/voyage/dynamics/wave_rhythm.tres) |
| 横涌、疯狗浪、巨型浪墙 | 自然生成限于玩家驾驶、艇自由航行且平面速度超过 **1 m/s** 时，硬上限 **2 槽**。选址避开岛岸、泊位、巨构、礁石与浅滩，接近岸线或进入异常静海时提前平息。 | 前方可见先行深谷、陡壁和长后坡。调试入口为「航行浪态与疯狗浪」，Release 配对用 `voyage-replay rogue-wave-probe rogue-wave-pair audit`。[调度](../../game/voyage/rogue_waves/VoyageRogueWaveDirector.cs) · [回归](../../tests/VoyageDynamicsTest.cs) |
| 深海巨兽 | 点亮灯塔解锁首演，找到安全深水路径后才跃海。最多 **3 只**，跃海节奏单体由早期 **16–26 s** 缩至后期 **9–14 s**，全局最小间隔由 **9.5 s** 缩至 **5 s**。落水产生 **20–26 m** 水柱，360° 环浪最多 **3 槽**。 | **16 关节**脊柱使用 Bishop 平行输运标架和 GPU Catmull–Rom 样条蒙皮。浅滩与泊位可脱战，雾笛可使近处巨兽偏转。探照灯按实体 `SpotLight3D` 的三维锥体（**65 m**、半角 **26°**）计算归一化照度，达到 **0.55** 并连续 **1.35 s** 可打断跃海蓄势或冲锋。Release 配对用 `voyage-replay leviathan-probe leviathan-pair audit`。[领域模拟](../../architecture/Watcher.Domain/Voyage/LeviathanSimulation.cs) · [航行调度](../../game/voyage/leviathan/VoyageLeviathanDirector.cs) · [回归](../../tests/VoyageLeviathanTest.cs) |
| 夜间荧光浮游带 | 默认从 **7 条固定潮带**选带，**45 m** 切换滞回、**1.2 s** 渐变。启用 `offshore-encounters` 时由外海遭遇接管荧光槽。 | 夜暗或云墙黑暴下可观察发光的浪缘和尾迹。普通白天无活跃效果。控制器每物理步评估，相同发布值直接早退。调试入口为「荧光浮游带」。[选带](../../architecture/Watcher.Domain/Voyage/BioluminescenceField.cs) · [发布](../../game/voyage/bioluminescence/VoyageBioluminescenceDirector.cs) · [回归](../../tests/VoyageBioluminescenceTest.cs) |
| 全海图外海抬升 | 撤离战役按环境时钟的 **1.45 次幂**曲线在 **18 分钟**内从 **0 m** 升至 **24 m**，进入自由巡航后解除战役抬升。**18 个**保护区使岛岸和巨构周边回到当地潮位基准，过渡坡度上限 **9°**。 | 开阔水与地平线升高，航向上的水面坡度、测深和浮体随局地水位变化，未受保护的礁石逐步淹没。调试控制台「海况」可覆盖数值或恢复自动。[归零规则](coast.md#全海图外海抬升与自适应归零) · [回归](../../tests/VoyageOffshoreRiseTest.cs) |

巨兽拍尾和气泡网可触发定向浪与漩涡，船底潜行时测深仪可能读到假海底。漩涡、疯狗浪和深海巨兽均为瞬态海险，读档落位时清场，之后按当前航行、天气及战役条件重新生成。[巨兽动作](../../game/voyage/leviathan/VoyageLeviathanDirector.cs) · [落位重置](../../game/voyage/VoyageRuntime.Persistence.cs)

## 北海区巨构与礁险

北海区固定布局有五型巨构各两座和四类礁群各三处。沿 Kittiwake 航线能看到钻井平台，沿 LEGACY 航线能看到混凝土堡垒。现有航标走廊可正常往返，驶离主航线后可穿过平台腿间、进入堡垒背浪侧、沿断桥辨向、穿静态坝口或绕过倾覆船身。主航道按 24 m 宽、低潮水深至少 1.2 m 校验。[布局资源](../../world/voyage/obstacles/layout/north_reach_obstacles.tres)

玄武岩拱门留有可穿行净空。呼吸暗礁露出前会出现浅色水和白水，另留可往返的深槽。黑礁通过磁场服务使船载与手持指南针产生方位偏移、向下磁倾和高频微抖，也会令测向仪失锁、手持电台试音带沙声。强极光磁暴与异常静海接入同一服务。双闪险区标和雾钟提供方向。喷孔先低鸣再喷发，外侧水束有偏心冲量，极强喷发可以把艇抬离水面。触浅仍约束船体的位移和转角。临时推进失灵暂停，旧档里的失灵阶段随存档保留。[磁场服务](../../world/magnetic/MagneticFieldService.cs) · [艇体冲量](../../game/voyage/boat/SurveyBoat.Hazards.cs) · [礁石与测深](../../world/voyage/obstacles/reefs/VoyageReefKit.cs)

离线烘焙按 2,048 m 宏格先选巨构，再按 512 m 分区选礁群。固定检查 64 个种子，发行通过校验的一张。稳定位置和种子用于复现水线与碎件。验证输出位于 `.godot/north-reach-obstacles/`，含俯视图、两条航线的接近范围和候选原因。[离线烘焙入口](../../world/voyage/obstacles/layout/authoring/BakeNorthReachObstacles.cs)

巨构的入水截面取自近景网格。坝口和柱间开水随潮位保留，背浪侧可见水面平缓，迎水侧可见拍浪和湿痕。代理、碰撞与礁区碎件随[障碍流送](#流送缓存与原点迁移)换入。[挡浪与入水截面](coast.md#编辑与烘焙)

```powershell
& .\tools\godot.ps1 --headless --script res://world/voyage/obstacles/layout/authoring/BakeNorthReachObstacles.cs '--' --check
& .\tools\godot.ps1 --headless --script res://world/voyage/obstacles/structures/authoring/BakeVoyageStructureWaterlines.cs '--' --check
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/NorthReachObstaclesTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyageObstacleWaterTest.cs '--' boat-roll
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 960x540 --audio-driver Dummy --fixed-fps 60 --script res://tests/VoyageObstacleWaterTest.cs
```

Windows Voyage 发行回放在常规参数后加入 `budget-10ms quick-75 audit obstacle-route`，从海上快照驶向平台。加入 `obstacle-fortress` 切为堡垒，加入 `obstacle-passage` 沿已烘焙的中心开口穿行，加入 `squall` 切为暴雨。绝对帧时与证据见[首发验证](../tasks/north-reach-megastructures.md#发行帧时)。

给出 `obstacle-id=dam-01` 或其他海图 ID 可验证指定变体，完整航线检查接近与驶离时的近远代理交接。追加 `obstacle-passage` 从近处开始，适合通行和配对计时。追加 `obstacle-capture` 输出驾驶位画面，`WATCHER_OBSTACLE_REPLAY_OUTPUT` 指定该轮日志和截图的绝对目录。[航线夹具](../../tests/VoyageRouteReplay.Obstacles.cs) · [入水轮廓交互复验](../tasks/north-reach-megastructures.md#入水轮廓交互复验)

## 航程存档

锚泊航程使用 `user://voyage-anchor-<航标修订>-<障碍修订>.json` 与同名 `.bak`。存储器兼容可迁移的旧档，旧系缆档保留在原路径。[文件读写](../../game/voyage/persistence/VoyageStorage.cs)

| v19 快照 | 续接内容 |
| --- | --- |
| 人艇与设备 | 海图位置、玩家驾驶状态、甲板局部脚点、生命值、锚泊、船体姿态及线速度和角速度。保存发动机、雨刮、除雾、探照灯、燃油、油温、测向 ID（`TunedBeaconId`）和舱底自动泵锁存（`BilgeAutoPumpActive`）。休眠的舱底积水、船况、缠藻和临时失灵仍可随档读写。续玩油门回空挡。 |
| 环境与天气 | 模拟岛时、环境秒、双精度浪钟、剧情时刻和月相、云墙、海丘状态、持久化的剧情磁场覆盖。记录独立的云与极光时钟、阵雨窗口与租约、前次大风暴结束时间。正式天气过程保留阶段、种子和自动天气抽样进度，包括抽样次数和最近的自动过程索引。旧档缺少剧情时刻时跟随岛时。 |
| 调查与物资 | 调查事实与时间、补给箱与存档卡、装备与掉落物，以及外海风暴、领取记录、修补料和**已吊起的挂筒**。挂筒续玩后仍可在船上打开。值班簿续接已确认的记录。 |

[快照定义](../../game/voyage/persistence/VoyageSnapshot.cs) · [天气进度](../../game/voyage/persistence/OffshoreWeatherResume.cs) · [续接回归](../../tests/VoyageResumeContinuationTest.cs)

WATCH 值班台打卡成功后扣一张卡，并同时写入续玩和检查点。新航程与旧档补给迁移默认两张卡。撤离战役音乐转阶段和自由巡航天气音乐换段会免费提交检查点。新航程先建立内存开场检查点。暂停菜单「保存并退出」和关窗免费保存当前快照，通常只更新续玩。存在待提交的阶段检查点且玩家**未快速坠落**时，免费退出会一并提交检查点。倒地期间关窗保留已有存档。「重新开始」会清空航档并经正式入口重开。[打卡](../../game/voyage/VoyageRuntime.PunchClock.cs) · [检查点保存](../../game/voyage/VoyageRuntime.Persistence.cs) · [退出流程](../../game/Main.VoyageExit.cs)

生命归零后闭眼返回最近检查点并满血恢复，配乐继续。续档和回泊先等待所需几何发布，再检查船体及玩家净空。甲板脚点按恢复后的艇姿换算，站姿胶囊相对脚点抬高 **0.10 m** 再查询。存档落点受阻时回退到 WATCH 安全泊位，并保留快照中的天气与调查等进度。安全泊位仍受阻时等待重试。主动回泊受阻、取消或超时可从原位置继续。[落位流程](../../game/voyage/VoyageRuntime.Persistence.cs) · [甲板回归](../../tests/WatchVoyageDeckTest.cs) · [蹲姿回泊回归](../../tests/PatrolPauseTest.Recovery.cs)

旧档缺少指南针时优先补入右外侧胸钩，再查其余胸钩、空手与空胸挂位。装备全满时，迁移会把一件在胸钩、手中或收纳位携带的箱内物资归还原箱，由指南针占用腾出的槽位。掉落物在玩家或艇进入 **60 m** 后恢复模拟，两者都离开 **75 m** 后冻结。稳定放在甲板上的物资存艇体局部坐标。[指南针迁移](../../game/voyage/persistence/KeeperVoyageState.Validation.cs) · [物资续档回归](../../tests/KeeperSalvageVoyageTest.cs)

写入先在同目录刷盘，再原子替换主档。倒扣艇姿（艇体上轴的 Y 分量 **≤ 0**）会被存档校验拒绝，损坏主档可回退到有效备份。若下次写入时主档仍无效，会保留用于恢复的有效备份。同目录的 `<主档名>.incompatible-<SHA256>` 保留结构有效但与现行内容不兼容的原档，归档失败即停止保存。未来版本与无法辨认版本的超限主档受写入保护。另一会话已提交新的检查点时，拒绝旧会话覆盖并保留原卡片余额。落位未完成或保存失败时，退出对话框可重试、取消或不保存并退出。[艇姿校验](../../game/voyage/persistence/VoyageSnapshotValidation.cs) · [文件读写](../../game/voyage/persistence/VoyageStorage.cs) · [存储回归](../../tests/VoyageStorageRecoveryTest.cs)

## 制作与装配

| 内容 | 编辑入口 |
| --- | --- |
| 海图范围、岛岸坐标和航标口门 | [north_reach.tres](../../world/voyage/north_reach.tres) 登记六岸、测绘、碰撞和 HLOD，[航标线路配置](../../world/voyage/authoring/north_reach_buoy_routes.json) 单独维护航门。 |
| 岛体、岸线和信号站 | 海岸发布地形与碰撞、设施、远景代理。Kittiwake 的旧烘焙工具见[导出预设](#导出预设)中的使用限制。 |
| 船体与驾驶 | [小艇场景](../../game/voyage/boat/survey_boat.tscn) 保存驾驶席、甲板、船梯和仪表安装位置。[SurveyBoat](../../game/voyage/boat/SurveyBoat.cs) 将操船力与浮力交给 Jolt 刚体，[BoatDrive](../../game/voyage/boat/BoatDrive.cs) 保存操船参数。 |
| 工作艇与两岸栈桥模型 | 在仓库根目录运行 `node world/harbour/model_source/bake_voyage.mjs` 重新烘焙。[船体线型](../../world/harbour/model_source/survey_launch.mjs)、[驾驶棚与舷外机](../../world/harbour/model_source/survey_wheelhouse.mjs)、[栈桥木作与系泊件](../../world/harbour/model_source/timber_landing.mjs) 可分别调整。木板顺纹、节疤和磨损由[栈桥木材质](../../world/voyage/island/jetty_timber.gdshader)控制。 |
| 正式场景装配 | [VoyageRuntime](../../game/voyage/VoyageRuntime.cs) 管理小艇、玩家、场景原点和交互。`VoyageStreaming` 每帧最多推进一个分区装配阶段，后台最多两份读取。 |
| 水面 | [Ocean.Voyage](../../world/weather/Ocean.Voyage.cs) 提供共享海面。岸区的测深与水线接入见[航行测绘](#随玩家移动的海浪细节)。 |

[改型前的工作艇靠泊主岛南岸栈桥](../media/survey-launch-at-berth.webp)

巡检艇船壳长 **7.60 m**，护舷处最宽 **3.15 m**。硬顶最高处高出设计水线 **3.41 m**。左舷置物台位于船梯前方，两侧留有登船空间。WATCH 安全泊位的锚点从 `Mooring` 向水侧移 **1.55 m**，给船梯和艇体回旋留出净空。[小艇场景](../../game/voyage/boat/survey_boat.tscn) · [泊位锚点](../../game/voyage/VoyageOpeningPlan.cs)

### 驾驶台

码头梯和两侧船梯使用通用 `PatrolLadder`。抓梯后 `W/S` 攀爬，手脚跟随梯档。水面交接随潮位，船梯的脚点跟随船体，跨舷两段均检查净空。坐下和离座使用船体局部动作，动作结束后恢复推进和步行。[攀爬](../../game/locomotion/PatrolClimb.cs) · [驾驶动作](../../game/keeper/KeeperBoatTransfer.cs) · [正式交互回归](../../tests/WatchPlayerInteractionTest.cs)

离座过程中玩家仍随船运动。动作结束时以当前船姿复查驾驶席后方落点的船体支撑和站立净空，同一物理步接上移动甲板。落点受阻时保留驾驶席，可清理后重试。[离座交接](../../game/PatrolPlayer.BoatTransfer.cs) · [航行中离座回归](../../tests/WatchPlayerInteractionTest.cs)

驾驶席眼位距设计水线 **1.98 米**。抬高的座椅和加高的窗框让视线越过仪表台和窗沿，便于看清船首附近的水面。入座时镜头向下 **17°**，画面同时保留前窗视野和方向盘。顶棚、窗框上沿和棚顶设备抬高 **0.32 米**，前窗下沿和雨刮支点保持原位。[驾驶视线回归](../../tests/VoyagePatrol.cs) · [窗格和棚顶碰撞回归](../../tests/SurveyBoatTest.Hull.cs)

入座结束时用短弹簧过冲与机械声表现落位。船首抬起、俯冲和拍击时叠加受限的轻抬或下顿。打开驾驶台面板时保持当前驾驶视角与远海景深清晰，不强制转动镜头。镜头稳定模式停用新增的角度过渡。[驾驶镜头](../../game/PatrolPlayer.Voyage.cs) · [驾驶台面板](../../game/PatrolPlayer.HelmPanel.cs)

驾驶员双脚踩在驾驶台下的脚踏上。右手先开指松开油门，再抬腕、伸食指并略微前倾。指垫随按钮实际行程压到行程末端后触发，短暂停留再松开。退出面板时手腕沿原弧线退回，最后合指握住油门。期间左手保持在轮缘的同一个握点。[按键姿势](../../game/keeper/KeeperPanelMotion.cs) · [实际驾驶台回归](../../tests/KeeperDeviceControlsTest.Panel.cs) · [驾驶位姿势参考](../art-direction/helm-poses/README.md)

方向盘和油门随座椅抬高。右手从右侧包住油门杆头偏上的位置，拇指朝杆头顶端。空挡时手腕延续前臂方向，推拉时握点随杆头移动。驾驶回归在靠泊和航行时采样实际骨骼，检查手腕弯曲和手掌贴合。[油门握点](../../game/voyage/instruments/helm_throttle.tscn) · [驾驶动作回归](../../tests/KeeperDeviceControlsTest.cs) · [握柄模型源](../../world/harbour/model_source/bake_helm_lever.mjs)

抓握汽笛配重绳时，左手先在方向盘原握点张开，再沿避开设备的弧线伸手，抵达配重球后合指。松手沿同一路径退回，途中再次按下从当前位置续接。驾驶时复用眼点的物理步加速度，迎浪时骨盆短暂下压，转弯和加减速时胸部随负载侧倾或前后倾。手掌和脚底用原接触点解算，操作面板时减弱惯性姿势。[换握](../../game/PatrolPlayer.HelmGrips.cs) · [坐姿负载](../../game/keeper/KeeperHelmBalance.cs)

油门杆向船首推为前进，向座椅拉为倒车。短按可微调，持续按键逐步推到底。回到中位会经过机械卡位，换向需经过空挡。鼠标拖动实体油门与键盘、手柄共用同一个杆位。首次登船发动机已运行。按实体 **发动机** 键会切断推力并回空挡，船靠惯性滑行。再次启动后可重新推杆。离座、下锚或读档均回空挡。

按住 **Tab** 或手柄 Back 保持当前驾驶视角不变，隐藏系统指针并唤出与[胸前挂钩](runtime.md#胸前挂钩)共享的海事自定义光标。用鼠标左键操作实体按钮，或用右摇杆移动光标并按手柄 A。松开查看键收起自定义光标并返回驾驶。面板接管指针时会松开油门握杆，关面板后可重新握杆。打开面板期间仍可用键盘和手柄调整油门和转舵。海带珐琅与旧黄铜实体面板全部采用图标按键，顶部红色护框离舵键用于离开驾驶位；若甲板落脚位置受阻，驾驶员保持就座。**测深**报出脚下的潮位修正水深，**测向**与 `B` 共用目标选择。平时驾驶，低头可见测向仪，它以船首为零度指示目标相对方位。仪表台中央嵌有向驾驶员微倾的复古黄铜双轴万向节罗经，内含深海青固定刻度盘、重油阻尼红白立体磁针与随船电波动的遮光罩暖色仪表灯，剧烈风浪撞击万向限位时发出轻脆铜碰声，遇磁场异常叠加高频微抖与磁倾偏转；倾角仪与转速、对水航速、电压、燃油及油温表直接反映船的状态。[控制台](../../game/voyage/instruments/HelmPanel.cs) · [船舱仪表](../../game/voyage/instruments/cabin/BoatCabinReadouts.cs) · [船载罗盘](../../game/voyage/instruments/cabin/CabinCompass.cs)

| 设备 | 操作与反馈 |
| --- | --- |
| 雨刮与除雾 | 雨刮键循环关闭、自动、低速和高速。自动模式在小雨中间歇摆动，拍浪打中前窗后会短时提速。除雾开关控制指示灯。 |
| 探照灯 | 用驾驶台实体图标键开关。灯的开关状态与朝向在离座后保留。 |
| 船锚 | 点按左列锚图标控制船首锚机。启用外海仪表后，水听器键在锚键下方。指示灯亮起表示已下锚，锚机运行中会提示状态并防止重复触发。 |
| 舱底泵 | 驾驶台舱底泵实体图标键随舱底积水模拟暂停。 |
| 雾笛 | 向下拉驾驶位左侧的配重绳。船体摇晃或转向时，绳身从上至下依次摆动，拉紧后逐渐伸直。岸壁能产生延迟回声，邻近的海鸥会受惊起飞。 |

测向切换遵循[当前航程允许的岸区](#北海区六岸)，切换提示同步显示呼号与本地化岛名。键盘和手柄给单侧 **108°** 的舵轮施力，鼠标抓舵后可拖动目标角。反打时先减速，再跨过机械虚位带动舵叶。沿船轴的对水速度低至 **0.28 m/s** 时松手留位，升至 **0.36 m/s** 后恢复回正。驾驶视点随座椅移动，衰减约 **65%** 的慢速横摇并保留短促的拍浪。[船舵参数](../../game/voyage/boat/BoatHelmTuning.cs) · [驾驶镜头](../../game/PatrolPlayer.Voyage.cs)

### 船体、水面与听感

船壳和凹入的后甲板由贴合船形的凸多面体组成，共用 Jolt 刚体。左右各四个浮力点采样共享海面，汇总垂向浮力、阻尼和力矩。艇体大幅倾覆时，湿态储备浮力施加自扶正力矩，完全倒扣时也能启动回正。远处船体每半秒更新海况，刚体继续逐步积分。[碰撞烘焙](../../world/harbour/model_source/survey_collision.mjs) · [浮力与自扶正](../../game/voyage/boat/BoatBuoyancy.cs) · [倒扣恢复回归](../../tests/VoyageBoatRecoveryTest.cs)

船首采样柱从对应浮力点向前伸 **2.50 m**，随滑行混合额外前伸最多 **2.55 m**。船尾和两舷的采样柱外伸 **2 m**，每秒最多刷新 **30 次**。船首陡浪预判的水头上限随滑行混合从 **0.70 m** 升至 **0.78 m**。预判按浸水深度淡入，浮力点离水后停止施力，原点迁移保留采样历史。[浮力预判](../../game/voyage/boat/BoatWavePreview.cs)

深水平水无风时，满油门稳定航速约 **12 m/s**，倒车约 **2 m/s**。加速时抬首沉尾，进入滑行后纵倾逐步压平。正式配置启用迎浪阻力与桨盘通气，停用船损、缠藻、舱底积水与发动机临时失灵。[推进与滑行](../../game/voyage/boat/BoatDrive.cs) · [正式配置](../../game/voyage/dynamics/voyage_dynamics.tres) · [迎浪回归](../../tests/SurveyBoatTest.WaterContact.cs)

离开驾驶位的角色在船体原点 **6 米**内时，小艇使用逐物理步的离散碰撞。这样浪面托起船体时，甲板和舱顶能载着角色一起上升。角色进入驾驶位或离开该范围后，船体恢复连续碰撞检测。载人和空船共用浮力参数。[船体碰撞](../../game/voyage/boat/SurveyBoat.cs) · [载人随浪回归](../../tests/SurveyBoatTest.WaterContact.cs)

锚机在右舷前甲板，红灯为下锚，绿灯为收锚。点按确认后，移开准星、走出范围或关闭面板，收放行程仍会完成。船可就地下锚，回旋量随水深从 **0.65 m** 增至 **8 m**。锚泊切断推进、限制水平漂移，并保留升沉和转动。锚张力约束将纠偏速度限制在 **4 m/s**、加速度限制在 **30 m/s²**。[锚机](../../game/voyage/boat/anchor_windlass.tscn) · [锚张力](../../game/voyage/boat/SurveyBoat.cs)

船首、船侧和舷外机分别测深。每个物理步最多 **16 个预测细分**扫描艇体平移与转向的触浅路径，首次触浅后再细化安全边界。渲染水线按刚体插值位姿沿船壳截面裁切。[触浅扫描](../../game/voyage/boat/SurveyBoat.cs) · [船壳水线](../../world/weather/launch_waterline.gdshaderinc)

螺旋桨白水沿桨后的位置、油门和运动方向更新。短段局部白水留在桨后，航迹泡沫和水下气泡存入 **128 米见方、256²** 的随动水面纹理，以不超过 **30 Hz** 输运。旧白水在转弯后留在海图位置，过远或消散时停止更新。船首分水读取相对水速并贡献波纹法线。它沿用共享海面的原有高程和 CPU 水线查询。[尾迹调度](../../game/voyage/boat/BoatWake.cs) · [尾迹实现与回归](../tasks/boat-wake.md)

推进力线低于质心，转弯与横风可产生倾侧。船体横摇突变会短暂反推舵轮，偏航使用经过传动虚位和滞后的舵叶角。网格叠加的视觉微抖由海况、紧张度和高速水压决定，两个抖动分量的周期分别约为 0.34 秒和 0.15 秒。船首拍浪会压低转速并触发船壳低频震动，飞沫命中前窗时会触发自动雨刮。船板和甲板保留退水湿痕，风速加快排干，积盐处的干湿反差较明显。[操纵与拍浪](../tasks/boat-handling.md) · [船体反馈与遥测](../../game/voyage/boat/SurveyBoat.Helm.cs)

夜航启用舷灯、尾灯和暖色灯。棚顶探照灯的主灯束射程 **65 米**，连同固定船首补光一起开关。平静水面保留轻微的水体散射灯斑，浪面在合适的角度反出暖白高光。右舷船尾小绿灯每 **2 秒**亮 **0.35 秒**。启动马达、雨刮换向、泵起转和亮灯共用电气负荷，仪表和舱灯短暂变暗后回亮。[电气负荷](../../game/voyage/boat/equipment/BoatElectrical.cs) · [灯束与岸雾](lighting.md#四类空气与散射效果)

干燥前窗保持通透。迎雨及飞沫在前窗表面产生局部折射和水痕，雨刮按实际转角清扫。棚顶和窗格随船遮挡舱内环境雨，后部敞开。眼位进入雨棚时玩家镜片停止新增雨珠，残迹继续排干。[挡风玻璃](../../game/voyage/boat/windscreen/BoatWindscreen.cs) · [玻璃画面回归](../../tests/BoatWindscreenRender.cs) · [雨棚回归](../../tests/LaunchRainCoverTest.cs)

正常航行时，贴水泡沫、细水束和水珠由两舷独立发出，随浪高、相对水速和风变化。水束大轮廓用带光流和六向受光的序列帧，细水珠继续按弹道运动。越浪飞沫在实际船首、双舷、船尾的舷缘采样，用越缘水高、上升速度与来浪坡度控制卷沫和水雾。喷溅受船壳遮挡，迁移原点时随整片海面平移。[船周破浪](../../game/voyage/boat/BoatBreakingSpray.cs) · [定向受光与图集](../tasks/boat-spray-relight.md)

船首拍浪时，两束水冠各自朝舷外翻卷。[360° 环绕对照](../media/bow-impact-orbit.webp) · [三个典型角度](../media/bow-impact-angles.png)

船壳和甲板下的空间沿烘焙截面裁水。外浪即使高于凹下的后甲板，也要先越过可进水的舷缘。船附近以 **30 Hz** 在 **15×33** 的局部格网推进进水前缘，各入口可先后进水。主海面在前缘到达的甲板上方连续盖过船身。退浪后，甲板材质按保留的浅水量显示薄层反光和下坡流水，薄水排干后留下湿痕。格网跟随船壳，原点迁移保留进水与薄水历史。[甲板进水与退水](../../game/voyage/boat/BoatDeckFlood.cs) · [主海面裁切](../../world/weather/launch_waterline.gdshaderinc)

舱底泵和积水模拟暂停，越过舷缘的甲板水和退水湿痕照常显示。积水和排水由设备回归独立验证。[舱底设备回归](../../tests/BoatEquipmentTest.cs)

船上和海里的镜头共用水线、折射、水下散射、镜片湿膜和浸没音频。共享海面在小艇附近返回含进水前缘的真实水深，近裁面被水面切过时显示半浸没，眼位没入水下后按潜深处理画面和声音。座椅继续负责驾驶，脚下有甲板支撑时继续步行，离船下水则按游泳规则移动。[水深查询](../../world/weather/Ocean.Voyage.cs) · [风雨镜头](storm-effects.md#水线湿膜与玩家风暴镜头)

## 流送、缓存与原点迁移

| 机制 | 就绪与退场规则 |
| --- | --- |
| 近岸分区 | 以 **512 m** 网格索引 `CoastalBounds`，按到矩形的距离选择岸区。当前位置和按速度外推 **12 s** 的位置参与 **512 m** 预读，**256 m** 内装配。WATCH 地形也可按预测位置提前装配。驶离 **640 m** 后撤销 Near 需求，代理接管后卸载。[距离计算](../../world/voyage/VoyageChartIndex.cs) · [流送](../../world/voyage/VoyageStreaming.cs) |
| **72 m** 近岸通行门禁 | 碰撞必须经过物理步，且 Near **地形与设施均已发布可见**。岸区无独立设施场景时以地形为准。LEGACY 等分批挂载时维持代理，已挂入的碰撞仍须等 Near 发布。[场景阶段](../../world/voyage/VoyageSceneSlot.cs) · [门禁回归](../../tests/Wave3AVoyageWorldTest.cs) |
| 近景缓存 | 离岸卸载节点和碰撞。LRU 最多缓存 **6 项**卸载的 Near `PackedScene`，地形和设施分别计项。折返按当时原点实例化。后台最多两份岸区读取，每渲染帧最多处理一次场景装配、挂载批次或卸载。 |
| 六岸 HLOD | 按主相机投影误差选档，超过 **1.5 px** 升档，**1 px** 及以下降档，中远档按 **120 ms** 交接。按 6× 望远镜可能看到的范围预测 Mid 预载。稳定 Near 进入近岸预读区内侧且预测继续留在内侧时，释放隐藏 Mid。Far 仍保有 `ReflectionHull`，供中远代理与交接共用。驶离前先恢复所需代理。[选档](../../world/voyage/IslandHlodState.cs) · [调度](../../world/voyage/VoyageStreaming.Hlod.cs) · [代理烘焙](../../world/voyage/island_hlod/authoring/README.md) |
| WATCH 岸物 | 玩家离岛心超过 **520 m** 时暂停岸物处理，返回 **420 m** 内恢复。驾驶期间岸滩来物保持休眠。[岸物调度](../../game/voyage/StationVoyageDetail.cs) |
| 巨构与礁体 | 按到障碍实际占地的距离计算滞回。代理 **3,000 / 3,200 m** 接入与退场，近景 **760 / 600 / 660 m** 预读、装配与退场，碰撞 **250 / 330 m** 接入与退场（含预测），碎件 **256 / 300 m** 接入与退场。近景分扇区挂载，碰撞需经过物理步。[障碍流送](../../world/voyage/obstacles/VoyageObstacleStreaming.cs) |
| 原点迁移 | 玩家距局部原点达到 **1,024 m** 时，将新原点吸附到 **512 m** 海图网格，对已装配场景、灯光锚点、人艇和海面同步迁移，保留海图位置、波相与尾迹。浅滩岛破网用岛屿局部顶点计算风相，迁移后轮廓保持连续。[坐标变换](../../game/voyage/VoyageFrame.cs) · [破网着色](../../world/voyage/shoal_kit/materials/shoal_torn_net.gdshader) · [图形回归](../../tests/Wave3AVoyageWorldTest.Graphics.cs) |

岸区或障碍资源失败时，准备中的接近点会阻止通行。资源失败可按当前交互绑定重试（默认键盘 `F`、手柄 `X`）。键盘仍用默认交互绑定且 `E` 未另占时，`E` 兼容。菜单回泊也会重新请求所需资源。[交互处理](../../game/voyage/VoyageRuntime.Interaction.cs) · [兼容绑定](../../game/settings/ControlBindingRuntime.cs) · [失败恢复回归](../../tests/VoyageObstacleStreamingRecoveryTest.cs)

## 随玩家移动的海浪细节

航行共享海面随镜头选择分块，船体浮力按物理测点采样，镜头水线用可见三角形。浪尖、波相和残泡历史随海图坐标跨区与迁移。分块、卷浪和白沫的渲染细则见[主海面分块](coast.md#主海面分块)与[外海短浪和残泡](coast.md#航行外海的短浪与残泡)。

| 航行测绘 | 取样与验收 |
| --- | --- |
| CPU 测深 | 按海图测点读取岸区测深、深槽和礁顶高程，再计入潮位与局部外海抬升，供测深仪和触浅扫描。SHOAL 的海床碰撞和测深同源，Wave 3-A 在 **0.60 m** 通航阈值两侧的测点校验误差小于 **3 mm**。[测深查询](../../game/voyage/VoyageRuntime.cs) · [同源校验](../../tests/Wave3AVoyageWorldTest.cs) |
| GPU 测深片 | 距测深片矩形 **192 m** 内选最近一片供近岸海面着色，测深纹理 LRU 最多 **4 张**。[测深分区](../../world/voyage/VoyageShelfSectors.cs) |
| 潮位水线截面 | 岛岸与巨构按指定水位切出湿侧、实体段和接触边，用于挡浪、返波与岸击。SPIT 的残骸 `Col_053` 在平均水位（**0 m**）挡浪，截面越出残骸实体高度后恢复通水。[岛岸水线](../../world/voyage/VoyageIslandWaterline.cs) · [水线与挡浪烘焙](coast.md#编辑与烘焙) |
| WATCH 离线碰撞 | 陆架碰撞直接使用同源烘焙的 **225,792 个三角形**。岩体使用离线烘焙的 **41 个碰撞体 / 292,794 个三角形**，正式场景换入时复用烘焙形状。[陆架场景](../../world/island/window_station/littoral.tscn) · [岩体场景](../../world/island/window_station/window_island.tscn) · [岩体回归](../../tests/Wave3BPackagingTest.cs) |

## 导出预设

`Windows Voyage` 有两层发行闭包。发布时使用与 `watcher.csproj` Godot .NET SDK 匹配的模板，分发同目录的 `watcher.exe`、PCK 和 .NET 数据目录。

| 层级 | 保留与排除 |
| --- | --- |
| PCK 资源 | `export_presets.cfg` 使用 `customized`。保留正式入口、六岸按路径加载的流送资源、烘焙碰撞和指定诊断入口。通过目录规则与 `exclude_filter` 排除原型、Gym、离线烘焙输入和普通测试，`include_filter` 显式纳入动态读取的布局、叙事数据和 Release 油画预设等文件。[导出预设](../../export_presets.cfg) |
| C# 程序集 | `watcher.csproj` 的 `ExportRelease` 排除原型、Gym、编辑期工具和普通测试源码，并显式纳回运行时仍需要的地形和路线类型，以及发行计时、回放与审计脚本。[编译闭包](../../watcher.csproj) |

日常导出直接使用仓库内的烘焙资源。仅在重制 Kittiwake 地形时使用 [bake_kittiwake.mjs](../../world/voyage/authoring/bake_kittiwake.mjs)。该脚本会覆写 `kittiwake_chart.tres`，丢弃 `WaterlineHeightPath` 和 `WaterlineGrid`，重制后须还原水线登记并复核岸区挡浪。

```powershell
& .\tools\export_voyage_release.ps1 -OutputDirectory .godot/voyage-export
```

零着色器、场景和材质变更时，可追加 `-BaselineReleaseDirectory <基线发行包目录> -BaseRef <基线发行包提交>` 来迁移基线的 PCK 缓存。发行首绘、D3D12 缓存捕获和驱动 PSO 复测见[D3D12 着色器烘焙自检](d3d12-shader-baking.md)及[旧岛接近的发行缓存](performance.md#旧岛接近的发行缓存)。

正式空档实际落在 `Offshore`，用 `EvacuationRunTest` 验证开局。`startup-control-timing` 默认断言 `Harbour`，用空档直接运行会报落位不匹配。发行计时要测内港，需提供有效内港档。断言 `--landing=offshore` 需要由隔离发行启动器提供 QPC。审计矩阵的 `release-boot-offshore` 会在这一路径预置外海续航档。测 Release 首次应用包内油画预设时，可在匹配实际落位的计时用例中追加 `--check-release-oil-paint`。[输入探针](../../tests/ReleaseStartupControlTiming.cs) · [发行矩阵](../../tests/playthrough_audit.json) · [隔离启动器](../../tests/run_playthrough_audit.ps1) · [油画预设](oil-paint.md#油画预设)

## 回归

### 引擎脚本与构建验证

先用 `& .\tools\godot.ps1 --headless --import --build-solutions` 导入并构建。开局、船体恢复、存储和发布闭包按下表验证。Wave 3-A 两种模式覆盖各自的断言，需分别运行。

| 验证范围 | 用例与覆盖 |
| --- | --- |
| 开局路径 | `EvacuationRunTest` 覆盖正式空档外海开局及战役，`PlayerPatrol` 覆盖无战役 WATCH 内港。 |
| Wave 1-D | `VoyageBoatRecoveryTest` 校验湿态倒扣回正、锚张力和触浅查询预算。`VoyageResumeContinuationTest` 校验外海续玩、回泊和受阻艇落点。`VoyageStorageRecoveryTest` 校验 v19 字段、指南针迁移、倒扣拒绝、备份与检查点。 |
| Wave 3-A | `Wave3AVoyageWorldTest` 无头核对测深、SPIT 挡浪、烘焙陆架、碰撞发布和 Near 门禁。D3D12 模式检查桥面蒙皮、反射预热和浅滩破网跨原点。 |
| Wave 3-B | `Wave3BPackagingTest` 核对 WATCH 岩体烘焙碰撞、复用和依赖。`verify_export_excludes.ps1` 校验 PCK 资源闭包与 `ExportRelease` 编译项。 |

```powershell
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/EvacuationRunTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/PlayerPatrol.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyageBoatRecoveryTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyageResumeContinuationTest.cs
& .\tools\godot.ps1 --headless --script res://tests/VoyageStorageRecoveryTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/Wave3AVoyageWorldTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 960x540 --audio-driver Dummy --fixed-fps 60 --script res://tests/Wave3AVoyageWorldTest.cs
& .\tools\godot.ps1 --headless --script res://tests/Wave3BPackagingTest.cs
& .\tests\verify_export_excludes.ps1
```

航标、设备、交互和水线专项可独立运行。

```powershell
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyageBuoysTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1280x720 --audio-driver Dummy --fixed-fps 60 --script res://tests/VoyageBuoysTest.cs '--' --render-signals
& .\tools\godot.ps1 --headless --script res://tests/BoatHelmActuationTest.cs
dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj -c Release --filter FullyQualifiedName~HelmDynamicsTests
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/KeeperDeviceControlsTest.cs '--' --helm-only
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/KeeperHelmBalanceTest.cs
& .\tools\godot.ps1 --headless --script res://tests/BoatWindscreenTest.cs
& .\tools\godot.ps1 --headless --script res://tests/LaunchRainCoverTest.cs
& .\tools\godot.ps1 --headless --max-fps 60 --script res://tests/BoatEquipmentTest.cs
& .\tools\godot.ps1 --headless --script res://tests/BoatCabinReadoutsTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyageMagneticInstrumentsTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/KeeperCompassTest.cs
& .\tools\godot.ps1 --headless --script res://tests/LaunchDeckDevicesTest.cs
& .\tools\godot.ps1 --headless --script res://tests/GullDeckPerchTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyageObstacleStreamingRecoveryTest.cs
& .\tools\godot.ps1 --headless --script res://tests/WatchCoastMigrationTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchSavedPatrolTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchVoyageBackupTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchVoyageDeckTest.cs
& .\tools\godot.ps1 --headless --audio-driver Dummy --fixed-fps 60 --script res://tests/PatrolPauseTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchVoyageBackupTest.cs '--' --close-pending
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchVoyageBackupTest.cs '--' --close-future
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyageBoundaryTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyagePatrol.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchPlayerInteractionTest.cs '--' --boarding-only
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchPlayerInteractionTest.cs '--' --windlass-only
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchPlayerInteractionTest.cs '--' --moving-helm-only
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --fixed-fps 24 --script res://tests/VoyagePatrol.cs
& .\tools\godot.ps1 --headless --script res://tests/SurveyBoatTest.cs
& .\tools\godot.ps1 --headless --script res://tests/BoatHullWetnessTest.cs
& .\tools\godot.ps1 --headless --script res://tests/VoyageSeaContinuity.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyageEnvironmentClockTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --script res://tests/VoyageSeaContinuity.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --audio-driver Dummy --script res://tests/BoatWakeTransportTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --audio-driver Dummy --script res://tests/BoatWakeOceanTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --script res://tests/VoyageWaterSurfaceTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --script res://tests/VoyageHullWaterlineTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatWindscreenRender.cs
& .\tools\godot.ps1 --headless --script res://tests/BoatDeckFloodTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 800x450 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatDeckFloodRender.cs -- --capture
& .\tools\godot.ps1 --rendering-driver d3d12 --fixed-fps 30 --script res://tests/LaunchSearchlightRender.cs -- --capture
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatSprayRender.cs '--' '--capture'
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatSprayRender.cs '--' '--bow-orbit'
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1280x720 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatSprayHalfRender.cs
& .\tools\godot.ps1 --headless --script res://world/voyage/authoring/VoyageContentTest.cs
```

### Release 性能复测与回放参数

`release-legacy-departure` 用正式驾驶输入两次跨过旧岛退场距离。每次先确认设施、地形和碰撞已接管，再落在退场线内的航线上向外驶离，检查两个近景场景离树和远景代理恢复。`trace-coast-retirement` 记录 QPC、帧号、出树与销毁耗时。诊断时可追加 `trace-launch-callbacks` 对齐绘制前的回调。 [Release 回放矩阵](../../tests/playthrough_audit.json) · [定向回放](../../tests/VoyageRouteReplay.LegacyDeparture.cs)

`release-legacy-coast-overlap` 在同一进程中先后布置旧双岛与 Kittiwake 的两个航向。每轮在交叠区确认两岛近景同时可见，再用实际驾驶输入驶离，检查身后的设施和地形离树、代理恢复。`VoyageModelPaintRetentionTest` 另测共享材质去重、待还原期间复用和队列清空。 [交叠回放](../../tests/VoyageRouteReplay.LegacyDeparture.cs) · [材质生命周期回归](../../tests/VoyageModelPaintRetentionTest.cs)

航线回放用游戏的模拟摇杆输入表达比例舵量和油门。经过航点时维持最低前进杆位，进泊时按停船条件回到空档。 [回放控制](../../tests/VoyageRouteReplay.cs) · [摇杆输入](../../tests/VoyagePatrol.cs)

外海开关对照使用 `--fullscreen --resolution 2560x1440 -- voyage-replay offshore-probe offshore-pair`。用 `offshore-case=` 选择 `empty`、`glow`、`flotsam`、`fog`、`ice`、`dual`、`whale` 或 `storm-drift`。`offshore-case=storm-drift` 比较空流迹与 **36 条**风暴流迹满载。需要截图时加 `offshore-capture`，用 `WATCHER_OFFSHORE_REPLAY_OUTPUT` 指定绝对输出目录。连续航行可加 `without-offshore-encounters` 关闭外海遭遇和配套仪表。[外海回放](../../tests/VoyageRouteReplay.Offshore.cs) · [风暴来物测点](coast.md#半日潮与风暴来物)

`OffshoreEncountersTest` 用 `offshore-fixture` 回归打捞、读图和落盘，并确认休眠的修船交互不出现，旧船况、缠藻和修补料仍可续档。追加 `storm-drift-only` 可单测风暴来物拾取。[遭遇回归](../../tests/OffshoreEncountersTest.cs)

航标往返回放从 WATCH 港内航迹的第一个转向点驶向共用南侧外港口，随后沿烘焙中心线往返，在岸外低速抛锚。`buoy-dock-probe` 从外港口前的中心线起航，单独复查转向和近岸减速。加 `without-buoys` 关闭航标显示、浮态、碰撞与声源，可在同一海况和画质下比较整段。近景配对可在同一进程以关、开、开、关的顺序测每种标。传入 `buoy-capture` 在 `.godot/buoy-verification/` 保存画面。

```powershell
& .\tools\godot.ps1 --headless --fixed-fps 24 res://tests/voyage_route_replay.tscn '--' buoys-kittiwake round-trip
& .\tools\godot.ps1 --headless --fixed-fps 24 res://tests/voyage_route_replay.tscn '--' buoys-legacy round-trip
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 res://tests/voyage_route_replay.tscn '--' buoy-probe buoys-kittiwake buoy-pair buoy-capture
```

旧岛交接专项 `buoys-legacy legacy-handoff` 从最后一道航门前 1,024 m 驶至门前 400 m。回放从仅显示远景代理开始，记录地形入树和代理隐藏时的采样帧数，到段末断言地形与设施可见且流送已就绪。Windows Voyage 发布包可用 `run_playthrough_audit.ps1 -Id release-legacy-handoff` 采集整帧和绘制耗时。[回放实现](../../tests/VoyageRouteReplay.Buoys.cs) · [发布包采样入口](../../tests/run_playthrough_audit.ps1)

用 Windows Release 和 Forward+ D3D12 原生 1080p 测主岛出港、外海、Kittiwake 进港和折返，分别记录帧时分位数、流送耗时和驻留数量。常规航行预算为 **P95 ≤ 16.7 ms、P99 ≤ 22.2 ms**，启用和首次绘制的整帧峰值 **≤ 33.3 ms**。冷、热缓存与采样口径见[性能复测](performance.md#复测必记口径)。[性能规约](performance-rules.md)

用以下命令启动 Release 回放，把下表开关追加到 `-GameArguments`。[并行验证与导出包启动](../validation.md#并行验证与导出包启动)

```powershell
& .\tools\run_watcher_game.ps1 -Executable .godot/voyage-export/watcher.exe -GameArguments @(
    '--rendering-driver', 'd3d12', '--resolution', '1920x1080', '--', 'voyage-replay'
)
```

| 参数 | 作用 |
| --- | --- |
| `round-trip` / `squall` / `night` | 切换往返航线、暴雨或夜间工况 |
| `probe` / `look-ashore` | 采样出港、深水与新岛岸外固定机位；追加 `look-ashore` 增测港外回望主岛 |
| `release-balanced` | 与 `budget-10ms` 同用，加载设置页定义的平衡档并为回放隔离本地配置 |
| `walk` | 在回放的巡视出生机位横向往返步行 |
| `audit` | 逐帧记录模拟耗时、各回调的主线程分配、进程托管分配、CLR 暂停时间、物理步数和反射遮挡图重建次数 |
| `audio-probe` | 在同一港内机位记录 1×、20× 与 0× 运行时混音。可与 `audit` 和 `squall` 组合，输出 32 位浮点 WAV 与声部数据。见[音频回归](audio.md#回归) |
| `trace-launch-callbacks` | 与 `audit` 同用，记录节点回调、海面分项、合成阶段及原生渲染长间隔。需要引擎内部绘制标签时追加 `--gpu-profile` |
| `limit-60` | 以实际墙钟限制在 60 FPS，复查同一帧率预算下的分配量和 GC 暂停 |
| `without-paint` | 关闭屏幕油画以分离厚涂开销 |
| `native-1440` | 在 Release 中校验根渲染纹理确为 2560×1440、缩放 1.0 和 2× MSAA。与 `--fullscreen --resolution 2560x1440 --disable-vsync` 一起使用 |
| `first-helm` | 从首次操作油门开始记录 10 秒墙钟，在第 5 秒调用雨刮、除雾和探照灯的设备命令，记录首次推力延迟及设备启用窗口峰值 |
| `cost-decisions` | 与 `squall native-1440 audit` 同用，在固定波相与舵位对照七项候选画质。每组保留两轮默认、两轮候选的帧时和截图 |
| `enforce-launch-budget` | 使用隔离的默认设置验证 `native-1440`。搭配 `squall departure-only` 检查整段 P99，搭配 `first-helm` 检查十秒内的整帧峰值。超标时先写结果，再以非零状态退出 |

工作艇改型的独立验收目标为默认画质原生 1440p 下 P99 ≤ 16.67 ms，前十秒及首次设备启用窗口峰值 ≤ 33.33 ms。整段指标写入 `user://voyage-replay-metrics.log`，逐帧数据写入同目录 `voyage-audit-*.csv`。[小艇改型实测](../tasks/launch-overhaul.md) · [原航线实施记录](../tasks/voyage-north-reach.md)
