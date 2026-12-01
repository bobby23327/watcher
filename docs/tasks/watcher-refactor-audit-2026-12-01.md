# Watcher 全库代码审阅与重构候选

审阅基线为 `a8d023815361d53898454eb11e72767008546adb`。证据采集于 2026-12-01，Windows、Godot 4.7.2 .NET、.NET SDK 8.0.428，Forward+ 图形验证使用 RTX 4060、D3D12 和驱动 610.88。本文供后续实施和验收使用。源码行号均指审阅时的版本，W 系列指本次保存的工作区补丁。

原工作区的 30 个改动共 7 个 C#、12 个 shader include 和 11 个 `.glsl.import`。补丁 SHA-256 为 `07876447ee11be36e2b2ed68df4d5b35f6e4110c64eb60887d2ec729cf2db52f`。基线与补丁分别检出，Godot 配置和 `user://` 放在隔离目录。导入额外写入的 `.import` 元数据保留在验证检出中。源程序修复排入本文的实施批次。

## 结论和取证口径

优先修复航程头部识别和候选提交。两处头扫描边界可以让有效备份无法进入选档流程，或让未知的新版本主档失去覆盖保护。另有一个能通过存档层的自由船锚点值，在位置提交后段才抛异常。暂停期间的输入归属、分段装配失败和流送区海鸥栖点注册是下一批正式路径问题。在途云改造需要先核对棋盘更新下的采样序列和时域历史几何。

P1 关注航程不可恢复或文件保护失效，P2 关注可达的玩法、生命周期、数值一致性和发行风险，P3 关注特定配置、作者工作流或维护成本。条目注明实测、数值复算或静态证据。归因采用当前的调用方与配置。使用历史版本或夹具说明的条目保留其时间和适用场景。

| 编号 | 优先级 | 问题 | 证据 |
| --- | --- | --- | --- |
| A01 | P1 | 非数字版本头阻断续档，超限文件中的后置未来版本可被覆盖 | 存档头复算和隔离探针 |
| A02 | P1 | 存档接受无法应用的自由船锚点，落位失败前已修改环境 | 验证与提交链，隔离 F5 探针 |
| A03 | P2 | 甲板站姿缺支撑校验，船与玩家使用不同的岸区就绪条件 | 静态调用链 |
| A04 | P2 | 岸区安装尾段异常停在 `Installing`，交互重试接管不到 | 静态状态机 |
| A05 | P2 | 抓取暂停帧期间仍可提交胸钩交易，模式切换继承手柄扳机 | 静态事件顺序 |
| A06 | P2 | 两套观测入口短暂叠加倍率，抓帧只排除其中一套 | 静态调用链 |
| A07 | P2 | WATCH 延迟挂载的岩面栖点漏注册 | 现行场景、历史机测和基线回归 |
| A08 | P2 | 正常风暴续档恢复了时钟和目标海况，丢失入射涌浪过渡 | 真实天气阶段与数值复算 |
| A09 | P2 | 合法长浪钟下，CPU／GPU 波包插值权重分叉 | 浮点复算 |
| A10 | P2 | 半分辨率飞沫无法遮掉混入前层的后层颜色，退树后还会失去捕获 | 合成及节点生命周期 |
| A11 | P2 | 现行植被与风障的烘焙入口使用未装配区域或旧站点配置 | CLI／场景链和离树探针 |
| A12 | P2 | 海床成套烘焙逐件覆盖，末段失败留下混合版本 | 静态发布顺序 |
| A13 | P2 | 音频发行校验缺三个绑定，发行和审计入口漏验关键产物 | 工具实测、发行日志、配置 |
| A14 | P3 | 窗口原生尺寸变化可能被无关的设置改动覆盖 | 静态调用链 |
| A15 | P3 | 物理大气切原生云预览后，气溶胶合成仍读取已关探针 | 静态调用链 |
| A16 | P3 | 部分渲染资源分配失败缺回滚，灯泡延迟挂载漏注册 | 静态生命周期、模型元数据 |
| A17 | P3 | 涨退潮与标准、异常浪使用不同挡浪断面 | 现行几何复算 |
| A18 | P3 | 域规则恢复、输入校验和潮池缓冲暴露破坏失败原子性 | 已有程序集探针 |

## P1 航程保护

### A01 固定候选的头部读取与保护规则

`LoadCandidates` 先读主档，只有该调用返回结果才读备份。宽松扫描在顶层 `schemaVersion` 读到 `null`、字符串或布尔值时调用 `Utf8JsonReader.TryGetInt32`。当前令牌类型不对会抛 `InvalidOperationException`，越过 `Read` 的格式及 I/O 错误处理。正常主档加一个这类字段就会触发。有可用备份时仍能用截断 JSON 对照正常的回退路径。发布新档时还会用同一个读取入口重判当前两份档。 [VoyageStorage.cs](../../game/voyage/persistence/VoyageStorage.cs) 第 82、118、145、263、509 行附近。

同一个扫描在超过 64 KiB 时先看前缀，再由前缀内的 schema 决定是否扫剩余内容。顶层 JSON 按 `version: 2`、65 KiB 文本、`schemaVersion: 16` 的顺序写入，文件仍小于 256 KiB 的读入上限。扫描返回海岸版本 2 和空 schema，主档被归为普通无效文件。仅将 `schemaVersion` 移到长字段之前就会识别为未来档。保存入口允许直接覆盖前一种主档。 [VoyageStorage.cs](../../game/voyage/persistence/VoyageStorage.cs) 第 280–305、497–532 行。现有长档夹具分别检查超长字段在两个版本之前或之后。 [VoyageStorageRecoveryTest.cs](../../tests/VoyageStorageRecoveryTest.cs) 第 384–416 行。

隔离的 `voyage-boundary-probe.log` 记录三种错类型均抛 `InvalidOperationException`，截断对照返回 `RecoveredBackup`。后置未来 schema 主档长 66,605 字节，读档返回 `RecoveredBackup`，下一次 `Save` 覆写主档。备份字节保持。这两个行为都经过实际 `VoyageStorage`，头扫描的字段重排另用相同方法在本机 .NET 复算。

建议让头扫描在文件长度上限内按顶层键读取，先检查令牌类型，再解释版本。由同一结果决定解码、候选选择及轮转保护。验收加入错类型、空值、头部字段任意排列、大于 64 KiB 的晚到未来 schema、有效备份和覆盖前后字节摘要。已有可读旧版和现行格式按现有存档约定验收。 [航程存档指南](../guides/voyage.md#航程存档)

### A02 在落位前完成依赖转换和校验

船体保存坐标使用 `double`。存档结构只校验锚点有限，海图边界校验只处理已抛锚，游戏落位却会把所有非系泊船的锚点转为 `Vector2`。将主档船改成 `Free` 且 `anchorX=1e100` 能保存和重新读入。转换后的无穷值会在 `PlaceHull` 被拒绝。此时岛时、天气和值班簿已经开始恢复，`_pending` 仍在，物理步会继续走同一条提交路径。8:00 备份和 11:00 主档可用来观察部分状态提交。 [VoyageSnapshotValidation.cs](../../game/voyage/persistence/VoyageSnapshotValidation.cs) 第 36–52、146–166 行 · [VoyageRuntime.Persistence.cs](../../game/voyage/VoyageRuntime.Persistence.cs) 第 311–328、386–407 行 · [SurveyBoat.cs](../../game/voyage/boat/SurveyBoat.cs) 第 436–443 行。

隔离探针经普通 F5 装配，存档层返回 `Loaded`。多帧重复出现 `Boat pose and velocity must be finite`。取样时 `placing=True`、`control=False`、`hour=11.000`。航程相关源码与基线相同，探针在已复制的云补丁检出以无图形模式运行。

建议为落位准备阶段生成已校验的状态。只在实际抛锚时转换锚点，按海图和浮点范围验证。把程序编译、资源读取、可用泊位和碰撞就绪放在可失败的阶段，通过后由一个提交点更新船、玩家、天气和值班簿。遇到永久无效候选时用同一判定尝试备份，并以 `VoyageStorageRecoveryTest`、`WatchVoyageBackupTest` 加上上述 F5 特例证明，下个物理帧没有重复产生部分提交。

## P2 正式路径与资产契约

### A03 复位要同时验证玩家支撑和船的环境

`DeckFeet` 校验允许距离原点 6 m 的记录，运行时只用人体体积与碰撞判断净空。`{x:5,y:1,z:0}` 可以通过前者，在外海开阔位置通过后者，但已经超出船宽，提交后玩家会掉水。在玩家和工作艇分别位于两处岸区的岸上档里，流送只保证玩家落点附近岸区就绪，船位只对外海障碍做就绪查询。岸区预取 `PackedScene` 也未保证船周围的碰撞已挂载。将甲板接触范围、独立船位和碰撞就绪纳入同一个放置所有者。用 `WatchVoyageDeckTest` 加越舷、头部受阻和不同海区的人／船组合，验收真实支撑和原安全泊位回退。 [VoyageSnapshotValidation.cs](../../game/voyage/persistence/VoyageSnapshotValidation.cs) 第 137–144 行 · [VoyageRuntime.Persistence.cs](../../game/voyage/VoyageRuntime.Persistence.cs) 第 255–304 行 · [VoyageStreaming.cs](../../world/voyage/VoyageStreaming.cs) 第 211–218 行。

### A04 分段安装失败仍应可以清理与重试

在 LEGACY 岸区的测试副本中去掉场景上的 `Soundings`，保留海图调查数据。分段挂载可以开始，最后一个子树完成时 `InitializeMaterials` 才拒绝缺少的资源。装配游标已经到末尾，槽仍为 `Installing`，下次访问越界。失败槽的清理和交互重试只覆盖预备阶段。将装配尾段的高风险校验放在发布前，或者用显式失败结果释放已挂子树并回到可重读状态。用 `VoyageContentTest` 加最后分支失败、连续两次重试及立即退树，断言错误只报告一次、半装配和读取句柄都被回收。 [LegacyWatchCoast.cs](../../world/voyage/legacy_watch/LegacyWatchCoast.cs) 第 35–49 行 · [VoyageSceneAssembly.cs](../../world/voyage/VoyageSceneAssembly.cs) 第 26–31 行 · [VoyageSceneSlot.cs](../../world/voyage/VoyageSceneSlot.cs) 第 93–109 行 · [VoyageStreaming.cs](../../world/voyage/VoyageStreaming.cs) 第 163–169、304–317 行。

### A05 暂停和胸钩需要同一个输入所有者

图形模式进入 `CapturingPause` 后，树已暂停，玩家的控制状态直到抓帧回调结束才交接。始终接收输入的暂停入口会传入 `acceptsInput=false`，胸钩仍会从已开始的交互派发鼠标或扳机松键。在挂钩到达「松键」状态后，给同一个输入批次压入 Esc 和鼠标松键，抓帧尚未完成时可提交取挂。已有测试在暂停调用后等了物理步，Headless 走同步呈现路径。 [Main.Presentation.cs](../../game/Main.Presentation.cs) 第 77–91、110–126 行 · [Main.cs](../../game/Main.cs) 第 198–223、270–285 行 · [PatrolPlayer.ChestHooks.Input.cs](../../game/PatrolPlayer.ChestHooks.Input.cs) 第 19–38 行 · [PatrolPlayer.ChestHooks.Reach.cs](../../game/PatrolPlayer.ChestHooks.Reach.cs) 第 86–143 行。

胸钩打开会取消普通持物操作，然后使用空的来源状态。玩家先在普通模式压住扳机，再进入胸钩并继续改变扳机压力，在没有回到中立位时也能被认为是新按下。同手只记录一个手柄位，另一个手柄的松键能清掉第一个手柄仍按住的状态。交给同一输入路由记录设备、动作、按下和中立位，进入模态时同步撤销物品提交资格。扩展 `KeeperChestHooksTest` 和 `PatrolPauseCaptureFailureTest`，覆盖按住切模式、同批次暂停与松开、失焦、两个手柄及抓帧失败重试。 [胸钩测试](../../tests/KeeperChestHooksTest.cs) 第 183–205、364 行附近。

### A06 两套观测叠加倍率并污染暂停抓帧

玩家举起胸钩望远镜后，空处按 E 仍可选旧风暴 `Observe`。旧倍率与持物倍率分别写入观察表现和玩家相机，直到持物动画真正转移才停止其中一个。两个镜圈在同一画布层上的过渡可能重叠。暂停抓帧隐藏旧观测和钩提示，持物叠层仍可进入根视口截图。为相机倍率、镜圈和暂停快照设一个观测状态所有者，按下时决定本次入口。验证举镜后按 E、反向顺序、切 F6、暂停及失焦。 [PatrolInteraction.cs](../../game/PatrolInteraction.cs) 第 366–377 行 · [KeeperHandInput.cs](../../game/keeper/KeeperHandInput.cs) 第 60–72 行 · [KeeperBody.cs](../../game/keeper/KeeperBody.cs) 第 83–89 行 · [PatrolPlayer.cs](../../game/PatrolPlayer.cs) 第 405–415 行 · [暂停取图](../../game/ui/PauseFrameCapture.cs) 第 88–98 行。

### A07 流送的岩面栖点遗漏

`WatchStation` 创建海鸥栖息组件时只扫描已存在的 `GullPerchSource`。WATCH 场景此时的 `CoastalHabitat` 是占位节点，岩面栖点来自随后挂载的 `growth.scn`。区域完成回调只补了岸物和风，塔区另有显式栏杆注册。因而一次性扫描无法覆盖后到的岩面，问题同时影响同步装配和正式 F5。`GullFlightTest` 的岩面落脚断言有针对性，`WindowHabitatTest` 能证明资源确实带栖点。建议把栖点注册和退场清理绑定到同一区域生命周期。加双实例及延迟挂载用例，验证岩面和栏杆都能自然落脚。 [WatchStation.cs](../../world/WatchStation.cs) 第 113–140 行 · [WatchStation.Regions.cs](../../world/WatchStation.Regions.cs) 第 45–66 行 · [GullFlightTest.cs](../../tests/GullFlightTest.cs) 第 53–86 行。

### A08 实况天气快照与恢复后的海谱起点不同

以正式 `storm_landfall` 第 3 阶段推进 30 个环境秒为例。按入射涌浪 `Hs=6.8 m` 的转换，原会话已达到 1.879 m RMS，刚读档的海况仍在平静档约 0.65 m RMS。恢复暖机只推进大气，安装天气阶段给海洋设置新目标并把海谱过渡的已过时间归零，恢复 FFT 又以零步长提交。水丘的涌浪字段保存的是另一层的标量。跨进程续档会从错误的入射涌浪开始再过渡一次。建议为海谱的权威过渡状态提供恢复契约，并保留旧版没有这一信息时的显式初始化行为。用同一程序阶段、坐标和波相对比续档前后 RMS、波高、漂移及船体载荷。 [Weather.Programs.cs](../../world/weather/Weather.Programs.cs) 第 180–191、224 行附近 · [OffshoreSwellHistory.cs](../../world/weather/OffshoreSwellHistory.cs) 第 42–56 行 · [VoyageRuntime.Persistence.cs](../../game/voyage/VoyageRuntime.Persistence.cs) 第 355–366 行 · [Ocean.Voyage.cs](../../world/weather/Ocean.Voyage.cs) 第 218 行附近。

### A09 波包用相对时标保持 CPU／GPU 一致

主 FFT 已经使用双精度航程时钟，表面和近岸波包仍把绝对秒数转为 `float`。在 `524288.375 s` 处，两个 60 Hz 物理步把可表示的快照时间推进到 `524288.4375 s`。按 12 Hz 快照长度复算 CPU 插值权重为 `0.75`，GPU 相邻上传端点相差 `0.0625 s`，权重为 `1.0`。到 `2^21 s`，浮点时间格为 `0.25 s`，已大于波包更新周期。现有长航程用例可以进入该时钟范围，主要验证是否继续走钟。建议 CPU/GPU 共享近原点时标或同一归一化权重。加入活动近岸波包和较大航程时间，对照同一点的插值、浪翼和水面高度。 [Ocean.cs](../../world/weather/Ocean.cs) 第 73 行 · [WaveParticles.cs](../../world/weather/WaveParticles.cs) 第 93–126、171–176 行 · [波包着色器](../../world/weather/wave_particles.gdshaderinc) 第 94–95 行。

### A10 半分辨率飞沫的深度与复入

R10 的合成限制仍存在。前后两片各有 0.5 alpha 时，后片可以贡献 0.25 的预乘颜色，捕获结果只携带最近透明层深度。实体位于两片之间时，解析会接受这个最近深度，连同已经混入的后片颜色一起显示。用两片不同颜色的飞沫和中间实体做最短像素用例，对照原生与半分辨率，先确认相同边界再选择按深度层分开合成或回退。 [捕获](../../world/weather/shore_impact/shore_spray_capture.glsl) 第 63–70 行 · [解析](../../world/weather/shore_impact/shore_spray_resolve.glsl) 第 73–106 行。

整只 `SubViewport` 退树时，动态捕获视图先清掉 `_layers` 和解析资源。后续发射器注销遇到空 `_layers` 直接返回，留下已释放的视图。复入注册还能找到它，刷新再次因空状态返回。船的半分辨率飞沫也在退树释放捕获，按相同画质重新设置会早退。让注册器显式重建已释放的视图，在每次入树恢复独立捕获。扩展 `ShoreSpraySharedViewTest` 覆盖移除并重挂整只视口及同一艘船，确认半分辨率效果、原生回退和资源计数连续。 [ShoreSprayHalfView.cs](../../world/weather/shore_impact/ShoreSprayHalfView.cs) 第 35–70、73–101、205–211 行 · [BoatBreakingSpray.Half.cs](../../game/voyage/boat/BoatBreakingSpray.Half.cs) 第 21–24、66–70 行。

### A11 作者入口和运行场景的装配时机不同

文档的 `BakeHabitat` 命令用旧 `world/ecology/station.tres`。该资源指向现行 WATCH 场景，仍引用 `BasaltIsland/ColumnarBasalt`、`Satellite` 和旧路线，当前调查图又对应 Window。烘焙在离树实例上查第一处岩面会失败。11 月 30 日已经调整测试去用旧 WATCH 与 Kittiwake，CLI 的场景组合仍在。为旧站点维护专用的输入资源和配套测绘，或者在作者入口选择现行的 WATCH／Kittiwake 烘焙方案，启动即校验宿主。 [BakeHabitat.cs](../../world/ecology/BakeHabitat.cs) 第 16–36 行 · [烘焙资源](../../world/ecology/station.tres) 第 9–18 行 · [岛体与资产指南](../guides/assets.md)。

`BakeWindObstacles` 只把站点场景上直接配置的 `SurveyRoots` 拆进临时场景，再释放站点。现行塔体和仪器要等区域装配后才注册。按默认输出重烘会漏掉这些碰撞体，影响下一次生成的 `island_clearance.res`。建议明确声明测绘装配入口，在临时输出上执行塔轴遮蔽高度验收，再发布结果。已提交的风障图与重烘行为分别核验。 [BakeWindObstacles.cs](../../world/weather/authoring/BakeWindObstacles.cs) 第 15–55 行 · [正式站点](../../world/watch_station.tscn) 第 55、75–88 行 · [测绘验证](../../world/weather/window_coast/verify_survey.gd) 第 91–101 行。

离树装配探针确认两项源数据。生态计划实际打开 `res://world/watch_station.tscn`，旧岩面和旧副岛路径都缺失。风障 `SurveyRoots` 只有 `BasaltIsland` 和 `Harbour`。输出见 `authoring-roots-probe.log`。

### A12 同一版岸区的烘焙产物应成组发布

海床脚本先写水深和岸距，再计算潮池门槛与岩壁水线。损坏潮池参数、末段水线失败或后一路径不可写时，前几件正式资源已经覆盖。浮标打包用断言和 `void` 保存函数，失败状态未由命令结束路径统一返回。将计算和文件发布分段，把成套产物写到同文件系统的临时位置并验证，再发布。增加最后一项校验失败、目标路径不可写、缺目录或坏目录清单的用例，校验退出码和原产物摘要。 [BakeCoastalBed.cs](../../world/weather/authoring/BakeCoastalBed.cs) 第 28–32、56–57、77–78 行 · [浮标打包](../../world/voyage/marks/models/authoring/pack_buoys.gd) 第 8–24、98–100 行。

### A13 发行和审计验收需要检查实际产物

`check_audio_assets.ps1 -Release` 报三处未登记的场景绑定。船舱仪表使用 `pendulum_stop.wav`，锈箱使用 `hinge.wav` 和 `strike.wav`。后两段已有门廊用途记录，需补上新场景的实际绑定。预设排除的两段旧雨声仍被随包的旧 WATCH 测试场景引用。为该夹具改用已登记的等效音源，并将发行音频检查连同托管程序集和正式启动验收接入发行步骤。 [音频检查](../../tools/check_audio_assets.ps1) 第 307 行 · [旧 WATCH 场景](../../tests/shared/former_watch/station.tscn) 第 38–40 行 · [发行预设](../../export_presets.cfg) 第 8–10 行。

审计执行器按退出码和超时决定结果。退出 0 的历史 `watch-stations-final` 仍报告了无效 RID、内存指针和场景剔除错误。`CoastalHabitatTest` 把图像放在 `.godot/coastal-habitat`，矩阵未声明该目录，执行器也只扫直接子文件。建议让每个矩阵条目声明必要的通过标记、诊断白名单和产物，并在各次运行分配独立设置与存档。明确跨进程续玩夹具需要共享的档案。当前审阅把逻辑分组分别隔离，确定性状态变更的复现再按用例使用唯一文件。 [审计执行器](../../tests/run_playthrough_audit.ps1) 第 29–55、97–122、144–167 行 · [CoastalHabitatTest.cs](../../tests/CoastalHabitatTest.cs) 第 200 行。

## P3 配置与生命周期边界

| 编号 | 调用链与触发 | 建议和回归 |
| --- | --- | --- |
| A14 | 设置面板已打开后用系统拖动或最大化窗口。显示页更新窗口尺寸的现场记录。随后改音频或胸钩操作，`SettingsPanel` 从所有控件重新生成并应用草稿，显示页按打开时的选项重新设置窗口。 [SettingsPanel.cs](../../game/settings/SettingsPanel.cs) 第 191–242 行 · [DisplaySettingsPage.cs](../../game/settings/DisplaySettingsPage.cs) 第 39、91–97、173–205 行。 | 按字段应用与取消设置，窗口尺寸用当前的窗口状态所有者。给 `PatrolSettingsTest` 加设置打开前后各一次原生尺寸事件，以及更改操作设置、取消和重启的组合。 |
| A15 | 物理大气和不透明空气透视已活跃时开 `UseNativeCloudPreview`。预览关闭云合成发布，`FramePreDraw` 仍进入空气透视，要求两个天空探针可用，随后每帧抛异常。 [MaritimeLight.cs](../../world/weather/MaritimeLight.cs) 第 169–175、227 行 · [MaritimeAerialPerspective.cs](../../world/weather/atmosphere/MaritimeAerialPerspective.cs) 第 47–49 行。 | 用同一有效预览状态同时切换云、空气透视和雾。扩展 `DaylightUpgradeTest`，等待 LUT 和探针活跃后切换、切回，检查渲染错误和画面。 |
| A16 | 云渲染先分配追踪着色器，再分配解析、缓冲和采样器。后续分配抛错时，构造未赋值，后续渲染回调还能重复尝试。另有门廊发光面的晚到注册问题。风暴电路只扫描一次，流送过程中门廊模型可以在电路初始化后才挂入，近雷压降只改变灯光强度，漏掉晚到灯泡材质。 [CloudRenderGpu.cs](../../world/weather/cloud_rendering/CloudRenderGpu.cs) 第 32–52 行 · [FixtureCircuit.cs](../../world/storm_fixtures/FixtureCircuit.cs) 第 21–63 行 · [塔楼场景](../../world/lighthouse/lighthouse.tscn) 第 105–107 行。 | 用临时资源集合管理云分配，故障注入应释放本轮已成功的 RID。门廊在挂载时登记、应用当前电压并在卸载时解绑。结合 `StationDetailStreamingTest` 与 `StormFixtureTest`，判断灯光和发光表面同步。 |
| A17 | 标准长涌浪的挡浪调查只接收海面抬升，异常浪使用实际潮位。按已提交的旧栈桥桩几何，在 −0.9、0、+0.9 m 潮位的横截面约为 10.764、10.496、10.228 m。标准路径长期使用 10.496 m。更新的挡浪掩码也只从零潮水上格开始。 [Ocean.cs](../../world/weather/Ocean.cs) 第 597 行 · [Ocean.Special.cs](../../world/weather/Ocean.Special.cs) 第 164–165 行 · [Horizon.cs](../../world/weather/Horizon.cs) 第 103–130 行。 | 向标准和异常浪提供同源潮位与相同测绘断面，通过带滞回的更新策略限制重算。`SwellShelterTest` 扩展到只变潮位的工况，比较低潮刚露出的礁面和高桩断面的透射。 |
| A18 | 在已有领域程序集复算三个边界。`WeatherTimeline.Restore` 在拒绝候选第二阶段后留下第一阶段，先前流程已丢失。`GullFlightCycle.Approach(NaN)` 在报错前把飞行切为降落。潮池公开数组写入 `NaN` 后仍返回隔离状态和非有限水高，并绕过变更追踪。 [WeatherTimeline.cs](../../architecture/Watcher.Domain/Weather/WeatherTimeline.cs) 第 62–75 行 · [GullFlightCycle.cs](../../architecture/Watcher.Domain/Environment/GullFlightCycle.cs) 第 53–57 行 · [TidePoolState.cs](../../architecture/Watcher.Domain/Coast/TidePoolState.cs) 第 13–42 行。 | 先构造和校验整个天气恢复，再提交。海鸥在任何状态变化前校验参数。潮池用只读视图访问数组。为各自的失败路径补回归，并覆盖现有预约和涨落规则。 |

下面几个条件适合随对应批次验证，涉及的实景边界还需用专门夹具固定。

- **工位与撬箱触达。** 工位通过眼睛朝向、距离筛选，点按时能绕过手的触达判断，待用可通行背侧位置验证。锈箱使用 1.6 m 的瞄准范围和时间轴推动撬动，手臂 IK 可以在手够不到时仍到达弹盖时点。现有箱测试把站位放在约 0.55 m。应复用已编辑的操作标记和可用的手部触达规则，补正侧、反侧、遮挡和最远成立位置。 [FacilityBench.cs](../../world/island/window_facilities/FacilityBench.cs) 第 113–117 行 · [RustedBox.cs](../../world/interaction/rusted_box/RustedBox.cs) 第 95–123 行 · [KeeperRustedBoxTest.cs](../../tests/KeeperRustedBoxTest.cs) 第 38 行附近。
- **雨深对移动箱盖的失效。** 正式补给栈桥锈箱转动不透明盖板。移动雨障显式注册门廊门，箱盖走静态遮蔽刷新。固定机位和稳定风时，旧深度可以留下合箱轮廓。应让资产声明可动遮蔽区域，给分层雨夹具加入官方栈桥实例，保持相机不动读深度。 [RustedBox.Pry.cs](../../world/interaction/rusted_box/RustedBox.Pry.cs) 第 205–210 行 · [WatchStation.Regions.cs](../../world/WatchStation.Regions.cs) 第 63、94 行 · [PrecipitationCover.cs](../../world/weather/PrecipitationCover.cs) 第 54–67 行。
- **远岸音频的重复装卸。** 只让 `WatchStation` 退树再入，保留 `VoyageRuntime` 时，站点释放远岸雨声、房间和岸击作用域，航行侧的登记只在 `Configure` 执行。相反，只替换航行节点也可让旧作用域留在站点。建议把音频租约与区域状态的可重入绑定一起管理。用时钟夹具的退树结构复核双站点声部、档位和总线隔离。 [VoyageRuntime.cs](../../game/voyage/VoyageRuntime.cs) 第 76–115 行 · [Soundscape.cs](../../world/soundscape/Soundscape.cs) 第 202–206 行 · [VoyageEnvironmentClockTest.cs](../../tests/VoyageEnvironmentClockTest.cs)。
- **岸浪异步任务故障后的资源释放。** 获取已完成任务结果在清空句柄之前，首个任务失败可以阻止后续调查和另一条挡浪链清理。先取出并清空所有权，在 `finally` 中释放剩余资源，保留原故障并允许新查询。补主调查和交叉浪任务各一次故障注入，沿用岸浪和 FFT 现有失败夹具。 [WaveShelterUpdates.cs](../../world/weather/WaveShelterUpdates.cs) 第 108–145 行 · [SwellShelterField.cs](../../world/weather/SwellShelterField.cs) 第 159–176 行。

## 在途云渲染补丁

| 编号 | 差异证据 | 建议和验收 |
| --- | --- | --- |
| W01 | 每个半分辨率像素从 32 个蓝噪声切片变成只访问其中 8 个。显示帧直接推进游标，棋盘追踪使固定像素每四帧更新一次。以实际 atlas 的全部 1,024 个瓦片位置，按同样 32 次访问、每 8 次更新一个周期计算，归一化功率从 0.219 到 4.453，平均抖动偏差 RMS 从 0.0055 到 0.1073 个步长。 [游标](../../world/weather/cloud_rendering/CloudBlueNoise.cs) · [棋盘相位](../../world/weather/cloud_rendering/cloud_camera.gdshaderinc) · [现有阈值测试](../../tests/CloudBlueNoiseTest.cs)。 | 让各棋盘相位都能访问完整序列。测试从实际逐相位提交的游标索引计算逐像素偏差和周期能量，保留现有全切片测试。对象的可见频闪仍需同机位回放。 |
| W02 | 新追踪样本能混入已经移开的前方云。叠加函数核对的是不透明场景深度。晴空同深度下，云缘邻域同时有空与厚云时，方差窗可以保留旧前层的全部 alpha。示例中新样本 alpha 为 0、旧样本为 1，结果约 0.75，随后以新样本深度写回。在同一半像素中用新几何描述了旧前层辐亮度。 [追踪 include](../../world/weather/cloud_rendering/cloud_trace.gdshaderinc) 补丁第 279–309、344–345 行。 | 只用相同前缘或有效云体的历史。对照移动云缘显露空域、不同单体交叉和镜头切换，分别采新样本与提交的 alpha、深度、历史权重。 |
| W03 | 宽 2 像素的视口半宽为 1。奇相位对应的半像素不存在，但解析仍可生成索引 1 并读取放电附件。 [解析 include](../../world/weather/cloud_rendering/cloud_resolve.gdshaderinc) 补丁第 91–99、145–158 行。 | 任一半分辨率维度小于 2 时启用全量追踪或适当限制索引。增加窄视口、放电、缩放和恢复常规视口回归。 |
| W04 | C# 相机块尺寸 84 个浮点数与着色器 3 个 `mat4`、9 个 `vec4` 一致。`SeaSkyCachePipelineTest` 重复常量，但纹理槽用例不绑定相机。新放电附件每个活跃视图按尺寸约增加 1080p 3.96 MiB、4K 15.82 MiB。工作区的 11 个 `.glsl.import` 另外多了末尾空行，`git diff --check` 会报。 [GPU 资源](../../world/weather/cloud_rendering/CloudRenderGpu.cs) · [槽复用回归](../../tests/SeaSkyCachePipelineTest.cs)。 | 从有名布局类型导出相机块大小，用紧凑与回退路径的实际渲染读回验证。用两视口同配置反复开关对照活跃附件容量。入库前单独复核导入元数据。 |

蓝噪声复算按 PNG 每个切片的值 `rank` 转成 `(rank + 0.5) / 256`。基线索引 `t` 遍历 32 次，补丁索引 `(q + 4t) % 32`，`q` 来自棋盘相位次序 `(0,0)、(1,1)、(1,0)、(0,1)`。对每个像素的高低半区序列计算归一化傅里叶功率，再汇总所有瓦片位置。可用 `cloud-blue-noise-phase.mjs` 和 `cloud-blue-noise-phase.json` 重算。结果描述采样规律和附件理论容量，画面与耗时分别由回放判断。

## 可直接清理的接口与写死规则

### 删除前的引用证据

Roslyn 对 1,217 份 C# 运行两套条件解析，索引 25,355 处声明和源文件行号。得到 34 个无同名 C# 读取的候选和 64 个只有测试或原型引用的生产成员。再按名称和下划线形式复核 C#、GDScript、着色器、场景、资源、测试、工具和文档。`CrestFronts.GetResetReason`、`GetSurveyWork` 是有价值的反例，`RealTimeStormCrestGate.gd` 通过 `has_method` 和动态调用消费。保留停止时机、渲染器、编辑器及离线作者入口可达的能力。 [动态夹具](../../tests/RealTimeStormCrestGate.gd) 第 31–40 行。

| 候选 | 仓库内清理边界 |
| --- | --- |
| `VoyageChart.DestinationBedBounds` | 全库仅有属性声明。`VoyageChart` 为普通 C# 类型。保留正式测深和目标区纹理创建。 [VoyageChart.cs](../../world/voyage/VoyageChart.cs) 第 45 行。 |
| `SeaPhenomenonDirector.IceSampleId`、`TryPushIce` | 普通内部 C# 类中无调用的常量和包装。保留实际海冰生成、接触和调查条目。 [SeaPhenomenonDirector.cs](../../game/voyage/offshore/phenomena/SeaPhenomenonDirector.cs) 第 7、72 行。 |
| `FftSea.BandWeather`、`Weather.SampleRainField` | 内部只读访问及包装无调用。保留缓存字段、`CurrentRainField`、正式采样与 CPU／GPU 雨场对照。 [FftSea.cs](../../world/weather/FftSea.cs) 第 261 行 · [Weather.RainField.cs](../../world/weather/Weather.RainField.cs) 第 102 行。 |
| `RustedBox.Prying` | 内部便捷属性无读取或属性绑定。保留 `RustedBoxState.Prying` 和 `State` 等现有夹具观察点。 [RustedBox.cs](../../world/interaction/rusted_box/RustedBox.cs) 第 92 行。 |
| `TIDE_DEBUG_BARRIER`、`CANVAS` | 两个着色器常量无读取。数值 1 的潮池热图和数值 5 的表面导入模式仍有运行路径。只删除常量符号。 [潮池 include](../../world/weather/tide_pools.gdshaderinc) 第 12 行 · [表面着色器](../../world/materials/painted_finish.gdshader) 第 21 行。 |

每项用检索结果和相应编译或局部回归确认删除边界。`SurveyWalker.ReadInput`、`IslandClock.SolarDirectionChanged` 等公开成员还应做接口契约核查。`WeatherStageEffect.Activate` 现行执行由 `CompiledWeatherProcess` 编译的工厂完成，可在收敛天气所有者时连同调试及作者入口终审。 [SurveyWalker.cs](../../game/locomotion/SurveyWalker.cs) 第 108 行 · [IslandClock.cs](../../world/weather/IslandClock.cs) 第 15、131 行。

### 决策和值的所有权

| 候选 | 当前代价和局部改法 |
| --- | --- |
| 船设备极限散落在存档与设备 | 探照灯角度、舱底及燃油容量有多处定义。将单位、合法范围和序列化校验交给各自设备契约，旧存档只保留有版本原因的迁移范围。测试每个上界及越界。 [设备存档校验](../../game/voyage/persistence/VoyageSnapshotValidation.cs) 第 170–186 行。 |
| 天气规则平行实现 | 风速和雨率上限、风向跨 0° 插值分别出现在域层和 Godot 包装。让纯规则返回同一结果，保留引擎向量与场景应用在现有适配层。用两侧边界、方向回绕和生成雨场对照验收。 [AtmosphericPlayback.cs](../../architecture/Watcher.Domain/Weather/AtmosphericPlayback.cs) 第 7 行附近 · [HorizontalWind.cs](../../world/weather/wind/HorizontalWind.cs) 第 41 行附近。 |
| 站点身份、组和坐标 | 外海硬障碍组在艇、漂浮物、冰排各自声明。出海提示和流送细节有零原点假设，现海图主岸正好在原点。统一节点组契约，让已有海图配置提供中心。用主岸复制后平移的海图验证独立分配和接触。 [SurveyBoat.Offshore.cs](../../game/voyage/boat/SurveyBoat.Offshore.cs) 第 17、72–73 行 · [OffshoreVoyageOpening.cs](../../game/voyage/OffshoreVoyageOpening.cs) 第 60 行。 |
| 字符串、提示与姿态 | 胸钩提示、操作设置及箱满提示绕过已有 `UiText`，README 还写三个胸钩。同步四钩和两种操作方式，让已有文本表承担 UI 和手柄提示。默认持握姿态在物品没有覆盖值时重复计算，可直接复用一份结果。 [操作设置](../../game/settings/ControlsSettingsPage.cs) 第 6–24 行 · [胸钩提示](../../game/PatrolPlayer.ChestHooks.Prompts.cs) 第 49–86 行 · [持握姿态](../../game/keeper/KeeperUpperBodyAnimation.cs) 第 48–61 行。 |
| 重烘影响无关旧双岛地形 | `Geology` 一条随机序列承担岩帽筛选、断面和装饰。更改前面的区域会改变后面的保留结果。旧工程若继续扩建，先冻结旧资源散列及调查断言，再按地块坐标和用途派生确定种子。 [旧岛生成](../../world/island/authoring/Geology.cs) 第 43–103 行。 |
| 生产和原型的引用环 | 正式 WATCH 藏有原型目录里的构造脚本、布局 JSON 和材质 include。启动脚本也支持已导出的性能回放。迁移生产依赖后，可建立独立回放预设收窄发行图。逐一保持海图动态路径、正常启动、发行续档和回放入口。 [正式岛体](../../world/island/window_station/window_island.tscn) 第 5、14、22 行 · [启动脚本](../../game/startup.gd) 第 3–20 行 · [既有迁移计划](watch-runtime-refactor-plan.md)。 |
| 可复现的工具输入 | Godot 缓存按 SDK 名与安装标记复用，显式更换同 SDK 引擎或模板目录也可能命中旧缓存。雨场配对仅保存 `HEAD`。记录实际引擎／模板、输入摘要及工作区差异，常规验证运行雨场生成器的 `-Check`。 [引擎缓存](../../tools/godot.ps1) 第 25–36、132–180 行 · [雨场配对](../../tools/measure_rain_upgrade.ps1) 第 19–40、79–83 行。 |

四钩的开局物品、先空手再空钩、锈箱本局状态，以及动作层的先后顺序来自明确的玩法契约。兼容的存档版号、着色器绑定号、物理标定和同源生成结果按各自契约验证。样本中存在 GDScript、资源和编辑器调用证明的 Public 成员，以及手工工具、旧 WATCH、守望员评审和独立卷积实验等入口。 [巡视与站点指南](../guides/runtime.md) · [离线烘焙索引](../index.md#三场景入口与离线烘焙脚本速查)

解析按声明的起止行定位到 14 个至少 30 行的 `game/`、`world/` 和领域层手写 C# 方法。优先拆实际多职责的路径。`ValidateStateHeader` 同时辨认格式、拒绝不一致的标记并检查多个扩展包，可沿 A01 把头规范化和扩展校验各放一处。`ReceiveHelmPanelInput` 同时决定模式进入、设备接管和按钮派发，适合在 A05 按输入归属与面板操作拆。`KeeperBody.PresentHands` 的装备层与持握表现可沿 A06 明确顺序和所有者。再用现有手部、油门及存档回归核对动作时序。 [存档规则](../../game/voyage/persistence/VoyageStorage.cs) 第 333 行 · [驾驶台输入](../../game/PatrolPlayer.HelmPanel.cs) 第 45 行 · [手部表现](../../game/keeper/KeeperBody.cs) 第 81 行。

## 历史问题复核

11 月 26 日原始审阅点 `cd7191ac` 是当前基线的祖先。11 月 27 日原报告的 `4a697627` 对象在本地不可读，移植记录与实际合入的提交可用。11 月 29 日证据包的 `summary.json` 给出了最终尝试的 20 个失败或超时用例，现行矩阵保留 157 个原用例并增加 3 个。11 月 30 日针对首见、流送和海面更新做了配对验证，`ShoreDebrisTest` 与 `WindDetailSpectrumTest` 的两项旧失败同样列入本轮补跑。 [原审阅](watcher-code-audit-2026-11-26.md) · [移植](watcher-review-port-2026-11-27.md) · [路线复测](watcher-playthrough-audit-2026-11-29.md) · [性能后续](watcher-performance-followup-2026-11-30.md)

| 旧号 | 当前代码、资源和覆盖 |
| --- | --- |
| R01 | 原南岸问题属于扩建 B 岛资源。现行 WATCH 已用 Window 岩体，生产 LEGACY 的 cliff 和测深 Git blob 与扩建前 A 版一致。`PlayerPatrol` 和 `CoastalTraversal` 分别覆盖现行与岸线对照范围。 |
| R02 | 未知泊位已有备份回退、字节归档和轮转检查，见 `c0eb4125` 与 `WatchVoyageBackupTest`。新发现 A01 检查的是头部和极端字段顺序。 |
| R03 | FFT 范围谓词进入存档和海面恢复，浪钟恢复使用双精度。`WatchVoyageBackupTest` 覆盖两个时钟越界，`VoyageStorageRecoveryTest` 覆盖边界值。A09 检查范围内的岸浪浮点精度。 |
| R04 | 长按驾驶和 E 双筒入口已有按下和释放归属，驾驶时排除步行观测。`WatchPlayerInteractionTest` 走正式输入。A06 属于新增胸钩望远镜与旧入口的组合。 |
| R05 | `83e36fba` 接入岸区退树清理、读取领取和复入等待。`VoyageContentTest` 覆盖读取竞争、装配撤离和已安装复入。原案的 `Staged` 后立即退场可加直接计数。A04 是装配回调失败的另一条路径。 |
| R06 | `55779bc0` 为外海方形浪提供无岸遮蔽查询。`SquareSeaTest` 从远海无挡浪场起步。 |
| R07 | `de4d06ef` 让流送岸区同步登记雨深、云影和时钟；现行门廊湿面还有 `1d8228cd`。有 `VoyageRainDepthTest` `RainCoverParity`，移动箱盖是后续动态资产条件。 |
| R08 | `LanternFogFlow` 退出时请求重新就绪，复入重建密度纹理。`LanternFogFlowTest` 检查三次脱挂和绑定。 |
| R09 | `CloudRenderGpu` 用独立 RID 快照保存绑定，`SeaSkyCachePipelineTest` 置换有效纹理模拟槽复用。待提交补丁保留这个方法。 |
| R10 | 半分辨率近远透明层混合仍使用一个深度，见 A10。原生档和两种质量间切换分别验证。 |
| R11 | `56675aa2` 将门区改为 X/Z 精确裁剪。领域用例、旧夹具资源和现行 LEGACY 的 A 版缘线对此各有依据。 |
| R12 | `SurveyBoat` 探测整个回旋盘并加船体足迹半径。`SurveyBoatTest` 用 Kittiwake 斜向浅水验收低潮与涨潮。 |
| R13 | 甲板脚点使用船体局部坐标恢复，旧版本和受阻回泊见 `WatchVoyageDeckTest`。A03 给出补足支撑和双位置就绪的边界。 |
| R14 | `55779bc0` 接入远岛水柱的海图海床。`VoyageSeaContinuity` 用目标岸区的压力水柱对照。 |
| R15 | `56675aa2` 合成装置场景根与锚点变换，落盘前验证 `Finish` 与地坪配方。`IslandRegionsTest` 与 `StationConfigurationTest` 对照。 |
| R16 | `8707419b` 用地形局部坐标存足印，并按现场变换查水线。`55779bc0` 让水下效果用海图相位。已有原点迁移回归。 |
| R17 | `16d9bb9e` 上报进入设置前最近的正常窗口尺寸。`PatrolSettingsTest` 覆盖该顺序，A14 涉及设置已打开后的变化。 |
| R18 | `b1743598` 将不兼容视口和掩码导回原生。离岸暂停也清除越浪状态。`ShoreSpraySharedViewTest` 对不同发射器、视口层检验。A10 另有整视口复入缺口。 |
| R19 | 现行 LEGACY 保留扩建前 cliff `daf5a16f` 和测深 `8873051e`，旧 B 测点差异保留为历史证据。旧版 `Geology` 继续共享 RNG，独立区域重烘仍应保留随机稳定性验收。 |

## 覆盖与验证账目

| 范围 | 跟踪文件／源码 | 主要追踪链 |
| --- | ---: | --- |
| `game/` | 849／338 | F5 与 F6、输入、暂停、设置、Keeper、持物、航行控制、存档和设备 |
| `world/` | 2,611／881 | 站点装配与声场、地形测绘、天气、海谱、潮池、岸浪、云、光、后处理和玩法资源 |
| `architecture/` | 49／45 | 领域边界、天气过程、路线、步态、潮池、声学、日志本及领域测试 |
| `tests/` | 890／436 | 启动、按键、状态、物理、像素、发行、超时、历史实验和两版矩阵 |
| `prototypes/` | 230／50 | WATCH 布局与材质、Keeper 评审、卷积实验、作者工具和已生成产物的消费方 |
| `tools/` | 21／21 | Godot、平台、文档、音频、生成公式、性能采集及报告脚本 |
| 文档与根配置 | 620／0 | 正式入口、autoload、输入、导出、历史结论、作者入口和验证约定 |

路径账含 5,270 项，脚本、着色器与工具源码 1,771 项。文本扫描包含场景、资源和导入映射，共 4,050 项。识别 1,929 个 UID 所有者，重复为零。从配置和源码提取 4,081 个带引号的路径引用，其中 2,879 个定位到跟踪文件，345 个定位到 UID。7 个未直接匹配主项目路径的结果来自动态资源前缀、独立卷积项目的本地路径或生成物，以及航程故障夹具的有意缺失路径。二进制包按入口关系和命中的运行或作者用例检查，GLB 灯丝、海图数据和旧海岸的 Git 对照均有单独依据。审阅深度由调用链和候选风险决定，覆盖账中的目录统计包含自动盘点。 [项目入口](../../project.godot) · [总索引](../index.md)

### 当前运行结果

| 验证 | 结果 |
| --- | --- |
| 基线导入、C# 构建、领域 | Godot `Import` 和 `Build` 通过。领域测试使用本地 NuGet 缓存和允许本机回环的 `testhost`，70 项通过。首次缺 `DOTNET_CLI_HOME`，随后有默认源不可用和沙箱回环超时的记录。 |
| 全部逻辑矩阵 | `run_playthrough_audit.ps1` 按 ID 分四组隔离执行全部 86 项。73 项退出 0，11 项非零退出，2 项超时。20 个历史项中的当前结果见下表。额外非零的 `voyage-input` 和 `BuoyMooringTest` 分别停在驾驶交接的连续碰撞断言和离开舵位断言。 |
| Keeper 与数学补跑 | `KeeperAnimationMixTest`、`KeeperIdleLayerTest`、`KeeperGaitLayerTest`、`KeeperWeatherLayerTest`、`KeeperTelescopeTest`、`KeeperRustedBoxTest`、`StationConfigurationTest`、`FftSeaTransformTest` 均退出 0。`ShoreWaterQueryParity` 首次缺环境参数，按 `record`／`verify` 配对后分别写入与核对 120 条记录。11 月 30 日留存的高处干岸物断言及独立 Fourier 导数断言仍分别在 `ShoreDebrisTest`、`WindDetailSpectrumTest` 未通过。 |
| 基线 Forward+ | 16 个选定工况，13 个退出 0。`render-voyage-input`、`CloudBlueNoiseTest` 和历史南岸 4K 未通过。云镜头、云绑定、云影、倒影槽、灯室雾、迁址乳状云、雨深、飞沫共享视口、暂停抓帧故障、旧岸栖息及巡视路线均有通过记录。暂停两项含故障注入诊断。旧岸栖息生成 11 张 PNG，因 A13 所述采集限制手工收录。 |
| 云补丁 Forward+ | 独立 `Import`／`Build` 通过。镜头切换、附件绑定、云影和倒影槽复用退出 0，`CloudBlueNoiseTest` 和基线命中同一夹具断言。W01 另用实际 atlas 复算。 |
| 音频发行和 Windows 包 | `check_audio_assets.ps1 -Release` 确认 A13 三项登记缺口。第一次 Godot 发行构建报三个 `NU1101`，仍产生 EXE／PCK，缺 `watcher.dll`。在隔离的 NuGet 配置加入仓库缓存的三个 Windows x64 .NET 8.0.34 运行包后重做导出，得到 EXE、PCK、`watcher.dll` 与 Windows 托管数据目录。正式启动加载 `main.tscn`、流送设施并正常退出。两个发行长航线的结果见下表。 |

两版 `CloudBlueNoiseTest` 均先打印 atlas 静态功率 `0.010/0.079`，再报选择器没有改变输出。夹具名为 `gradient` 的首张截图由现行 `sky.tscn` 创建，`CloudJitter = 1` 已启用蓝噪声。下一步也把渲染器设成蓝噪声。先明确两张截图各自的入参，再复测切换、冻结和 W01 的相位。 `MaritimeLight` 在建合成器时把场景值赋给它。 [当前夹具](../../tests/CloudBlueNoiseTest.cs) 第 91–111 行 · [天空配置](../../world/weather/sky.tscn) 第 90 行 · [绑定](../../world/weather/MaritimeLight.cs) 第 115 行。

连续碰撞的快速断言也做了独立探针。`Piloting` 第一次成立时仍在座舱交接，`ContinuousCd=False`。下一个物理步由船体更新为 `True`。将测试改为等待这一状态的临时副本随后完成 1,150.1 m 出港、原点迁移、下水上船、续档、两个靠泊和边界用例。LEGACY 最后达到离泊位 2.46 m、速度 0.65 m/s。探针退出后有 3 个 `ObjectDB` 实例诊断。`PatrolPauseTest` 的早退另有排队条件，登船动作尚未完成时只将接管舵位入队。应分别等待登船、舵位接管、船体物理和相机交接。`BuoyMooringTest` 仍需用浮筒站位、甲板净空与接管状态继续定位。 [连续碰撞测试](../../tests/VoyagePatrol.cs) 第 74–86 行 · [船体更新](../../game/voyage/boat/SurveyBoat.cs) 第 137–155 行 · [登船交接](../../game/PatrolPlayer.BoatTransfer.cs) 第 13–24、50–55 行。

`RuntimeDebugConsoleTest` 从中立起步只等 8 个物理步就断言已恢复推力。按当前弹簧系数复算，8 步杆位约 0.0551，第 13 步才越过入档门槛 0.12。应先检查输入恢复，再等实体油门入档。`KeeperDeviceControlsTest` 仍在等待港区后立即点数按需挂载的仪器，现行输出停在数量断言。给夹具分别等待 `Instruments`、峰顶和实际动作就绪。`StationSmoke` 的八次失败都在浮筒与中心波高比对，实际浮态用四点均值。用同一时刻、同一浮筒足迹复核。 [控制台夹具](../../tests/RuntimeDebugConsoleTest.cs) 第 589–606 行 · [设备夹具](../../tests/KeeperDeviceControlsTest.cs) 第 196–209 行 · [浮筒夹具](../../tests/StationSmoke.cs) 第 200–213 行 · [浮筒浮态](../../world/harbour/Buoy.cs) 第 66–82 行。

用于验证正式 F5 的 `WatchOffshoreResumeTest` 在 Godot .NET Headless 下完成外海存档恢复、操舵和光学交接，退出时记录 150 个 `ObjectDB` 实例诊断。用 Windows 发行版经 `--script` 启动同一夹具，固定步进及限帧的尝试均超时。最后日志位于资源加载阶段。官方模板禁用 `--main-pack` 和直接覆盖场景路径。使用默认入口启动的发行对照在 33.64 s 内完成，退出 0。

发行续档采用包内 `north-reach-platform-breeze`。该用例先保存指定海图点，正式 `Main` 读取并恢复船与玩家，随后夹具等待 `IsPlacing` 完成，核对舵位输入、自由船系泊状态和海图位置。发行包在隔离配置下驶过平台入口和平行穿行段，退出 0，未报告错误，耗时 90.04 s。两段共 3,607 个采样帧。 此次用途为功能验证。 [外海续档夹具](../../tests/WatchOffshoreResumeTest.cs) · [北海回放](../../tests/VoyageRouteReplay.Obstacles.cs) 第 29–50、86–114 行。

### 11 月 29 日的 20 个未通过项

本轮全部复跑，5 个退出 0，13 个非零退出，2 个超时。已复现的早期夹具断言和仍待验证的后段在对应行标明。

| 历史 ID | 基线复跑与归因 |
| --- | --- |
| `kittiwake-breeze` | 非零。自动靠泊在 `(12.82,1514.86)` 超时。 |
| `legacy-breeze` | 非零。自动靠泊在 `(-1114.43,894.38)` 超时。 |
| `kittiwake-squall` | 非零。WATCH 出港卡在 `(-1.30,60.83)`，未到 `(-20,61)`。 |
| `legacy-squall` | 外层 360 s 超时，保留轨迹和日志。 |
| `kittiwake-dock-probe` | 非零。就近对准停在 `(13.24,1515.55)`，无法靠泊。 |
| `legacy-dock-probe` | 外层 190 s 超时，保留启动与回放日志。 |
| `StationSmoke` | 非零。八次浮筒判定，见四点采样差异。重复设备 ID 错误是有意的拒绝夹具。 |
| `PlayerPatrol` | 退出 0。`5818c377` 更新正式塔区及碰撞就绪等待，当前完整路线通过。 |
| `GullFlightTest` | 非零。`rock=False, rail=True`，见 A07。 |
| `PatrolPauseTest` | 非零。首个失败提前到上甲板后 E 尚未接管舵位，尚未走到历史的暂停字段断言。 |
| `RuntimeDebugConsoleTest` | 非零。恢复油门的固定步数断言，见机械杆位复算。 |
| `KeeperDeviceControlsTest` | 非零。未发现五项设备，见区域就绪条件。已到达此前的驾驶杆位检查。 |
| `WatchVoyageBackupTest` | 退出 0。现行 F5 恢复、耗时超限回退和下一次保存均通过。 |
| `render-voyage-input` | 非零。现行首个失败在接管时的连续碰撞断言。延后一物理步后完整的 Headless 探针通过，图形硬跳路径仍待按新条件核验。 |
| `release-kittiwake-roundtrip` | 非零。发行包完成启动、操舵和两个外海航段，在 Kittiwake 由 `(21.45,1512.37)` 向 `(5.8,1522)` 对泊时超时。保留回放与逐帧 CSV。 |
| `release-legacy-roundtrip` | 非零。40 mm/h 夜暴雨出港回放推进 390 游戏秒，在 `(−0.31,57.80)` 未到 `(-20,61)`，保留 26,297 帧的路径和时序。 |
| `CoastalHabitatTest` | 退出 0。已切换到旧 WATCH／Kittiwake，现行截图已收录。 |
| `render-rain-interior` | 退出 0。现行夹具使用已挂载的旧塔和匹配玻璃。 |
| `render-player-route` | 退出 0。正式巡视路线上次缺少的塔入口已覆盖。 |
| `perf-storm-shore-4k` | 实际绘制 3840×2160。首绘后夹具报告需在活动且有支撑的玩家上采集，进程随后以 `0xC0000005` 结束。未纳入性能样本。 |

连续航路的控制器只取 WATCH 航道首个转折点，正式港湾夹具逐点覆盖 12 个航道点，本轮 `harbour-roundtrip` 退出 0。历史远岸回放失败保留为待校准路径与控制问题，短程通过也只证明其实际覆盖的动作。 [导航回放](../../tests/VoyageRouteReplay.Buoys.cs) 第 29–62 行 · [港湾回归](../../tests/WatchHarbourPassage.cs) 第 24–58 行。

### 证据与复跑位置

本地原始输出位于仓库根的 `.godot/refactor-audit-20261201/`。`coverage-paths.jsonl`、`resource-refs.jsonl`、`syntax-*.jsonl` 和 `literal-branches.jsonl` 留存覆盖账。`run-ledger.csv` 汇总各组，`logic-*`、`render*`、`release*` 各有 `runs.jsonl`、启动参数和逐用例日志。数值脚本及存档探针日志一同保留。基线检出在 `.godot/worktrees/refactor-audit-20261201/`，补丁检出在 `.godot/worktrees/refactor-audit-pending-20261201/`。导入、构建和领域结果在各自的 `.godot/validation/`。

## 实施批次

| 批次 | 归属与改动 | 完成条件 |
| --- | --- | --- |
| 1 航程保护 | `VoyageStorage` 统一头部读取和轮转保护，`VoyageRuntime` 准备可一次提交的落位状态。先完成 A01、A02，再用其放置入口处理 A03。 | 错类型主档回退备份，后置未来档字节保持，自由船无效锚点不会部分恢复。旧版、有效档、锁定与并发、实际 F5 及发行包续档全通过。 |
| 2 输入及正式区域生命周期 | `Main`／玩家统一动作所有权、观测与暂停截取，`VoyageSceneSlot` 明确安装成功或失败，站点区域登记拥有海鸥、门廊和声场。处理 A04–A07、A14 及晚挂载项。 | Esc 与松键同批次、混用输入、视角交接通过。装配失败只报一次且可重入。延迟岛体保留岩面栖点、发光面和对应音频登记。 |
| 3 发行与作者链 | 一次发布成套烘焙产物，明确现行与旧资产的作者根，接入音频、程序集与运行证据。处理 A11–A13 和现有夹具等待条件。 | 末件烘焙失败时原数据摘要一致。音频出处、稳定出包、实际掌舵与必需截图可验。更新后的用例用状态或资源就绪判定，保留路线及物理合同。 |
| 4 环境与渲染契约 | Ocean 负责可恢复涌浪、时钟与挡浪数据，渲染所有者负责历史、附件和退树。基线处理 A08–A10、A15–A18，在途 W01–W04 以补丁检出验证。 | 实况与续档 RMS、长时波包、潮差、双视口、升降分辨率、透明遮挡和近远云分离都有对应回归。任何存档字段新增有读旧版覆盖。先用正确性对照，再收集同 GPU 的性能数据。 |
| 5 局部清理与共享规则 | 去除已核查的内部成员和失用着色器符号。沿现有代码所有者收拢设备极限、UI 文本、节点组、天气规则等。较大的生产资源迁移依赖第 3 批的导出验收。 | 引用复核、构建和调用者回归通过。已用数值模式、资源 UID、存档格式、烘焙入口及既有作者工作流各有回归依据。每项变更核对提交范围。 |

执行前先选定一批和对应调用方。证据记录文件行号、复现入口和目前的限制。本文同主题索引一并提交，后续实施按批次和对应的用例独立提交。 [验证规则](../validation.md#按改动选用例)
