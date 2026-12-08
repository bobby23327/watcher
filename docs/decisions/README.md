# 决策记录

本页按日期与状态收录跨模块技术取舍与设计边界。当前现行规则以对应 `docs/guides/` 专题为准。

状态列从 `提议中` / `已采纳` / `部分落地` / `已取代` 中选一个值。审批进度、取代范围和已落地范围写入「核心结论」列。

| 日期 | 状态 | 记录 | 核心结论 | 当前入口 |
| --- | --- | --- | --- | --- |
| 2026-11-30 | 部分落地 | [体积云时域、光照、云型与性能改造](2026-11-30-cloud-overhaul.md) | 历史插值、邻域钳制、累积、渐进重置和独立放电已落地。方向环境光、逐采样透视及云型扩展沿用五阶段签收，保留云通道 P95 净降 30% 的目标 | [体积云与云影](../guides/cloud-rendering.md) |
| 2026-11-30 | 提议中 | [天气图作为真实局地天气](2026-11-30-weather-map.md) | GPU 平流图、异步读回、强对流区驱动雷暴及纹理快照方案待审批。现行天气采用 CPU 区域气候、对流与局地影响采样，航程存档续接正式天气过程 | [天气过程与采样](../guides/weather-runtime.md) |
| 2026-11-30 | 部分落地 | [降雨用途共用雨场](2026-11-30-shared-rain-field.md) | CPU 即时查询与半分辨率云 compute 从同源公式求值，默认 `Off`，成组启用待验收 | [统一雨场实验](../guides/weather-runtime.md#统一雨场实验) |
| 2026-11-28 | 已采纳 | [以天气阶段提供独立涌源](2026-11-28-offshore-swell-sources.md) | 天气资源提供两个独立源，开阔水域共用一次长带逆 FFT，风浪按波数保留旧方向。历史方案的两个频带已扩展为四级联 | [海面与海岸](../guides/coast.md) |
| 2026-11-23 | 已采纳 | [共享模型纹理的编辑器导入顺序](2026-11-23-shared-texture-import.md) | 设 `editor/import/use_multiple_threads=false`，避免批量重导模型改写共享 PNG 的 UID 与 mipmap | [资源与版本控制](../project.md#资源与版本控制) |
| 2026-11-23 | 已取代 | [运行时架构与扩展入口](2026-11-23-runtime-architecture.md) | 确立 `Main` / `IslandVisit` / `SurveyControls` / `WatchStation` 职责划分与扩展接口。原记录的导览部分已由现行指南取代 | [巡视与站点](../guides/runtime.md) |
| 2026-11-23 | 部分落地 | [灯塔电影级光照与大气设计](2026-11-23-lighthouse-lighting.md) | 峰肩 `VoxelGI`、灯室雾流和远束已落地。全岛 SDFGI 与光追仍处于设计讨论 | [灯塔与体积光](../guides/lighting.md) · [显示链路](../guides/oil-paint.md) |
| 2026-11-24 | 已采纳 | [每座岛的天气过程与空间事件](2026-11-24-weather-programs.md) | 确立按站点独立的 `WeatherProcess` 时序、六种预览与 `AddInfluence`/`SpawnStormCell` 空间接口 | [天气过程与局地采样](../guides/weather-runtime.md) |
| 2026-11-24 | 部分落地 | [岸边小物件、风暴来物与后续玩法](2026-11-24-shore-flotsam.md) | 旧站点四槽来物已接入运动、投放与搁浅通知。航行系统的搁浅物另有领取与航程存取档 | [海面与海岸](../guides/coast.md) · [岸物验收](../tasks/shore-physics-2026-11-25.md) |
| 2026-11-25 | 已采纳 | [站点装配与规则的所有者](2026-11-25-station-composition.md) | 将纯规则收口至 `Watcher.Domain`，Godot 节点、资源、订阅与缓存归 `WatchStation` 实例所有 | [巡视与站点](../guides/runtime.md) |
| 2026-11-27 | 已采纳 | [模拟时间、剧情时间与天光](2026-11-27-story-time.md) | 剧情事件持有站点时钟，环境持续推进，完成时从锁定点恢复 | [剧情时钟与天光](../guides/weather-runtime.md#剧情时钟与天光) |
| 2026-11-27 | 已采纳 | [运行时调试控制台](2026-11-27-runtime-debug-console.md) | 在当前巡视中接入可视化调参、镜头与诊断 | [巡视与站点](../guides/runtime.md#运行时调试控制台) |

使用[决策模板](TEMPLATE.md)记录新决定并登记到本页。实质改变旧决定时，链接前序记录并标明取代的范围，保留作出原决定时的背景。修改后运行 `& .\tools\check_docs.ps1`。
