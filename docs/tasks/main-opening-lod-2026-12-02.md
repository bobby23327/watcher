# 主干港湾开场、体积云管线与大陆架 LOD

| 项目 | 记录 |
| --- | --- |
| 基线 | 本地 `main` 的 `4c9c2b38`，A 另含双方相同的验收探针 `ac7795e4` |
| 候选 | `cc11ca15`，集成体积云、港湾开场和大陆架 LOD |
| 引擎与设备 | Godot 4.7.2 .NET `ed1daf0bf`，Windows Forward+ D3D12，RTX 4060，驱动 610.88 |
| 验收 | 正式入口首次玩家绘制、走动、登船，以及首张玩家画面后 15 秒的最长帧，分项核对画面和碰撞 |

## 实施与专项验收

- 体积云沿用主干烘焙的 SPIR-V。加载期同时准备 MSAA 和单样本追踪的驱动着色器及计算管线，正式开场在两种准备完成后交接。D3D12 专项直开时首个 MSAA 追踪准备约 8.32 秒。后台样本的两个变体在约 10.44 秒区间重叠，回调接管分别约 0.84 ms 和 0.034 ms。固定输入的五张图 SHA-256 相同，覆盖缩放、MSAA 改动和重进树。提前退出通过。[云管线](../../world/weather/cloud_rendering/CloudStartupWarmup.cs) · [合成回放](../../tests/CloudBindingReplay.gd)
- 港湾开场预绘塔外、门廊水洼和实际玩家机位，靠近塔区的续档另预绘室内。12 具航标继续装配，原本首批的 12 组锚链降至 1 组，其他锚链按原有可见范围生成。值班簿界面在打开时装配。D3D12 Debug 的五处首次查看均无新增 Surface 或 Draw 管线，候选最长 151 ms，基线 143 ms。玩家从码头走到灯室，最长无支撑时间为 0 秒。两侧无图形的 `BuoyMooringTest` 同在离舵步骤失败。[开场预绘](../../game/Main.Opening.cs) · [锚链](../../game/voyage/buoys/VoyageBuoyChain.cs)
- 大陆架现有 16 块各增加两级边界锁定 LOD，最粗档共 5,353 面，近档 21,487 面的网格数组逐项一致，原 225,792 面碰撞与测绘逐面相同。D3D12 1080p 隔离对照的海滩和区块边界画面逐像素一致，外海机位提交由 21,487 面降至 6,693 面。主干的四个大型岩体已有 86 个可见块和 211 档。角点接缝实验使岩体最粗档由 27,306 面增加到 39,456 面，集成版沿用主干岩体与投影资产。[大陆架烘焙](../../world/weather/window_coast/WindowShelfRenderMesh.cs) · [数值回归](../../tests/WindowShelfLodTest.cs)

整合版构建、体积云烘焙检查、大陆架 LOD、出生岛流送、港湾通航和外海读档回归通过。专项原始记录位于工作区 `.godot/boot-opt-20261202/` 的 `cloud-evidence`、`terrain` 和`harbour-evidence`。

## 使用未烘焙 PCK 的 Windows Release 对照

两侧均以同一 Windows Voyage 预设无图形导出，实际运行使用 D3D12 图形窗口。首轮图形 Shader Baker 导出在打包阶段异常退出，后续图形打包见本页复核。本组使用 1280 × 720、100% 3D 比例、2× MSAA、默认油画与天气、60 Hz 物理、实时墙钟、Dummy 音频和关闭 VSync。每轮以独立空档、同一份应用 ShaderRD 缓存副本启动，沿用系统驱动缓存。启动前连续三次检查整卡用量，要求 GPU 利用率不高于 35% 且显存占用不高于 5,000 MiB。第一张玩家画面取开场遮罩撤下后的首个完整绘制，15 秒窗口包含跨过终点的帧间隔。[正式入口用例](../guides/performance.md#release-正式开场)

| 轮次 | 场景就绪 s | 玩家首绘 s | 走动生效 s | 登船生效 s | 15 秒最长帧 ms | 观察帧数 | 超过 33 ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| A1 | 31.364 | 137.397 | 137.562 | 137.576 | 167 | 573 | 56 |
| B1 | 23.159 | 68.991 | 69.112 | 69.125 | 119 | 735 | 37 |
| B2 | 19.567 | 57.514 | 57.616 | 57.625 | 103 | 815 | 21 |
| A2 | 25.500 | 87.279 | 87.427 | 87.441 | 143 | 531 | 32 |

四轮均正常退出，游戏日志无错误。启动前最后一次整卡利用率依次为 26%、4%、2%、3%，整卡显存用量分别为 3,966、3,445、4,862、4,624 MiB。四轮保留整卡采样。两次 A 的走动时间相差约 50.1 秒。两次候选都比两次基线更早完成走动和登船，15 秒最长帧均缩短。候选从场景就绪到首次玩家画面仍需 37.947–45.832 秒，15 秒走动目标与 33.3 ms 长帧预算仍超限。原始 `stdout.log`、四轮 `runs.jsonl`、GPU 采样与 `summary.csv` 位于 `.godot/boot-opt-20261202/Warm-ABBA/`。

应用缓存为空时另有两个诊断样本。A 在 224.677 秒走动、224.689 秒登船，15 秒最长帧 903 ms，正常退出。B 在 301.720 秒走动、301.737 秒登船，15 秒最长帧 4,910 ms，之后触及 330 秒外层时限。该轮起跑时整卡已有 93%–99% 的负载。冷样本保存在 `main-A-probe` 和 `ABBA/B1`，暖缓存四轮用于比较。

## 图形导出复核

上述 A/B 测量了真实 D3D12 Release 运行，但使用未执行 Shader Baker 的两个 PCK。仅将其用于该打包条件下的版本比较。候选版另以 D3D12 图形编辑器执行 Windows Voyage 的 `--export-pack`，用原候选 Release 可执行文件和托管程序集装载生成的 PCK。图形烘焙新增 277 个 D3D12 ShaderRD 容器，其中 180 个是 `SceneForwardClusteredShaderRD`，PCK 从 285.74 MB 增至 420.49 MB。引擎在新用户目录完成正式开场和 15 秒观察后，又写出 138 个容器共 86.52 MiB，其中 126 个属于 Forward+ 场景着色器。追加这些容器后 PCK 是 511.25 MB。[Godot 的烘焙范围](https://docs.godotengine.org/en/4.7/tutorials/performance/pipeline_compilations.html#shader-baker) · [补包工具](../../tools/bundle_opening_shader_cache.ps1)

| 候选版诊断样本 | 场景就绪 s | 玩家首绘 s | 就绪后到首绘 s | 走动 s | 登船 s | 15 秒最长帧 ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 图形烘焙，应用冷，启动时整卡 99% | 29.978 | 116.816 | 86.838 | 116.931 | 116.946 | 116 |
| 图形烘焙，应用冷，连续三次 GPU 起跑检查通过，最后一次 11% | 42.845 | 224.982 | 182.137 | 225.129 | 225.149 | 173 |
| 图形烘焙并补齐运行时容器，应用冷，启动前整卡 24% | 21.444 | 51.634 | 30.190 | 51.744 | 51.755 | 110 |

同机为 i7-13700、RTX 4060，画质与上表一致。每次用独立空应用目录，系统驱动缓存沿用。两轮仅烘焙都生成 138 个新容器，玩家首绘附近的累计进程 CPU 分别约 1,339 秒和 1,317 秒。补齐包在此处约为 339 CPU 秒，开场与观察期间生成 0 个新容器，首绘等待期间仍采到 NVIDIA 编译器栈。CPU 秒为各线程之和。仅烘焙包的墙钟相差逾 100 秒，机器同期负载及系统驱动缓存有波动。三轮用来验证候选版的发布路径，未重复主干与候选的图形导出 A/B。烘焙只负责中间代码，Godot 4.7.2 的 D3D12 后端未实现引擎管线缓存的创建及序列化。驱动本身的缓存状态另外影响实际管线准备。[D3D12 后端实现](https://github.com/godotengine/godot/blob/ed1daf0bf/drivers/d3d12/rendering_device_driver_d3d12.cpp#L3863)

## 首次绘制分解

旧 A/B 日志记录场景就绪和玩家首绘，两者相差 37.947–45.832 秒。使用同一个候选 PCK 和同一份 A 侧应用缓存复跑，场景在第 28.113 秒就绪，遮罩下的塔外预绘从第 30.041 秒持续到 84.108 秒，第 84.428 秒完成玩家首绘。两种云追踪着色器的 SPIR-V 转本地代码与计算 PSO 准备约在第 16.310 秒完成，已在加载期并行。第一处不透明回调之前耗时 20.329 秒，利用率采样平均约 6%，同时进程累计消耗约 158 CPU 秒。之后的第一处透明绘制阶段耗时 9.546 秒，进程读取字节计数持平。第一处透明后回调结束至整帧完成另有 23.129 秒，其中约 130 MiB 进程读取无法由计数器定位至具体文件。[开场门禁](../../game/Main.Opening.cs) · [云管线准备](../../world/weather/cloud_rendering/CloudStartupWarmup.cs)

保留候选 Release 资源与程序集，只替换显式审计脚本，给每个视口的合成器回调打点并抽样本进程的 Windows 原生栈。该轮场景就绪到玩家首绘为 32.561 秒，遮罩下第一张 3D 画面用 31.172 秒。按视口的实际渲染尺寸识别回调，同一合成器的标记可能随相机继承。下表以这一轮的时间戳分段。

| 区间 | 墙钟 s |
| --- | ---: |
| 场景就绪至第一张 3D 帧开始 | 1.107 |
| 帧开始至 853 × 480 水线视口的首个不透明回调，含 128 × 128 上、下水接触图 | 9.132 |
| 水线视口从首个不透明至最后一个透明后回调结束 | 6.791 |
| 水线回调结束至 256 × 256 门廊镜面的首个不透明回调 | 9.803 |
| 门廊镜面从首个不透明回调至透明后回调结束 | 0.284 |
| 门廊镜面回调结束至 1280 × 720、2× MSAA 主视口首个不透明回调 | 4.812 |
| 主视口首个回调至整帧完成 | 0.350 |
| 整帧完成至玩家首绘 | 0.283 |

水线视口透明段为 6.116 秒，油画首次回调约 0.626 秒。镜面和主视口的云回调分别约 86 和 69 毫秒。视口之间的区间包含前一个视口的收尾和后一个视口的准备。第一张 3D 帧的引擎计数新增 288 个 Surface、49 个 Draw 和 114 个 Specialization 管线。CPU 活跃工作线程的原生栈多次落在 `nvgpucomp64.dll`，游戏主线程轮流进入 Windows 等待和 NVIDIA 编译。调用栈按模块和偏移保存，单个 PSO 的名称仍需引擎内计时。

干燥的码头视角也会触发 `DrawAirView`，第一次调用 `WaterlineView.Prepare` 会排入一次低分辨率水下场景绘制。门廊镜面有独立的单样本缓冲和云合成，随后主视口才用双样本绘制。三者的附件格式、MSAA 与通道不同，有各自的首用管线；体积云追踪的两种预热只覆盖其计算管线。[水线预绘](../../world/weather/submersion/CoastalSubmersion.cs) · [镜面视口](../../world/weather/PlanarReflection.cs) · [Godot 管线键](https://github.com/godotengine/godot/blob/ed1daf0bf/servers/rendering/renderer_rd/pipeline_cache_rd.h#L44)

原始日志和取样脚本保存在工作区 `.godot/boot-opt-20261202/first-draw-analysis/`。开场诊断视口与栈日志在 `B-viewport-warm`，同 PCK 的复跑在 `B-exact-warm`，发行包原始输入时序在 `B-graph-cold`、`B-graph-cold-repeat` 和 `B-graph-plus-startup-cold`。

## 复跑

在相应工作树导出同一预设。给每轮新建输出目录，先把同一份 `shader_cache` 副本放到输出目录下的 `release-profile/APPDATA/Godot/app_userdata/watcher/shader_cache`，然后以 A1、B1、B2、A2 顺序运行。

```powershell
New-Item -ItemType Directory -Path .godot/voyage-export -Force | Out-Null
& .\tools\godot.ps1 --headless --export-release 'Windows Voyage' .godot/voyage-export/watcher.exe
& .\tests\run_playthrough_audit.ps1 -Id release-boot-input `
    -ReleaseExecutable .godot/voyage-export/watcher.exe -OutputDirectory .godot/startup-input-a1
```
