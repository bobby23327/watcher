# Windows D3D12 开局工具

## Release 海风诊断

在固定 Godot 源码上将 [QPC 阶段补丁](patrol_qpc_phases.patch) 应用到隔离的 Release 诊断模板。用本页的 Windows x64 .NET 模板参数做增量构建，使用独立的模板和导出目录。Windows 消息泵、引擎物理步组及渲染服务器同步会发出带原生帧号和 QPC 的 `Watcher-PatrolNativePhases` 事件。DXGI Present 起止由 WPR 采集。[海风采集方式](../../docs/guides/performance.md#海风场景尖峰)

在隔离工作树的 `Windows Voyage` 导出预设中启用 `dotnet/include_debug_symbols`，清空该诊断预设的 `exclude_filter`。回放基类会预加载旧巡视场景，该场景引用 `gutter.mp3` 和 `glass.wav`。导出到诊断目录，将同一次构建的 `watcher.pdb` 与 `data_watcher_windows_x86_64/watcher.dll` 放在一起。在诊断可执行文件旁写入如下 `override.cfg`，通过 `measure_patrol_spike.ps1 -Executable` 指向该可执行文件。

```ini
[application]
run/main_loop_type="PatrolSpikeAuditLoop"
run/main_scene="res://tests/patrol_spike_entry.tscn"
```

引擎需要有效的入口场景才能启动。诊断入口是空节点，巡视场景由回放夹具以固定工况实例化。

## 正式发行模板

Windows Voyage Release 通过固定的 Godot 4.7.2 .NET 模板显示原生状态栏。它观测 GLSL 编译、DXIL 转换以及 D3D12 图形和计算管线创建。状态栏在独立的 Win32 线程上绘制，按游戏窗口的位置、DPI 和前台状态更新，关闭加载层时停止。[启动入口与验收](../../docs/guides/performance.md#release-正式开场)

准备 Godot `4.7.2-stable` 的独立检出、Visual Studio 2022 C++ 工具、Windows SDK 10.0.22621 或更新版本、.NET 8 SDK 和 Python 3.9 以上。从 Visual Studio 的 x64 开发者 PowerShell 构建。Python 环境使用 `SCons==4.10.1` 与 `zstandard==0.25.0`。D3D12 使用 [Mesa NIR 25.3.1-3 的 x64 MSVC 库](https://github.com/godotengine/godot-nir-static/releases/tag/25.3.1-3)。从固定版本的 Godot 源码运行 `misc/scripts/install_accesskit.py` 和 `misc/scripts/install_angle.py` 准备相同版本的 AccessKit 与 ANGLE x64 MSVC 依赖。

```powershell
& .\tools\native_startup\build_status_template.ps1 `
    -GodotSource .godot/native-startup/godot-release `
    -PythonExecutable .godot/native-startup/.venv/Scripts/python.exe `
    -MesaDirectory .godot/native-startup/mesa `
    -AccessKitDirectory .godot/native-startup/accesskit `
    -AngleDirectory .godot/native-startup/angle-x86_64-msvc
```

脚本验证引擎提交，应用状态观测和航行渲染补丁，并将模板复制到 Windows Voyage 导出预设引用的 `.godot/native-startup/templates/watcher-windows-release.exe`。模板与引擎中间产物留在忽略目录。工作线程的耗时只在 `startup-control-timing` 审计启用。正常游戏只统计当前正在执行的调用，额外使用一个只在开局存活的窗口线程。

同一脚本传入 `-Target Editor -EditorPackage <Godot 4.7.2 官方 .NET 包目录>`，构建用于 F5 与高速导出的编辑器，并复用同版本的托管程序集。脚本会依次应用状态观测、航行渲染与着色器烘焙缓存补丁：后者为 `ShaderBakerExportPlugin` 增加了磁盘与共享缓存（`WATCHER_SHADER_BAKER_CACHE`）命中复用、逐组即时落盘降内存、独立有界 `ShaderBaker` 线程池（`WATCHER_SHADER_BAKER_THREADS`，默认 `clamp(CPU*3/4, 4, 12)`）、区分编译器的导出配置哈希，以及 `.gdshader` / `.gdshaderinc` 传递依赖摘要失效。默认输出到 `.godot/native-startup/editor/`，系统盘空间紧张或旧编辑器进程正在运行时，建议用 `-OutputDirectory` 指定项目盘上的独立目录（如 `.godot/native-startup/v2`），并提前把 `TEMP`/`TMP` 定向至非系统盘。仅改动 [着色器烘焙缓存补丁](godot_shader_baker_cache.patch) 时只涉及 `editor/export/*`，无需重编 Release 模板，按现有 `build-cache` 增量重编 `-Target Editor` 即可。脚本在工作区内登记构建位置（`.godot/native-startup/editor-package.txt`），之后在主 worktree 及 linked worktree 中运行 `& .\tools\godot.ps1` 与 `export_voyage_release.ps1` 会自动使用该编辑器。 [航行渲染补丁](godot_voyage_rendering.patch) · [着色器烘焙缓存补丁](godot_shader_baker_cache.patch)

用同一项目构建补齐 Windows Voyage 的 ShaderRD 缓存后，可将发行包里的 D3D12 字节码装入 F5 项目的 `.godot/shader_cache`。安装会保留项目缓存中已有的变体。 [合包与缓存核对](../../docs/guides/d3d12-shader-baking.md)

```powershell
& .\tools\bundle_opening_shader_cache.ps1 -ReleaseDirectory $release -EditorProjectDirectory .
```

## 首次 Canvas 管线实验

该实验模板基于 Godot 4.7.2 .NET `ed1daf0bf001b61586d9930840f2f1394092c079`。它与 Windows Voyage 的常规导出分开构建。两个实验模式共用模板、PCK 和导出的 .NET 运行数据。

原型在岸边泡沫首个目标和 `SeaSkyReflection/SkyMap1` 的矩形进树时取得各自的真实帧缓冲格式。每个目标只提交一个专用四边形管线，最多提交两个。绘制沿用 Godot 的管线查询和等待路径。记录中的匹配检查覆盖着色器版本、帧缓冲、顶点格式、图元、特化位和混合标志。

## 构建实验模板

需要 Visual Studio 2022 C++ 工具、Windows SDK 10.0.22621 或更新版本、.NET 8 SDK 和 Python 3.12 x64。到 Godot 官方仓库检出 `4.7.2-stable`，将源码、依赖和输出放在忽略目录中。Python 环境使用 `SCons==4.10.1` 和 `zstandard==0.25.0`。将官方 Mesa NIR 25.3.1-3 的 x64 MSVC ZIP 解压后把含 `bin/libNIR.windows.x86_64.lib` 的目录传给脚本。[Godot Windows 构建文档](https://docs.godotengine.org/en/4.7/engine_details/development/compiling/compiling_for_windows.html) · [Mesa NIR 发布资产](https://github.com/godotengine/godot-nir-static/releases/tag/25.3.1-3)

```powershell
& .\tools\native_startup\build_template.ps1 `
    -GodotSource .godot/native-startup/godot `
    -SConsExecutable .godot/native-startup/.venv/Scripts/scons.exe `
    -MesaDirectory .godot/native-startup/mesa `
    -BuildCache .godot/native-startup/build-cache
```

输出为引擎源码下 `bin/godot.windows.template_release.x86_64.mono.exe`。实验采用 MSVC 构建并使用系统 D3D12 运行时。ANGLE 和 AccessKit 驱动在该实验构建中禁用。先复制独立 PCK 的 Windows Voyage 导出目录，再以实验模板替换副本中的 `watcher.exe`，保留同名 `watcher.pck` 和托管数据目录。

## 对照

在项目根目录通过 `tests/run_playthrough_audit.ps1` 启动。沿用被测发行包的正式开场用例、存档、分辨率和画质。四轮各用新的输出目录，按 A1、B1、B2、A2 顺序，传入同一个实验 `-ReleaseExecutable`。各轮使用同一份应用 ShaderRD 缓存的副本，记录图形驱动缓存口径和整机负载。正式开场探针检查首次玩家绘制、走动、登船及此后 15 秒的长帧。

A 使用 `$env:WATCHER_NATIVE_STARTUP = 'trace'`，B 使用 `$env:WATCHER_NATIVE_STARTUP = 'precompile'`。完成后清除此环境变量。每轮的标准输出记录首次查询、管线创建时长，以及 B 的提前提交时间。单独汇总两组日志即可查验键和顺序。

```powershell
& .\tools\native_startup\summarize_trace.ps1 `
    -TraceLog $logA1,$logA2 -PrecompileLog $logB1,$logB2
```

`LookupMs` 为首次绘制查询的墙钟耗时，包含在调用线程等待编译的时间。`PipelineMs` 为 `RenderingDevice::render_pipeline_create` 耗时。`QueueLeadMs` 为提前提交至首次绘制查询之间的时间。开场指标取正式探针，以便捕捉提前编译对加载和其他渲染工作的影响。

## 独立视口复测

独立测试包从当前工作树复制两份在用的着色器及其传递引用，实例化同尺寸、同透明配置的 HDR 矩形视口。准备实验模板后，将 `$referenceRelease` 设为已有的 Windows Voyage 导出目录，将 `$shaderCacheSeed` 设为同一份港湾回放的 `shader_cache` 目录。

```powershell
$scratch = (Resolve-Path .godot/native-startup).Path
$fixture = Join-Path $scratch 'canvas-project'
$release = Join-Path $scratch 'canvas-release'
$python = Join-Path $scratch '.venv/Scripts/python.exe'
$packer = (Resolve-Path tools/native_startup/fixtures/pack_canvas_probe.gd).Path
$template = Join-Path $scratch 'godot/bin/godot.windows.template_release.x86_64.mono.exe'

& $python ./tools/native_startup/prepare_canvas_fixture.py $fixture
if ($LASTEXITCODE) { throw 'Unable to prepare the Canvas fixture.' }
New-Item -ItemType Directory -Path $release | Out-Null
$pack = Join-Path $release 'watcher.pck'
& ./tools/godot.ps1 --headless --path $fixture --script $packer '--' $fixture $pack
if ($LASTEXITCODE) { throw 'Unable to pack the Canvas fixture.' }
Copy-Item -LiteralPath $template -Destination (Join-Path $release 'watcher.exe')
Copy-Item -LiteralPath (Join-Path $referenceRelease 'data_watcher_windows_x86_64') -Destination $release -Recurse
```

以下命令使用专用测试包运行两轮。每轮使用新建的用户目录，并复制相同的 ShaderRD 文件。正式发布测试沿用独立的发行包。

```powershell
$manifest = 'tools/native_startup/fixtures/canvas_audit.json'
$exe = Join-Path $release 'watcher.exe'
$previousMode = $env:WATCHER_NATIVE_STARTUP
try {
    foreach ($mode in @('trace', 'precompile')) {
        $output = Join-Path $scratch "canvas-$mode"
        $profile = Join-Path $output 'release-profile/APPDATA/Godot/app_userdata/watcher'
        New-Item -ItemType Directory -Path $profile | Out-Null
        Copy-Item -LiteralPath $shaderCacheSeed -Destination $profile -Recurse
        $env:WATCHER_NATIVE_STARTUP = $mode
        & ./tests/run_playthrough_audit.ps1 -Id native-canvas-hdr -Manifest $manifest `
            -ReleaseExecutable $exe -OutputDirectory $output
        if ($LASTEXITCODE) { throw "Canvas fixture failed in $mode mode." }
    }
} finally {
    $env:WATCHER_NATIVE_STARTUP = $previousMode
}
& ./tools/native_startup/summarize_trace.ps1 `
    -TraceLog (Join-Path $scratch 'canvas-trace/runs/native-canvas-hdr-1/stdout.log') `
    -PrecompileLog (Join-Path $scratch 'canvas-precompile/runs/native-canvas-hdr-1/stdout.log')
```

## 本机验证

Visual Studio 2022、Windows SDK 10.0.26100、8 个 BelowNormal 构建任务，模板构建用时 28 分 50 秒。完整港湾原型轮使用 A 版的 PCK 和托管程序集。原型固定在 4.7.2 `ed1daf0bf`，已验证 `--version`、.NET 托管模块初始化和 D3D12 单帧退出。

独立测试使用 RTX 4060、驱动 610.88、相同的一份 138 文件 ShaderRD 缓存、192 × 192 岸边泡沫与 96 × 96 天空方向图。两侧均完成绘制，进程退出码为 0。测试包未生成全局脚本类缓存，两轮各记录一条对应的引擎错误。

| 模式 | 视口 | 提交提前量 ms | 首绘管线查询 ms | 创建管线 ms |
| --- | --- | ---: | ---: | ---: |
| trace | FoamTransport |  | 2,716.84 | 2,716.71 |
| trace | SkyMap1 |  | 5,495.22 | 5,495.06 |
| precompile | FoamTransport | 3,820.12 | 4,249.16 | 4,255.23 |
| precompile | SkyMap1 | 7,950.13 | 3,710.23 | 7,965.84 |

两个 B 视口的首次真实绘制均命中已提交的完整管线键。单次配对记录了排队顺序、命中与剩余等待。完整港湾 1080p 原型跟踪轮在 333.256 秒达到外层时限，日志为空，整段输入时序因此缺少有效样本。原始文件保存在工作区 `.godot/native-startup/` 下的 `build-release-8j.log`、`probes/fixture-summary.csv`、`probes/fixture-trace`、`probes/fixture-precompile` 和 `runs/A1-run`。
