# 近岸水面、吊桥和漂浮岸物的 CPU 开销

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 模拟优化 |
| 分支与起始提交 | `codex/full-performance-simulation`，`0db7a2f` |
| 可写范围 | `WaveParticles` 求解和网格、近岸测深、吊桥和岸物物理及回放 |
| 依赖 | 使用审查快照中的原双岛及扩建资源、正式桥和岸物场景 |
| 状态 | 已落地 |

## 实现

在[全模块性能报告](watcher-performance-audit-2026-11-26.md)的 20× 暴雨工况中，最长帧包含七个物理步。用同一步长缩短每步内的取样、装配和发布成本。

- **近岸波包。** 用定长托管槽存放工作线程独占的波包，减少 Godot 数组索引的原生往返。谱带两端只需要求解波数，中心谱带仍计算群速和折射率。破碎损失复用同一次未破碎振幅。湿网格、发射点、传播和坡度只在需要深度时读取深度通道，现有四角插值和边界规则沿用。[波包调度与求解](../../world/weather/WaveParticlesSolver.cs) · [有限水深传播](../../world/weather/WaveParticlesRay.cs) · [测深](../../world/weather/CoastalBathymetry.cs)
- **吊桥。** 运行期生成的护栏胶囊由桥独占。桥使用自己最后发布的高度与位姿进行原有阈值比较，复用初始直径，减少每个胶囊的原生属性读取。木板保存上次是否发布滚转，静止木板无需读取节点的欧拉角。[护栏触碰](../../world/interaction/SpanContact.cs) · [桥面板](../../world/island/rope_bridge/BridgeDeckBay.cs)
- **漂浮岸物。** 首个湿探点解冻后读一次刚体速度、角速度和质量。同一物理步其余探点共享刚体快照，各自提交原来的力和力臂。[浮力与阻力](../../world/island/littoral/ShoreBody.cs)

## 回放与验收

Godot 4.7.2 .NET Debug、Windows x64、Jolt，以固定 60 Hz 运行。波包回放在同一条测试轨迹中切换风向、潮位、海床抬升、波障和恢复。桥测试在 1×、20×、暂停三段采样真实绳缆和木板碰撞。岸物夹具已更新扩建后的实体数量。

- 120 次已发布的波场快照共 6,021,120 字节，SHA-256 与基线一致。768 个桥物理步的胶囊高度、碰撞形状全局位姿和木板局部位姿摘要与基线一致。[波场与吊桥回放](../../tests/CoastalSimulationReplay.cs)
- 两版岸物回放均完成 576 步，覆盖 446 件岸物、单件货物的一次搁浅和一次复浮。61,064,274 字节的输出逐字节相同，SHA-256 为 `B1AA75503920E54238D0B9BEB16CA0E7637B0CFCEDECAA924E85E90FBB8C7B01`。[岸物轨迹](../../tests/ShoreBodyTrajectoryOracle.cs)
- 波障反射、55% 能量保留与 FFT 变换回归通过。`CoastalImpactCellsTest` 的西滩玄武岩飞沫断言在基线和候选均失败。桥模型的 GPU 回归需要 `FramePostDraw`，无窗口回放核验碰撞和木板位姿。[波障回归](../../tests/WaveBarrierReflectionTest.cs) · [FFT 回归](../../tests/FftSeaTransformTest.cs) · [浪击采样](../../tests/CoastalImpactCellsTest.cs)

在同一工作树下按 A1/B1/B2/A2 顺序独立启动四次，无窗口运行并关闭分层编译。B 为本次修改。下表为各轮内部 CPU 计时的中位数，单位 ms。波包时间计入一或五个波步、光栅化和 CPU 网格发布，桥时间计入桥物理回调。两组的采样均排除输出哈希和进程启动。

| 采样 | A1 | B1 | B2 | A2 |
| --- | ---: | ---: | ---: | ---: |
| 波包快照 | 6.379 | 5.812 | 11.000 | 8.088 |
| 桥 1× | 0.999 | 1.054 | 1.461 | 1.410 |
| 桥 20× | 1.356 | 1.467 | 1.939 | 1.951 |
| 桥暂停环境时钟 | 0.514 | 0.500 | 0.710 | 0.880 |

四轮存在机器负载波动，波包和桥的成对区间重叠，无法从这些值估计稳定加速幅度。真实 20× 暴雨的整帧与物理追帧表现按集成场景测量。

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/CoastalSimulationReplay.cs '--' 52FD604D099AEE39842953E9EAE6FC17955B36C57A8C5BD21361AB1663E9A628 00A92BC9B0C121DE5CD1FA3898ED56731CDC200B5D93FAF8C4B580BF5DE30265
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/ShoreBreakerChartReplay.cs '--' 0294DD650FBB1BBDE621DECD74D1922D36AEDF7ED6B408DE29264F18B84A7815
$env:SHORE_TRAJECTORY_PATH = Join-Path (Get-Location) '.godot/shore-trajectory.bin'
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/ShoreBodyTrajectoryOracle.cs
```

## 卷浪实验

延后求等相位轮廓的群相位、传播时钟、迎风与潮位。384 帧回放共 26,848 条卷浪，实验版和基线的实例数及 RG8 泡沫字节摘要均为 `0294DD650FBB1BBDE621DECD74D1922D36AEDF7ED6B408DE29264F18B84A7815`。密集轮廓可能在同一测点的不同谱带重复计算潮位和迎风，缺少稳定分项收益，实验独立保留。[卷浪图表](../../world/weather/ShoreBreakerChart.cs) · [回放夹具](../../tests/ShoreBreakerChartReplay.cs)
