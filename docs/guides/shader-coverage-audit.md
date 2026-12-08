# 着色器漏编排查手册

从一份 Windows Voyage 发布包出发，查清玩家在哪个入口首次遇到哪些着色器、哪些变体随包交付、哪些工作仍在驱动上发生。每个结论写明触发它的路线、画质和构建身份。未跑到的内容列为待查。

## 派工与静态清点

主 Agent 冻结源码、资源和导出预设，保存提交、未提交差异、Godot 版本及 EXE、PCK、主 DLL 和 `Watcher.Domain.dll` 的 SHA-256。可并行清点内容、核对发行包和准备回放。同一张 GPU 上的正式帧时采集串行执行。使用仓库的 Windows 启动入口和已安装的同版本模板。原始导出按 `watcher-release-manifest.json` 核对四文件和 `ShaderSurfaceFingerprint`。补包改写 PCK 后，按 `opening-shader-cache-manifest.json` 的 `outputBuild` 核签。游玩审计收据记录 EXE、PCK 和主 DLL。 [工程概况](../project.md) · [四文件与指纹契约](d3d12-shader-baking.md#增量导出与缓存复用) · [构建与验证](../validation.md#基础命令)

从项目根目录查以下入口，再沿调用方追到真实构造函数。对每项登记「所有者或工厂 → 触发条件 → 实际材质或计算着色器 → 渲染状态 → 覆盖路线」。`rg` 能找到文本入口；二进制场景、导入模型和导出时的资源重映射需要在 Godot 中读取实际 Mesh、材质及依赖。

```powershell
rg --files -g '*.gdshader' -g '*.gdshaderinc' -g '*.glsl' -g '*.tres' -g '*.tscn' -g '*.scn' -g '*.res'
rg -n -g '*.cs' -g '*.gd' 'ShaderMaterial|StandardMaterial3D|MaterialOverride|MaterialOverlay|NextPass|SurfaceSetMaterial|new MultiMesh|CreateFromSpirV|ShaderCreate|PipelineCreate|shader_create|pipeline_create|GD\.Load|ResourceLoader'
```

| 清点对象 | 要追到的分支 |
| --- | --- |
| 岛屿、巨构、自然礁石、悬索桥、植被 | 远／中／近景、隐藏入树、显现和卸载。读取顶点格式、Mesh／MultiMesh、蒙皮、颜色和自定义实例数据、投影开关、透明淡变、表面材质和覆盖材质。对运行时生成的模型实际调用生产工厂。 |
| 海面、天空、雾、降雨、粒子和光照 | 晴雨昼夜、首次浪击、浸水／出水、驾驶和登陆。检查 Compute、粒子处理材质、深度／阴影、倒影、水线和辅助视口。记录触发这些 pass 所需的实际条件。 |
| 相机、后处理、UI、道具与设置 | 首开地图／菜单／仪器、举镜、画质或分辨率切换。确认实际相机、HDR、MSAA、颜色／深度附件、合成效果，以及运行时生成的 Canvas 材质和参数分支。 |

同一个 `.gdshader` 可以出现在不同的管线键中。先区分只改变 uniform 值的情况，以及会改变生成代码、顶点布局、实例类型、附件格式、采样数或 pass 的情况，再选最少的代表实例。为已发现的动态工厂保留一个可以重建的样本来源。检查导出影响面时，将 `shader_export_inputs.ps1` 跟踪的 C# 生成器、`.import` 和项目/预设配置纳入。 [自然礁石工厂](../../world/voyage/obstacles/reefs/VoyageReefKit.cs) · [航线样本烘焙器](../../world/voyage/pipeline_preparation/authoring/BakeVoyagePipelineCatalog.cs) · [生成器范围](../../tools/shader_export_inputs.ps1)

## 覆盖路线与真实入口

| 入口 | 至少观察的窗口 | 触发凭证 |
| --- | --- | --- |
| 项目管理器启动后真 F6 | 进程启动、遮罩放行、指定起点静置前 15 秒、首次旧岛、回港卸载、热返回、Kittiwake。 | F6 被接受、实际高度与航向、远中近节点显隐、碰撞放行和回程卸载。 |
| Windows Voyage 正式开场 | 启用撤离篇的空档 `Offshore`、受影响的塔区／外海续档、首画面和实际走动或操船。港湾走动、登船和镜头用显式夹具或港档。 | 包身份、实际落点、放行和首次位移。分别保存各入口的画质、油画配置和相机。 |
| Windows 首次接近巨构 | 另开进程跑平台路线，保留外侧 1,500 米定位、远景请求、连续接近和近模显现。需要审全图时再覆盖堡垒、桥、坝和沉船。 | 平台和沿途礁石／邻岛代理分别记事件，存海图坐标、距中心和边界的距离。 |
| 专项天气、光影、UI或玩法 | 跑到清单中的特效真正开始绘制或派发计算，再重复相同动作。 | 活跃视口、pass、效果参数、节点或游戏断言。正式航行与直接实例化 Main 的专项夹具分别标注。 |

每个冷进程使用新的应用目录，记录工程导入缓存、应用缓存和显卡驱动缓存各自的初始状态。复访测同一进程；跨启动复用另设一轮。锁定种子、存档、镜头、实际内部分辨率、MSAA 和输入。Debug 和 Release 各自可能选择不同的油画配置，保留读回值。截图、GPU 同步读回和插桩另跑。外部鼠标输入造成偏航时，只采用偏航前且已经触发的窗口。[发布用例清单](../../tests/playthrough_audit.json) · [性能规约](performance-rules.md)

## 从实际发布包取得证据

正式图形导出后，先用仓库捕获器取得目标用例、包身份、退出状态及运行时 ShaderRD 清单。对不同用例复用同一个源包，分别给新的输出目录。`release-boot-input` 在 `playthrough_audit.json` 中省略落点，探针仍断言 `Harbour`，空档冷跑会报 `Expected Harbour, got Offshore`。正式空档用临时审计清单明确 `--landing=offshore` 并省去 `startupSave`。内置 `release-boot-offshore` 捕获的是外海续档，`release-legacy-handoff` 验证旧岛交接。港湾用 `release-boot-harbour-1080p` 和 `release-camera-presentation` 时须准备有效港档。 [用例清单](../../tests/playthrough_audit.json) · [空档和港湾命令](performance.md#release-正式开场) · [图形导出与缓存捕获](d3d12-shader-baking.md#图形导出和捕获)

用独立应用目录另跑 `-RuntimeCatalog`。探针现场组合刚性 `jetty_pile`，与运行时和航行两份烘焙目录比对。捕获取得 `validated`、`live_model_paint` 及零报错的收据后，再把清单和已触发实际材质的路线清单交给补包工具。`shader_cache_container.ps1` 校验 D3D12 变体载荷，PCK 迁移可锁定源 PCK SHA-256 并补同名容器的空槽。 [组合探针](../../tools/shader_bake_probe/RuntimeModelPaintProbe.cs) · [变体校验](../../tools/shader_cache_container.ps1) · [PCK 迁移](../../tools/transfer_pck_shader_cache.ps1)

下例可独立重跑首次飞近，并直接比较该轮的应用缓存和实际 PCK 索引。使用 PowerShell 7.2+ 和 Node.js，先在当前工作树编译 Debug、用 Windows Voyage 图形导出同源发布包。将示例中的发行目录替换成实际路径。选一个新的工作目录，保留先前的样本。

```powershell
$shaderProject = (Resolve-Path .).Path
$auditDir = Join-Path $shaderProject ('.godot/shader-audit-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$releaseDir = (Resolve-Path '.godot/my-windows-release').Path
Expand-Archive -LiteralPath 'docs/media/flight-shader-coverage-2026-12-03.zip' -DestinationPath $auditDir
$runner = Join-Path $auditDir 'run.ps1'
$exe = Join-Path $releaseDir 'watcher.exe'
& $runner -ProjectRoot $shaderProject -Run current-f6 -Mode islands
& $runner -ProjectRoot $shaderProject -ReleaseExecutable $exe -Run current-platform -Mode platform
node (Join-Path $auditDir 'inspect_shader_pack.cjs') (Join-Path $releaseDir 'watcher.pck') (Join-Path $auditDir 'current-pack.json')
$run = Join-Path $auditDir 'runs/current-platform'
node (Join-Path $auditDir 'summarize.cjs') $run
node (Join-Path $auditDir 'approach_distances.cjs') $run
node (Join-Path $auditDir 'check_shader_cache.cjs') $run (Join-Path $auditDir 'current-pack.json')
```

包索引读取器使用本项目 Godot 4.7.2 Windows PCK 格式。发行包的飞行驱动在独立副本加载，保留原 EXE/PCK/DLL，先确认发行版拒绝 F6，再通过实际玩家飞行入口施加输入。无外置驱动的启动和移动另从正式空档或显式港档验证。查看 `identity.json`、`status.json`、`quality.json`、`render-identity.json`、实际油画配置与 `events.csv`。若程序、采样或游戏断言失败，保留原始日志并将该轮标为失败或部分覆盖。 [回放脚本、缓存读取器与实例证据](../media/flight-shader-coverage-2026-12-03.zip)

## 将缺项定位到具体着色器

1. **核对缓存身份。** 对同一 PCK 比较 ShaderRD 家族、组目录、版本哈希、大小和内容摘要。分别列出运行新增路径和同名改写路径；后者继续比较容器内的非空变体槽位。空应用缓存只证明这一工况的首次写入。发布包的容器总数无法证明某种材质已覆盖。
2. **找出玩家所经历的帧。** 从首次可能触发的位置开始记录。逐帧对齐整帧墙钟、pre-draw 之前、pre→post-draw、根视口 GPU、物理步、引擎管线计数、节点与显隐事件。单列每个阶段的最长帧、超过 500 ms 和达到 2 秒的次数，以及开场到真实输入的总时间。pre→post-draw 包含 CPU 等待和辅助视口工作。
3. **确认所有者。** 用游戏时钟与系统时钟锚点将文件写入对齐到帧，再对照工厂条件、布局位置和材质。写入时刻不能单独给编译耗时定价。仍有歧义时，在同源诊断包追踪 ShaderCompilation、SPIR-V→DXIL、D3D12 `CreatePipelineState`、根视口和辅助视口的工作组等待。可用 DXIL 的资源绑定和多项独特常量与源码交叉确认。记录插桩包和正式包各自的身份。[原生诊断](../../tools/native_startup/README.md) · [已验证的工作线程等待实例](../tasks/flight-first-use-2026-12-03.md)
4. **分别处置。** ShaderRD 缺项用可重复的生产材质样本让导出器覆盖，或将同一发行构建的有效路线捕获补进包里。若中间字节码已命中而最终图形 PSO 仍在首用创建，则在本机用相同材质、布局、pass 和附件状态做小范围准备。直接通过 RenderingDevice 创建的计算／渲染管线也要检查其创建和分派时间。预热需要计入加载和放行后的帧时。

本项目实例中，Windows 飞向平台与 F6 飞向旧岛分别在 8.16 秒和 11.53 秒的绘制长帧内写出了同一礁石 shader 版本的两个组。两轮分别经过 `breathing-reef-01` 与 `blowhole-03` 的远景代理，根 GPU 时间约 9 和 12 ms。压缩包的 `reef/` 保留了逐轮归因；`runs/` 是当时的基线和第一版候选，`candidate/` 是后续七样本版本的构建身份。后者按本次交付约定只编译和重载了样本，秒级停顿是否消失仍待实机确认。[可核查的记录](../media/flight-shader-coverage-2026-12-03.zip)

用礁石案例的同帧核对方法解读 2026-12-07 基线。对齐缓存写入、PSO 计数、绘制包络和实际帧间隔后，按各自的证据确定复测重点。 [2026-12-07 通用全量性能基线](../tasks/watcher-general-performance-baseline-2026-12-07.md)

| 观测 | 首用证据 | 复测重点 |
| --- | --- | --- |
| ShaderRD 缺项 | 空档 `Offshore` 新写 16 组，`Summit` 首访新写 2 组，共 18 组、36 文件，均属 `SceneForwardClusteredShaderRD`。 | 对齐版本和组路径，再核对补包后是否仍有相同缺项及秒级长帧。 |
| 同步 Surface PSO | 北海平台暴雨入场连续两帧 531.61 ms 和 465.56 ms（约 532 + 466 ms），Surface PSO 各增加 7 个，共 +14。 | 对齐巨构材质与管线调用，检查预绘和正式视口是否命中同一 PSO。 |
| 零 PSO 增量下的长等待 | 堡垒逼近帧的渲染墙钟约 256 ms（整帧 263.10 ms），PSO 无新增。基线也将零 ShaderRD 缺项的 `Summit` 热-2 最长帧 236.5 ms 列入零 PSO 增量待查项。 | 对照资源接入和上传、渲染线程与 `Present` 同步。`Summit` 的启动逐帧文件记录帧间隔，具体等待点仍需原生追踪确认。 |

## 回归

验过 `outputBuild` 后，用另一个空应用目录复跑相同入口和触发。用 `-RequireBaked` 核对目标容器是否随包命中，并检查新组、同名新增变体、最终 PSO 和缓存命中后仍存在的长帧。流送路线从实际放行位置起逐距离检查远处定位、首绘前入树、热返回和卸载。一起交付加载时间、首用最长帧、稳态 P95/P99、包增长和画质。多路线合包使用同一源包的捕获清单和已有旧岛覆盖的体积对照。 [多路线缓存合包](performance.md#release-正式开场) · [验收记录要求](performance-rules.md#agent-交付记录)

| 路线／触发／画质 | 包与缓存身份 | 已触发或未覆盖的分支 | 缺项家族／版本／变体 | 最慢帧／位置／GPU | 修正与空缓存复测 | 判定 |
| --- | --- | --- | --- | --- | --- | --- |
| 每种实际工况一行 | EXE、PCK、DLL；应用／驱动冷暖 | 给出节点、事件或 pass | 新路径、同名改写或已命中 | 同列开场总时长及热返回 | 制品、证据位置和剩余缺项 | 已覆盖、仍有缺项、仅最终 PSO 等待，或未验证 |
