# 港湾 D3D12 首帧和登船的原生管线追踪

| 项目 | 记录 |
| --- | --- |
| 基线 | `main` 调查起点 `f5c4c140`。实机复用 1080p 港湾诊断归档的补齐包，读取该包的配置、PCK 和托管程序集 |
| 范围 | 进程启动、落位、遮罩下辅助绘制、首个玩家帧、真实走动和登船、首绘后 15 秒。其他落点、长跑、间隔卸载和正式画质改动在本次工况之外 |
| 环境 | Godot 4.7.2 .NET `ed1daf0bf`，Windows Release，Forward+ D3D12，i9-13900H、RTX 4060 Laptop、591.86，1920×1080，100% 3D 比例，2× MSAA，关闭 VSync，Dummy 音频 |
| 并发 | 发行包内 Windows Godot 工作池 4 个线程，低优先级比例 0.75。云追踪的两个后台计算准备走 .NET 线程池 |
| 预算 | 首次启用、绘制或切换的事件窗最长整帧 ≤33.3 ms。开场记录独立的启动至输入和首帧依赖结束至输入，现行交接门槛为后者 ≤5 秒。此前港湾长帧已超预算。 [性能规约](../guides/performance-rules.md#预算与失败条件) · [开场交接门槛](startup-shader-status-2026-12-02.md) |

## 1. 最慢的图形与计算 PSO

原始补齐包从启动到首绘 **63.911 秒**，到实际走动 **64.083 秒**。玩家首帧等待 **32.231 秒**。该窗口内原生图形调用相交 **267** 次，完整 264 次，另有 3 次跨界。对完整调用取最近秩，P50 **30.729 ms**、P95 **2,090.432 ms**、P99 **8,866.110 ms**。15 次超过 2 秒，前 20 次占所有完整调用相加墙钟的 **60.44%**。最慢调用的线程累计 CPU 为 14.891 秒，API 墙钟为 15.093 秒。不同线程的墙钟重叠，前 20 次相加值用于度量长尾集中度。原始 `d3d12-bundled.tsv` 仅保留 API 类别、Windows 线程、线程 CPU 和区间，可用 `worker_task` 包络匹配任务 ID。

| 排名 | 历史 API 墙钟 ms | 历史线程 / 任务 | 历史 TSV 行 | 按队列结构对应的 A1 着色器与通道 | A1 TSV 行 |
| ---: | ---: | --- | ---: | --- | ---: |
| 1 | 15,092.880 | 62528 / 1148 | 14904 | `beach_roller.gdshader`，色彩 | 20487 |
| 2 | 9,564.923 | 28148 / 1261 | 15314 | `ocean.gdshader`，色彩 | 21409 |
| 3 | 8,866.110 | 61260 / 主线程 | 14848 | `SkyShaderRD`，半分辨率八面体辐亮度图 | 20389 |
| 4 | 7,040.042 | 28148 / 1201 | 15018 | `shore_impact/coastal_spray.gdshader`，色彩 | 20663 |
| 5 | 5,478.901 | 71016 / 1149 | 14812 | `crest_lip.gdshader`，色彩 | 20321 |
| 6 | 4,517.451 | 71016 / 1161 | 14854 | Forward+，色彩，路径为空 | 20407 |
| 7 | 2,757.810 | 28148 / 1166 | 14838 | Forward+，色彩，路径为空 | 20369 |
| 8 | 2,588.927 | 63400 / 1158 | 14810 | Forward+，色彩，路径为空 | 20313 |
| 9 | 2,436.570 | 28148 / 1151 | 14808 | `spume_surface.gdshader`，色彩 | 20309 |
| 10 | 2,338.441 | 63400 / 1162 | 14824 | Forward+，深度法线粗糙度及 VoxelGI，路径为空 | 20341 |
| 11 | 2,283.302 | 63400 / 1173 | 14858 | Forward+，色彩，路径为空 | 20415 |
| 12 | 2,131.421 | 62528 / 1323 | 15330 | Forward+，色彩，路径为空 | 21524 |
| 13 | 2,109.717 | 71016 / 1321 | 15186 | Forward+，色彩，路径为空 | 21148 |
| 14 | 2,090.432 | 28148 / 1194 | 14894 | `limestone.gdshader`，色彩 | 20499 |
| 15 | 2,076.574 | 28148 / 1159 | 14816 | `rain.gdshader`，色彩 | 20325 |
| 16 | 1,949.343 | 63400 / 1317 | 15144 | Forward+，色彩，路径为空 | 20979 |
| 17 | 1,924.131 | 62528 / 1302 | 15132 | Forward+，色彩，路径为空 | 20959 |
| 18 | 1,900.898 | 71016 / 1196 | 14900 | `limestone.gdshader`，色彩 | 20503 |
| 19 | 1,892.058 | 28148 / 1178 | 14862 | Forward+，色彩，路径为空 | 20423 |
| 20 | 1,810.160 | 71016 / 1304 | 15136 | Forward+，色彩，路径为空 | 20963 |

两种云追踪的 C# 作用域各包含一次 `ComputePipelineCreate`。用持续时间、线程及起止对齐可唯一匹配原始第 902、903 行。`trace_msaa_compact` 用 **11.550 秒**，`trace_compact` 用 **11.383 秒**，相互重叠 **11.324 秒**。调用前各有 **6.192、6.417 秒**从烘焙 SPIR-V 转换成原生中间代码。`CloudShaderPrograms` 另有 `user://cloud_shader_cache`，由后端、设备缓存 UUID、引擎提交和源指纹确定目录。首个玩家帧直接取走 `trace_msaa_compact`，`resolve_msaa_compact` 图形管线约 98 ms。那一帧新建的 5 个计算 PSO 最慢约 621 ms。加载期另有 `coastal_impact.glsl` 的显式计算准备，原始第 625、711 行分别为 2.065 秒 DXIL 与 3.955 秒 PSO。慢计算榜还出现 8.434 秒和 4.022 秒的池内调用。 [云准备](../../world/weather/cloud_rendering/CloudStartupWarmup.cs) · [云程序与缓存](../../world/weather/cloud_rendering/CloudShaderPrograms.cs) · [计算准备](../../game/StartupComputePreparation.cs)

从同一个 PCK 取出并检查 `cloud_programs.res`，两条实际 SPIR-V 分别为 431,056 B、432,840 B，25,803、25,921 条指令，28、29 个 `OpLoopMerge`。两条各有 318 个 `OpFunction`，循环控制为 `None`，未出现 `OpSpecConstant*`。`CLOUD_MSAA` 是编译期宏，MSAA 版增加一个以 `textureSamples` 为边界的深度采样循环。云密度、风暴、光柱、历史重投影也在同一源树。现有证据将成本定位到 D3D12 PSO 创建调用边界及发起线程的 CPU，驱动内部的循环展开、寄存器分配与 spill 尚无测量。 [云追踪源](../../world/weather/cloud_rendering/cloud_trace.gdshaderinc) · [Godot 管线与 Shader Baker](https://docs.godotengine.org/en/4.7/tutorials/performance/pipeline_compilations.html)

### 带标签的复现

A1 首绘窗口仍有 **267** 次图形创建，264 次在窗内完整结束，实际 2 样本 210 次、单样本 57 次。完整调用 P50 **30.108 ms**、P95 **3,531.658 ms**，44 次超过 2 秒。其前 20 中 19 条为 Forward+ Ubershader，一条为 `SkyShaderRD`。首绘前实际绑定确认前三个项目材质的首用，首帧中的三条用同一类透明变体 `SceneForwardClusteredShaderRD:19`，真实 RTV 为 `R16G16B16A16_FLOAT`（其余两个槽位 `UNKNOWN`），DSV 为 `D32_FLOAT_S8X24_UINT`，2 样本。

| 着色器和通道 | A1 API s | 应用目录复用 API s | A1 任务 / 原生行 |
| --- | ---: | ---: | --- |
| `beach_roller.gdshader`，透明色彩 Ubershader | 20.659 | 19.470 | 1216 / 20487 |
| `shore_impact/coastal_spray.gdshader`，透明色彩 Ubershader | 12.735 | 8.867 | 1269 / 20663 |
| `ocean.gdshader`，透明色彩 Ubershader | 12.367 | 11.786 | 1329 / 21409 |
| `sky_composited.gdshader` / `SkyShaderRD`，半分辨率八面体辐亮度图，HDR 单样本、无深度附件 | 11.387 | 9.523 | 主线程 / 20389 |
| `crest_lip.gdshader`，透明色彩 Ubershader | 6.036 | 6.302 | 1217 / 20321 |
| `trace_msaa_compact`，云计算 | 14.589 | 12.487 | .NET 池 / 1566 |
| `trace_compact`，云计算 | 14.533 | 12.072 | .NET 池 / 1568 |
| `ParticlesShaderRD`，三条加载期计算 | 9.936 / 5.149 / 4.795 | 逐条见计算表 | 268 / 269 / 231 |

A1 与历史补齐样本的 258 个首帧工作线程图形调用可按任务序列偏移 +68 对齐。逐次墙钟的 Spearman 等级相关为 0.972，偏移前后错一位时仅约 0.45–0.47。两轮主线程图形也各有 9 条，最长天空调用在同一序位。历史表的 A1 列属于队列结构推断，实采字段是 A1 原生记录。表内 19 条 Forward+ 都是 2 样本 Ubershader。A1 的天空 VS/PS 散列在同包的 `SkyShaderRD` 缓存中唯一命中 `SKY_VERSION_OCTMAP_HALF_RES`，此时根视口天空材质使用 `sky_composited.gdshader`。三个 `ParticlesShaderRD` 计算的原生散列也各自唯一匹配 PCK 对应容器的 variant 0。新 TSV、`first-player-top20.csv` 和 `loading-compute-top20.csv` 保留逐项时间、任务、附件、采样数、路径和变体。部分动态生成或组合的材质没有 `ShaderData::path`，用引擎容器、原生散列与所采集的变体字段标识。 [近岸卷浪](../../world/weather/beach_roller.gdshader) · [岸涌飞沫](../../world/weather/shore_impact/coastal_spray.gdshader) · [海面](../../world/weather/ocean.gdshader) · [天空材质](../../world/weather/sky.tscn) · [Godot 天空变体](https://github.com/godotengine/godot/blob/ed1daf0bf001b61586d9930840f2f1394092c079/servers/rendering/renderer_rd/environment/sky.h#L83)

## 2. 同步等待和 4 线程工作池

| 原始运行 | 主线程 → 目标 worker | 目标任务 | 进入等待到任务开始 | 任务耗时 | 驱动调用耗时 |
| --- | --- | ---: | ---: | ---: | ---: |
| 补齐包，空应用目录 | 61260 → 71016 | 1361 | 21,291.1476 ms | 0.1004 ms | 0.0637 ms |
| 候选另一包，带应用 ShaderRD 种子 | 69248 → 29940 | 1329 | 20,613.9563 ms | 0.1016 ms | 0.0580 ms |

两次长等待都在玩家首帧。等待返回后约 370 ms 出现 `PostSky` 回调内的 `trace_reused`。自进入等待到目标开始，分别有 **186** 个前序任务与区间相交，每个包括一次图形创建。两个窗口均有三条前序任务在目标开始时仍在其他线程执行。四个线程同时在图形 PSO API 内的交集覆盖 **99.934%**、**99.942%**。两轮最早有线程分别在 **+0.998、+1.223 秒**完成手头任务，随即接走前序工作。补齐包的 186 个编号统一减 32 后与另一轮完全重合，可复核调度形态。原始等待位于 `d3d12-bundled.tsv:15222`、`d3d12-candidate.tsv:15162`。

| 运行 | 等待起点占用的线程 / 任务 | 任务相对等待起止 s | 图形 API 墙钟 s | 窗内前序任务数 |
| --- | --- | ---: | ---: | ---: |
| 补齐 | 62528 / 1148 | −8.999 至 +6.094 | 15.093 | 43 |
| 补齐 | 71016 / 1161 | −3.520 至 +0.998 | 4.517 | 42 |
| 补齐 | 63400 / 1173 | −0.944 至 +1.340 | 2.283 | 87 |
| 补齐 | 28148 / 1178 | −0.396 至 +1.497 | 1.892 | 14 |
| 候选 | 13000 / 1116 | −8.778 至 +6.552 | 15.331 | 48 |
| 候选 | 29940 / 1129 | −3.884 至 +1.223 | 5.107 | 63 |
| 候选 | 74220 / 1141 | −1.186 至 +1.810 | 2.997 | 23 |
| 候选 | 35664 / 1146 | −0.647 至 +1.772 | 2.419 | 52 |

Godot 把获准执行的高、低优先任务放入同一 ready 队列，按 FIFO 取任务。低优先工作最多占 3 个已获准位置。在池外等任务走完成信号，待等任务的队列位置没有提升。旧追踪缺少提交时间、优先级、调用栈、着色器与视口字段。两个原始阶段至少有一条前序任务也是当前首帧的同步依赖。补齐包任务 1261 的图形 PSO 用 9.565 秒，主线程随后仍同步等它 173.023 ms。候选包的任务 1229 分别为 8.167 秒、311.092 ms。前序任务能否延期取决于其首次实际绑定与画质要求。 [Godot 取任务与入队](https://github.com/godotengine/godot/blob/ed1daf0bf001b61586d9930840f2f1394092c079/core/object/worker_thread_pool.cpp#L208) · [Godot 管线同步查询](https://github.com/godotengine/godot/blob/ed1daf0bf001b61586d9930840f2f1394092c079/servers/rendering/renderer_rd/pipeline_hash_map_rd.h#L155)

A1 的任务 **1429** 和温跑的 **1565** 都是 `painted_fitting.gdshader`，根视口的 2 样本深度、法线与粗糙度 Ubershader。提交点为根视口 `Surface` 预编译，高优先。实际消费点为 `RenderForwardClustered::_render_list_template` 的深度预通道，测绘艇 `Voyage/SurveyBoat/Deck/Launch/survey_launch` 的五金面 surface 7。两轮任务进同步等待前已分别排队 11.542、9.699 秒，再等 **35,553.443、28,024.271 ms** 才开始执行。任务作用域 **0.133、0.126 ms**，其中 API **0.068、0.066 ms**。 [船体模型导入](../../world/harbour/models/survey_launch.gltf.import) · [五金材质](../../game/voyage/boat/fitting_hardware.tres)

从进入同步等待到目标任务开始，A1 为 **186 个高优先、0 个低优先**的先行任务，温跑为 **183 个高优先、0 个低优先**。这些任务都由主线程在第一张玩家帧内为根视口提交，来源为 `Surface`，每个含一个图形调用。两轮四线程同时处于图形 API 的覆盖分别为 99.927% 和 99.898%。首帧在长等之前另外提交的低优先任务未进入该先行执行集合。等待起点的四条占用管线均为 2 样本色彩 Ubershader。

| A1 / 温跑任务 | 着色器 | A1 / 温跑 API ms | 消费时机 |
| --- | --- | ---: | --- |
| 1216 / 1355 | `beach_roller.gdshader` | 20,658.863 / 19,470.234 | 首绘前根视口 |
| 1229 / 1368 | `SceneForwardClusteredShaderRD:19`，路径为空 | 6,647.122 / 4,444.834 | 首绘前根视口 |
| 1241 / 1380 | `SceneForwardClusteredShaderRD:19`，路径为空 | 3,298.937 / 3,193.940 | 首绘后根视口 |
| 1246 / 1385 | `SceneForwardClusteredShaderRD:19`，路径为空 | 2,994.045 / 3,063.224 | 首绘前根视口 |

A1 的 186 条前序任务中，40 条在首绘前首次绑定，30 条在首绘后，116 条在采样内未观察到绑定。温跑分别为 40、29、114 条。海面 `ocean.gdshader` 是明确的首绘依赖，温跑对应任务 1468 在同帧稍后仍同步等待了约 918 ms。仅做调度重排会改变哪个依赖先阻塞，必要管线本身的慢创建仍需治理。首绘后才有消费的候选可按首次可见时刻排序，并同时检查放行后的长帧。

## 3. 水线、天气与辅助视口分账

原始补齐包在落位后以 **6.458 秒**完成第一张全局辅助帧，其中四条图形 PSO 为 **14.20、1,629.61、277.00、3,652.81 ms**，API 墙钟并集 **5.574 秒**。`Main.Opening` 此时仍挂起主视口 3D，并延后干态水线和天空捕获。外海接触图及泡沫的 `UpperContact`、`LowerContact`、`BandFilms`、`ContactFilm` 等 2D 目标在该窗内挂入。之后的独立天空与水线窗为 **96 ms**、**31 ms**，两窗原生 PSO 创建数均为零。玩家首帧是再下一阶段。 [开场分帧](../../game/Main.Opening.cs) · [外海接触图](../../world/weather/WaterContactAtlas.cs)

天气预绘 **14.604 秒**包含两次串行等待，匹配实际图形 PSO **4,694.50 ms** 和 **9,886.83 ms**。两条云计算在同期异步执行。`OpeningWeatherWarmup` 明确提交 `ShoreFoam` 和 `SeaSky` 两个 HDR Canvas 绘制，视口顺序指向 `foam_transport.gdshader` 和 `sea_sky_cache.gdshader`。较早的单独固定视口实验证实两条路径可分别花 **2.717 秒**和 **5.495 秒**。 [天气预绘](../../world/weather/OpeningWeatherWarmup.cs) · [岸泡源](../../world/weather/foam_transport.gdshader) · [天空方向图源](../../world/weather/sea_sky_cache.gdshader) · [固定视口夹具](../../tools/native_startup/README.md#本机验证)

A1 直接读到同名天空、岸泡 Canvas 的首次绑定，专用变体分别为 **12.631 秒**、**5.535 秒**。温跑分别为 **10.579 秒**、**5.764 秒**，其中岸泡另排队 **1.895 秒**。后续方向图、漫射图和岸泡共享其中已创建的管线。落位后的四个同步键按视口与绑定重新对齐如下。四条实际均为单样本 `R16G16B16A16_FLOAT`、无深度附件。

| 首次消费视口 | Canvas 着色器 | A1 API ms | A1 温跑 API ms |
| --- | --- | ---: | ---: |
| `UpperContact`，`LowerContact` 复用 | `water_contact_height.gdshader` | 12.806 | 14.776 |
| `FarWave1`，`NearWave1` 等复用 | `offshore_foam_transport.gdshader` | 1,492.407 | 1,486.771 |
| `BandFilms1` | `offshore_band_transport.gdshader` | 266.872 | 304.311 |
| `ContactFilm1` | `offshore_contact_transport.gdshader` | 3,324.999 | 2,804.445 |

落位辅助帧墙钟为 **6.115、5.323 秒**，四个 API 的窗内并集为 **5.097、4.610 秒**。两轮均登记了水线捕获 RID，整轮该 RID 的绘制、首次绑定与跳过次数均为零。两轮玩家首帧各有 57 条单样本创建，分别为 33 个普通深度、18 个双抛物面深度、5 个天空、1 个色调映射。前 51 条均由根视口入队，后 6 条在根视口实际绑定。 [外海泡沫更新](../../world/weather/OffshoreFoam.cs)

这个干态港湾工况实测水线的额外图形调用为 **0**。诊断开关只有在排好序、当前帧会绘制的水线 RID 且更新模式是 `UPDATE_ONCE` 时才生效。两个自然样本均未触发该绘制路径，按用户补充的逻辑核验要求，关水线轮在等待运行名额时结束。水线切换的实测耗时差值及近水、半浸没路线的增量保留为后续独立工况。 [水线准备条件](../../world/weather/submersion/WaterlineView.cs) · [水线近水夹具](../../tests/WaterlinePerformance.gd)

| 视口 | 共享场景与图形状态 | 首次或持续触发 |
| --- | --- | --- |
| 玩家主视口 | 正式玩家相机和场景，1920×1080，2× MSAA | 遮罩下辅助帧完成后释放主视口 3D |
| `WaterlineView/Capture` | 共享 `World3D`，HDR、FXAA、单样本，1080p 工况上限 1280×720。继承玩家剔除掩码，排大气粒子层，加入水中漂浮物 | 干态眼距水面 ≤1.25 m 且目标尚未准备时 `Once`，半浸没 `Always`，稳定全潜使用主视口 |
| `PlanarReflection` | 原 WATCH 门廊水洼曾用共享世界、单样本、256²。已移除开场主动预绘；流送的 `OuterLandingPuddle` 保留相似镜面 | 最新港湾归档到观察结束只加载 Instruments 占位，镜面在对应区域接入后才有机会绘制 |
| 2D 天气与外海泡沫 | HDR Canvas 目标，单样本，无 3D 相机 | 加载期主动绘制岸泡与方向图，落位后按海面模拟和天气更新 |

水线保留浪底、海床、礁岩、码头桩、船体和遮挡。缩窄到海面层是画质取舍，需要像素与交互验证。D3D12 图形 PSO 状态包含 RTV、DSV 和采样数。需要同一字节码在不同状态下被请求，才构成可归因的变体增量。减少目标分辨率本身主要改变 GPU 工作与缓冲成本。较早的 720p 诊断包切掉干态预绘后，场景就绪至首绘为 32.940 秒，含水线基线为 40.793 秒。其水线和镜面路径、级联目标与机器负载口径不同，本次另行复测。 [水线捕获](../../world/weather/submersion/WaterlineView.cs) · [可见层](../../world/watch_station.tscn) · [流送水洼](../../world/island/window_facilities/instruments.tscn) · [历史单项对照](main-opening-lod-2026-12-02.md#原生渲染阶段和单项隔离) · [D3D12 状态描述](https://learn.microsoft.com/en-us/windows/win32/api/d3d12/ns-d3d12-d3d12_graphics_pipeline_state_desc)

## 4. D3D12 温启动与登船长帧

Vulkan 历史配对走同一 PCK，首次与复用应用目录的走动时刻分别为 **160.202、19.319 秒**，玩家首帧阶段为 **48.295、0.740 秒**。温跑同时复用了 **65.65 MiB** 的 `VkPipelineCache` 文件和 **318 个，共约 78.64 MiB** 的 ShaderRD 文件。冷跑同期有另一个活跃 Godot 进程。原始 D3D12 候选 **31.315 秒**是有 ShaderRD 种子的另一包的玩家首帧阶段，到走动为 **55.652 秒**。Vulkan 和 D3D12 比较须对齐端点和启动包。固定 Godot 提交的 D3D12 `pipeline_cache_create` 返回 false，缓存查询及序列化为空，仍请求驱动创建 PSO。Vulkan 创建持久缓存并在 PSO 创建时传入。D3D12 的隐式缓存另由 Windows 运行时与驱动管理。 [Godot D3D12 固定源码](https://github.com/godotengine/godot/blob/ed1daf0bf001b61586d9930840f2f1394092c079/drivers/d3d12/rendering_device_driver_d3d12.cpp#L4216) · [Godot Vulkan 固定源码](https://github.com/godotengine/godot/blob/ed1daf0bf001b61586d9930840f2f1394092c079/drivers/vulkan/rendering_device_driver_vulkan.cpp#L5316) · [Microsoft 缓存分类](https://learn.microsoft.com/en-us/windows/win32/api/d3d12/ne-d3d12-d3d12_shader_cache_kind_flags)

原始补齐包**登船站稳**落在首绘后第 64 帧。整帧 **96.814 ms**，主线程 61260 等 7698 **57.966 ms**，任务在等待后 **0.010 ms** 开始，由 63400 执行图形创建 **57.693 ms**。此处主要为任务执行时间，和开局等队列的情形不同。**放行窗口最长**为第 1 帧 **137.564 ms**，主线程各等待裁切后的并集 **29.737 ms**，其中任务 1705 的图形 PSO 为 **29.355 ms**。同窗还有后台图形任务。15 秒窗 P95 为 **54.593 ms**，P99 为 **81.732 ms**，共 426 帧，220 帧超过 33 ms。另一有种子包的站稳帧为 60.740 ms，其中图形 PSO 41.395 ms。  [正式输入与逐帧探针](../../tests/ReleaseStartupControlTiming.cs)

系统 DXCache 旧快照录得 13 个、268,914,688 B 增至 14 个、537,350,144 B。新增 `.nvph` 的写入时间早于两次历史 D3D12 采样。新测试在每轮前后独立读取真实系统 `%LOCALAPPDATA%/NVIDIA/DXCache`、`%LOCALAPPDATA%/D3DSCache`、`%USERPROFILE%/AppData/LocalLow/NVIDIA/PerDriverVersion/DXCache`。只读枚举保留文件数、大小和写入 UTC。文件级增删改反映该期间的目录活动。单 PSO 缓存命中、驱动配置的配额和内部淘汰原因没有公开逐调用记录。 [NVIDIA Shader Cache Size](https://www.nvidia.com/content/Control-Panel-Help/vLatest/en-us/mergedProjects/3D%20Settings/Manage_3D_Settings_%28reference%29.htm) · [Microsoft 持久化句柄的兼容性](https://learn.microsoft.com/en-us/windows/win32/api/d3d12/ns-d3d12-d3d12_cached_pipeline_state)

### 同包连续复跑

| 记录 | A1 空应用目录 | 复用 A1 应用目录 |
| --- | ---: | ---: |
| 进程到首绘 / 走动 s | 85.895 / 86.113 | 71.214 / 71.444 |
| 玩家首帧阶段 s | 49.001 | 40.506 |
| 首帧图形调用相交数 | 267 | 265 |
| 15 秒窗帧数、P95 / P99 ms | 565，50.448 / 82.357 | 537，52.057 / 72.305 |
| 放行窗口最长帧，`sea_ink` 图形 PSO ms | 174.037，36.690 | 186.140，30.770 |
| 登船站稳帧，`etched_brass` 图形 PSO ms | 83.108，45.027 | 103.236，51.276 |

两轮实际走动和登船断言均通过，进程退出码为 0。诊断包日志均保留一条系统证书读取错误和一条 `ObjectDB` 退出时泄漏警告，与旧探针同类。`etched_brass.gdshader` 在根视口通过 `RendererCanvasRenderRD::_get_pipeline_specialization_or_ubershader` 同步请求，专用 Canvas variant 0，RTV HDR、1 样本、无深度附件。A1、温跑主线程各等 **45.237、51.522 ms**。放行后的首帧另等 `sea_ink.gdshader` **36.887、31.026 ms**。两对分别匹配已记录的字节码、根签名与附件状态。Canvas 探针定位到根视口、驱动状态和 shader，具体 CanvasItem 仍需绑定点记录。两帧剩余时长归因待逐阶段采样。（历史黄铜/海墨着色器 `game/ui/skin/etched_brass.gdshader` 与 `game/ui/skin/sea_ink.gdshader` 后续已由 [液态墨着色器](../../game/ui/ink/frost_ink_modal.gdshader) 取代）

A1 退出后约 7 秒启动温跑。共享应用目录两轮合计生成 0 个 ShaderRD DXIL 文件和 0 个独立云字节码文件。三处系统缓存合计 **421 个文件**，每轮前后均无可见增删、大小或最后写入时间变化。各目录为 Local DXCache **16 个 / 805,851,136 B**、LocalLow DXCache **371 个 / 2,858,187,776 B**、D3DSCache **34 个 / 665,624 B**。A1 开跑快照早于实际启动约 3 分 53 秒，期间仍在等待本机运行名额。温跑快照紧随 A1 退出。两轮进程采样都观测到常驻编辑器约 100 CPU 秒、GPU 累计无增长。慢图形和两条云计算的创建成本仍为秒级，`etched_brass` 的站稳等待复现。文件元数据保持一致的原因及隐式缓存逐键命中率仍不可观测。

## 复测与证据口径

隔离目录 `.godot/opening-pso-deep-20261202/`。`instrument_pso.py`、`instrument_objects.py` 从旧原生探针的引擎副本生成诊断模板。发行资源复用补齐 128 个 DXIL 容器的归档 PCK，SHA-256 `04E5A949F9743DF463855948705CDB225431E08088D89D946D1B9DE1AB4C2A6D`，托管程序集 SHA-256 `FD1A0CD5D612693456283DB50465B9DB75490F8A79F54E0EC6499B4730B5327D`。各轮保持同一 EXE、PCK、程序集、场景、QA 输入、分辨率和默认画质。B 仅在诊断引擎里消费 `_draw_viewport` 之前路径匹配的水线 `UPDATE_ONCE`，实时半浸没照常按 `Always` 更新。

`run_pair.ps1` 经正式开场启动器排队执行 `release-boot-harbour-1080p`。原始图形归因用 `native.tsv`，按进程内线程及区间把 D3D12 API 调用联接到 RenderingDevice，再用管线 RID 联接 Forward 或 Canvas 键和首次绑定。有项目路径时用实际 `ShaderData::path`，内建或生成材质用引擎容器名。RTV、DSV 和采样数直接取 D3D12 描述。字节码散列、根签名 CRC 和已采集的状态字段只能匹配状态族，进程内裸哈希和 RID 会变化，同一状态族也可能有多个顶点布局。QPC 频率 10 MHz，首绘、登船和逐帧用同一个启动 QPC 对齐。用同一场景就绪事件恢复引擎时钟，阶段边界因毫秒日志存在舍入。优先级取提交参数，消费视口取实际绑定。在模板里开启的线程计时和日志属于诊断开销，当前样本适合定位路径和依赖，正式耗时门槛仍取经标准模板验证的同口径样本。 [正式开场启动器](../../tests/run_playthrough_audit.ps1) · [正式开场用例与预算](../guides/performance.md#release-正式开场)

复跑发现 PowerShell 不区分 `$Directory` 和 `$directory`。审计脚本原先在配置应用目录时覆盖了逐帧 CSV 的输出参数，温跑可能覆盖同一目录内的冷跑 CSV。将局部变量改为 `$profileDirectory` 后，共用应用档案仍可复用，每轮 CSV 写进本轮审计目录。利用同一个档案调用路径函数的两次测试复现了旧写法的冲突，并验证了新写法的两个独立输出。多用例的独立应用路径也通过。前两轮旧路径生成的逐帧文件已各归档，按帧数和最长帧与日志核对。 [逐帧输出修复](../../tests/run_playthrough_audit.ps1)

历史对照原始材料位于 `.godot/opening-root-cause-20261202/`。`d3d12-bundled.tsv` 是 63.911 秒补齐样本，`d3d12-candidate.tsv` 是另一个带 ShaderRD 缓存种子的构建，`psos-d3d12-bundled.json` 给出阶段窗口，`d3d12-bundled-frames-native.csv` 给出放行与登船。旧版 720p 仅用于交叉定位现象。报告中的正式性能门槛适用于当时构建和同口径有效样本。

从仓库根目录重新汇总两轮已归档证据。诊断目录另保留实际 `manifest.json`、`package-hashes.csv`、引擎构建日志、各轮的 `runs.jsonl`、`host-process.csv` 与缓存快照。

```powershell
$diagnostic = '.godot/opening-pso-deep-20261202'
& 'E:/00000_environment/python_env/runtime/python.exe' "$diagnostic/analyze.py" A1 A1-warm
& .\tools\check_docs.ps1
```

本次交付验证为正式港湾的实际走动和登船、逐帧文件路径、原生证据联接和文档。两次诊断的放行和登船窗口均有超过 33.3 ms 的整帧。性能问题定位有实测证据，现有帧时预算仍未达到。

## 依据当前结果安排下一轮优化

| 优化对象 | 首个可验证的改动及验收 |
| --- | --- |
| 主视口三个慢材质 | 先拆查 `beach_roller`、`coastal_spray`、`ocean` 的透明 2 样本色彩 Ubershader。逐个比较相同默认画质下的驱动 API 成本和最终像素，保留同期真实首绘、阴影、海面遮挡与雨暴工况。再检查 `crest_lip` 和 `sky_composited` 八面体辐亮度路径 |
| 加载期 | 天气两条 Canvas、两条云 Compute、慢粒子计算并行分账。云的中间代码转换和 PSO 创建分别验证。任何渐进预热均要测首次消费窗口以及同时活跃的任务上限 |
| 工作池等待 | 以 40 条实际首绘依赖为本样本的排序证据。评估轻量关键键抢在后用任务之前，仍用实际绑定证实哪些任务可延后。同步检查队列等待、首帧总时间和放行后新热点 |
| UI 的两条首用 | 优先按根视口 HDR、单样本和实际 Canvas 变体复现 `etched_brass` 与 `sea_ink`，做同键独立预绘的 A/B。记录启动到真实输入，以及放行首帧和登船帧，防止把开销转移到另一个交互事件 |
| 水线与后端 | 港湾干态样本的证据优先级落在其他视口。水线若要优化，另走首次半浸没与全潜往返录像及实帧预算。后端决策需同包、同画质、同路线的冷暖对照，D3D12 持久缓存实验需另外考虑硬件、驱动和键的失效 |
