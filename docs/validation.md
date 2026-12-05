# 构建与验证

在要验证的 worktree 根目录运行命令。先按改动选一条验证路径，再进入对应专项找机位、参数和判定条件。

## Windows 下从 Codex 运行 Godot

[tools/godot.ps1](../tools/godot.ps1) 按 [watcher.csproj](../watcher.csproj) 的 SDK 版本选用 Godot .NET，自动传入当前 worktree 的 `--path`。需要 x64 .NET 8 SDK 和运行时。默认首次执行会把 Godot 安装包复制到该 worktree 的 `.godot/windows-godot/`，编辑器配置、`user://` 和 Godot NuGet 缓存也放在其中。

默认在系统盘的 `Godot` 目录查找官方 Windows x64 .NET 包。其他位置可通过环境变量 `WATCHER_GODOT_DIRECTORY` 指向两个 Godot 可执行文件与 `GodotSharp/` 所在的解压目录。旧 worktree 缺少脚本时，可在其根目录用 `&` 调用其他 worktree 中脚本的绝对路径。Godot 直接从安装目录运行时，Codex 沙箱可能报 `.NET assemblies not found`，此时使用仓库脚本提供的本地副本。

Windows x64 导出使用本工作树的同版本 .NET 模板，缺少时从当前用户的 Godot 模板目录准备。可以将 `WATCHER_GODOT_TEMPLATE_DIRECTORY` 指向包含 `windows_release_x86_64.exe` 或 `windows_debug_x86_64.exe` 的版本目录。[Windows Voyage 导出](guides/voyage.md#导出预设)

### 并行验证与导出包启动

Godot 和 Windows 导出包直接启动。不同 worktree 的功能验证可以并行，各自使用独立的输出目录。同一 worktree 中按依赖顺序完成导入、构建和测试，并在启动测试前完成缓存预填。雨效 GPU 回放会临时使用工作树根目录的 `override.cfg`，与其他用例并行时使用各自的 worktree。

正式性能采样按既定顺序进行，采样时避开同机其他图形任务。全流程审计的每个用例超时从启动该用例时计时。旧 worktree 可在自身根目录调用新版 `tools/godot.ps1` 的绝对路径。

使用 `-GameArguments` 向 Windows 导出包传入回放参数。[导出包启动脚本](../tools/run_watcher_game.ps1)

```powershell
& .\tools\run_watcher_game.ps1 -Executable .godot/voyage-export/watcher.exe
```

### 多 worktree 复用引擎

在主 worktree 通过 [build_status_template.ps1](../tools/native_startup/build_status_template.ps1) 登记补丁版自定义 MSVC 编辑器和发行模板后，[tools/godot.ps1](../tools/godot.ps1) 会在所有 linked worktree 自动继承该编辑器、按需硬链接/复制 `watcher-windows-release.exe` 模板，并自动将 `WATCHER_SHADER_BAKER_CACHE` 指向按编辑器摘要隔离的主仓共享缓存（`.godot/shared-shader-baker-cache/<sha16>/`）。使用自定义 MSVC 模板的预设默认禁止回退到官方 MinGW 编辑器（如需显式放行，可设置 `WATCHER_ALLOW_OFFICIAL_EDITOR_EXPORT=1`）。切勿手工删除 `.godot/shared-shader-baker-cache` 或 `.godot/exported`，需要洁净导出时使用 `export_voyage_release.ps1 -Mode Clean`。

在本轮 PowerShell 会话中，将 `WATCHER_GODOT_ENGINE_CACHE` 指向所有任务可访问且可写的缓存根目录。可以直接用主 worktree 下已有的 `.godot/windows-godot/`，同一 Godot SDK 版本的多个 worktree 共用一份引擎文件。首次安装按版本加锁，工作区导入结果、编译产物、编辑器配置、`user://` 和 NuGet 包缓存仍各自在本 worktree 下。用完可用 `Remove-Item Env:WATCHER_GODOT_ENGINE_CACHE` 恢复默认模式。

```powershell
# 在主 worktree 设置本轮共用的缓存，随后进入任务 worktree
$env:WATCHER_GODOT_ENGINE_CACHE = Join-Path (Get-Location).Path '.godot/windows-godot'
```

## 快速验证入口

[tools/validate.ps1](../tools/validate.ps1) 按给出的顺序运行 `Docs`、`Domain`、`Import`、`Build` 或自选 `Godot` 命令。成功时输出步骤、耗时和日志路径。命令退出非零时打印退出码及最多 20 行日志，停止后续步骤。启动期异常直接抛出。每次运行在当前 worktree 的 `.godot/validation/` 下创建独立目录，便于从交接记录直接定位证据。

```powershell
# 文档改动
& .\tools\validate.ps1 -Step Docs

# 资源或 C# 改动，需要导入、编译并运行已选的站点用例
& .\tools\validate.ps1 -Step Import,Build,Godot -GodotArguments @(
    '--headless', '--fixed-fps', '60', '--script', 'res://tests/StationSmoke.cs'
)
```

`Import` 和 `Build` 按需要选择。已有可用导入结果的 worktree 可以直接编译，已有匹配程序集时可运行已选用例。`Godot` 透传 `-GodotArguments`，需要图形设备的用例以专题要求为准。原始命令见下文，调试时可直接运行查看实时输出。

## 基础命令

```powershell
# 新 worktree 或场景、导入资源改动
& .\tools\godot.ps1 --headless --import

# 编译 Godot C# 工程
& .\tools\godot.ps1 --headless --editor --build-solutions --quit

# 运行游戏
& .\tools\godot.ps1

# 无图形的站点冒烟检查
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/StationSmoke.cs

# F5 巡视中的剧情时钟和镜头交接
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/PlayerPatrol.cs '--' --daylight-only

# 运行时调试控制台及航程存档
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/RuntimeDebugConsoleTest.cs

# 纯 .NET 领域规则测试
dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj

# Windows Voyage 增量导出（自动复用多线程共享缓存；零着色器改动传入 -BaselineReleaseDirectory 与 -BaseRef 自动走无头 PCK 迁移）
& .\tools\export_voyage_release.ps1 -OutputDirectory .godot/voyage-export

# 导出缓存、增量分流与排除闭包工具自检
& .\tests\tools_export_cache_test.ps1
& .\tests\tools_incremental_export_test.ps1
& .\tests\verify_export_excludes.ps1

# 文档链接、锚点与索引完整性校验
& .\tools\check_docs.ps1
```

其他平台可用与项目 SDK 版本匹配的 Godot .NET，在以上命令中以 `godot --path .` 调用本工程。

## 按改动选用例

| 改动范围 | 首选验证与入口 |
| --- | --- |
| [Watcher.Domain](../architecture/Watcher.Domain/) 中的纯规则 | `dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj` |
| 正式入口、输入、调试控制台、双实例、碰撞 | [站点与巡视回归](guides/runtime.md#回归) |
| 群岛航行、工作艇、流送缓存、海图与导出 | [群岛航行回归](guides/voyage.md#回归) |
| 双岛地形、建筑、桥梁接缝、设施与海鸥 | [岛体与资产回归](guides/assets.md#回归) |
| 天气时序、局地采样、风雨接管 | [天气回归](guides/weather-runtime.md#回归) |
| 体积云、云影、天空倒影 | [云与光照回归](guides/cloud-rendering.md#回归) |
| 峰线、挡浪、潮池、岸物、静态遮挡、水下 | [海面与海岸回归](guides/coast.md#回归) |
| 声场、门洞、声部调度、音频设置和素材许可 | [音频回归](guides/audio.md#回归) |
| 油画、模型边缘、灯塔、风雨与镜头 | [渲染链路](rendering.md) · [油画回归](guides/oil-paint.md#回归) · [灯塔回归](guides/lighting.md#回归) · [风雨回归](guides/storm-effects.md#回归) |
| 新增或扩展玩法、场景、资产和共用运行时系统 | 在上列功能和图形用例之外执行[扩展改动性能验证](#扩展改动性能验证) |
| 首帧、整帧尾部、托管内存或 GPU 开销 | [性能复测](guides/performance.md#回归) |
| 文档目录、索引、专题结构与相对链接 | `& .\tools\check_docs.ps1` |

### 运行注意事项

- **图形设备测试**：云、油画、合成、像素读回等检查需要图形设备和 Forward+。例如在 Windows 上复测油画时，可用：
  `& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/OilPaint.cs`
- **预期日志说明**：`StationSmoke` 会故意插入重复的 `fixture_id` 来验证索引拒绝行为，请以测试汇总与退出码判断结果。
- **领域测试连接**：VSTest 需要本机回环连接，遇到套接字错误 10013 时在允许该连接的终端运行。
- **步进与墙钟口径**：像素回归用夹具要求的固定步进（如 `--fixed-fps 60`）；帧时间对照须记录分辨率与内部缩放、画质、机位、天气与时钟、引擎与驱动、GPU 负载及预热条件，真实性能度量使用墙钟。

## 扩展改动性能验证

1. 按规约锁定 A/B 构建、预算和工况。先运行上表对应的功能和图形回归，再覆盖受影响的既有正式路线、新内容首次启用、稳态、最大负载和离场。 [工况选择](guides/performance-rules.md#工况选择)
2. 复用现有专项夹具定位增量。适用巡岛对照时按 A1/B1/B2/A2 运行 `measure_patrol_pair.ps1`，同时指定 `-ObserveGpu -EnforceBudget`。交付结论还需实机图形 Release 的真实墙钟与实际输入验证。 [采样与可比性](guides/performance-rules.md#采样与可比性) · [性能复测](guides/performance.md#回归)
3. 按性能规约填写预算、实际数值、长帧和内存证据。回归、超预算或数据不足时，按规约修正、复测或交付阻塞原因。 [预算与失败条件](guides/performance-rules.md#预算与失败条件) · [Agent 交付记录](guides/performance-rules.md#agent-交付记录)

## 辅助脚本（tools/）

| 脚本 | 用途 |
| --- | --- |
| [godot.ps1](../tools/godot.ps1) | 准备本地 Godot .NET 副本并透传参数运行 |
| [export_voyage_release.ps1](../tools/export_voyage_release.ps1) | Windows Voyage 统一导出入口（自动分流无头 PCK 迁移、增量缓存预填/失效与图形烘焙） |
| [seed_export_cache.ps1](../tools/seed_export_cache.ps1) | 跨 worktree 安全预填已校验的 D3D12 ShaderRD 与未改动资源导出缓存 |
| [invalidate_export_shader_cache.ps1](../tools/invalidate_export_shader_cache.ps1) | 按 `.gdshader` / `.gdshaderinc` / `.glsl` 传递依赖精准失效导出缓存 |
| [transfer_pck_shader_cache.ps1](../tools/transfer_pck_shader_cache.ps1) | 在同源 Release 之间流式迁移校验通过的 PCK v4 D3D12 ShaderRD 容器 |
| [cleanup_stale_godot.ps1](../tools/cleanup_stale_godot.ps1) | 巡检并按需清理长时间卡死的自动化 Godot 进程（默认仅预览，保护交互式编辑器） |
| [run_watcher_game.ps1](../tools/run_watcher_game.ps1) | 启动 Windows 导出包并透传回放参数 |
| [validate.ps1](../tools/validate.ps1) | 顺序执行指定检查，回传简明结果并保存完整日志 |
| [worktree_status.ps1](../tools/worktree_status.ps1) | 汇总登记的 worktree，并按路径或分支筛选 |
| [check_docs.ps1](../tools/check_docs.ps1) | 校验全库 Markdown 相对链接、标题锚点、任务/决策索引与专题结构 |
| [measure_patrol_pair.ps1](../tools/measure_patrol_pair.ps1) | 按 A1 / B1 / B2 / A2 顺序执行固定模拟步的巡岛配对性能采样 |
| [compare_patrol_frames.ps1](../tools/compare_patrol_frames.ps1) | 重算并对比已采集的 `PatrolFrameAudit` 逐帧统计与 P95 / P99 分位数 |
| [oil_paint_comparison.py](../tools/oil_paint_comparison.py) | 汇总 `OilPaintComparison` 回放截图与原始计时数据 |
| [oil_paint_tile_report.py](../tools/oil_paint_tile_report.py) | 汇总 8 px 与 10 px 融合统计核的配对图像与耗时数据 |
| [shore_spray_edges.py](../tools/shore_spray_edges.py) | 度量原生与半分辨率飞沫的遮挡边缘像素并生成对比条带 |
| [shore_spray_replay_report.py](../tools/shore_spray_replay_report.py) | 合并同源风暴回放的逐帧 GPU 查询与屏幕覆盖率数据 |
