# 工程概况

| 项目 | 工程默认 |
| --- | --- |
| 工程名与图标 | 碧海之巅（`Summit of the Azure Sea`，工程代号、程序集与用户目录沿用 `watcher`），应用图标 [icon.svg](../icon.svg)。 |
| Godot / .NET | Godot 4.7.2 .NET，目标框架 `net8.0`，程序集 `watcher`。[C# 工程](../watcher.csproj) · [C# 脚本迁移记录](tasks/csharp-migration.md) |
| 渲染与物理 | Forward+，Windows 默认渲染驱动 `d3d12`，3D 物理使用 `Jolt Physics`。Windows 游戏进程使用 4 个 Godot 工作线程，低优先级任务并发上限为 3。 |
| 视口与窗口 | 工程根视口基准 1,440 × 810，窗口覆盖 1,280 × 720，拉伸模式 `canvas_items`、比例策略 `expand`。窗口尺寸和 3D 渲染比例决定实际内部尺寸。 |
| 抗锯齿、阴影与 HDR | 3D MSAA 2×，GI 半分辨率，方向阴影 Soft Ultra；开启 HDR 2D，并向系统请求窗口 HDR。 |

配置见 [project.godot](../project.godot)。运行时画质和窗口设置见[渲染链路](rendering.md#画质设置)。

## 仓库顶层目录

| 目录 | 定位 | 详细映射 |
| --- | --- | --- |
| `game/` | 正式巡视入口、玩家 3C、设置界面、风暴交互、群岛航行运行时与健身房白盒 | [巡视与站点](guides/runtime.md) · [群岛航行](guides/voyage.md) |
| `game/debug/` | Debug 运行时控制台、观测机位与调参面板 | [巡视与站点](guides/runtime.md) |
| `world/` | 可复用站点 `WatchStation`、双岛地形设施、灯塔光照、油画材质、海洋、云雨与声场 | [总索引](index.md) |
| `architecture/` | 纯 .NET 领域模型 `Watcher.Domain` 及其单元测试 `Watcher.Domain.Tests` | [巡视与站点](guides/runtime.md) · [构建与验证](validation.md) |
| `tests/` | 无界面场景/逻辑回归、Forward+ 图像读回与性能审计夹具 | [构建与验证](validation.md) |
| `tools/` | Godot 启动封装、文档健康检查、性能配对采帧与图像分析脚本 | [构建与验证](validation.md#辅助脚本tools) |
| `docs/` | 工程指南、总索引、技术决策、任务归档与实机媒体（已由 `.gdignore` 排除导入） | [项目文档库](README.md) |

## Windows 下从 Codex 运行 Godot

从目标 worktree 根目录执行 `& .\tools\godot.ps1`。构建、导入、测试命令与安装目录约定见[构建与验证](validation.md#windows-下从-codex-运行-godot)。

## 场景入口

- **正式入口**：F5 进入 [startup.tscn](../game/startup.tscn)，后台加载完成后运行[正式巡视](../game/main.tscn)。
- **调试入口**：在 Debug 构建按反引号键打开[运行时调试控制台](guides/runtime.md#运行时调试控制台)。
- **坐标与移动约定**：双岛基坪、岸线与海面按约定的世界坐标生成；成组移动灯塔时调整 `LighthouseSite`，改动岸形或基坪需同步更新关联路线与岸涌。[巡视与站点](guides/runtime.md)说明出生点、共用装配、设备接口与测试。

## 组件与编辑入口

地形、海床、建筑、设施、索桥与烘焙入口见[岛体与资产](guides/assets.md)。完整代码目录与烘焙脚本检索见[总索引](index.md)。

### 海鸥飞行与表现

飞行模拟、动画和距离分档见[海鸥飞行与表现](guides/assets.md#海鸥飞行与表现)。

## 玩法接入

设备标识（`fixture_id`）、碰撞接收、场景风和水面查询见[站点玩法接口](guides/runtime.md#玩法接入)。天气过程与局地采样见[天气过程与局地采样](guides/weather-runtime.md)。

## 资源与版本控制

- 将源资源与对应的导入配置一同纳入 Git，例如 [icon.svg](../icon.svg) 和 [icon.svg.import](../icon.svg.import)。添加脚本或着色器时，一并提交 Godot 生成的 `.uid`。
- 每个 worktree 自己生成 `.godot/` 导入和运行缓存，[.gitignore](../.gitignore) 已排除该目录。Godot 引擎包可[按需跨 worktree 复用](validation.md#多-worktree-复用引擎)。[docs/.gdignore](.gdignore) 将文档和媒体排除在 Godot 资源扫描之外。
- 共享模型纹理采用编辑器顺序导入（`editor/import/use_multiple_threads=false`），避免成批烘焙后贴图 UID 和 mipmap 设置变化。[导入决策](decisions/2026-11-23-shared-texture-import.md)
