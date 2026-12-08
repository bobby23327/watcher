# 工程概况

| 项目 | 工程默认 |
| --- | --- |
| 工程名与图标 | 碧海之巅（`Summit of the Azure Sea`，工程代号、程序集与用户目录沿用 `watcher`），应用图标 [icon.svg](../icon.svg)。 |
| Godot / .NET | Godot 4.7.2 .NET，目标框架 `net8.0`，程序集 `watcher`。[C# 工程](../watcher.csproj) · [C# 脚本迁移记录](tasks/csharp-migration.md) |
| 渲染与物理 | Forward+，Windows 默认渲染驱动 `d3d12`，3D 物理使用 `Jolt Physics`，启用 `physics/common/physics_interpolation=true`。Windows 游戏进程使用 4 个 Godot 工作线程，低优先级任务并发上限为 3。 |
| 视口与窗口 | 工程根视口基准 1,440 × 810，窗口覆盖 1,280 × 720，拉伸模式 `canvas_items`、比例策略 `expand`。窗口尺寸和 3D 渲染比例决定实际内部尺寸。 |
| 抗锯齿、阴影与 HDR | 3D MSAA 2×，GI 半分辨率，方向阴影 Soft Ultra；开启 HDR 2D，并向系统请求窗口 HDR。 |

海墨界面使用浮点着色器全局 `u_ui_paper_white`，工程默认值和 `UiPresentationHub` 发布值均为 `1.0`。旧全局 `u_ui_env_state` 已移除。[project.godot](../project.godot) · [UiPresentationHub](../game/ui/UiPresentationHub.cs) · [画质设置](rendering.md#画质设置)

项目 `[input]` 中的旧交互绑定由 `ControlBindingRuntime.EnsureActions` 在运行时从 `E` 迁到默认 `F`，并补登记共用检视 `patrol_inspect`、驾驶台按键 `voyage_panel_press`、滤镜和手柄离散方向动作 `patrol_pad_digital_*`。`ControlBindings` 读取 `binding_schema`，无冲突时迁移旧 `E`，将旧胸钩和驾驶台检视绑定择一迁入共用检视。设置与 HUD 从同一套生效绑定读取。[运行时绑定](../game/settings/ControlBindingRuntime.cs) · [旧设置迁移](../game/settings/ControlBindings.cs)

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

- **正式入口**　F5 与 Windows Release 进入 `startup.tscn`，异步装配主场景，默认开启撤离战役。按存档落位续玩，新航程从 WATCH 外海接管驾驶位。[启动脚本](../game/startup.gd) · [正式巡视](guides/runtime.md#入口与状态所有者)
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
- `watcher.csproj` 的 `ExportRelease` 排除 Gym、原型、制作源码、测试和烘焙脚本，显式留用 WATCH/LEGACY 仍需的地形、路线与管线类型及发布审计夹具。`Windows Voyage` 预设单独控制资源包，默认去掉测试目录及开发资源，仅保留指定发行回放资源、地形制作目录内的运行依赖，并用 `include_filter` 纳入 WATCH 布局 JSON、叙事 JSON、目标 CSV、油画默认配置和许可文件。改动任一清单后可用导出排除闭包测试检查运行依赖。[C# 工程](../watcher.csproj) · [导出预设](../export_presets.cfg) · [导出排除闭包测试](../tests/verify_export_excludes.ps1)
