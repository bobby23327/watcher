# 性能回归夹具债 · 三项独立审批

三项均为待批的测试基建工作。P0-1 使用的 FFT 对照、异步失败及卷浪实时门禁可以独立执行。

| 独立事项 | 拟改文件与影响范围 | 完成判据 |
|---|---|---|
| 1. 海鸥脚掌接地从 12 mm 收紧至 ≤2 mm | `tests/GullRigTest.cs` 当前以 0.012 m 比较蒙皮脚掌和支撑面；`tests/GullFlightTest.cs` 的场景射线确认支持物，需把真实双脚的动画后位置投影到命中的世界支撑平面。覆盖现有七种姿态和动态栖位，记录每只脚的最大误差。影响骨骼与落脚回归。 | 用未舍入的绝对法向距离逐样本比较 `≤0.002 m`，同时报告最大正负偏差、姿态和采样帧。验证 2 mm 边界与超过 2 mm 的负对照。若现有动画确实超差，附资产及姿态单独审批修复。 |
| 2. 泡沫计时夹具的退场音频报错 | `tests/ShoreFoamGpuTiming.gd` 在采满 144 次发布后停止音源并释放场景。审计日志指向 `world/soundscape/rain/RainSoundscape.cs` 的 `Unregister → AudioStreamPlayer3D.Stop → _remove_node_from_process_group`。先标记退出、退出树、注销回调和最后一次播放的顺序，复现后在实际责任方修正；若涉及发声节点生命周期，再改 `world/soundscape/rain/RainAudioEmitter.cs`。影响夹具与共享雨声音源退场。 | 连续重复加载/退场并等异步回调结束，日志无该引擎错误、无遗留播放和重复注销；144 次 GPU 发布样本完整，计时区间一致，正常 F5 在场雨声与空间定位通过。 |
| 3. 命名特殊浪型与 72 波包同时满载 | 新增独立场景测试（建议 `tests/NamedWavePacketPeakTest.cs`）；必要时在 `tests/PatrolFrameAudit.gd`、`tests/PatrolAuditCounters.cs` 接入只读观测。在 `world/weather/WaveParticlesSolver.cs`、`WaveParticlesField.cs` 的已发布快照边界确认实际活跃并参与栅格化的个数。当前初始活动为 48，暴雨目标容量为 72；现有天气配置没有直接可选的同名浪型。影响测试输入、观测和回归口径。 | 用确定性相位和方向布置各自可验证的疯狗浪／驻波输入，分别断言局部极端波峰突出度、驻波节点稳定与腹部振幅。对每种浪型，在同一个已发布波时断言 72 个不同波包均满足 `Age < Lifetime && Amplitude > 0` 且对有效场有贡献，并与峰值风雨、近岸撞击及鸟群窗口对齐。保存 seed、波时、ID、贡献和未达标负对照。生产级新浪型或天气预设若有需要，另列功能变更。 |

原始资产、测试与误差口径见 [GullRigTest](../../tests/GullRigTest.cs#L216)、[GullFlightTest](../../tests/GullFlightTest.cs#L188)、[泡沫计时退出](../../tests/ShoreFoamGpuTiming.gd#L42)、[雨声注销](../../world/soundscape/rain/RainSoundscape.cs#L61)、[波包初始化](../../world/weather/WaveParticlesSolver.cs#L48)、[波包有效条件](../../world/weather/WaveParticlesField.cs#L69) 及[完整审计](performance-audit-2026-11-25.md)。
