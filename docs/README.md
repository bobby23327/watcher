# 项目文档库

本库按「**入口与索引 → 现行专题指南 → 技术决策 → 任务归档**」四层组织，另维护[游戏设计文档（GDD）](gdd/README.md)与美术/音频制作台账。**`docs/guides/` 是各子系统的唯一现行规范**；历史任务归档不应覆盖现行指南。

## Agent 检索最短路径（低 Token 路由）

| 你的起点 | 首选入口 | 推荐动作 |
| --- | --- | --- |
| 已知**要改的功能或系统** | 下方「按改动选专题」 | 只读对应 1 篇 `docs/guides/*.md` 及 `#回归` |
| 已知**代码目录、契约、节点组、信号或 `user://` 文件** | [总索引](index.md) | 直接查路由表，或执行 `git grep -n "<关键词>" -- docs/index.md docs/index/` |
| 需查**离线烘焙命令、产物与触发条件** | [离线烘焙与素材链](index/bake-pipelines.md) | 按岛体/航区/天气/材质/音频直取可复制命令 |
| 已知**类名、着色器名、CanvasLayer、音频总线、`tools/` 或审计 ID** | [符号、着色器与测试速查](index/symbol-and-test-map.md) | 1 跳直达源码、专题与最短验证命令 |
| 需查**历史实测、性能基线、审批记录或设计背景** | [任务索引](tasks/README.md) · [决策索引](decisions/README.md) | 仅需溯源或核对历史数据时再读取 |
| 开工查**工程规范、派工、worktree 或提交门禁** | [工程规范](../AGENTS.md) · [协作流程](collaboration.md) | 并行派工与集成前核对写入边界与验收要求 |

## 按改动选专题（唯一现行真相源）

| 要做的事 | 现行专题与入口 |
| --- | --- |
| 确认版本、默认配置、启动、导入、编译、工具脚本或选验证用例 | [工程概况](project.md) · [构建与验证](validation.md#快速验证入口) |
| 新增或扩展玩法、场景、资产或运行时系统，定预算与提交门禁 | [玩法与场景扩展性能规约](guides/performance-rules.md) · [扩展改动性能验证](validation.md#扩展改动性能验证) |
| 改正式外海/撤离开场、巡视 3C、调试控制台、输入、站点装配、设备或 `Watcher.Domain` | [巡视与站点](guides/runtime.md) |
| 改主线/撤离剧情、目标追踪、调查线索、值班簿、多语种字幕、配音或侧边提示 | [叙事配置与本地化](guides/narrative-data.md) · [主线剧情与解谜](gdd/narrative.md) · [20 分钟撤离篇导演手册](evac-director-brief.md) · [英文配音导演手册](voice-direction.md) · [撤离配音表](evac-voice-recording-sheet.csv) · [撤离侧边提示表](evac-side-hints-sheet.csv) · [男主人声效表](keeper-vocal-sfx-sheet.csv) |
| 改工作艇驾驶、六岸海图流送、海险巨兽、原点迁移、存档或 `Windows Voyage` 导出 | [群岛航行](guides/voyage.md) |
| 改音频总线、混音、环境声场、交互声音、水下听感或音频资产台账 | [音频与声场](guides/audio.md) · [非人声音效需求](sfx-requirements-guide.md) · [音频搜集](audio-sourcing.md) · [音频台账](audio-requirements.csv) · [音效采购表](sfx-production-sheet.csv) |
| 改 WATCH/LEGACY 地形、岩体/陆架碰撞、建筑、设施、生态、悬索桥、接地细节、风暴设施或海鸥 | [岛体与资产](guides/assets.md) · [WATCH 美术委托总览](art-direction/watch/README.md) |
| 用 Tripo 制作静态模型，选运行时贴图、实例化与远景分档 | [Tripo 资产制作与性能验收](guides/asset-pipeline.md) |
| 制作或修改贴图、PBR 材质、镂空网叶、暗色表面或海岸海床着色 | [贴图、材质与海岸着色规范](guides/texture-material-rules.md) |
| 改自动天气、撤离云墙、剧情接管、预览、岛时、昼夜大气/月相或局地风雨采样 | [天气过程与采样](guides/weather-runtime.md) · [昼夜光照与大气配置](guides/weather-runtime.md#昼夜光照与大气配置) · [天气与云](weather-and-volumetric-clouds.md) |
| 改体积云、乳状云、对流单体、极光、云影或天空倒影 | [体积云与云影](guides/cloud-rendering.md) |
| 改海谱 FFT、外海抬升、挡浪、破浪、白沫、漩涡、荧光带、潮池、折射或水面倒影 | [海面、海岸与潮池](guides/coast.md) |
| 改渲染通道次序、CanvasLayer 栈、海墨界面、暂停抓帧或画质设置 | [渲染链路](rendering.md) |
| 新增着色器、运行时材质或渲染变体，复查 Release 首用与缓存迁移 | [D3D12 着色器烘焙自检](guides/d3d12-shader-baking.md) |
| 全面调查着色器漏编，定位 ShaderRD 缺项与驱动 PSO 停顿 | [着色器漏编排查手册](guides/shader-coverage-audit.md) |
| 改表面厚涂、`ModelPaint`、全屏油画、景深、色调映射或暗部颗粒 | [厚涂、油画与显示](guides/oil-paint.md) |
| 改灯塔聚光、复明包络、雾号、海雾、灯室雾流、峰肩 `VoxelGI` 或远光 | [灯塔与体积光](guides/lighting.md) |
| 改分层降雨、湿面、拍岸飞沫、水下 MSAA 光学、湿膜或暴雨镜头 | [风雨、飞沫与镜头](guides/storm-effects.md) |
| 诊断首帧、整帧尾部、CPU/GPU 开销、常驻内存或查阅 2026-12-07 全量性能基线 | [性能复测](guides/performance.md) · [2026-12-07 通用全量性能基线](tasks/watcher-general-performance-baseline-2026-12-07.md) |

## 文档库四层结构

| 层级 | 目录 | 职责与写作规则 |
| --- | --- | --- |
| 1. 入口与索引 | `docs/*.md` · `docs/index/*.md` | 低开销路由、工程默认配置、构建验证、全局渲染/天气概览与多 Agent 速查卡 |
| 2. 现行专题指南 | `docs/guides/` | 各子系统的**唯一现行规范**（入口、状态所有者、关键参数、源码与 `## 回归`），随代码同步更新 |
| 3. 技术决策 | `docs/decisions/` | 跨模块取舍的背景、方案与复查条件；使用[决策模板](decisions/TEMPLATE.md)并按统一四态登记到[决策索引](decisions/README.md) |
| 4. 任务与实测归档 | `docs/tasks/` | 按主题登记在 `docs/tasks/index/` 的实施、实测、审批与实验记录；使用[任务模板](tasks/TEMPLATE.md)并遵守统一词表 |

## 维护与自检

1. 修改系统行为、接口、参数、烘焙链或回归命令时，同步更新对应 `docs/guides/*.md` 与受影响的索引条目（`docs/index.md`、`docs/index/*.md`）。
2. 新增决策或任务记录时，分别登记到[决策索引](decisions/README.md)或[任务索引](tasks/README.md)（及其主题索引），严格使用规定词表。
3. `docs/tasks/` 中的历史数据按当时提交与硬件条件解读，不覆盖 `docs/guides/` 对现行行为的描述。
4. 每次修改文档后，从仓库根目录运行 `& .\tools\check_docs.ps1`（或在受限策略下运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\check_docs.ps1`），确认链接、锚点、可达性、词表、专题结构与索引字面路径全部通过。
