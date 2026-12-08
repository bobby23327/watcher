# D3D12 着色器烘焙自检

Windows Voyage 图形导出用 Shader Baker 将中间着色器写入 PCK。正式运行还可能生成导出时未遇到的材质变体。按受影响的玩家路线查找新写入的 D3D12 ShaderRD 缓存，并把需要的变体补进同一构建。最终图形与计算管线在玩家机器上由驱动创建，首绘耗时单独验收。 [发行开场与计时](performance.md#release-正式开场)

D3D12 开场加载阶段预绘接触高度、外海泡沫输运、带状泡膜、接触膜和海面天空 GGX，各使用一个临时视口并在绘制后释放。根视口在不透明开场遮罩下预绘 `frost_ink_modal`、`frost_ink_aperture`、`pause_scene` 及正式液态墨弹窗。调整这些阶段时，复测空档首驾及受影响的续档。用港湾夹具或港档复查首次走动与登船，并用原生追踪核对正式视口是否绑定预绘创建的管线。 [港湾 Canvas 验收](../tasks/opening-canvas-warmup-2026-12-02.md)

自然礁石、岛岸和巨构中的刚性表面使用 ModelPaint 在运行时组合的代码。`voyage_shader_programs.scn` 保存这些组合及巨构倒影、飞沫的材质供导出器编译。改动列出的着色器、包含文件或组合器后，编译 Debug，再运行 `& .\tools\godot.ps1 --headless --script res://world/voyage/pipeline_preparation/authoring/BakeVoyageShaderPrograms.cs` 重建该资源。按实际模型接近路线核对发布包的缓存哈希。 [导出样本生成器](../../world/voyage/pipeline_preparation/authoring/BakeVoyageShaderPrograms.cs)

`runtime_shader_programs.scn` 为 `game/` 和 `world/` 中的着色器保存导出材质。它还保存 ModelPaint 可生成的刚性变体，以及实际使用蒙皮 UV 的变体。飞沫、平台排水和外海事件等仅在运行时创建的材质也进入这份清单。新增、移动或修改着色器及其包含文件后，编译 Debug 并重建清单。使用官方未打补丁编辑器时，Godot 按材质所在文件的时间戳和摘要跳过处理，需通过 [invalidate_export_shader_cache.ps1](../../tools/invalidate_export_shader_cache.ps1) 按传递依赖精准失效受影响资源；使用已应用 [着色器烘焙缓存补丁](../../tools/native_startup/godot_shader_baker_cache.patch) 的自定义编辑器时，导出器会自动把 `.gdshader` / `.gdshaderinc` 摘要纳入缓存校验。 [运行时着色器样本生成器](../../world/materials/authoring/BakeRuntimeShaderPrograms.cs)

```powershell
& .\tools\godot.ps1 --headless --script res://world/materials/authoring/BakeRuntimeShaderPrograms.cs
```

## 判断是否需要检查

全项目盘点、正式路线回放、PCK 索引对比和长帧归因见[着色器漏编排查手册](shader-coverage-audit.md)。

- 检查本次差异、未跟踪资源和调用方。新增或改变着色器、着色器包含文件、运行时创建的材质、粒子处理材质、合成通道、视口或渲染配置时，找出它们在 Release 的首次使用点。新模型沿用现有着色器时，也检查它是否第一次启用新的材质或渲染组合。
- 程序化生成的物体也要沿正式工厂检查。以自然礁石为例，代理会在远海流送时通过 `VoyageReefKit.CreateVisual` 创建网格并绑定 `reef_stone.gdshader`。用真实代理和近景材质制作烘焙样本，核对发布包中的着色器容器，并从代理尚未生成的位置复测首用。[礁石工厂](../../world/voyage/obstacles/reefs/VoyageReefKit.cs)
- 正式启动启用撤离篇，空档落到海上驾驶位 `Offshore`。`playthrough_audit.json` 的 `release-boot-input` 省略落点时仍断言 `Harbour`，冷跑会报 `Expected Harbour, got Offshore`。空档审计在临时清单中显式写 `--landing=offshore` 并省去 `startupSave`。内置 `release-boot-offshore` 和 `release-boot-summit` 分别验证外海和塔区续档。港湾走动、登船与镜头用明确的港湾夹具或港档，`--landing=harbour` 只声明预期落点。流送用实际触发内容的路线，记录镜头、天气、画质和输入。 [正式开场命令](performance.md#release-正式开场) · [Release 用例清单](../../tests/playthrough_audit.json)
- 旧双岛与 Kittiwake 近景同时驻留的覆盖由 `release-legacy-coast-overlap` 验证。补齐该路线的 `SceneForwardClusteredShaderRD` 容器后，用空应用目录复跑。用 `trace-launch-callbacks` 的帧号和 QPC 对齐第一帧 `PreOpaque`、缓存生成时间与场景退场。 [交叠回放](voyage.md#release-性能复测与回放参数)
- 显示状态和首绘时序分别提供线索。新写出的 `*.d3d12.cache` 记录 ShaderRD 缓存缺项；时间线上的管线创建指向驱动首用。直接以 `RenderingDevice` 创建的着色器也要检查编译和管线耗时，其耗时可能出现在空的 ShaderRD 缓存目录之外。 [引擎计时接入](../../tools/native_startup/README.md) · [计算管线准备](../../game/StartupComputePreparation.cs)

## 图形导出和捕获

从要验证的 worktree 根目录执行，使用 PowerShell 7.2+ 和新的输出目录。先用 `-Mode Graphical` 生成源包。每个捕获用独立应用目录，记录完整包身份、成功退出的路线收据和缓存哈希。核对触发位置、画质和输入断言。着色器或引擎变更后，从更新后的包重新捕获。 [模板构建](../../tools/native_startup/README.md#正式发行模板) · [导出预设](../../export_presets.cfg) · [捕获工具](../../tools/capture_opening_shader_cache.ps1)

合包的 `-ReleaseDirectory` 必须是产生捕获清单的源包。`-BaselineReleaseDirectory` 提供 256 MiB 发行目录增长预算的对照和已验的旧岛覆盖。首次引导时，两个参数同指源包并且只传一份 `release-legacy-handoff` 捕获。用新应用目录验过该包的旧岛路线后，再将它作为多路线合包的基线。多路线的捕获清单仍来自同一个源包，且须保留旧岛交接证据。 [合包实现](../../tools/bundle_opening_shader_cache.ps1)

```powershell
$review = '.godot/shader-bake-review'
$release = Join-Path $review 'release'
$legacyCapture = Join-Path $review 'legacy-capture'
$legacyBaseline = Join-Path $review 'legacy-baseline'
& .\tools\export_voyage_release.ps1 -Mode Graphical -OutputDirectory $release
& .\tools\capture_opening_shader_cache.ps1 -ReleaseDirectory $release `
    -Id release-legacy-handoff -OutputDirectory $legacyCapture -ObserveHost
& .\tools\bundle_opening_shader_cache.ps1 -ReleaseDirectory $release -BaselineReleaseDirectory $release `
    -CaptureManifest "$legacyCapture/shader-cache-capture.json" -OutputDirectory $legacyBaseline
& .\tools\capture_opening_shader_cache.ps1 -ReleaseDirectory $legacyBaseline `
    -Id release-legacy-handoff -OutputDirectory "$review/legacy-verify" -RequireBaked
```

发行前的 `-RuntimeCatalog` 探针以隔离包启动，启用高级空间变体并创建真实 D3D12 材质。`RuntimeModelPaintProbe.cs` 用生产组合器现场生成无蒙皮的刚性 `jetty_pile`，逐字对照 `runtime_shader_programs.scn` 和 `voyage_shader_programs.scn` 两份目录内的烘焙代码。捕获要求 stdout 同时有 `RuntimeShaderCoverage validated=<正数>` 和 `RuntimeShaderCoverage live_model_paint=res://…`，且审计零报错。正式路线仍需覆盖真实视口、运行时 StandardMaterial3D、派发条件和首次绘制。 [运行时材质探针](../../tools/shader_bake_probe/runtime_shader_probe.gd) · [ModelPaint 组合探针](../../tools/shader_bake_probe/RuntimeModelPaintProbe.cs)

```powershell
$offshoreCapture = Join-Path $review 'offshore-save-capture'
$catalogCapture = Join-Path $review 'catalog-capture'
$bundled = Join-Path $review 'bundled-release'
$case = 'release-boot-offshore'
& .\tools\capture_opening_shader_cache.ps1 -ReleaseDirectory $release -Id $case -OutputDirectory $offshoreCapture
& .\tools\capture_opening_shader_cache.ps1 -ReleaseDirectory $release -RuntimeCatalog -OutputDirectory $catalogCapture
$captureManifests = @($legacyCapture, $offshoreCapture, $catalogCapture) | ForEach-Object { "$_/shader-cache-capture.json" }
& .\tools\bundle_opening_shader_cache.ps1 -ReleaseDirectory $release `
    -BaselineReleaseDirectory $legacyBaseline -CaptureManifest $captureManifests -OutputDirectory $bundled
```

补包改写 PCK 后，复制自源包的 `watcher-release-manifest.json` 中 PCK 哈希失效。验收时读取新 `opening-shader-cache-manifest.json` 的 `outputBuild`，用其中的 EXE、PCK、主 DLL 和其余随包文件的合并摘要核对实际文件。游玩审计的三文件身份可与这些字段交叉核对。 [发行包身份](performance.md#release-正式开场) · [合包清单实现](../../tools/bundle_opening_shader_cache.ps1)

从执行图形导出的同一 worktree 调用合包脚本。带捕获清单的合包通过身份和体积校验后，会把 D3D12 ShaderRD 缓存同步到该 worktree 的 `.godot/shader_cache`，保留已有非空变体。`-ShaderCacheDirectory` 原始输入适用于单路线诊断，只将新增容器写入输出包。某路线已覆盖且没有新组时，保留成功收据即可。 [已合包缓存的单独安装](../../tools/native_startup/README.md#正式发行模板)

## 增量导出与缓存复用

`Auto` 进入无头迁移须满足以下条件。任一前提失配时，自动模式使用图形导出。选择 `-Mode HeadlessTransfer` 可要求只走无头迁移，前提失配时退出失败。 [统一导出入口](../../tools/export_voyage_release.ps1)

1. 显式指定 `-BaseRef` 和 `-BaselineReleaseDirectory`。基线原始导出清单 `watcher-release-manifest.json` 的 `BaseCommit` 和 `Preset` 必须与本次基线提交和预设匹配。
2. 相对基线的已提交差异、暂存差异和未忽略的未跟踪文件中，着色器变体输入均无改动。检查覆盖 `.gdshader`、`.gdshaderinc`、`.glsl`、场景、材质资源、`.glb`/`.gltf`、`.import`、`project.godot`、`export_presets.cfg`、`override.cfg`，以及 `shader_export_inputs.ps1` 跟踪的 ModelPaint、航行管线准备和运行时着色器目录 C# 生成器。现有输入文件的内容指纹必须与基线 `ShaderSurfaceFingerprint` 完全一致。 [生成器路径契约](../../tools/shader_export_inputs.ps1)
3. 按基线清单核验 `watcher.exe`、`watcher.pck`、`data_watcher_windows_x86_64/watcher.dll` 和同目录的 `Watcher.Domain.dll` 四个文件的 SHA-256。无头导出后重新检查输入面，新 `watcher.exe` 也须与基线一致。迁移时以已验的源 PCK SHA-256 锁定输入。 [PCK 迁移工具](../../tools/transfer_pck_shader_cache.ps1)

按工况选择命令。所有输出目录须为新目录。预检示例中的基线目录应含当前 `HEAD` 的原始导出清单及其文件。

```powershell
# 查看自动分流的模式与受影响路径
& .\tools\export_voyage_release.ps1 -OutputDirectory .godot/fast-release `
    -BaselineReleaseDirectory .godot/validated-baseline -BaseRef HEAD -DryRun

# 强制增量图形导出，并对运行时目录验包
& .\tools\export_voyage_release.ps1 -Mode Graphical -OutputDirectory .godot/verified-release -VerifyBaked

# 清理本工作区导出记录与生成的场景/资源文件
& .\tools\export_voyage_release.ps1 -Mode Clean -OutputDirectory .godot/clean-release
```

- **图形增量**使用 `Graphical` 或自动分流。首次图形导出会尝试预填缓存，`-SeedFromProject` 可指定已准备的源 worktree。预填以编辑器摘要校验缓存，同卷可硬链接。导出对已变动的着色器与生成器执行传递失效，重建受影响的目录。已打补丁的编辑器还会将传递依赖摘要用于自身的 `file_cache` 校验。 [缓存预填](../../tools/seed_export_cache.ps1) · [按依赖失效](../../tools/invalidate_export_shader_cache.ps1)
- **Clean** 清理本 worktree 的 `file_cache` 和导出派生资源，继续复用 Baker 缓存。加 `-NoSharedCache` 才在本 worktree 移除 `shader_baker` 并为本次导出禁用共享缓存。保留共享目录本身。`-DryRun` 只显示分流、变动路径、预填计划或清理路径。
- **共享缓存与线程控制**由 `godot.ps1` 继承已登记的补丁版 MSVC 编辑器和模板，默认使用按编辑器摘要隔离的 `.godot/shared-shader-baker-cache/<sha16>/`。`-ShaderBakerThreads` 或 `WATCHER_SHADER_BAKER_THREADS` 可覆盖默认 `clamp(CPU*3/4, 4, 12)`。读 `ShaderBaker: groups=... cache_hits=... compiled=... variants=... threads=... elapsed_ms=...` 确认实际命中与线程数。 [Godot 包装入口](../../tools/godot.ps1) · [引擎补丁](../../tools/native_startup/godot_shader_baker_cache.patch)
- **D3D12 容器校验**由 `shader_cache_container.ps1` 检查变体载荷格式、反射、阶段及代码边界。PCK 迁移校验来源后补齐同名容器的空槽并保留已有变体，`-ExpectedSourcePckSha256` 可锁定源包。正式合包合并各捕获中新路径的空槽。源 PCK 已含同名容器但缺少捕获到的变体时，正式合包会报错。 [变体验证器](../../tools/shader_cache_container.ps1) · [PCK 迁移工具](../../tools/transfer_pck_shader_cache.ps1) · [合包工具](../../tools/bundle_opening_shader_cache.ps1)
- **.NET 和烘焙验包**。即使 Godot 导出进程退出 0，日志中的 .NET publish 失败仍会使统一导出报错。生成的包必须有四个非空文件。`-VerifyBaked` 在发布输出目录前执行 `-RuntimeCatalog -RequireBaked`，要求目录探针通过并且没有缓存缺项。现场路线另行验收。
- **PowerShell 版本**。统一导出、预填、失效和 PCK 迁移支持 Windows PowerShell 5.1 与 PowerShell 7.2+。`-VerifyBaked` 需要 `PATH` 可找到 7.2+ 的 `pwsh`。捕获、合包、开场配对和正式模板构建也需要 PowerShell 7.2+。

## 回归

以合包清单的 `outputBuild` 核签产物，再用新的应用目录复跑每个捕获用例。`-RequireBaked` 在出现新 ShaderRD 容器或日志报告 `Shader cache miss` 时保留证据并使验收失败。保持系统驱动缓存并记录口径，锁定 D3D12、画质、存档、天气、镜头、分辨率和限帧。比较启动耗时按 A1、B1、B2、A2 运行，A 为原图形导出包，B 为只补齐 ShaderRD 的包。 [采样规约](performance-rules.md#采样与可比性) · [开场配对](../../tools/measure_opening_pair.ps1)

```powershell
& .\tools\capture_opening_shader_cache.ps1 -ReleaseDirectory $bundled `
    -RuntimeCatalog -OutputDirectory "$review/catalog-verify" -RequireBaked
foreach ($verifyCase in $case, 'release-legacy-handoff') {
    & .\tools\capture_opening_shader_cache.ps1 -ReleaseDirectory $bundled `
        -Id $verifyCase -OutputDirectory "$review/$verifyCase-verify" -ObserveHost -RequireBaked
}
```

- 核对补齐包中目标缓存组已命中。检查新应用目录剩余的 `*.d3d12.cache`，发现目标工况还有缺项时用同构建继续捕获、补齐和复跑。
- 分段记录 `cloud_warmup_ready` 到 `patrol_assembled`、`patrol_assembled` 到 `opening_waterline_frame_drawn`、`player_pre_draw` 到 `player_frame_drawn`。同时保留从启动到玩家首绘、实际移动或操船的时间。前三段分别覆盖场景准备、落位及辅助视口、玩家视口首绘。 [开场时序](../../game/Main.Opening.cs) · [输入探针](../../tests/ReleaseStartupControlTiming.cs)
- 记录新增缓存组数、PCK 和发行目录体积变化、首用长帧、通过的功能断言及日志路径。按实际工况检查画面和首次交互。若仍慢，用编译和管线计时区分缺失变体、驱动首次创建与其他开销。 [交付记录](performance-rules.md#agent-交付记录)
