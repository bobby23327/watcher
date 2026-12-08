# 巡视与站点任务记录

当前操作见[巡视与站点](../../guides/runtime.md)和[群岛航行](../../guides/voyage.md)。漩涡及三处浅滩岛的验收已登记在[海岸任务索引](coast.md)。复测入口见[性能复测](../../guides/performance.md)，2026-12-07 通用全量基线见[性能任务索引](performance.md#基线提案与整帧)。返回[任务索引](../README.md)。

## 装配和迁移

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [音频架构重构](../audio-architecture.md) | 实施 | 已落地 | 总线、声部、门洞、物理海岸声、声音设置与素材登记已接入。原生卷积保留独立对照，发行复核中，按固定海岸和完整航线记录 |
| [WATCH 正式美术接入与多岛玩法修复、重构计划](../watch-runtime-refactor-plan.md) | 实施 | 已落地 | P0 已实施，覆盖输入互斥、正式暂停与回泊、有效备份及双站点回归。记录亦保留美术首件、跨日续航与 Release 性能复测的后续计划 |
| [站点架构重构与集成回归](../station-architecture-integration.md) | 集成 | 已验收 | 完成 `WatchStation`、`IslandVisit` 与 `Watcher.Domain` 各子系统合入并全量通过回归 |
| [站点环境重构](../architecture-environment.md) | 实施 | 已落地 | 收口 `CoastalSubmersion` 视口归还、`FogHistoryCamera` 与雨声退树回收 |
| [运行时调试控制台](../runtime-debug-console.md) | 实施 | 已落地 | 在当前巡视调试环境、镜头和渲染，并查看读数和日志 |
| [巡视会话与可选导览](../refactor-patrol-session.md) | 实施 | 历史/已替代 | 由 `IslandVisit` 持有每轮会话的后处理、油画参数与按需加载的导览模块 |
| [C# 脚本迁移](../csharp-migration.md) | 实施 | 已落地 | 将起始提交 `b647a5d` 当时的 92 个 GDScript 迁移至 C# `watcher` 程序集，烘焙与回归等价通过。现行正式入口仍有 [`startup.gd`](../../../game/startup.gd) |

## 群岛航行

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [航行浪态油门节奏与不定时横袭大涌／疯狗浪模块验收](../voyage-wave-rhythm-and-rogue-waves-2026-12-05.md) | 实施 | 已验收 | 接入迎浪斜切、顺浪骑浪与三档非正弦疯狗浪及飞沫声场。完成 D3D12 烘焙空缓存归零与原生 1080p Release A/B 实测 |
| [北航区外海来物与奇观](../north-reach-sea-encounters.md) | 实施 | 已落地 | 八组遭遇、挠钩回收、纸图和存档已接入，通过 `offshore-encounters` 试航。修船属于原任务范围，现行休眠。原生 1440p 双槽增量仍待验收 |
| [群岛航行与北海区首条航线](../voyage-north-reach.md) | 集成 | 已落地 | 接入 16 × 16 km 海图、流送与细浪。当时的原生 1080p Windows Release 记录 WATCH 至 Kittiwake 晴天全程，另以 `9cb1685` 冻结场景和资源做 40 mm/h 暴雨实船出港 A/B。优化版两轮合并 P95 15.41 ms，峰值 123.32 ms，17 帧超过 33.33 ms |
| [北海区巨构与礁险首发验证](../north-reach-megastructures.md) | 集成 | 已实施·暂缓签收 | 固定布局、巨构与礁险回归已接入。合并前的 Windows Voyage Release 以 `738542b9` 为基线，按 1920 × 1080、75% 内部比例比较晴天接近和暴雨穿越平台。暖缓存候选包的暴雨入腹仍有 555.20 ms 峰值 |
| [工作艇船壳水线](../launch-waterline.md) | 实施 | 已落地 | 沿 12 站位双舷剖分裁切越过舷缘的浪峰，联动主海面、外海卷浪与沙滩破浪 |
| [滑行工作艇与实体设备](../launch-overhaul.md) | 集成 | 已实施·暂缓签收 | 连续油门、实体发动机键、滑行、舱底泵和雨窗接入航线。从 `56ecd767` 起以原生 1440p Windows Voyage Release 在默认画质复测暴雨首次操船及出港，两项仍超出当时的预算。现行正式航行暂停舱底泵和积水模拟 |
| [巡检艇破浪和越浪水花](../boat-breaking-spray.md) | 实施 | 已落地 | 两舷独立喷溅并留下泡沫，浪峰经过驾驶视点时出现短暂白沫、水雾与水珠 |
| [工作艇 P0 与 P1 船海交互](../boat-interaction-upgrade.md) | 集成 | 已落地 | 正式接入持久弯尾、拍浪、船板湿痕、夜航受光和驾驶越浪 |
| [工作艇海图尾迹与船首分水](../boat-wake.md) | 实施 | 已落地 | 船尾泡沫与气泡按海图输运，解析法线贡献保留既有海面高程契约 |
| [工作艇操纵与拍浪](../boat-handling.md) | 实施 | 已落地 | 增加船首拍浪、推力线、风倾、转弯和桨盘浸没反馈 |
| [工作艇船舵力学设计规格书](../helm-dynamics-spec.md) | 计划 | 参考计划 | 历史设计规格，记录 108° 轮盘、鼠标目标角、低速留位、满速过冲与回稳门槛。现行操作见[驾驶台](../../guides/voyage.md#驾驶台) |
| [工作艇驾驶越浪](../boat-helm.md) | 实施 | 已落地 | 近裁面水线、水帘、镜片湿膜与临时音频遮水 |
| [工作艇喷溅受光](../boat-spray-relight.md) | 实施 | 已落地 | 烘焙定向光流和六向受光，沿用实体深度遮挡，支持船首拍浪突发 |
| [巡视艇驾驶台视角与方向盘](../launch-helm.md) | 实施 | 已落地 | 前移驾驶席视点、加宽倾斜海图屏并接入可旋转回中的实体方向盘 |

## 巡视、交互和设置

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [正式玩家入口回归](../player-patrol-tests.md) | 验证 | 已验收 | `PlayerPatrol` 在 F5 `startup → main` 路径关闭战役，作为 WATCH 内港夹具校验出生点、移动、制动和巡岛。正式撤离战役的外海空档入口由 [EvacuationRunTest](../../../tests/EvacuationRunTest.cs) 覆盖 |
| [守望员程序化双手](../procedural-keeper-hands.md) | 实施 | 已落地 | 双手换持、胸腰收纳、设备握点、双轴灯摆和游泳划臂。 |
| [《灯塔守望》物品系统：黄铜与帆布](../maritime-item-system.md) | 计划 | 参考计划 | 四件贴身挂具、六组作业器材和四类双手货件的操作、环境反馈、工坊依赖与可玩验收 |
| [《灯塔守望》第一人称 3C 开发计划](../first-person-3c.md) | 计划 | 参考计划 | 初版 3C 分阶段计划与 `3C_Metrics_Gym.tscn` 白盒说明；现行装配见[巡视与站点](../../guides/runtime.md) |
| [巡视设置与灯塔实景预览](../patrol-settings.md) | 实施 | 已落地 | Esc 设置面板、实时预览 `SubViewport` 与 `user://settings.cfg` 持久化 |
| [角色输入、落脚与支承](../refactor-character-contacts.md) | 实施 | 已落地 | 共用 `SurveyWalker.AdvanceMotion`、`SurveyWalker.Planted` 步点事件与 `GroundSurface` 支承 |
| [自由巡视的脚步声与地面痕迹](../player-footsteps.md) | 实施 | 已落地 | `Footsteps` 监听 `StrideTaken` 触发分材质脚步声与沙草足印变形 |
| [第一人称风暴巡视](../patrol-storm.md) | 集成 | 已验收 | 接入逆风减速、顺风漂移、阵风取样与手柄震动反馈（震动强度待实机微调） |
| [巡视铁门与望远镜](../storm-interaction.md) | 实施 | 已落地 | 长按 E 顶风开灯塔南门、中途松手回拍及望远镜交互与阵风扰动 |
| [风暴中的设施与声场](../storm-fixtures.md) | 集成 | 已验收 | `StormFixtures` 接入近雷预报电晕、暖灯压降、GPU 索具摆动与环境声总线 |
