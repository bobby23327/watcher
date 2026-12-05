# 项目文档库

本库按「**总索引 → 专题指南 → 决策记录 → 任务归档**」四层组织。改动代码或资源前，先按任务类型直达对应专题查状态所有者、可编辑资源与回归命令；需要按代码目录、契约或待办检索时，直接查[总索引](index.md)。

了解玩家体验、核心循环、模块职责与当前可玩范围，从[游戏设计文档（GDD）](gdd/README.md)进入。

## 多 Agent 按需检索入口

| 检索需求 | 入口 | 适合什么时候读 |
| --- | --- | --- |
| 按**代码目录、接口、节点组、烘焙脚本或未闭环项**定位 | [总索引](index.md) | 只知道目录、类名或问题现象，需要快速路由到专题、源码和测试 |
| 按**历史实施、实验对照、验收数据与审批稿**溯源 | [任务索引](tasks/README.md) | 需要查某项功能的历史设计、性能基线、A/B 数据或审批边界 |
| 按**设计背景与技术取舍**溯源 | [决策索引](decisions/README.md) | 需要理解架构划分、导入顺序或系统边界的原因与复查条件 |
| 查看编码、提交与多 Agent 并行约定 | [工程规范](../AGENTS.md) · [协作流程](collaboration.md) | 开工查工程规范，派工、建 worktree 或集成时查对应流程 |

## 按改动选专题（现行真相源）

| 要做的事 | 现行专题与入口 |
| --- | --- |
| 确认版本、启动、导入、编译或选验证用例 | [工程概况](project.md) · [构建与验证](validation.md#快速验证入口) |
| 新增或扩展玩法、场景、资产或运行时系统，确定性能预算与提交门禁 | [玩法与场景扩展性能规约](guides/performance-rules.md) · [扩展改动性能验证](validation.md#扩展改动性能验证) |
| 改巡视、运行时调试、输入交互、站点装配、接触或设备 | [巡视与站点](guides/runtime.md) |
| 改主线剧情、调查线索、值班簿、多语种字幕或配音/侧边提示 | [叙事配置与本地化](guides/narrative-data.md) · [主线剧情与解谜](gdd/narrative.md) · [20 分钟撤离篇导演手册](evac-director-brief.md) · [英文配音导演手册](voice-direction.md) · [撤离片段配音表](evac-voice-recording-sheet.csv) · [撤离片段侧边提示表](evac-side-hints-sheet.csv) · [男主人声效表](keeper-vocal-sfx-sheet.csv) |
| 改工作艇驾驶、海图流送、近岸细浪、原点迁移或导出 | [群岛航行](guides/voyage.md) |
| 改环境混音、交互声音、室内和水下听感 | [音频与声场](guides/audio.md) · [非人声音效需求](sfx-requirements-guide.md) · [音频搜集](audio-sourcing.md) |
| 改地形、建筑、巡检线、悬索桥、接地细节、风暴设施或海鸥 | [岛体与资产](guides/assets.md) · [音频搜集](audio-sourcing.md) |
| 用 Tripo 制作静态模型，选择运行时贴图、实例化与远景方案 | [Tripo 资产制作与性能验收](guides/asset-pipeline.md) |
| 制作或修改贴图、PBR 材质、镂空网叶、暗色表面或海岸海床着色 | [贴图、材质与海岸着色规范](guides/texture-material-rules.md) · [Tripo 资产制作与性能验收](guides/asset-pipeline.md) |
| 改自动天气、剧情接管、预览、时钟或局地风雨采样 | [天气与云](weather-and-volumetric-clouds.md) · [天气过程与采样](guides/weather-runtime.md) |
| 配置物理大气、月相与潮汐、方向补光或昼夜显示 | [昼夜光照升级](tasks/daylight-upgrade.md) |
| 改体积云、乳状云、对流单体、云影或天空倒影 | [体积云与云影](guides/cloud-rendering.md) |
| 改海谱、挡浪、破浪、白沫、潮池、折射或水面倒影 | [海面、海岸与潮池](guides/coast.md) |
| 改渲染次序或画质设置 | [渲染链路](rendering.md) |
| 新增着色器、运行时材质或渲染变体，复查 Release 首用 | [D3D12 着色器烘焙自检](guides/d3d12-shader-baking.md) |
| 全面调查着色器漏编，定位程序化内容的首用长帧 | [着色器漏编排查手册](guides/shader-coverage-audit.md) |
| 改表面厚涂、全屏油画、景深、色调映射或暗部颗粒 | [厚涂、油画与显示](guides/oil-paint.md) |
| 改灯塔聚光、海雾、灯室雾流、体素反弹光或远光 | [灯塔与体积光](guides/lighting.md) |
| 改分层降雨、湿面、拍岸飞沫、水下镜头、湿膜或暴雨镜头 | [风雨、飞沫与镜头](guides/storm-effects.md) |
| 诊断首帧、整帧尾部、CPU/GPU 开销或常驻内存 | [性能复测](guides/performance.md) |

## 文档库四层结构

| 层级 | 目录 | 职责与写作规则 |
| --- | --- | --- |
| 1. 入口与总览 | `docs/*.md` | 路由、工程默认配置、构建验证、全局渲染/天气概览与多 Agent 索引 |
| 2. 现行专题指南 | `docs/guides/` | 各子系统的**唯一现行规范**（入口、状态所有者、关键参数、源码与回归），随代码同步更新 |
| 3. 技术决策 | `docs/decisions/` | 跨模块取舍的背景、方案与复查条件；使用[决策模板](decisions/TEMPLATE.md)并登记到[决策索引](decisions/README.md) |
| 4. 任务与实测归档 | `docs/tasks/` | 按主题登记在 `docs/tasks/index/` 的实施、实测、审批与实验记录；使用[任务模板](tasks/TEMPLATE.md) |

## 维护与自检

1. 修改系统行为、接口、参数或回归命令时，同步更新对应 `docs/guides/*.md` 及受影响的顶层概览。
2. 新增决策或任务记录时，分别登记到[决策索引](decisions/README.md)或[任务索引](tasks/README.md)（及其主题索引），写明当前状态与验证范围。
3. `docs/tasks/` 中的历史数据按当时提交与硬件条件解读，不应覆盖 `docs/guides/` 对现行行为的描述。
4. 每次修改文档后，从仓库根目录运行 `& .\tools\check_docs.ps1`，确认链接、锚点、索引覆盖与专题结构全部通过。
