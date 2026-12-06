# 群岛航行

本页说明从主岛工作艇启航、海图分区流送、原点迁移、随镜头移动的近岸细浪，以及 `Windows Voyage` 导出与性能回放。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [VoyageRuntime](../../game/voyage/VoyageRuntime.cs) · [VoyageStreaming](../../world/voyage/VoyageStreaming.cs) · [Ocean.Voyage](../../world/weather/Ocean.Voyage.cs) · [north_reach.tres](../../world/voyage/north_reach.tres) |
| 主要代码目录 | `game/voyage/` · `world/voyage/` · `world/weather/Ocean.Voyage.cs` · `world/weather/Weather.Voyage.cs` |
| 关联专题 | [巡视与站点](runtime.md) · [海面、海岸与潮池](coast.md) · [性能复测](performance.md) |
| 任务与决策索引 | [群岛航行任务](../tasks/index/runtime.md#群岛航行) · [北海区首条航线实录](../tasks/voyage-north-reach.md) |

## 玩法与航线概况

| 操作 / 流程 | 说明 |
| --- | --- |
| 登船与操船 | 首次巡视从 WATCH 内港木泊道开始，工作艇已下锚。面向码头梯按 `F` 抓梯，`W/S` 上下攀爬。下水后游到船尾任一侧舷梯，从水中爬到甲板。可对准船首锚机点按 `F` 收锚或放锚，也可在驾驶位通过驾驶台实体锚键遥控锚机。到驾驶座按交互键入座。驾驶时按住 `Tab` 调出指针，点按驾驶台顶部的实体离舵键离开驾驶位。驾驶中 `W/S` 连续推拉油门，`A/D` 转舵。 |
| 手柄操作 | `Y` 抓梯，左摇杆前后攀爬。长按 `X` 操作锚机，短按 `X` 在驾驶座入座或离座。左摇杆纵轴推拉油门，横轴转舵。按住查看驾驶台键进入指针模式，右摇杆选取，`A` 操作。 |
| 旧双岛航线 | 旧双岛位于主站西南约 1.4 公里。驾驶时按 `B` 或手柄左肩键切换测向目标，选 `LEGACY` 后沿指针前往原双岛的码头。靠岸后可沿梯登岸步行登塔、过桥和登上副岛瞭望坪。 |
| 首条航线 | 由主岛向南约 1.5 公里到 Kittiwake 岛北岸码头。码头西侧沙岸可游上去，岸上路径通往信号瞭望站。驾驶台无线电测向仪默认指向此航段的目标岛。 |
| 存档与续玩 | WATCH 值班台可消耗存档卡保存。暂停菜单的「保存并退出」与关窗免费保存当前位置。菜单可将守望员和工作艇送回 WATCH 开局位置。续玩先准备落点区域，再恢复驾驶、步行或游泳状态。 |
| 环境与剧情时间 | 航程存档保存模拟岛时、环境秒和浪钟。剧情完成造成的时差以可选的剧情时刻及月相保存。旧档缺少该字段时，剧情时间跟随岛时。进行中的剧情锁由事件进度在读档后重建。[剧情时钟](weather-runtime.md#剧情时钟与天光) |

## 海图边界

北海区 16 × 16 公里海图的四条边均有实体碰撞。镜头进入最后 **40 米**时，能量屏障沿靠近镜头的局部渐显。船身或玩家碰到边界时，涟漪从接触处展开。[碰撞与显示](../../game/voyage/VoyageBoundary.cs) · [屏障材质](../../game/voyage/voyage_boundary.gdshader)

驾驶者接管舵位且船体自由航行时，用船体在海图上的实际平面速度预测首先到达的边。距离该边 **120 米**以内可发出一条 `VoyageBoundary` 自语事件。一次接近最多发出一条，船体与四条边的距离都超过 **180 米**后可再次触发，驶向转角只使用最先到达的一边。通用自语事件按类型累计 **90 秒**有效游玩冷却，暂停冻结计时，原点迁移保留计时与接近状态。事件依次轮转 `voyage-boundary.01`、`voyage-boundary.02`、`voyage-boundary.03`，供后续播放订阅，状态保存在当前会话内。[航行触发](../../game/voyage/VoyageRuntime.Remarks.cs) · [自语事件](../../game/narrative/PlayerRemarks.cs)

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

当前通过 `offshore-encounters` 启用海面玩法。从项目根目录运行 `& .\tools\godot.ps1 '--' offshore-encounters` 即可试航。原生 1440p 的发行对照达到增量门槛后再打开正式启动的默认开关。

`north_reach_hydrography.tres` 标定锋面、背流、深槽、寒流和露礁。WATCH 至 Kittiwake 东侧有少量可绕行的来物和夜光，其他遭遇主要在两条航线之外。选点避开口门、航线中心线两侧 80 米、各航标和码头附近。来物检查整段漂移范围，雾团和冰排在用完选址预留的漂移距离时淡出。深槽的测深随地理位置变化。鲸影、海豹和荧光都是现场观察线索，净空依测深和航标判断。

| 遭遇 | 现场操作 |
| --- | --- |
| 藻毯 | 深绿褐叶带压低经过的短浪。 |
| 漂木与半沉箱角 | 箱角有实体碰撞。低速靠船头可用挠钩收回漂木和箱边木衬。 |
| 无主挂筒 | 近扫浮子的浅色环，离舵到甲板用实体挠钩对准提环，提起后在船上打开。手绘航标补丁收进驾驶台海图夹。 |
| 雾团与荧光带 | 预判雾缘，决定绕行或对着实体罗盘穿行。夜里观察尾迹和确实破碎的浪缘发光，必要时用远光复查。 |
| 碎冰、鲸影与海豹 | 怠速推开薄冰，绕开厚冰。可慢靠钩一块冰样至甲板。空挡且相对水速不超过 0.7 m/s 时可用驾驶台左列底部的水听器键下放探头，给油或离座会收起。海豹随潮浪、推进和距离改变行为。 |

正式航行暂时停用船况损耗、船况限速、检修和缠藻。硬碰撞仍直接改变船体运动并触发撞击反馈。旧档中的船况、缠藻值与修补料可继续读写。独立船体回归可启用这些规则。[正式配置](../../game/voyage/VoyageRuntime.cs) · [船体回归](../../tests/SurveyBoatTest.cs)

`StormFlotsamManager` 更新艇周 3×3 个 512 米格，60 米升格、75 米退格，近景最多 10 个对象。`SeaPhenomenonDirector` 在航行时每 15 个环境秒检查前向扇区，最多同场一个大型奇观和一个生态／光学奇观。两者通过 `VoyageFrame` 共享海图坐标与原点迁移。

## 海面随机漩涡

正式航行默认在深水海域与宽阔岛间峡道随机生成小（直径 16–26 m、深 1.8–3.2 m）、中（38–60 m、深 4.8–7.8 m）、大（85–130 m、深 11–17 m）、超大（180–280 m、深 20–30 m）四档平缓深漏斗漩涡及偶发漩涡群，岸上步行与登灯塔俯瞰时亦可偶见。所有尺度的选址统一避开岛屿岸线、码头泊位、巨构与礁石模型，并校验各档最小海图水深与玩家安全退让距；异常静海下自动加速平息并暂停生成。[配置资源](../../world/weather/whirlpool/voyage_whirlpools.tres) · [选址校验](../../game/voyage/whirlpools/WhirlpoolPlacement.cs) · [航行调度](../../game/voyage/whirlpools/VoyageWhirlpoolDirector.cs)

漩涡切向与向心流场直接叠加到共享海面漂移。小/中涡可操控脱出，大/超大涡需顺切向全速外切。跌入大/超大涡眼核心会触发船体剧烈倾侧打转、甲板越浪和拍击反馈。持续困在深核后会触发有界切向甩出脉冲避免软锁。游泳落水者被吸入深核后受向下抽吸转入潜泳并持续扣血。大/超大漩涡附带单批次旋转水雾气幕（远距可读且打湿前窗/镜头）、单批次涡缘旋转碎物与 3D 空间轰鸣/水听器深层脉动声场，画质档按渲染比例自适应缩放次级实例。反引号调试控制台「海况 → 海面漩涡」提供四档及漩涡群瞄准生成、清除、自动开关、参数倍率与力场辅助环。Release 1080p 配对复测入口为 `voyage-replay whirlpool-probe whirlpool-pair audit`。[视觉批次](../../game/voyage/whirlpools/VoyageWhirlpoolVisuals.cs) · [空间声场](../../game/voyage/whirlpools/VoyageWhirlpoolAudio.cs) · [调试面板](../../game/debug/DebugSeaPanel.Whirlpools.cs) · [Release 复测入口](../../tests/VoyageRouteReplay.Whirlpools.cs)

## 航行浪态与疯狗浪

正式航行通过可插拔的[海面模块接口](../../game/voyage/dynamics/IVoyageSeaModule.cs)与[操船修正接口](../../game/voyage/dynamics/IBoatHandlingModifier.cs)挂载浪面油门节奏与不定时横袭大涌／疯狗浪，由[总配置资源](../../game/voyage/dynamics/voyage_dynamics.tres)与[航行装配](../../game/voyage/dynamics/VoyageRuntime.Dynamics.cs)统一管理。后续增删航行机制只需注册或移除模块实现，或通过配置开关与 `without-voyage-dynamics` 命令行参数整体关闭，不影响核心船体与海面主循环。[操船接入](../../game/voyage/boat/SurveyBoat.Handling.cs)

- **浪面油门节奏（迎浪斜切与顺浪骑浪）**：复用水线浮力已采样的八点坡度（零额外海面查询），实时求解迎浪顶撞阻力、28°–55° 斜切破浪减阻、顺浪背坡骑浪加速（滑行上限 16.2 m/s）与横浪有界横倾／偏航力矩（严格限幅，不会失控倾覆）。骑浪时叠加油门水流冲刷声与受舒适设置约束的轻微视野延伸，顶撞强浪头时触发舵盘震冲与前窗泼水。[领域求解](../../architecture/Watcher.Domain/Voyage/WaveRhythmSolver.cs) · [运行时修正器](../../game/voyage/dynamics/WaveRhythmModifier.cs) · [节奏配置](../../game/voyage/dynamics/wave_rhythm.tres)
- **不定时横袭大涌与疯狗浪**：在航行前方外海深水随机生成三档非正弦陡峭浪墙（横涌 `CrossSwell`、疯狗浪 `FreakWave`、巨型浪墙 `MonsterWall`，自然上限 2 槽），具备陡峭前壁、长可骑乘后坡、先行深谷、双谐波弯曲浪脊、起伏子峰与单脊有机锯齿，并放大叠乘的四带 FFT 风浪。渲染复用海面已有噪声纹理绘制撕裂白沫与深海翠蓝透光，另以单个 `MultiMesh` 批次（最多 220 簇、零纹理）沿浪脊抛洒翻卷水沫与飞溅水滴，配合 3D 空间浪墙轰鸣与近距破浪嘶鸣声场。选址自动避开泊位、岛岸、巨构礁险与浅滩，逼近岸线或异常静海时提前平息；瞬态现象不写入第 19 版存档。反引号调试控制台「海况 → 航行浪态与疯狗浪」提供开关、实时读数、四类定向生成与参数倍率；Release 1080p 配对复测入口为 `voyage-replay rogue-wave-probe rogue-wave-pair audit`。[解析浪场](../../architecture/Watcher.Domain/Voyage/RogueWaveField.cs) · [疯狗浪配置](../../world/weather/rogue_wave/voyage_rogue_waves.tres) · [航行调度](../../game/voyage/rogue_waves/VoyageRogueWaveDirector.cs) · [飞沫批次](../../game/voyage/rogue_waves/VoyageRogueWaveVisuals.cs) · [空间声场](../../game/voyage/rogue_waves/VoyageRogueWaveAudio.cs) · [调试面板](../../game/debug/DebugSeaPanel.Dynamics.cs) · [功能回归](../../tests/VoyageDynamicsTest.cs) · [Release 复测入口](../../tests/VoyageRouteReplay.Dynamics.cs)
- **深海巨兽与 360° 环形巨浪**：通过同一 `IVoyageSeaModule` 挂载 38 米级写实深海抹香鲸×苍龙感巨兽生态与三槽解析 360° 环形巨浪场（`RingWaveField`）。灯塔尚未点亮时系统保持休眠（0 只）；灯塔点亮瞬间（`BeaconIgnitionStruck` / `evac.tower-awake`）立即在外海深水唤醒第 1 只巨兽并触发一次启幕远景跃海。随后期进度（离岛数据核心、撤离回航、时长与风暴强度）活跃数量从 **1 只递增至 3 只**，跃海与攻击频率同步提升并严格封顶（单只冷却硬下限 16 秒、多兽全局错峰硬下限 9.5 秒）。视觉采用 **16 节程序化关节平滑软体脊柱 + GPU Catmull-Rom 样条蒙皮 + Bishop 平行输运标架**，搭配逐节软组织水线压缩回弹与胸鳍／新月尾鳍流体弹性滞后，在跃海重砸（自然抛物线彩虹拱跃 → 落水 26 米水柱王冠与 360° 立体环形巨浪墙）、巨尾拍海（定向疯狗浪）、气泡网潜旋（瞬态漩涡）、破浪冲锋掠袭与船底潜行（测深仪报浅水假海底）中呈现完整物理与感官压迫；支持棚顶探照灯持续直射打断、雾笛近距偏转与浅滩（< 14 米）／泊位安全脱战。音频提供八个即插即用实录槽位及缺省合成兜底。反引号调试控制台「海况 → 深海巨兽」提供状态读数、自动与灯塔绕过开关、1–3 只数量覆盖、五类动作定向召唤与倍率调节；Release 1080p 配对复测入口为 `voyage-replay leviathan-probe leviathan-pair audit`。[环形浪场](../../architecture/Watcher.Domain/Voyage/RingWaveField.cs) · [巨兽领域模拟](../../architecture/Watcher.Domain/Voyage/LeviathanSimulation.cs) · [软体脊柱](../../game/voyage/leviathan/LeviathanSoftBodySpine.cs) · [巨兽配置](../../game/voyage/leviathan/voyage_leviathan.tres) · [航行调度](../../game/voyage/leviathan/VoyageLeviathanDirector.cs) · [视觉与水花](../../game/voyage/leviathan/VoyageLeviathanVisuals.cs) · [空间声场与寻音清单](../../game/voyage/leviathan/audio/README.md) · [调试面板](../../game/debug/DebugSeaPanel.Leviathan.cs) · [功能回归](../../tests/VoyageLeviathanTest.cs) · [Release 复测入口](../../tests/VoyageRouteReplay.Leviathan.cs)
- **夜间／黑暴荧光浮游带（蓝眼泪）**：通过同一 `IVoyageSeaModule` 默认启用，在北海区 7 条主要航道与潮带（含 WATCH 至基蒂韦克／旧双岛／浅潮沙嘴航道、锋前磁异常南带、钻井平台西航道及自由巡航东北／北向潮带）按观察点自动选带、带 45 m 滞回与 1.2 s 淡入淡出切换，无需开启完整 `offshore-encounters`（开启完整外海奇观模式时自动让渡槽位以防冲突）。仅在天文夜暗或终局云墙暗暴下显现，白天和远离潮带时自动清零零开销；着色器 [bioluminescence_optics.gdshaderinc](../../world/weather/bioluminescence_optics.gdshaderinc) 复用海面已有 `breakup` 与 `wind_sea_detail` 纹理，分层表现域扭曲兰缪尔洋流浮游带、受菲涅尔透射调制的水下幽蓝散射底光、软羽化浪脊与船尾迹电光蓝青细脉络及近景微星点闪烁，且不失效 CPU 水线缓存。反引号调试控制台「海况 → 荧光浮游带」支持开关、无视昼夜预览、前方固定生成、恢复自动与亮度倍率调节。[领域目录与选带](../../architecture/Watcher.Domain/Voyage/BioluminescenceField.cs) · [航行调度](../../game/voyage/bioluminescence/VoyageBioluminescenceDirector.cs) · [调试面板](../../game/debug/DebugSeaPanel.Bioluminescence.cs) · [功能与视觉回归](../../tests/VoyageBioluminescenceTest.cs)

## 北海区巨构与礁险

北海区固定布局有五型巨构各两座和四类礁群各三处。沿 Kittiwake 航线能看到钻井平台，沿 LEGACY 航线能看到混凝土堡垒。现有航标走廊可正常往返，驶离主航线后可穿过平台腿间、进入堡垒背浪侧、沿断桥辨向、穿静态坝口或绕过倾覆船身。主航道按 24 m 宽、低潮水深至少 1.2 m 校验。[布局资源](../../world/voyage/obstacles/layout/north_reach_obstacles.tres)

玄武岩拱门留有可穿行净空。呼吸暗礁露出前会出现浅色水和白水，另留可往返的深槽。黑礁通过磁场服务使船载与手持指南针产生方位偏移、向下磁倾和高频微抖，也会令测向仪失锁、手持电台试音带沙声。强极光磁暴与异常静海接入同一服务。双闪险区标和雾钟提供方向。喷孔先低鸣再喷发，外侧水束有偏心冲量，极强喷发可以把艇抬离水面。触浅仍约束船体的位移和转角。临时推进失灵暂停，旧档里的失灵阶段随存档保留。[磁场服务](../../world/magnetic/MagneticFieldService.cs) · [艇体冲量](../../game/voyage/boat/SurveyBoat.Hazards.cs) · [礁石与测深](../../world/voyage/obstacles/reefs/VoyageReefKit.cs)

离线烘焙按 2,048 m 宏格先选巨构，再按 512 m 分区选礁群。固定检查 64 个种子，发行通过校验的一张。稳定位置和种子用于复现水线与碎件。验证输出位于 `.godot/north-reach-obstacles/`，含俯视图、两条航线的接近范围和候选原因。[离线烘焙入口](../../world/voyage/obstacles/layout/authoring/BakeNorthReachObstacles.cs)

远处以轮廓代理保留地标，接近时换入实体装配并注册船体碰撞。进入 256 m 的碎件范围后加载漂木、险区标和贴附礁面的海藻。海鸟停在险区标的固定顶盖上，会在近距离接近时沿标杆朝外的方向飞离。[障碍流送](../../world/voyage/obstacles/VoyageObstacleStreaming.cs) · [礁区碎件](../../world/voyage/obstacles/VoyageObstacleDetails.cs)

平台腿、堡垒柱、桥墩、坝墙和倾覆船共用从各自近景网格烘焙的入水截面。坝口和柱间开水随潮位保留。接近时可看见拍浪、贴边泡沫和沿模型排干的湿痕。远近模型按同一潮位着色，倒影随可见模型切换。[海面交互](coast.md#编辑与烘焙)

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

格式 14 记录当期风暴、领取、船况、材料、缠藻、已发现线索和正式天气阶段。格式 15 还记录发动机临时失灵的恢复阶段和剩余时长。格式 16 保存守望员装备、胸钩、锈箱开合和掉落物，同时沿用原版的船载设备、值班簿和甲板落脚点。格式 17 保存外海丘峦的当前天气强度，可同时保存守望员装备。格式 18 在同一快照中加入存档卡和补给箱状态。独立版本使用格式 16 保存丘峦天气强度和使用格式 17 保存补给状态的档案仍可读取。旧档缺少守望员状态时采用开局装备和完好的锈箱。

四件箱内物资各有独立身份。手、挂具、胸钩、箱内和掉落状态随档保存，提灯灯态与望远镜滤镜一并恢复。掉落物在玩家或工作艇 60 米内恢复模拟，两者都离开 75 米后冻结在海图位置，折返时恢复浮力和碰撞。稳定落在甲板上的物资使用艇体局部坐标记录。[物资续档回归](../../tests/KeeperSalvageVoyageTest.cs)

锚泊航程使用 `user://voyage-anchor-<航标修订>-<障碍修订>.json` 和同名 `.bak`。初次进入该存档槽从 WATCH 开局。旧系缆档保存在原路径。锚泊保存船的实际位置、锚点、回旋范围与船况，续玩恢复原处的艇姿和运动。[文件读写](../../game/voyage/persistence/VoyageStorage.cs)

继续游玩时的手动保存由 WATCH 值班台打卡机完成。新航程与旧档迁移带两张卡，打卡将扣卡后的余额和航程快照一起写入，写入失败保留卡片与原有存档。退出保存免费，从当前位置续航。航程尚未落位或写入失败时，退出对话框可重试、取消或明确不保存并退出。补给箱耐久、已结算的掉落和领取状态归入同一快照，随海岸流送重新装配。指定箱在同一航程中只结算一次。[打卡入口](../../game/voyage/VoyageRuntime.PunchClock.cs) · [退出流程](../../game/Main.VoyageExit.cs) · [补给状态](../../game/voyage/persistence/VoyageSupplyState.cs)

第 19 版保存角色生命值和正式天气过程，并在同一原子保存中兼容续玩快照和检查点快照字段；环境段可选保存开启持久化的剧情磁场覆盖（`MagneticOverrides`）。旧版 v16–v19 档案若缺少手持指南针，读档迁移时自动补放至右外侧胸钩或首个可用挂位/槽位。撤离战役的每次音乐转阶段（灯塔唤醒入阶段 2、风暴逼近/两枚数据入阶段 3、三枚数据返航入阶段 4、断电入阶段 5、进入自由巡航及自由巡航天气音乐换段）会自动免费写入检查点（不消耗存档卡），成功打卡也会更新续玩与检查点两者，免费退出只更新续玩。另一会话更新检查点后，旧会话的写入会保留已有存档与卡片余额，重新打开航程可继续。新航程先用开场内存检查点（冷开局不提前落盘）。旧档缺少血量时按满血恢复。守望员生命归零倒地并闭眼后，配乐继续循环不中断，场景内按最近检查点满血重生（含天气、云墙、日志、补给与艇位），落点受阻时先回退安全泊位或弹出重试；倒地期间关闭窗口保留已有存档，手动选择「重新开始」才会清空存档并经 `startup.tscn` 从头重开。[存档格式](../../game/voyage/persistence/VoyageStorage.KeeperCheckpoint.cs) · [航程恢复](../../game/voyage/VoyageRuntime.Persistence.cs)

调查记录随当前航程保存来源、事实 ID 与剧情时间。返回 WATCH 保留已确认的记录，续档不重放发现批注。[航程快照读写](../../game/voyage/persistence/VoyageStorage.cs) · [值班簿](../../game/ui/story/WatchLogbook.cs)

装配和碰撞注册完成后才尝试落位。甲板上的脚点记录在船体局部坐标中，续玩用恢复后的艇姿转换，再检查支撑和站立净空。原落点受阻时尝试在 WATCH 开局位置恢复，保留时间、天气、船况和调查记录。WATCH 落点也受阻时仍可移开障碍后重试。落位、入离舵和攀梯完成后可保存。[落位流程](../../game/voyage/VoyageRuntime.Persistence.cs) · [甲板回归](../../tests/WatchVoyageDeckTest.cs)

回泊、续玩、登上甲板和踏回 WATCH 码头时，净空按落位后恢复的站姿胶囊检查。查询时将胶囊相对脚点抬高 0.10 米，以避开支撑面。低顶阻挡回泊时，玩家与小艇留在原处，移开障碍后可重试。[站姿净空](../../game/locomotion/PatrolGroundMotor.cs) · [蹲姿回泊回归](../../tests/PatrolPauseTest.Recovery.cs)

保存时在同目录写入并刷盘，再原子替换主档。写入锁内重新校验主档和将要轮换的备份。可恢复的主档可轮换成备份。从备份恢复且主档仍失效时，下一次保存保留备份。通过格式和结构校验但与当前航程内容不兼容的档案，在覆盖之前会将原始字节刷盘到同目录的 `<主档名>.incompatible-<SHA256>`。内容相同复用归档，归档失败则停止保存，主档和备份原样保留。未来版本和版本未知的超限主档受写入保护，玩家可以明确不保存并退出。读档和备份选择共用浪钟的 FFT 索引上限及环境动画秒数范围，浪钟按双精度秒数读写。[文件读写](../../game/voyage/persistence/VoyageStorage.cs) · [归档和失败回归](../../tests/VoyageStorageRecoveryTest.cs)

船载快照保存发动机、雨刮、除雾、探照灯、舱底积水、燃油和油温。暂停的船况、缠藻、舱底积水和临时失灵状态只随存档读写。自由航行和锚泊保留船体姿态、线速度和角速度，续玩时油门回空挡。[快照与设备字段](../../game/voyage/persistence/VoyageSnapshot.cs)

## 制作与装配

| 内容 | 编辑入口 |
| --- | --- |
| 海图范围、岛岸坐标和航道进近点 | [north_reach.tres](../../world/voyage/north_reach.tres)。同一坐标用于渲染、寻址、测深、碰撞和存档。海图 X 朝东，Z 朝南。旧双岛从归档测深图读取靠岸水深。Kittiwake 烘焙器更新独立的岛区资源，航线登记由海图清单维护。 |
| 岛体、岸线和信号站 | 近场地形与碰撞、设施、远景代理分开发布。使用 [Kittiwake 烘焙脚本](../../world/voyage/authoring/bake_kittiwake.mjs) 生成划分后的岛体网格。 |
| 船体与驾驶 | [小艇场景](../../game/voyage/boat/survey_boat.tscn) 保存驾驶席、甲板、船梯和仪表安装位置。[SurveyBoat](../../game/voyage/boat/SurveyBoat.cs) 将操船力与浮力交给 Jolt 刚体，[BoatDrive](../../game/voyage/boat/BoatDrive.cs) 保存操船参数。 |
| 工作艇与两岸栈桥模型 | 在仓库根目录运行 `node world/harbour/model_source/bake_voyage.mjs` 重新烘焙。[船体线型](../../world/harbour/model_source/survey_launch.mjs)、[驾驶棚与舷外机](../../world/harbour/model_source/survey_wheelhouse.mjs)、[栈桥木作与系泊件](../../world/harbour/model_source/timber_landing.mjs) 可分别调整。木板顺纹、节疤和磨损由[栈桥木材质](../../world/voyage/island/jetty_timber.gdshader)控制。 |
| 正式场景装配 | [VoyageRuntime](../../game/voyage/VoyageRuntime.cs) 管理小艇、玩家、场景原点和交互。`VoyageStreaming` 每帧最多推进一个分区装配阶段，后台最多两份读取。 |
| 水面 | [Ocean.Voyage](../../world/weather/Ocean.Voyage.cs) 启用共享海面。主岛继续用完整海岸测绘和潮池求解；Kittiwake 使用局部测深、潮位与近岸泡沫。 |

[改型前的工作艇靠泊主岛南岸栈桥](../media/survey-launch-at-berth.webp)

巡检艇船壳长 **7.60 米**，护舷处最宽 **3.15 米**。船舷从水线以上向外展开，硬顶最高处高出设计水线 **3.41 米**。左舷的 **1.48 × 0.64 米**平顶置物台位于船梯前方，左右舷梯的内侧都留有登船空间。宽 **1.62 米**的玻璃前窗居中对着驾驶位，上沿贴近棚顶，雨刷停在左侧。右侧窗框向内收，舷侧通道沿护栏接到前甲板坡道。WATCH 开局锚点比原靠船位置向水面外侧移动 **1.55 米**，让船梯在船体回旋时仍避开栈桥与护舷。

### 驾驶台

三岛码头梯和两侧船梯使用通用 `PatrolLadder`。抓梯后 `W/S` 攀爬，手脚跟随梯档。水面交接随潮位，船梯的脚点跟随船体，跨舷两段均检查净空。坐下和离座使用船体局部动作，动作结束后恢复推进和步行。[攀爬](../../game/locomotion/PatrolClimb.cs) · [驾驶动作](../../game/keeper/KeeperBoatTransfer.cs) · [正式交互回归](../../tests/WatchPlayerInteractionTest.cs)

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
| 船锚 | 左列底部船锚图标键联动船首锚机收放锚，指示灯亮起表示已下锚，动作中提示收放状态并防止重复触发。 |
| 舱底泵 | 驾驶台舱底泵实体图标键随舱底积水模拟暂停。 |
| 雾笛 | 向下拉驾驶位左侧的配重绳。船体摇晃或转向时，绳身从上至下依次摆动，拉紧后逐渐伸直。岸壁能产生延迟回声，邻近的海鸥会受惊起飞。 |

主岛出港时测向仪默认指向 `KITTIWAKE`，可按 `B` 或驾驶台「测向」键轮换目标并同步在底部提示中显示呼号与当前语言岛名。撤离战役（Act 0–4）期间仅轮换主岛与三座任务离岛（`WATCH / KITTIWAKE / LEGACY / SPIT`）并标注已采集站点，进入自由巡航（`FreeRoam`）或非撤离模式后开放全海图全部 6 座岛（含 `WRACK / SHOAL`）。键盘和手柄对单侧 108° 的轮盘施力，鼠标抓舵后拖动轮盘目标角。反打时轮盘先减速，再跨过机械虚位带动舵叶。沿船轴的对水速度低至 0.28 m/s 时松手留位，升至 0.36 m/s 后恢复回正。驾驶视点随座椅移动，衰减约 65% 的慢速横摇，保留短促的拍浪。减弱运动模式会关闭发力微倾。离座后恢复步行镜头。[船舵力学规格](../tasks/helm-dynamics-spec.md) · [改型前的驾驶位画面](../media/survey-launch-helm.webp)

### 船体、水面与听感

船壳和凹入的后甲板由贴合船形的凸多面体组成，共用一个 Jolt 刚体。烘焙从同一套船壳截面生成水线裁切数据和左右各四个浮力采样点。近处逐物理步查询各点浪高，按浸水量和垂向阻力计算浮力，合并为一次施力和一次施加力矩。浸水超过设计吃水时启用附加浮力和阻尼，让船更快抬上浪峰并抑制回弹。远处船体每半秒更新一次共用海况，各物理步继续积分。刚体的三轴转动惯量按改型前的实测值折算，使加宽后的甲板碰撞保持原有随浪响应。锚泊约束水平漂移，保留随浪升沉、横摇和纵倾。[碰撞烘焙](../../world/harbour/model_source/survey_collision.mjs) · [浮力](../../game/voyage/boat/BoatBuoyancy.cs)

船首前方 **2.5 米**、船尾和两舷外各 **2 米**处设有采样柱，距离从对应的浮力点算起，每秒最多更新 **30 次**。船内外水位在同一物理步比较，用高度差和变化方向识别来浪。普通波动沿用平滑的水位预判。当前方陡坡逼近时，船首预判最多计入 **0.70 米**水头，八个浮力点的阻尼逐步转为按该点相对浪面的垂向速度计算。这样船首驶上浪坡时，上升的水面能及时托起船首。预判修正随浸水深度淡入，浮力点离水即停止施力。横摇阻尼强于纵倾，升沉和倾斜由 Jolt 积分。重新放置或转入远距采样时清除历史，原点迁移保留浪相与采样历史。[浮力计算](../../game/voyage/boat/BoatBuoyancy.cs) · [船外浪高预判](../../game/voyage/boat/BoatWavePreview.cs)

深水平水无风时，满油门稳定航速约 **12 m/s**，倒车约 **2 m/s**。中段加速时船首抬起、船尾下沉，进入滑行后纵倾逐步压平。正式航行用对水速度计算船体水阻，波浪继续通过海面位移、浮力和拍浪作用于船体。附加迎浪阻力和桨盘通气暂时停用。独立迎浪回归启用原有阻力，覆盖 **6.25** 和 **12 m/s**，检查越过 **3.2 米**陡浪时的干舷、倾角、最低前进速度、离水与回稳。[推进与滑行](../../game/voyage/boat/BoatDrive.cs) · [迎浪回归](../../tests/SurveyBoatTest.WaterContact.cs)

离开驾驶位的角色在船体原点 **6 米**内时，小艇使用逐物理步的离散碰撞。这样浪面托起船体时，甲板和舱顶能载着角色一起上升。角色进入驾驶位或离开该范围后，船体恢复连续碰撞检测。载人和空船共用浮力参数。[船体碰撞](../../game/voyage/boat/SurveyBoat.cs) · [载人随浪回归](../../tests/SurveyBoatTest.WaterContact.cs)

锚机安装在右舷前甲板。红灯表示锚已放下，绿灯表示锚已收回。无论是前甲板点按 `F` 还是驾驶台点按锚图标键，确认后链轮、链节及锚都会自行走完约 1.25 秒的行程，移开准星、走出范围或关闭面板后动作仍会完成。船在任意水域就地下锚，浅水回旋约 0.65 米，深水逐步增至 8 米。锚泊限制水平漂移并切断推进，艇体仍随浪升沉和转动。[锚机](../../game/voyage/boat/anchor_windlass.tscn) · [锚泊规则](../../game/voyage/boat/SurveyBoat.cs)

船首、船侧和舷外机分别测深，依照当前位置和预测轨迹限制触浅。渲染使用刚体插值位姿计算水线，海面在船壳接触处保留少量重叠，并沿随浪移动的外缘生成断续泡沫。[船壳水线](../../world/weather/launch_waterline.gdshaderinc)

螺旋桨白水沿桨后的位置、油门和运动方向更新。短段局部白水留在桨后，航迹泡沫和水下气泡存入 **128 米见方、256²** 的随动水面纹理，以不超过 **30 Hz** 输运。旧白水在转弯后留在海图位置，过远或消散时停止更新。船首分水读取相对水速并贡献波纹法线。它沿用共享海面的原有高程和 CPU 水线查询。[尾迹调度](../../game/voyage/boat/BoatWake.cs) · [尾迹实现与回归](../tasks/boat-wake.md)

推进力线低于质心，转弯与横风可产生倾侧。船体横摇突变会短暂反推舵轮，偏航使用经过传动虚位和滞后的舵叶角。网格叠加的视觉微抖由海况、紧张度和高速水压决定，两个抖动分量的周期分别约为 0.34 秒和 0.15 秒。船首拍浪会压低转速并触发船壳低频震动，飞沫命中前窗时会触发自动雨刮。船板和甲板保留退水湿痕，风速加快排干，积盐处的干湿反差较明显。[操纵与拍浪](../tasks/boat-handling.md) · [船体反馈与遥测](../../game/voyage/boat/SurveyBoat.Helm.cs)

夜航启用舷灯、尾灯和暖色灯。棚顶探照灯的主灯束射程 **65 米**，连同固定船首补光一起开关。平静水面保留轻微的水体散射灯斑，浪面在合适的角度反出暖白高光。右舷船尾小绿灯每 **2 秒**亮 **0.35 秒**。启动马达、雨刮换向、泵起转和亮灯共用电气负荷，仪表和舱灯短暂变暗后回亮。[电气负荷](../../game/voyage/boat/equipment/BoatElectrical.cs) · [灯束与岸雾](lighting.md#四类空气与散射效果)

干燥前窗保持通透。迎雨及飞沫在前窗表面产生局部折射和水痕，雨刮按实际转角清扫。棚顶和窗格随船遮挡舱内环境雨，后部敞开。眼位进入雨棚时玩家镜片停止新增雨珠，残迹继续排干。[挡风玻璃](../../game/voyage/boat/windscreen/BoatWindscreen.cs) · [玻璃画面回归](../../tests/BoatWindscreenRender.cs) · [雨棚回归](../../tests/LaunchRainCoverTest.cs)

正常航行时，贴水泡沫、细水束和水珠由两舷独立发出，随浪高、相对水速和风变化。水束大轮廓用带光流和六向受光的序列帧，细水珠继续按弹道运动。越浪飞沫在实际船首、双舷、船尾的舷缘采样，用越缘水高、上升速度与来浪坡度控制卷沫和水雾。喷溅受船壳遮挡，迁移原点时随整片海面平移。[船周破浪](../../game/voyage/boat/BoatBreakingSpray.cs) · [定向受光与图集](../tasks/boat-spray-relight.md)

船首拍浪时，两束水冠各自朝舷外翻卷。根部沿拍浪弹道运动，水片中段向船首鼓出，迎向镜头的水平偏转从根部到浪尖逐渐增加，上限约 14°。环绕对照冻结同一次拍浪，每转 5° 用同一对实例绘制新旧形状。[360° 环绕对照](../media/bow-impact-orbit.webp) · [三个典型角度](../media/bow-impact-angles.png)

船壳和甲板下的空间沿烘焙截面裁水。外浪即使高于凹下的后甲板，也要先越过可进水的舷缘。船附近以 **30 Hz** 在 **15×33** 的局部格网推进进水前缘，各入口可先后进水。主海面在前缘到达的甲板上方连续盖过船身。退浪后，甲板材质按保留的浅水量显示薄层反光和下坡流水，薄水排干后留下湿痕。格网跟随船壳，原点迁移保留进水与薄水历史。[甲板进水与退水](../../game/voyage/boat/BoatDeckFlood.cs) · [主海面裁切](../../world/weather/launch_waterline.gdshaderinc)

正式航行暂停舱底积水、配重和排水模拟。越过舷缘的甲板水和退水湿痕照常显示。舱底固定件按原材质烘焙成一个网格。设备回归独立测试积水和排水。[固定件烘焙](../../game/voyage/boat/equipment/bake_bilge_hardware.gd) · [舱底设备回归](../../tests/BoatEquipmentTest.cs)

船上和海里的镜头共用水线、折射、水下散射、镜片湿膜和浸没音频。共享海面在小艇附近返回含进水前缘的真实水深，近裁面被水面切过时显示半浸没，眼位没入水下后按潜深处理画面和声音。座椅继续负责驾驶，脚下有甲板支撑时继续步行，离船下水则按游泳规则移动。[水深查询](../../world/weather/Ocean.Voyage.cs) · [风雨镜头](storm-effects.md#水线湿膜与玩家风暴镜头)

## 流送、缓存与原点迁移

| 机制 | 运行规则与数值边界 |
| --- | --- |
| 近岸分区流送 | 海图以 512 米格登记靠岸内容。流送器结合当前与预测位置，按海岸边界距离在 **512 m 内预读、256 m 内装配、640 m 外释放**；近岸碰撞需完成一个物理步才算就绪。 |
| 岛屿代理流送 | WATCH、LEGACY 和 Kittiwake 共用近景、中景和远景。地平线候选每移动 256 米重选一次，最多保留 12 座岛的远景代理。船位和预测位置进入 6 倍望远镜可能需要中景的范围时，提前读取和挂载中景。每个渲染帧最多执行一次实例化、挂载批次或卸载，物理追帧共用该额度，近岸装配优先。[代理装配](../../world/voyage/VoyageSceneSlot.cs) |
| 岛屿画面选档 | 主相机按内部渲染像素、当前投影和代理误差选档。超过 1.5 像素升档，等于或低于 1 像素降档。中远档以 120 毫秒的互补屏幕抖动交接，快速抬放镜时从当前覆盖率反向。交接由现有就绪档提供连续画面。中远档共用独立的海面反射遮挡网格，代理关闭实时投影。[屏幕误差与交接](../../world/voyage/IslandHlodState.cs) |
| 巨构与礁体流送 | 障碍按实际占地接近距离选择 3,000 m 内的代理、600 m 内近景及船周 256 m 内的碎件。巨构逐帧创建近景网格扇区，保持已显示的代理，所有扇区就绪后完成切换。预读场景按当前需求保存。失败按资源路径记录，远景代理失败时保留已完成的近景，其他障碍继续流送。近景失败时在实际预测的步行或船体接近点暂缓通行，提示对应障碍并可按 E 重试。碰撞以当前和预测位置在 250 m 内启用，经过一物理步才确认。退远时带滞回，碰撞复用已创建的凸形。续玩检查落点所需的可见几何和碰撞，菜单回泊和交互重试均重新请求失败的海岸与障碍资源。[障碍流送](../../world/voyage/obstacles/VoyageObstacleStreaming.cs) · [失败和重试回归](../../tests/VoyageObstacleStreamingRecoveryTest.cs) |
| 旧双岛分批挂载 | 独立的岩壁、巡检线、局部海床、桥体和设施子树按渲染帧挂入。全部近景批次完成并经过一个物理步后，才开放存档落位并切换远景代理。取消装配时释放已挂入的节点及剩余的离树分支。仍在后台读取的请求由场景树随后领回，碰撞在航区重新入树后也需等待一个物理步。 |
| 近景资源 LRU 缓存 | 离开岸区后卸载碰撞和场景节点；LRU 最多保留 **6 个**最近卸载的近景 `PackedScene`（同一岛地形与设施分别计项），折返时按当时原点重实例化。Godot 管理底层共享贴图、网格依赖与实际显存释放。 |
| 原点迁移与主岛暂停 | 玩家离局部原点超过 **1,024 米**时迁移物理坐标，站点、已装配代理和灯光锚点同步迁移。WATCH 在主站 520 米范围和近岸交互范围内使用原有外观。离岸后选择中远景代理，近景资源仍常驻。离岸驾驶时暂停岸物物理，背对主岛出航时减少画面外的岸沫和飞沫更新。 |
| 共享海面网格 | 主海面使用海图固定的十二级分块，最近格距 **0.22 米**。浮力以固定尺度取样，镜头水线使用可见三角形，两者共用水丘与四带 FFT。[主海面分块](coast.md#主海面分块) |

旧双岛岩体保留岩柱的原顶点和材质。岩柱侧壁和底面围成连续封闭网格，六侧用同一组高度环减面，冠顶和埋缝仍取自存档网格。海床按屏幕尺寸选择网格层级，各块固定共边。阴影网格保留外缘和堵住光线的岩柱高差。草甸保留原草皮顶面，远处省去薄泥炭边。草叶、海藻和岸生小物件按区块与镜头距离剔除。生态烘焙会去掉埋在岩石或海床中的潮间带实例。远处松树使用同一枝干和低面数针叶。码头刚体直接登记原形状及局部变换。[地形烘焙](../../world/voyage/legacy_watch/terrain/bake_render_sections.gd) · [生态烘焙](../../world/voyage/legacy_watch/terrain/bake_detail_rendering.gd) · [航区与落位回归](../../world/voyage/authoring/VoyageContentTest.cs)

三岛的中远景从现有地形和建筑外部烘焙。中景为望远镜保留可辨的塔窗、桥、桅杆、码头或信号站。远景保留岛形和信号。每岛最多挂载一份远景和一份中景，各档的稳态与过渡网格共用同一资源。修改源外观后重新烘焙，局部包围盒和误差随代理一同更新，再复测材质与交接。[代理烘焙](../../world/voyage/island_hlod/authoring/README.md) · [代理内容校验](../../tests/IslandHlodContentTest.cs)

旧双岛的岩壁和海床使用航行场景实际提供的雨湿、生态贴图与日照参数。岩壁保留测深遮蔽和背光，海床随岛屿坐标重定位。WATCH 主岛单独驱动的浪膜、泡沫反射、潮池、焦散及脚印使用主岛材质。[旧岛岩壁](../../world/voyage/legacy_watch/materials/basalt.gdshader) · [旧岛海床](../../world/voyage/legacy_watch/materials/sediment.gdshader)

遮挡网格取自外露岩壁和不透明塔身的原三角形，跟随各自分支的装配、显示和原点迁移。值班室补光使用室内和塔身投影，岩体阴影由其他有覆盖的光源投射。[遮挡网格烘焙](../../world/voyage/legacy_watch/terrain/legacy_occluder.gd)

```powershell
& .\tools\godot.ps1 --headless --script res://world/voyage/legacy_watch/terrain/bake_render_sections.gd
& .\tools\godot.ps1 --rendering-driver d3d12 --script res://world/voyage/legacy_watch/terrain/bake_detail_rendering.gd
```

旧双岛的近景生态烘焙会沿藤壶、贻贝和海带的附着方向核对原始岩面。旧 WATCH 离岸防波柱上的实例在这里找不到宿主，烘焙时会剔除。[附着检查](../../world/voyage/legacy_watch/terrain/legacy_habitat_anchors.gd)

## 随玩家移动的海浪细节

- **几何分级与材质渐变**。镜头选择海图上的近细远粗分块，细级在换块前贴合粗级三角形。镜头 **36 米以内**共用完整的风纹、反光和白沫。远处深水在 **36–88 米**间渐变到简化材质。浅水按连续水深平滑保留岸边光学。
- **动态卷浪与飞沫**。镜头周围约 **55 米**持续追踪 FFT 卷浪，最多绘制 **32 个**浪尖。卷浪、白沫遮罩和共享海面使用同一组源坐标与波时，跨区块和原点迁移保持浪相。外海飞沫使用主岛粒子池的 **12.5%–30%** 发射比例（依海况变化），迁移原点时重新发射。拍岩、沙滩卷浪和岸区残泡随主岛岸效启停。航行镜头周围在 **48 米和 240 米**两域保存浪峰短尾，四个频带各自留下不同寿命的细泡。海图滚动与原点迁移保留水中原来的泡痕位置。[外海短浪与残泡](coast.md#航行外海的短浪与残泡)
- **分区测深与 LRU 纹理**。岛屿测深共用 **512 米**区块坐标。CPU 按采样点查实际浅滩，GPU 在 **192 米**范围内选最近的一片浅滩，LRU 保留最多 **4 张测深纹理**供回看或折返重用。开阔海域使用共享 FFT 和实时卷浪，离岛沿用近岸泡沫，并按实际岸线产生拍岸飞沫和定向背浪区。离岛与巨构共用海图中的挡浪图集和近景飞沫预算，原点迁移后保留同一水线位置。[岸线接入](coast.md#编辑与烘焙)

## 导出预设

导出预设 `Windows Voyage` 保留海图中用字符串引用的流送素材，排除独立的守塔人模型和波形原型。使用选择性导出时，需显式纳入所有海图中的地形、设施、代理和小艇场景。导出模板版本与 `watcher.csproj` 的 Godot .NET SDK 匹配。

Release 隐藏 Godot 启动画面，使用 `project.godot` 中的版本号和游戏图标。解压完整发行目录后运行 `watcher.exe`，同目录的 PCK 和 .NET 数据目录随程序分发。

`Windows Voyage` 显式打包 `release-default.cfg`。没有本机油画配置时，Release 首次进入巡视即使用包内预设。可用 `startup-control-timing --check-release-oil-paint` 在独立用户目录核对实际应用的参数。[油画预设](oil-paint.md#油画预设)

```powershell
node world/voyage/authoring/bake_kittiwake.mjs
# 优先用统一增量导出入口（零着色器改动可追加 -BaselineReleaseDirectory <基线目录> -BaseRef HEAD 走无头 PCK 迁移）
& .\tools\export_voyage_release.ps1 -OutputDirectory .godot/voyage-export
```

发放 Windows 包时，用同一构建采集旧岛接近航段并补齐 D3D12 着色器。图形导出、缓存补齐、空用户目录复查的命令见[发布版性能复测](performance.md#旧岛接近的发行缓存)。

## 回归

### 引擎脚本与构建验证

```powershell
& .\tools\godot.ps1 --headless --import --build-solutions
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
& .\tools\godot.ps1 --headless --script res://tests/VoyageStorageRecoveryTest.cs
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

外海开关对照使用 `--fullscreen --resolution 2560x1440 -- voyage-replay offshore-probe offshore-pair`。可附加 `offshore-case=empty/glow/flotsam/fog/ice/dual/whale` 中的一项和 `offshore-capture`。用 `WATCHER_OFFSHORE_REPLAY_OUTPUT` 指定工作区内的绝对输出目录。连续航行基线可加 `without-offshore-encounters`，关闭外海遭遇和新增船载仪表。打捞、读图、修船和状态落盘用 [OffshoreEncountersTest](../../tests/OffshoreEncountersTest.cs) 回归，脚本参数为 `offshore-fixture`。

航标往返回放从 WATCH 港内航迹的第一个转向点驶向共用南侧外港口，随后沿烘焙中心线往返，在岸外低速抛锚。`buoy-dock-probe` 从外港口前的中心线起航，单独复查转向和近岸减速。加 `without-buoys` 关闭航标显示、浮态、碰撞与声源，可在同一海况和画质下比较整段。近景配对可在同一进程以关、开、开、关的顺序测每种标。传入 `buoy-capture` 在 `.godot/buoy-verification/` 保存画面。

```powershell
& .\tools\godot.ps1 --headless --fixed-fps 24 res://tests/voyage_route_replay.tscn '--' buoys-kittiwake round-trip
& .\tools\godot.ps1 --headless --fixed-fps 24 res://tests/voyage_route_replay.tscn '--' buoys-legacy round-trip
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 res://tests/voyage_route_replay.tscn '--' buoy-probe buoys-kittiwake buoy-pair buoy-capture
```

旧岛交接专项 `buoys-legacy legacy-handoff` 从最后一道航门前 1,024 m 驶至门前 400 m。回放从仅显示远景代理开始，记录地形入树和代理隐藏时的采样帧数，到段末断言地形与设施可见且流送已就绪。Windows Voyage 发布包可用 `run_playthrough_audit.ps1 -Id release-legacy-handoff` 采集整帧和绘制耗时。[回放实现](../../tests/VoyageRouteReplay.Buoys.cs) · [发布包采样入口](../../tests/run_playthrough_audit.ps1)

用 Windows Release 和 Forward+ D3D12 原生 1080p 测整段航程，关闭限帧和垂直同步，区分冷、热缓存；分别记录主岛出港、外海、Kittiwake 进港和折返的帧时分位数、流送耗时与驻留数量，并注明显卡、画质、天气、缓存与窗口设置。预计门槛为 **P95 ≤ 16.7 ms、P99 ≤ 22.2 ms，启用与首次绘制阻塞峰值 ≤ 33.3 ms**。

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
| `walk` | 从正式巡视出生点横向往返步行 |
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
