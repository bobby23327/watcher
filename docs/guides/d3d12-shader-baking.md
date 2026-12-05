# D3D12 着色器烘焙自检

Windows Voyage 图形导出用 Shader Baker 将中间着色器写入 PCK。正式运行还可能生成导出时未遇到的材质变体。按受影响的玩家路线查找新写入的 D3D12 ShaderRD 缓存，并把需要的变体补进同一构建。最终图形与计算管线在玩家机器上由驱动创建，首绘耗时单独验收。 [发行开场与计时](performance.md#release-正式开场)

D3D12 开场加载阶段预绘接触高度、外海泡沫输运、带状泡膜、接触膜和海面天空 GGX，各使用一个临时视口并在绘制后释放。根视口在不透明开场遮罩下预绘 `frost_ink_modal`、`frost_ink_aperture`、`pause_scene` 及正式液态墨弹窗。调整这些阶段时，复测港湾首次走动与登船，并用原生追踪核对正式视口是否绑定预绘创建的管线。 [港湾 Canvas 验收](../tasks/opening-canvas-warmup-2026-12-02.md)

自然礁石、岛岸和巨构中的刚性表面使用 ModelPaint 在运行时组合的代码。`voyage_shader_programs.scn` 保存这些组合及巨构倒影、飞沫的材质供导出器编译。改动列出的着色器、包含文件或组合器后，编译 Debug，再运行 `& .\tools\godot.ps1 --headless --script res://world/voyage/pipeline_preparation/authoring/BakeVoyageShaderPrograms.cs` 重建该资源。按实际模型接近路线核对发布包的缓存哈希。 [导出样本生成器](../../world/voyage/pipeline_preparation/authoring/BakeVoyageShaderPrograms.cs)

`runtime_shader_programs.scn` 为 `game/` 和 `world/` 中的着色器保存导出材质。它还保存 ModelPaint 可生成的刚性变体，以及实际使用蒙皮 UV 的变体。飞沫、平台排水和外海事件等仅在运行时创建的材质也进入这份清单。新增、移动或修改着色器及其包含文件后，编译 Debug 并重建清单。使用官方未打补丁编辑器时，Godot 按材质所在文件的时间戳和摘要跳过处理，需通过 [invalidate_export_shader_cache.ps1](../../tools/invalidate_export_shader_cache.ps1) 按传递依赖精准失效受影响资源；使用已应用 [着色器烘焙缓存补丁](../../tools/native_startup/godot_shader_baker_cache.patch) 的自定义编辑器时，导出器会自动把 `.gdshader` / `.gdshaderinc` 摘要纳入缓存校验。 [运行时着色器样本生成器](../../world/materials/authoring/BakeRuntimeShaderPrograms.cs)

```powershell
& .\tools\godot.ps1 --headless --script res://world/materials/authoring/BakeRuntimeShaderPrograms.cs
```

## 判断是否需要检查

全项目盘点、正式路线回放、PCK 索引对比和长帧归因见[着色器漏编排查手册](shader-coverage-audit.md)。

- 检查本次差异、未跟踪资源和调用方。新增或改变着色器、着色器包含文件、运行时创建的材质、粒子处理材质、合成通道、视口或渲染配置时，找出它们在 Release 的首次使用点。新模型沿用现有着色器时，也检查它是否第一次启用新的材质或渲染组合。
- 程序化生成的物体也要沿正式工厂检查。以自然礁石为例，代理会在远海流送时通过 `VoyageReefKit.CreateVisual` 创建网格并绑定 `reef_stone.gdshader`。用真实代理和近景材质制作烘焙样本，核对发布包中的着色器容器，并从代理尚未生成的位置复测首用。[礁石工厂](../../world/voyage/obstacles/reefs/VoyageReefKit.cs)
- 按玩家实际进入的位置选用例。普通港湾开场用 `release-boot-harbour-1080p`。影响塔区或外海续档时，加测 `release-boot-summit` 或 `release-boot-offshore`。航行或区域流送用实际到达该内容的路线，确认镜头、天气、画质和输入确实触发它。 [Release 用例清单](../../tests/playthrough_audit.json) · [旧岛缓存流程](performance.md#旧岛接近的发行缓存)
- 旧双岛与 Kittiwake 近景同时驻留的覆盖由 `release-legacy-coast-overlap` 验证。补齐该路线的 `SceneForwardClusteredShaderRD` 容器后，用空应用目录复跑。用 `trace-launch-callbacks` 的帧号和 QPC 对齐第一帧 `PreOpaque`、缓存生成时间与场景退场。 [交叠回放](voyage.md#release-性能复测与回放参数)
- 显示状态和首绘时序分别提供线索。新写出的 `*.d3d12.cache` 记录 ShaderRD 缓存缺项；时间线上的管线创建指向驱动首用。直接以 `RenderingDevice` 创建的着色器也要检查编译和管线耗时，其耗时可能出现在空的 ShaderRD 缓存目录之外。 [引擎计时接入](../../tools/native_startup/README.md) · [计算管线准备](../../game/StartupComputePreparation.cs)

## 图形导出和捕获

以下以 1080p 港湾为例，从要验证的 worktree 根目录执行。每个构建选用新的输出目录，优先通过统一导出入口 [export_voyage_release.ps1](../../tools/export_voyage_release.ps1) 生成 `Windows Voyage` 发行包：它会自动调用已登记的补丁版 MSVC 编辑器，启用多线程 `ShaderBaker`、项目盘共享缓存与 `.gdshader` / `.gdshaderinc` 传递依赖失效，并在零着色器改动时支持无头导出 + PCK 迁移。首次使用自定义模板时，先按发行模板流程准备；请勿手工清空 `.godot/exported` 或 `.godot/shared-shader-baker-cache`。 [模板构建](../../tools/native_startup/README.md#正式发行模板) · [导出预设](../../export_presets.cfg)

```powershell
$review = '.godot/shader-bake-review'
$release = Join-Path $review 'release'
$capture = Join-Path $review 'harbour-capture'
$bundled = Join-Path $review 'bundled-release'
$case = 'release-boot-harbour-1080p'

# 改动着色器/材质/场景时走增量图形烘焙（自动预填、传递失效并复用共享缓存）
& .\tools\export_voyage_release.ps1 -OutputDirectory $release
if ($LASTEXITCODE -ne 0) { throw 'Windows Voyage export failed.' }

# 捕获脚本要求 PowerShell 7.2+（pwsh）
$captureOptions = @{ ReleaseDirectory = $release; Id = $case; OutputDirectory = $capture; ObserveHost = $true }
& .\tools\capture_opening_shader_cache.ps1 @captureOptions
$record = Get-Content -Encoding UTF8 -Raw "$capture/shader-cache-capture.json" | ConvertFrom-Json
$record.containers | Group-Object { ($_.path -split '/')[0] } | Select-Object Name, Count
```

捕获工具用独立的应用目录运行正式入口，并记录 EXE、PCK、托管程序集和缓存的构建身份。核对用例完成、目标内容确实出现，以及输入通过。目标工况产生新缓存组时，将这批缓存补进同一构建。目标工况已覆盖且未产生新组时，记录检查结果并保留图形烘焙包。 [捕获工具](../../tools/capture_opening_shader_cache.ps1)

```powershell
if ($record.containers.Count -gt 0) {
    $cache = "$capture/release-profile/APPDATA/Godot/app_userdata/watcher/shader_cache"
    $bundleOptions = @{ ReleaseDirectory = $release; ShaderCacheDirectory = $cache; OutputDirectory = $bundled }
    & .\tools\bundle_opening_shader_cache.ps1 @bundleOptions
}
```

单路线验证可以使用上面的原始缓存输入。多路线正式合包时，在同一份源包上为每个用例生成 `shader-cache-capture.json`，再按发行指南用 `-CaptureManifest` 和 `-BaselineReleaseDirectory` 合并。该入口校验包身份、缓存哈希和发行体积预算，并要求保留旧岛覆盖。游戏着色器或引擎更新后从更新后的包重新捕获。 [多路线合包](performance.md#release-正式开场) · [打包工具](../../tools/bundle_opening_shader_cache.ps1)

从执行图形导出的同一 worktree 调用正式合包脚本。验包通过后，脚本会将 PCK 中的 D3D12 ShaderRD 缓存自动合入该 worktree 的 `.godot/shader_cache`，供后续 F5 使用。同步会补齐缺失变体并保留已有变体。原始缓存输入用于单路线诊断，自动同步使用带构建身份的捕获清单。 [已合包文件的单独安装](../../tools/native_startup/README.md#正式发行模板)

发行前用 `capture_opening_shader_cache.ps1 -RuntimeCatalog` 加载这份清单，逐个创建真实的 D3D12 材质，并让高级空间变体参与缓存查询。探针与正式路线分别使用空应用目录。将探针生成的捕获清单和正式路线的清单一起合包，再用 `-RuntimeCatalog -RequireBaked` 复跑。保留正式路线验收以覆盖运行时生成的 StandardMaterial3D、派发条件和首次绘制。 [材质探针](../../tools/shader_bake_probe/runtime_shader_probe.gd)

## 增量导出与缓存复用

按改动类型选择对应命令（均从待验证 worktree 根目录运行；`-DryRun` 可先预检路由与受影响文件，不执行实际导出）：

```powershell
# 1. 仅改 C#/GDScript/文案/数据（零着色器、场景、材质改动）：自动无头导出 + 流式迁入基线 PCK 的 D3D12 ShaderRD 缓存
& .\tools\export_voyage_release.ps1 -OutputDirectory .godot/fast-release -BaselineReleaseDirectory <已有基线发行目录> -BaseRef HEAD

# 2. 改 .gdshader/.gdshaderinc/.glsl、材质或场景：增量图形导出（自动预填、按传递依赖重建受影响清单、多线程共享缓存复用）
& .\tools\export_voyage_release.ps1 -OutputDirectory .godot/shader-release

# 3. 导出并直接执行 -RuntimeCatalog -RequireBaked 零缺项验包（需 pwsh 7.2+ 在 PATH 中）
& .\tools\export_voyage_release.ps1 -OutputDirectory .godot/verified-release -VerifyBaked

# 4. 最终发版需剔除历史残留着色器组：清理本地 file_cache 但仍复用共享缓存加速（仅在需要彻底冷烘时再加 -NoSharedCache）
& .\tools\export_voyage_release.ps1 -OutputDirectory .godot/clean-release -Mode Clean
```

- **统一导出入口**：优先用 [export_voyage_release.ps1](../../tools/export_voyage_release.ps1) 执行 `Windows Voyage` 导出。`Auto` 模式在提供 `-BaselineReleaseDirectory` 与 `-BaseRef` 且着色器/场景/材质面零改动时自动走 `--headless` 导出 + PCK v4 `ShaderRD` 迁移；涉及着色器或渲染改动时走图形导出、自动按需预填缓存并做传递失效；支持 `-DryRun`、`-Mode HeadlessTransfer`、`-Mode Clean`、`-ShaderBakerThreads` 与 `-VerifyBaked`。图形导出结束时会打印 `ShaderBaker: groups=... cache_hits=... compiled=... variants=... threads=... elapsed_ms=...` 供确认命中率与线程数。
- **跨 worktree 缓存预填**：新建 worktree 首次图形导出前，可用 [seed_export_cache.ps1](../../tools/seed_export_cache.ps1) 从主 worktree 或共享目录复用已校验的 `.d3d12.cache`（同卷硬链接）、`shader_baker/.../file_cache` 与未改动资源导出缓存，并通过 `.watcher-editor-sha256` 阻止跨编译器/跨编辑器污染。
- **传递精准失效**：修改 `.gdshader` / `.gdshaderinc` / `.glsl` 后，用 [invalidate_export_shader_cache.ps1](../../tools/invalidate_export_shader_cache.ps1) 仅从 `.godot/exported/<hash>/file_cache` 剔除受影响资源并保留未受影响资源的已烘焙缓存；加 `-RebuildCatalogs` 可一并重建受影响的清单场景。使用已安装补丁版 MSVC 编辑器时，导出器自身也会自动把 `.gdshader` / `.gdshaderinc` 传递摘要纳入 `file_cache` 校验。
- **零着色器改动快速打包**：[transfer_pck_shader_cache.ps1](../../tools/transfer_pck_shader_cache.ps1) 在校验同源 `watcher.exe` SHA-256 后，直接将基线 `watcher.pck` 中校验通过的 D3D12 ShaderRD 容器流式迁入无头导出的新 `watcher.pck`。
- **共享缓存与线程控制**：[godot.ps1](../../tools/godot.ps1) 会自动继承主 worktree 登记的补丁版 Watcher MSVC 编辑器与模板，禁止自定义模板预设静默回退到官方 MinGW 编辑器，并默认把 `WATCHER_SHADER_BAKER_CACHE` 指向按编辑器摘要隔离的主仓共享目录（`.godot/shared-shader-baker-cache/<sha16>/`）；可通过 `WATCHER_SHADER_BAKER_THREADS` 覆盖补丁编辑器的 `ShaderBaker` 线程数（默认 `clamp(CPU*3/4, 4, 12)`）。不要手动删除 `.godot/exported` 或 `.godot/shared-shader-baker-cache`。长时间卡死的自动化 Godot 进程可用 [cleanup_stale_godot.ps1](../../tools/cleanup_stale_godot.ps1) 检查（默认仅预览，加 `-Kill` 才终止）。
- **PowerShell 7 要求**：`export_voyage_release.ps1`、`seed_export_cache.ps1`、`invalidate_export_shader_cache.ps1`、`transfer_pck_shader_cache.ps1` 支持 Windows PowerShell 5.1 与 PowerShell 7.2+；`-VerifyBaked`、`capture_opening_shader_cache.ps1`、`bundle_opening_shader_cache.ps1` 与 `build_status_template.ps1` 需要 PowerShell 7.2+（`pwsh`）。

## 回归

用补齐包和新的应用目录复跑相同用例。`capture_opening_shader_cache.ps1 -RequireBaked` 在出现新的 ShaderRD 容器时会保留明细并让验收失败。保持系统驱动缓存并记录口径，锁定 D3D12、画质、存档、天气、镜头、分辨率和限帧状态。比较启动耗时时，按 A1、B1、B2、A2 运行，A 为原图形导出包，B 为只补齐 ShaderRD 缓存的包。 [采样规约](performance-rules.md#采样与可比性) · [开场配对](../../tools/measure_opening_pair.ps1)

```powershell
$verify = Join-Path $review 'harbour-verify'
$auditOptions = @{
    Id = $case
    ReleaseExecutable = Join-Path $bundled 'watcher.exe'
    OutputDirectory = $verify
    ObserveHost = $true
}
& .\tests\run_playthrough_audit.ps1 @auditOptions
if ($LASTEXITCODE -ne 0) { throw 'Bundled release audit failed.' }
Get-ChildItem "$verify/release-profile/APPDATA/Godot/app_userdata/watcher/shader_cache" -Recurse -Filter '*.d3d12.cache'
```

- 核对补齐包中目标缓存组已命中。检查新应用目录剩余的 `*.d3d12.cache`，发现目标工况还有缺项时用同构建继续捕获、补齐和复跑。
- 分段记录 `cloud_warmup_ready` 到 `patrol_assembled`、`patrol_assembled` 到 `opening_waterline_frame_drawn`、`player_pre_draw` 到 `player_frame_drawn`。同时保留从启动到玩家首绘、实际移动或操船的时间。前三段分别覆盖场景准备、落位及辅助视口、玩家视口首绘。 [开场时序](../../game/Main.Opening.cs) · [输入探针](../../tests/ReleaseStartupControlTiming.cs)
- 记录新增缓存组数、PCK 和发行目录体积变化、首用长帧、通过的功能断言及日志路径。按实际工况检查画面和首次交互。若仍慢，用编译和管线计时区分缺失变体、驱动首次创建与其他开销。 [交付记录](performance-rules.md#agent-交付记录)
