# Watcher 全库代码审查

审查版本 `cd7191ac1501beeaee83473484ec988bae4f4235`。第一父提交 `38dbd88` 已包含浪击交付 `4ff7cf7`。第二父提交 `55926da` 是扩建双岛、保留旧双岛和降低纹理重复感的交付。Git 在审查分支自动合并这两个父提交。比较用的 A 版本是 `38dbd88`，B 版本是合并结果，A/B 只用于归因双岛相关差异。报告中的行号以 B 为准。

审查日期 2026-11-26（用户时区 UTC−08:00）。Windows x64、Godot 4.7.2 .NET、Jolt、D3D12 ／ Vulkan Forward+。用户的主分支和玩家存档由原工作区保管，所有运行使用独立 worktree 和 launcher 的独立 `user://`。探针、日志和几何计算随本任务证据归档。

## 结论和优先级

| 编号 | 优先级 | 状态 | 影响 |
| --- | --- | --- | --- |
| R01 | P2 | A/B 实机和烘焙资源证实 | 扩建后的泊位连接岩体截断原南岸入水线，巡逻的入水、下潜、上浮检查连锁失败 |
| R02 | P1 | 正式启动及文件轮转复现 | 航行主档通过结构检查却不能按当前海图恢复时，跳过有效备份。下一次保存会覆盖备份 |
| R03 | P2 | 正式启动复现 | 海谱时间超 FFT 上限的航程被接受，随后反复在物理恢复阶段抛异常 |
| R04 | P2 | 正式输入复现 | 在驾驶位交互时长按 E 同时启动望远镜，74° 视角缩到 29.6° |
| R05 | P2 | 实际流送状态复现 | 航区在 Staged 阶段被卸载时，刚实例化的地形仍留作孤儿节点 |
| R06 | P2 | Headless 复现 | 远海开启方形浪后，CPU 水面查询读空挡浪场 |
| R07 | P2 | 正式流送后的成员对照 | 旧双岛与主站屋顶进入不同雨遮蔽范围，旧双岛设施遗漏 |
| R08 | P2 | Forward+ 复现 | 灯室雾所在节点退出并复入树后，密度纹理未重建 |
| R09 | P2 | 静态调用链确定 | 云渲染可能把已覆写的槽当成旧纹理快照，漏重绑仍然有效的旧云影 RID |
| R10 | P2 | 静态混合链确定 | 半分辨率飞沫合成把多个深度的透明层压成单一深度，中间的礁石无法遮掉后层颜色 |
| R11 | P2 | 烘焙与数学复核 | 新西鞍出入口的 AABB 误判交线，去掉原本在开口之外的南线护栏支柱 |
| R12 | P2 | 数值反例 | 锚地只检查四个正轴，接受斜向存在浅滩的回旋范围 |
| R13 | P2 | 静态调用链确定 | 船上非驾驶者按旧世界坐标还原，恢复的船身却采用初始姿态与泊位高度 |
| R14 | P2 | 静态调用链确定 | 远岛近雷气压触发的水纹以主岛海床为地面边界 |
| R15 | P3 | 静态调用链确定 | 装置点资源根变换与 Finish 的可编辑含义在运行时和烘焙时不一致 |
| R16 | P3 | 静态调用链确定 | 航行迁原点使旧脚印失配，水下光纹也可能出现可见相位跳变 |
| R17 | P3 | 静态调用链确定 | 原生窗口手动改尺寸后再最大化，经设置切回可能恢复到旧尺寸 |
| R18 | P3 | 静态边界已定位 | 不同公开层的飞沫在原生辅助相机共享掩码。离岸暂停近岸特效还有独立的码头越浪尾态问题 |
| R19 | P2 | A/B 测深、资源求交和随机状态置换证实 | 扩建改变共享随机序列，施工区外的旧水下礁石被筛掉，深度由 1.281 m 变为 2.742 m，硬底标记由 1 变为 0 |

P1 要优先保护玩家已有进度。P2 影响正式路径、可重现的状态组合、可编辑资源契约或稳定性。P3 需要特定工作流、机位或生命周期。运行、几何或数值证据与静态存在条件分别标出。单个失败留下的后续断言作为同一问题记录。

## 1. 巡视与岛岸工程

### R01 南岸入水线被泊位连接岩体截断

- 正式 `PlayerPatrol` 在 `(-4.709997, 1.075756, 27.11076)` 卡住。首个不可达点 `(-8, 30)`，其后的两个路点、变成游泳、下潜和上浮共六条断言失败。扩建前 A 执行同一夹具，零失败。B 的主线可以走到外海盐岩台，另外记录了这条老入水线受阻，两条线路的验收应同时通过。
- 独立探针从同一沙滩按正式输入转向。A 通过 `(-8, 30)`、`(-12, 35)`，在 `(-12, 44)` 进入 `Surface`。B 到 `(-4.7041, 1.0550, 27.2336)` 停住。朝首个失效点连续 510 次接触同一 `BasaltIsland/CliffCollision` 主法向 `(0.8772, 0.4786, 0.0378)`，后两段各 600 次接触该体。测试入口与路线数据在 [PlayerPatrol.cs](../../tests/PlayerPatrol.cs) 第 332–372 行和 [CoastalTraversal.cs](../../tests/CoastalTraversal.cs) 第 13–20 行。
- [IslandRegions.cs](../../world/island/authoring/IslandRegions.cs) 第 26–29、88–97 行把新泊位快线从约 `z=28.2` 伸向西南岸。阻塞点处于新连接带的岩面支持范围。[RegionGround.cs](../../world/island/authoring/RegionGround.cs) 第 8–9、30–36、57–58 行给出混合和岩基阈值。[Geology.cs](../../world/island/authoring/Geology.cs) 第 43–58、126–139 行先做旧沙滩切岩，再以连接带抬高岩冠并提交到碰撞烘焙。[BasaltJoints.cs](../../world/island/authoring/BasaltJoints.cs) 第 33–39 行把相邻不等高岩冠封面。
- 实际 `.res` 的 Zstd 解包和三角形求交复核显示，新 `cliff_collision` 第 10065 面在旧探针鞋底高度前方 0.1967 m 处命中，0.6 m 前方岩冠 1.4623 m，沙床 1.0232 m，差 0.4391 m。两版沙床在采样点相同，旧 cliff 与两版 outcrop 在同一线段无命中。故障碰撞来自新连接带与原沙滩线路重叠。碰撞证据含可重算脚本。
- 保留泊位连接线的同时约束其混合带并重烘，或者按明确的新路标重设入水线并验证连续净宽。修复验收应包含 A/B 同坐标的正反向实走、潮差工况和进入游泳，再测八个装置预留位和 66.85 s 主线。仅提高测试的步行超时不会改变几何。

### R04 航行 E 与望远镜争用

[Main.cs](../../game/Main.cs) 第 189–195 行消费船上输入事件。[VoyageRuntime.Interaction.cs](../../game/voyage/VoyageRuntime.Interaction.cs) 第 24–35、70–92 行结算上船和就位。[PatrolStormInteraction.cs](../../game/storm_interaction/PatrolStormInteraction.cs) 第 73–101 行另外读取全局动作状态。消费节点事件后，`Input.IsActionPressed` 仍为真。驾驶时玩家保持受控，[PatrolPlayer.Voyage.cs](../../game/PatrolPlayer.Voyage.cs) 第 98–107 行仍执行风暴视角表现，望远镜缩放经 [PatrolStorm.cs](../../game/storm/PatrolStorm.cs) 第 154–158 行生效。

用正式场景在主泊位按 E 上甲板，确认脚点距甲板出口 0.062 m。第二次按住 E 40 个物理步，`Piloting=True`、观测量 1.000、FOV 从 74.000° 降到 29.600°。松开恢复到 74.000°。航行动作与风暴交互应在按下时选择唯一处理者，并保持到释放。回归同时覆盖长按座位、短按上下船、门把手和离船后用望远镜。现有 `VoyagePatrol.Tap` 每次只保持两步，难以看到完整缩放。

### R11 出入口裁剪误判

[RailingClearance.cs](../../architecture/Watcher.Domain/Routes/RailingClearance.cs) 第 43–63 行比较端点外接矩形。[Linework.cs](../../world/island/authoring/Linework.cs) 第 29–34、46–69 行根据这个判定跳过支柱和链跨。B 的 [service_gates.tres](../../world/island/routes/service_gates.tres) 第 8 行西鞍新增门的 X 区间为 `[-4.85,-2.15]`，Z 区间为 `[11.15,13.85]`。主营南线第 6 个支柱横段两端 X/Z 为 `(-2.1631,10.0935)` 和 `(-1.2518,11.6805)`。线性参数满足 X 仅在 `t≤0.0144`，满足 Z 仅在 `t≥0.6657`，两条件无公共段。A 对应位置护栏柱有 24 个三角面，B 为 0。修复应使用线段与门矩形的实际投影裁剪，输出资源以及实体碰撞同时重烘并验证真正的通路开口。

### R15 装置锚点的两个烘焙契约

[RegionSiteSurvey.cs](../../world/island/authoring/RegionSiteSurvey.cs) 第 24–44 行只读子锚点 `DeviceSite.Transform`。正式主副岛实例递归应用 `DeviceSites` 的根变换。编辑根的高度再重烘，会造成运行时锚点与烘焙的支撑、植被避让和碰撞错位。修复应合成层级变换，或在读取边界校验场景根必须保持单位变换。

[DeviceSite.cs](../../world/island/regions/DeviceSite.cs) 第 11 行开放 Finish。[RegionGround.cs](../../world/island/authoring/RegionGround.cs) 第 80–84 行按 Finish 下挖不同厚度。[BakeIsland.cs](../../world/island/authoring/BakeIsland.cs) 第 68–76 行按两个固定站点名字创建砌石。把北岬改为 Masonry 会改变基底而未创建石坪，东坡改为 Bedrock 仍会输出石铺。应让同一烘焙数据驱动支撑和面层，或者在写盘前限制不受支持的配置。现有八点验收从当前资源核验尺寸和支撑，无法发现两类编辑失配。

### R16 航行重定位的视觉连续性

- [VoyageFrame.cs](../../game/voyage/VoyageFrame.cs) 第 7–8、21–32 行的门限和扇区取整可让从 `(725,725)` 一带返站后原点仍为 `(512,512)`。现有码头附近在局部坐标 `(-512,-512)`，未进入再次重定位门槛。[VoyageRuntime.cs](../../game/voyage/VoyageRuntime.cs) 第 189–200 行移动站点。[GroundTracks.cs](../../world/island/tracks/GroundTracks.cs) 第 58–59 行与 [FootprintField.cs](../../world/island/tracks/FootprintField.cs) 第 72–83、113–124 行保存原世界落点并用于水线洗刷，[boot_relief.gdshaderinc](../../world/island/tracks/boot_relief.gdshaderinc) 第 35–47 行以当前世界坐标找脚印。在同一持久脚印处上岸检查显示和冲刷，是独立回归的最短路径。站点局部储存可共享几何与足印坐标，海面查询时需要转换。
- 同次实机航程从 Kittiwake 返回主岛泊位外时仍保持 `(0,1024)` 的活动原点，印证到站后仍处于非零原点是可达状态。该航程只采帧和海图数据，脚印像素尚未做同位置前后对照。[真实往返航程](watcher-performance-audit-2026-11-26.md)
- 水下光学使用引擎世界坐标作为部分程序光纹的相位输入。原点迁移只重定位几何、天气与海面，着色器程序相位需要同源的航图锚点。证据附录记录了水下着色器入口。风险限定于重定位发生时仍在渲染水体或潜水画面的组合。

### R17 窗口尺寸记忆

[DisplaySettingsPage.cs](../../game/settings/DisplaySettingsPage.cs) 第 154–161、178–186 行的窗口大小记忆发生在应用设置时。原生拖动改变尺寸后，经过最大化再在设置中切回窗口，`ApplyWindow` 可能恢复上次设置缓存。验收用实际 OS 拖动与最大化，再通过游戏设置切回窗口。只在窗口模式保存尺寸变化能保留正常的全屏切换行为。

## 2. 航行、海况和持久化

### R02 恢复和备份采用了两套有效性检查

[VoyageStorage.cs](../../game/voyage/persistence/VoyageStorage.cs) 第 40–49 行在反序列化成功后直接返回主档。[VoyageRuntime.Persistence.cs](../../game/voyage/VoyageRuntime.Persistence.cs) 第 19–43 行随后校验海图范围、泊位 ID、天气和驾驶距离。失败时从主岛开始，没有向备份请求第二个候选。随后 `Save` 的轮转在 `VoyageStorage.cs` 第 61–76 行仍以结构校验决定替换备份。

在隔离 `user://` 生成可驾驶恢复的主岛存档做备份。主档只把安全泊位 ID 改成海图不存在的名称，保持可反序列化。正式场景启动后 `primary=Loaded`、`backup_before=watch_station`、`player_piloting=False`。再次通过正式 `SaveNow` 保存返回成功，`backup_after=audit-no-longer-on-chart`。如果主档因地图变化失效，正常的关闭保存就可以造成同类进度损失。建议文件层按顺序提供候选，调用者用同一套可恢复性判定选择，并以此决定能否轮转原主档。验收覆盖丢失泊位、超图位置、不支持版本、读写失败，以及至少一份仍可恢复时的用户提示。

### R03 海谱时间超限在恢复中留下挂起态

[VoyageSnapshotValidation.cs](../../game/voyage/persistence/VoyageSnapshotValidation.cs) 第 42–48 行接受任何非负有限浮点 `WaveSeconds`。[Ocean.Voyage.cs](../../world/weather/Ocean.Voyage.cs) 第 153–165 行还要求低于 FFT 帧索引上界。[VoyageRuntime.Persistence.cs](../../game/voyage/VoyageRuntime.Persistence.cs) 第 97–103、113–132、147–152 行先尝试恢复天气与时钟，海谱异常发生在清空 `_pending` 之前。后续物理帧重试，同一条件继续失败。

实测以 `200000000` 为海谱时间，文件层显示 `Loaded`，随后的物理帧反复报 `ArgumentOutOfRangeException(nameof(seconds))`。驾驶未恢复，`SaveNow=False`。有限值约束应在加载边界和恢复前共享，应用阶段要在修改时钟天气前完成校验。一份适用备份存在时应按 R02 的机制重新选择。

### R05 流送分两帧提交，卸载覆盖不完整

[VoyageStreaming.cs](../../world/voyage/VoyageStreaming.cs) 第 233–273 行每帧执行一次高成本场景变更。[VoyageSceneSlot.cs](../../world/voyage/VoyageSceneSlot.cs) 第 65–87 行的 Stage 已实例化根，等下一帧才把它接为 streamer 的子节点。两次正常更新之间切场景或关闭时，streamer 的树卸载只会释放已经安装的子树。当前没有退树清理工作集合的路径。正常流送回退使用的 `Deactivate` 第 102–108 行能清理该对象，但未接入退树。

固定保存 `Staged` 时的引用后释放 streamer，探针报告根 `LegacyWatchFar` 仍有效，父节点为空，孤儿节点数从 0 增到 8。测试随后显式释放该根。正在 Reading 的线程资源也有未领取结果的生命周期缺口，尚未按本用例量化。不要用这个测点解释引擎所有退出警告。可复验的修复是分别在 Reading、Staged 和 Installed 阶段退出，再开同一航区，检查孤儿节点、pending 句柄与首次可进入时间。

### R06 远海方形浪采用缺失的挡浪场

[Ocean.cs](../../world/weather/Ocean.cs) 第 331–346、459–486 行在离岸机位先推进 FFT，然后跳过近岸挡浪更新。给 `FftSea.CrossingShelter` 赋值的路径在这条提前返回之后。[FftSea.cs](../../world/weather/FftSea.cs) 第 223–224、458–476 行在方形浪混合大于零时调用它的 `TransmissionAt`。从默认关闭进入远海，再在未建立挡浪场的情况下启用预览，CPU 查询遇到空引用。

在海图 `(6144,-5632)` 独立机位启用实际航行水面，默认波高查询 1.0367035 m。启用方形浪、推进四次 1/60 s 后，`SampleVoyageHeight` 进入 `FftSea.SampleCrossSea` 第 475 行抛出 `NullReferenceException`。远海分支应显式使用其适用的传输模型，且约束近岸与远海切换时 CPU、GPU 的同源输入。方形浪是 Debug 或脚本可开启的路径，默认航行本身通过该初始波高查询。

### R12 锚定采样漏掉斜向浅水

[SurveyBoat.cs](../../game/voyage/boat/SurveyBoat.cs) 第 205–232 行在锚容量边界只检查四个正轴的水深。用实际 Kittiwake 测深资源与船壳采样独立复算，潮位 0 m，海图 `(134.7171,1577.4452)`、航向 `-π/8` 时船壳最浅 0.690 m，中心深 1.585 m。半径 3 m 加船体 4.05 m 的正轴样点给出 2.558、0.700、0.744、3.224 m，均通过 0.6 m 门槛。锚圈内斜向的 `(133.0504,1579.9396)` 同航向船壳最浅 0.183 m。实际驱动另有浅水裁剪，风险是锚定接受了无法完整回旋的范围，对应船会提前被深度限制。验收应覆盖环形或沿扫掠轮廓的真实海图样点及涨退潮。

### R13 船上保存与还原用不同参考系

[VoyageRuntime.Persistence.cs](../../game/voyage/VoyageRuntime.Persistence.cs) 第 70–81、113–125、155–176 行保存绝对世界脚点与船体位置、yaw，装配先检查旧脚点空位再恢复船。系缆船新放在泊位指定的标称位置，旧存档的升沉、俯仰和横摇未进入 restore。[SurveyBoat.cs](../../game/voyage/boat/SurveyBoat.cs) 第 252–266 行也仅以 yaw 放置。非驾驶者恢复于原脚点，可能落入新船体、留在海面上方或掉到水里。建议在船上的步行态保存甲板归属与局部脚点，先恢复船再按真实目标船姿验证。当前航行回归覆盖驾驶态与岸上落点，应增补旧岛低潮或大浪后甲板的非驾驶存档。

### R14 远岛压力水纹取错海床

[Ocean.cs](../../world/weather/Ocean.cs) 第 526–531 行的 `SampleWadingColumn` 总是从主岛地形的 `ShoreProfile` 采样。[CoastalBathymetry.cs](../../world/weather/CoastalBathymetry.cs) 第 103–111 行把外侧坐标夹到图边。与此同时，[VoyageRuntime.cs](../../game/voyage/VoyageRuntime.cs) 第 276–279 行及 [Ocean.Voyage.cs](../../world/weather/Ocean.Voyage.cs) 第 126–132 行已具备远岛局部海床信息。[PatrolStorm.cs](../../game/storm/PatrolStorm.cs) 第 220–231 行接收近雷气压，`StormWaterPressure` 在九乘九网格采样水柱。错误地面高度会影响干湿边界、压力波速度与 CFL 子步。正式用于气压波纹的路径和实验室专用的行走波纹应分别复验。远岛泊位逐柱比较海图水深和实测地面，近雷压力再检查推进。

### R19 新烘焙移除了既有的水下岩帽

[CoastalBathymetryTest.cs](../../tests/CoastalBathymetryTest.cs) 第 10、227–234 行测 `(-29.5,-13.5)` 的水下岩帽，A 通过，B 在首个测深断言失败。直接解码运行时 `coastal_bed.res` 同网格的两个通道，A 的深度为 1.28064 m、硬度 1，B 为 2.74243 m、硬度 0。

实际三角面垂直射线在 A 命中主岛 `cliff_collision.res` 第 4251 面，标高 −1.28277 m。在 B 的该点和四个相邻整米点，cliff 射线全部落空。两版 shelf 在中心均为 −2.74383 m，outcrop 射线也相同。水深差来自主岛碰撞资源失去岩帽，海床烘焙按更新后的几何正常输出底质。[BakeCoastalBed.cs](../../world/weather/authoring/BakeCoastalBed.cs) 第 91–114 行将顶层硬底与沉积几何分别栅格化。

从 A 的岩帽中心反查地质格 `(列 −15, 行 −11)`，两版格心和归一化半径 1.1956334 相同。[Geology.cs](../../world/island/authoring/Geology.cs) 第 53–54 行在外缘用 `roughness + Randf() × 0.48` 与 0.32 比较。用各版本自身流程走到目标格，及在 B 只替换目标格进入前的 RNG 状态，结果如下。

| 复核条件 | 筛选表达式值 | 目标格 | 测点岩帽标高 m |
| --- | ---: | --- | ---: |
| A，从行 −25 扫描 | 0.352614 | 保留 | −1.2827728 |
| B，从行 −29 扫描 | 0.034748 | 剔除 | 无岩帽 |
| B，仅将扫描起行恢复为 −25 | 0.245547 | 剔除 | 无岩帽 |
| B，仅将目标格的 RNG 状态替换为 A 同格状态 | 0.352614 | 保留 | −1.2827728 |

置换只改变 RNG 状态，B 的格心、岸形和冠面算法均保留，原岩帽测高精确复现。B 从旧起行起扫，先于目标格保留的柱数仍从 A 的 236 增到 342。整体岸形、预留范围、柱体拆分与植被散布会改变共同序列中前序的随机消耗，把施工区外的格子从保留掷成了剔除。仅恢复扫描起行无法保持旧礁。[岸形归一化](../../world/island/authoring/SiteLayout.cs) · [列筛选和生成](../../world/island/authoring/Geology.cs) · [散布随机输入](../../world/island/authoring/ColumnDressing.cs)

该位置在扩建施工点之外。若须保持既有岩礁，应以网格坐标稳定几何随机输入、将植被随机流与岩柱筛选分开，并按旧测深为局部兼容基准。验收比较施工范围外的深度和硬度图、具体岩帽剖面与正式近岸浪行为。若确认为设计上的岩帽移除，需要明确新测点和相应的近岸浪、脚底材质与水下视觉门禁。

## 3. 天气渲染、遮蔽和资源生命周期

### R07 旧双岛的屋檐没有加入风向遮雨

[LayeredRain.cs](../../world/weather/LayeredRain.cs) 第 74–86 行用正式镜头跟随雨遮蔽图。[RainDepthLayers.cs](../../world/weather/RainDepthLayers.cs) 第 39–47 行将集合限定在主 `WatchStation`。[ScopedSceneNodes.cs](../../world/ScopedSceneNodes.cs) 第 33–52 行的范围检查排除平级的流送分支。旧双岛灯塔的标注在 [legacy lighthouse.tscn](../../world/voyage/legacy_watch/lighthouse.tscn) 第 43–45、120–122 行。其树父级是 `Voyage/Sectors/LegacyWatchFacilities`。

用正式流送加载 LEGACY 后同步雨遮蔽登记。主站同类型 `Shaft` 获得第 24 位，旧塔 `Shaft` 未获得。数据层已证实漏登记。要观察画面，在强横风和檐口外观察粒子轨迹，保持眼部遮蔽与世界降雨分开。可将坐标范围、所有权和更新通知扩展到流送层，并再次验证多站点隔离以及扇区卸载时掩码恢复。

### R08 灯室雾重新入树后纹理空缺

[LanternFogFlow.cs](../../world/lighting/lantern_flow/LanternFogFlow.cs) 第 25–39 行只在 `_Ready` 创建 3D 密度纹理。第 114–123 行退树时释放并清空，复入没有重新初始化。第 88–96 行后续尝试上传新密度还依赖该纹理。父 `WatchStation` 的 `RequestReady` 不会自动重置子节点的 Ready。现有 Headless 双站点回归能查到父节点绑定，Headless 的雾 GPU 路径停用。

以同一个 `FogVolume` 和生产灯室子场景在 Forward+ D3D12 做 remove/add。探针初次绑定为 true，复入后为 false 并明确退出 1。修复可在相应的入树／退树生命周期成对管理纹理、任务状态及材质绑定，至少跑三次复入并等待一次 _Upload。

### R09 三槽共享数组使云影 uniform set 的判定失效

[CloudRenderGpu.cs](../../world/weather/cloud_rendering/CloudRenderGpu.cs) 第 211–220 行直接保存发布槽的 `Rid[]` 引用作为旧快照。[CloudShaderSource.cs](../../world/weather/cloud_rendering/CloudShaderSource.cs) 第 68–69 行轮用并覆写数组。[MaritimeLight.cs](../../world/weather/MaritimeLight.cs) 第 80、114–129 行按全局 `FramePreDraw` 发布。[SeaCloudShadows.cs](../../world/weather/SeaCloudShadows.cs) 第 247–264 行交换近层云影的两个有效纹理。若一个云合成 effect／MSAA 家族隔过两次提交再绘制，先前槽被重写，`SequenceEqual` 自比成立，旧 uniform set 保持着先前的纹理次序，并与新 blend、center 混用。被跳过的根 3D 或低频副视口是复测入口。

修复应保留渲染线程拥有的独立定长 RID 缓冲，仅在绑定更新后拷贝。最小验收需保持两个旧 RID 有效，绘制 A、跳过两份发布、复用 A 槽的内容，再核实合成读取的纹理次序。常态逐帧及 resize／MSAA 可见性测试给不出这一顺序的反证。

### R10 与 R18 半分辨率飞沫的遮挡和层掩码

[coastal_spray_half.gdshader](../../world/weather/shore_impact/coastal_spray_half.gdshader) 第 2 行的半分辨率透明绘制与 [shore_spray_capture.glsl](../../world/weather/shore_impact/shore_spray_capture.glsl) 第 13–17 行共用一个近深度和已经混色的颜色。[shore_spray_resolve.glsl](../../world/weather/shore_impact/shore_spray_resolve.glsl) 第 73–88、98–106 行用该近深度决定整块颜色是否在遮挡物前。先混入后方浪翼，再混入前方回涌，夹在两者之间的礁石无法遮掉已混入的后层。现有双源测试选择各自不重叠的取样像素，而单面接触测试只提供一层透明。可在专门的两透明面夹不透明板场景对照全和半分辨率。通过正确遮挡的像素门禁后再讨论近似合成的预算。

[ShoreSprayEmitter.cs](../../world/weather/shore_impact/ShoreSprayEmitter.cs) 第 32–48 行把多个源送到共用副视口层。[ShoreSprayViewLayers.cs](../../world/weather/shore_impact/ShoreSprayViewLayers.cs) 第 27–43 行按所有源公开掩码的 OR 配置辅助相机。自定义场景中只订阅 A 的相机也可看到不同公开层的 B。两层双源与双辅助机位才能验这个契约，默认正式同类源通常共享公开层。

另外，[Ocean.Voyage.cs](../../world/weather/Ocean.Voyage.cs) 第 181–194 行暂停近岸效果仅隐藏 Surf。[Ocean.cs](../../world/weather/Ocean.cs) 第 351–360 行也停止驱动 Surf。码头越浪片挂在 quay 下面，[JettyOvertopping.cs](../../world/weather/overtopping/JettyOvertopping.cs) 第 20–44、64–68 行的状态收敛依赖 Update 或 Clear。暴雨浪盖住码头时驶到离岸裁剪距离外并朝海，片元可能留在切换前的参数。该项为待目视复测的静态风险。

### 近岸 WaveParticles 的任务结果

[WaveParticles.cs](../../world/weather/WaveParticles.cs) 第 157、193 行将 `PrepareSteps` 放进无返回值的 WorkerThreadPool Callable，再按等待状态决定发布。当前 SDK 的 `WaitForTaskCompletion` 返回值只描述能否等待，生产者的运算成败没有跨这个调用边界传递。正常的 FFT 快照错误或取消另有 Task 结果。近岸路径可在测试夹具里注入计算中途的异常，检查本次工作数组和 GPU 图集是否仍会交换。在注入前，保留为故障处理风险。

## 4. 模块覆盖和范围

| 运行模块 | 检查重点和验证入口 |
| --- | --- |
| F5 与 F6、巡视、控制和设置 | 启动资源线程请求、会话焦点、正式输入／调试巡视、3C 地面／梯子／涉水、窗口生命周期、重复装卸。用 StationSmoke、PlayerPatrol、PatrolSettingsTest、PatrolLocomotionTest、PatrolGymRoute |
| 主副岛、旧双岛、地形、生态和设施 | 主线与沙滩支线、泊位、八处锚点、风遮蔽、网格与碰撞归属、桥台和栏杆、灯塔／建筑／仪器、护栏冻结对照。用 IslandRegionsTest、TerrainJoints、CrossingGeometry、CoastalDetailTest、TwinIslandRegionRender、VoyageContentTest |
| 航行、海图、船、存档 | 进退站、原点、场景就绪、靠泊／潜水上梯、海床、锚回旋、可恢复文件集。用 VoyagePatrol、VoyageSeaContinuity、VoyageHullWaterlineTest、SurveyBoatTest 及审查探针 |
| 天气、风雨、时钟、云和闪电 | 阶段／预览切换、局地采样、云影缓存、雨及声场遮蔽、音速时序。用 WeatherDirectorTest、WeatherInfluenceTest、WeatherProcessIntegration、CloudBindingReplay、StormAcousticsTest、ThunderPropagationTest |
| 海面 FFT、浪击、岸浪、潮、风浪 | 海况快照、跨岸采样、破浪白水、反射深度、卷浪及潮池。用 FftSeaTransformTest、ShoreWaterQueryParity、ShoreImpactTest、ShoreVolumeRender、TidePoolRendering、BoatWaveCurtainTest |
| 渲染链、照明、后处理、镜头 | 固定机位检查 Forward+，灯芯和雾、阴影、厚涂、MSAA、水下、镜头残水与呼气。用 CloudVolume、BeaconVolume、LanternFogFlowTest、OilPaint、MsaaEdgeRadiance、UnderwaterOpticsRender、WetLensRender、BreathVaporRender |
| 域模型、离线作者链、工具 | 42 项域规则测试、资源 UID 和静态 `res://` 路径、选取碰撞 `.res` 结构及具体函数、烘焙和文档验收。原型独立于正式入口，以引用和主路径风险为主 |

结合指南按运行所有者做调用链审查。Git 快照共 2,815 个跟踪文件，其中按扩展名计 880 个脚本／着色器／工具源码。对可读文本资源进行引用扫描，无重复 UID 和无缺失的静态资源路径。此项验证未遍历所有二进制内部字段，主要二进制深查为复现涉及的岸线碰撞与护栏资源。不同渲染器、设备和未采样的作者配置仍有覆盖边界。

## 5. 回归结果与剩余验证

| 证据 | 实测结果 |
| --- | --- |
| 首次导入及构建 | 新工作树 D3D12 首次导入时 C# 程序集还未生成，个别依赖托管脚本的 GDScript 报解析错误。仓库 launcher 构建成功，后续 C#、GDScript、渲染和资源加载均可运行。沙箱根证书读取提示独立于场景测试。 |
| 域规则 | MSTest 42 项通过，0 失败，0 跳过。使用本机离线包源和工作树中的 NuGet 配置。 |
| 正式场景 | StationSmoke、StationConfigurationTest、3C、设置、巡检风暴交互和 VoyagePatrol 正常完成。VoyagePatrol 实船覆盖 Kittiwake 和旧双岛、驾驶重定位、进入存档、靠泊与返航，退出仍报 1 个 ObjectDB 实例。StationSmoke 的重复 fixture_id 是夹具内的预期断言。 |
| 双岛与地形 | 八处净空有支撑，主线 66.85 s，双向路线、潮位和净空测试通过。PlayerPatrol 在新增碰撞处失败，CoastalBathymetryTest 的原岩帽未达到原深度与底质。A 同名两项均通过。详见 R01、R19。 |
| 新浪击与新船周水花 | `ShoreVolumeRender.gd` 在 D3D12 和 Vulkan 均通过，覆盖全／半分辨率与两档水位。D3D12 新白水根部信号 289.043 → 202.399，上方白水 2765.227 保持一致。BoatSprayRender、BoatWaveCurtainTest 与 VoyageHullWaterlineTest 在 D3D12 正常退出。 |
| 其它图形 | CloudVolume、CloudBindingReplay、UnderwaterOpticsRender、WetLensRender、PatrolStormOpticsRender、OilPaint、BeaconVolume、BeaconBounce、BeaconReflections、TwinIslandRegionRender、VoyageWaterSurfaceTest 正常退出。灯室雾的重复入树探针独立复现 R08。 |
| Headless 与 GPU 夹具 | BridgeConditionSceneTest、MammatusCoverageTest、CoastalHabitatTest、WindCoastalFlowTest、WindSeaFilterTest、LayeredRainTest、RainLandingsTest、RainSplashInterpolationTest 在 Forward+ 验收通过。首次的 Headless 模式报错或等待绘制另计。ShoreWaterQueryParity 在 B 以 record／verify 成对运行通过，避免把缺少模式参数的启动失败当成数值失败。 |
| 已存在的测试失败 | A、B 的 CoastalWindTest 对已改成 ShaderMaterial 的雨粒子做 ParticleProcessMaterial 强转，第 76 行退出。A、B 的 ShoreRockFilmTest 在 BuildProbe 的试验着色器编译时报错，后续全亮读回不代表正式材质结果。A、B 的 BreathVaporRender 步行雾阈值失败，B 的两种分辨率均可见。 |
| 退出与音频夹具 | MsaaEdgeRadiance 完成四个画面断言后退出超时。D3D12 的潮池像素与 435 步洪退潮检查通过，640×360 首轮在 `Godot.Collections.Array.Finalize` 发生访问冲突，1280×720 复测正常退出。RainSurfacePatrol 的玻璃雨声固定阈值失败，专项确认它与现有玻璃方向响应不符。 |

玻璃声源专项使用和 `RainSurfacePatrol` 相同的站点与音源，在 A 和 B 均测得西风 18 m/s、40 mm/h 时 `Glass.VolumeLinear=0.036486`。其锚点法向为 `+Z`，西风沿 `+X`，入射系数为 0.23，源增益是 −12 dB，理论稳态增益为 10^(−12/20) × √0.4 × 0.23 ≈ 0.036539。两版换成正对玻璃的南风均为 0.133043，音源处于活动状态，录音与檐沟不同。夹具的西风断言要求增益大于 0.05。可用迎风和侧风各自预期增益及资源身份作为回归条件。这条用例的失败在两版都能由同一混音公式解释。[断言](../../tests/RainSurfacePatrol.cs) · [发射方向](../../world/soundscape/rain/RainAudioEmitter.cs) · [响度混合](../../world/soundscape/rain/RainSoundscape.cs)

Headless 清单 64 次，图形首轮 25 次，针对运行模式和复发问题的 Forward+ 复查 10 次。另有两版对照、探针和 42 项领域断言。原始退出码、实际参数、脚本、运行日志和子审查细节一起归档。性能采样和指标定义见同次任务的性能报告。

[代码审查原始证据与复现脚本](../media/watcher-code-audit-evidence-2026-11-26.zip) · [全模块性能测试与分析](watcher-performance-audit-2026-11-26.md)
