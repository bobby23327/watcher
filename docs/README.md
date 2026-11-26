# 项目文档库

| 要做的事 | 文档入口 |
| --- | --- |
| 确认引擎版本、渲染设置和资源位置 | [工程概况](project.md) |
| 配置群岛资源、航行流送与近岸性能 | [群岛航行](guides/voyage.md) |
| 查阅油画、光照、体积光、海岸与镜头的完整渲染链路 | [画面渲染机制](rendering.md) |
| 配置天空、方向补光、海天倒影和月潮升级 | [昼夜光照升级](tasks/daylight-upgrade.md) |
| 开发第一人称移动、镜头与无 UI 设备交互 | [《灯塔守望》第一人称 3C 开发计划](tasks/first-person-3c.md) |
| 检查沙岸泡沫、干沙残丝、湿岩倒影与暴风海面的实际帧时间 | [海浪实景与回归](tasks/storm-sea-rendering.md) |
| 在导览开启方形浪，检查岛背主浪和副浪的透射 | [导览方形浪与固定测点](tasks/swell-runtime.md#导览方形浪) |
| 触发拍岸浪群、疯狗浪或驻波，复测巡视调度与波高 | [三种特殊海况与集成回归](tasks/special-sea.md) |
| 核对 FFT 快照复用、20× 暴雨真实时钟和近岸卷浪门禁 | [P0-1 验收与后续分批审批](tasks/fft-snapshot-buffer-2026-11-25.md) |
| 核对三轮真实时钟的逐帧卷浪、GPU 遮罩、重置与物理追帧 | [Batch 2 近岸卷浪连续性验收](tasks/crest-continuity-2026-11-25.md) |
| 比较 388 件岸物的实际水面查询、物理追帧、搁浅与恢复首步 | [Batch 3 岸物独占实测](tasks/shore-physics-2026-11-25.md) |
| 复查海上飞沫、地表雨花、漂浮物和副视口的等价优化，重放整帧预算 | [粒子与漂浮物渲染性能实测](tasks/particle-render-parity-2026-11-25.md) |
| 烘焙潮池门槛、检查退潮积水和运行潮汐像素回归 | [沙滩潮池与外海交接](tasks/tide-pools.md) |
| 调试迎风镜片、雷压水面、立体雨墙、设施声场与越顶通行 | [风暴反馈与港口通行](tasks/storm-feedback-integration.md) |
| 编排自动天气、触发区域风雨或扩展天气事件 | [每座岛的天气过程与空间事件](decisions/2026-11-24-weather-programs.md) |
| 调整岸边物件、风暴漂流物的出现机会或接入搁浅玩法 | [岸边小物件、风暴来物与后续玩法](decisions/2026-11-24-shore-flotsam.md) |
| 为灯塔、岸线与巡岛路线寻找音频素材，比较录音并记录授权 | [灯塔岛音频素材搜集与试听指南](audio-sourcing.md) |
| 修改站点装配、领域规则、调试预览或多实例行为 | [站点装配与规则的所有者](decisions/2026-11-25-station-composition.md) · [集成回归与对照](tasks/station-architecture-integration.md) |
| 扩展巡视、导览、设备或海况响应，选择对应回归 | [运行时架构与扩展入口](decisions/2026-11-23-runtime-architecture.md) |
| 分配并行任务、创建工作区、交接改动 | [多 agent 协作流程](collaboration.md) |
| 记录一个任务的范围、负责人、验收和结果 | [任务目录](tasks/) · [任务模板](tasks/TEMPLATE.md) |
| 了解或记录影响后续开发的技术取舍 | [决策目录](decisions/) · [决策模板](decisions/TEMPLATE.md) |
| 评估灯塔的动态 GI、体积云雾、焦散、湿面倒影与 HDR | [电影级光照与大气设计提案](decisions/2026-11-23-lighthouse-lighting.md) |
| 查询适用于全仓库的编码要求 | [AGENTS.md](../AGENTS.md) |

工程概况描述已落地的状态。任务记录跟随对应分支，集成后保留在主线。对存档决策有实质调整时，新建记录并链接被取代的决策，保留当时的理由。
