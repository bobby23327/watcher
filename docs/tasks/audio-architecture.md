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

- `AudioRoutingTest`、`AcousticVoiceBrokerTest`、`StormAcousticsTest`、`ThunderPropagationTest`、`CoastalTraversal`、`PatrolSettingsTest`、`RuntimeDebugConsoleTest`、`KeeperEquipmentTest` 与 `StationDetailStreamingTest` 通过。`StationSmoke` 的 7 项浮标贴水失败在改动前同样复现。
- 纯 .NET Release 套件通过 62 项测试。120 个请求的隔离测试保持 32 路上限，已预热的拒绝和更新路径测得零托管分配。场景注册与全游戏主线程审计另行计时。
- 素材发行门禁通过，58 项登记，启用素材来源待核对数为 0。生成的 `NOTICE.txt` 收录 10 个 CC0 来源。玻璃雨和檐沟雨改用已有工具生成的专用循环，原始文件从 Windows 发行包排除。[素材登记](../audio-requirements.csv) · [生成器](../../world/soundscape/source/render_surface_rain.mjs)
- 原生实验在 48 kHz、512 帧下验证离线脉冲响应，2,400 块 P99 为 0.210 ms。Windows Release 的 WASAPI 回调 P99 为 0.400 ms，最大 0.479 ms。50 ms 主线程暂停期间混音捕获连续 2,560 帧，进程回环覆盖暂停窗口且报告 0 次 Windows 采集不连续。该对照使用 426.7 ms 的合成 IR。[复现实验](../../prototypes/audio_convolution/README.md)

## 发行验收

同机统一使用 Windows Release、WASAPI 和相同输出设备，对比 1× 与 20× 的调度。120 个发声者、32 路上限和零热路径分配是单独门禁，验收时还要逐帧记录调度 P95、P99、峰值和各组拒绝。参考值为主线程音频 P95 ≤ 0.25 ms，20× 相对同一场景的 1× 增量 ≤ 0.05 ms。流送注册和资源载入单列。

自然模式的固定海岸回放以 −24 LUFS ±2 LU 为校准目标。自然、夜间以最终 PCM 的 ≤ −1.0 dBTP 为门槛。风暴同时记录 400 ms 瞬时与 3 秒短时响度。固定海岸采集和全航线端点回环各自保留证据。门口开合、木石水脚步、远近雷、夜间动态和无线电对白还需要听感验收。[验证方法](../guides/audio.md#回归)
