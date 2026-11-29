# Watcher 音频架构重构

实现分支为 `codex/audio-architecture`，起点为 `4f0374f`。运行入口、声音制作和验证命令见[音频指南](../guides/audio.md)。

## 交付范围

| 阶段 | 交付 |
| --- | --- |
| 总线与接线 | 分离室外遮蔽、近身反馈、室内雨壳和水声，接管玩家、船、设备和流送声源。按实际传播距离计算近雷避让，外场与室内环境的衰减上限分别为 7 dB 和 3 dB。导航与近身音效保留独立通道。 |
| 声部与时间 | 固定 32 路声部，含预留、借用、回收、远处循环相位及离树释放。纯 .NET 波前队列服务雷声，触岸采样和撞锤节流结合环境时间与墙钟。 |
| 空间与海岸 | 五种空间混响，南门实际开度控制风浪透射与声像。岸线按材质与撞击力度选择素材，四组声音并行表现礁石拍击、退水、沙滩和桩脚。主岛、Kittiwake 与 LEGACY 在各自岸段采样。 |
| 原生实验 | 比较 Godot 参数短混响与原生分区卷积。独立 Windows x64 工程可运行离线 PCM、混音回调计时和进程回环。正式总线使用参数混响，目标房间实录 IR 和听感证据留作原生采用门槛。 |
| 内容与工具 | 四路音量、自然和夜间动态、方向字幕与无线电试音。58 项素材登记包含可直接替换的槽位、来源、许可、编辑记录与待制作 IR。调试控制台显示房间、门洞、浸没、声部数、雷声队列和监听更新耗时。 |

## 已复验

- `AudioRoutingTest`、`AcousticVoiceBrokerTest`、`StormAcousticsTest`、`ThunderPropagationTest`、`CoastalTraversal`、`PatrolSettingsTest`、`RuntimeDebugConsoleTest`、`KeeperEquipmentTest` 与 `StationDetailStreamingTest` 通过。改动前已复现 `StationSmoke` 的 7 项浮标贴水失败，以及 `RainSurfacePatrol` 引用的 `BasaltIsland/LighthouseApron` 缺失。
- `VoyagePatrol` 在启用 WASAPI 的无头运行中完成驾驶、原点迁移、游泳、两处目的地靠泊和重新载入。流送岸标用场景标记和材质元数据声明，音频状态由声场持有。`VoyageStorageRecoveryTest` 通过。[航行回归](../../tests/VoyagePatrol.cs)
- 纯 .NET Release 套件通过 62 项测试。120 个发声者的隔离测试保持 32 路上限，已预热的拒绝和更新路径测得零托管分配。100 轮调度测得 P95 0.138 ms、P99 0.180 ms、最大 0.407 ms。场景注册与全游戏主线程审计另行计时。
- 素材发行门禁通过，58 项登记，启用素材来源待核对数为 0。生成的 `NOTICE.txt` 收录 10 个 CC0 来源。玻璃雨和檐沟雨改用已有工具生成的专用循环，原始文件从 Windows 发行包排除。[素材登记](../audio-requirements.csv) · [生成器](../../world/soundscape/source/render_surface_rain.mjs)
- 原生实验在 48 kHz、512 帧下验证离线脉冲响应，2,400 块 P99 为 0.210 ms。Windows Release 的 WASAPI 回调 P99 为 0.400 ms，最大 0.479 ms。50 ms 主线程暂停期间混音捕获连续 2,560 帧，进程回环覆盖暂停窗口且报告 0 次 Windows 采集不连续。该对照使用 426.7 ms 的合成 IR。[复现实验](../../prototypes/audio_convolution/README.md)

## Windows Release 固定泊位

通过 WASAPI 启动生产混音，停用图形显示，60 FPS 上限。每段预热后采样 240 帧。下表为首段 1× 的 Master 浮点 PCM，风暴加入近雷与试音。三种混音各四段，共 12 段，均为零满刻度采样，最高真峰值为 −1.92 dBTP。[采集入口](../../tests/VoyageRouteReplay.Audio.cs) · [分析工具](../../tools/measure_audio_pcm.py)

| 混音 | 积分 LUFS | 峰值 400 ms LUFS | 峰值 3 s LUFS | 真峰值 dBTP |
| --- | ---: | ---: | ---: | ---: |
| 晴天自然 | −22.84 | −20.83 | −22.61 | −11.82 |
| 风暴自然 | −11.25 | −10.57 | −11.27 | −1.96 |
| 风暴夜间 | −18.29 | −17.36 | −18.27 | −6.98 |

风暴自然回放中，环境底轨、监听与调度、雷声、雨声、拍岸五个回调合计用时如下。15 路为该回放观测峰值。稳定接触的雨声材料查询使用缓存，换支承面时读取一次场景元数据。1× 的 4 帧和 20× 的 5 帧仍有少量分配。原始 `voyage-audit-audio_squall_*.csv` 记录了各回调的用时和分配。[审计入口](../../tests/VoyageReplayAudit.cs)

| 环境时钟 | P95 ms | P99 ms | 最大 ms | 分配 P95 B/帧 |
| --- | ---: | ---: | ---: | ---: |
| 1× | 0.105 | 0.207 | 0.357 | 0 |
| 20× | 0.153 | 0.814 | 1.126 | 0 |
| 0× | 0.082 | 0.109 | 0.181 | 0 |
| 恢复至 1× | 0.141 | 0.376 | 0.758 | 0 |

## 发行验收

同机统一使用 Windows Release、WASAPI 和相同输出设备，对比 1× 与 20× 的调度。120 个发声者、32 路上限和零热路径分配是单独门禁，验收时还要逐帧记录调度 P95、P99、峰值和各组拒绝。参考值为主线程音频 P95 ≤ 0.25 ms，20× 相对同一场景的 1× 增量 ≤ 0.05 ms。流送注册和资源载入单列。

自然模式的固定海岸回放以 −24 LUFS ±2 LU 为校准目标。自然、夜间以最终 PCM 的 ≤ −1.0 dBTP 为门槛。发布还需复核带渲染的参考机调度，以及 WATCH、Kittiwake、LEGACY 往返和原点迁移、反复流送的端点连续性。门口开合、木石水脚步、远近雷、夜间动态和无线电对白需要耳机试听。[验证方法](../guides/audio.md#回归)
