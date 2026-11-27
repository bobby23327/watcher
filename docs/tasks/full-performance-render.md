# 南岸透明渲染复测

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 渲染性能子任务 |
| 分支与起始提交 | `codex/full-performance-render`，`0db7a2f` |
| 可写范围 | 海面和飞沫着色器、潮池门槛着色器及本记录 |
| 依赖 | Godot 4.7.2 .NET、性能审查的固定南岸巡岛夹具 |
| 状态 | 潮池覆盖已落地，反射与飞沫为实验 |

## 目标与验收

保持原生分辨率、2× MSAA、真实玩家相机、风暴天气和现行材质。每项着色优化需要通过相关画面回归，并在配对试验里表现出可重复的收益。[全模块性能基线](watcher-performance-audit-2026-11-26.md)

## 反射与飞沫联合实验

候选在完全遮住的反射方向跳过天空照明，在同一格内跳过不能抬高遮挡斜率的步进，在飞沫通过透明度和深度判定后采样光照与法线。两部分保存在 `codex/full-performance-render-experiment` 的 `79a1019`、`86a5266`。4K 的配对结果未达到合入条件。

Windows x64、GeForce RTX 4060、驱动 610.88、Vulkan 1.4.341 Forward+、Godot 4.7.2 Debug。根视口 HDR 2D 启用，显示驱动使用 SDR 输出。固定 60 Hz 模拟，种子 40352，太阳时 15:00，音频 Dummy。每轮新进程、90 帧预热、8 帧等计时稳定、300 帧采样。南岸正向入场脚点由审查夹具直接定位。相机和根纹理尺寸在四轮均有日志验证。

| 4K 阶段 | 根 GPU P50/P95 ms | 整帧 P95 ms | 透明阶段窗口中位 ms |
| --- | ---: | ---: | ---: |
| A1 | 36.292 / 46.089 | 48.156 | 11.96 |
| B1 | 37.946 / 46.518 | 47.824 | 13.09 |
| B2 | 37.200 / 45.600 | 47.393 | 13.04 |
| A2 | 36.946 / 46.309 | 47.747 | 13.85 |
| A 合并 | 36.698 / 46.237 | 48.156 | — |
| B 合并 | 37.561 / 46.259 | 47.824 | — |

两轮 A 的 4K 透明阶段窗口中位相差 1.89 ms。合并后根 GPU 中位慢 0.863 ms，超过 33.33 ms 的根 GPU 帧由 545/600 增至 588/600。候选的反射与飞沫开销未单独归因。另有 1080p 默认参数试跑，各轮 480 帧预热后采 144 帧。A1/A2 根 GPU 中位 12.237/12.244 ms，B1/B2 为 11.805/11.969 ms。这组样本用于约束 1080p 的观察，4K 与 1080p 各自保留预热口径。

## 潮池门槛图稀疏路径

主海面、卷浪、沉积和风送水珠用同一个潮池覆盖函数。在测绘区内，用一次纹理采集读取原中心格和可能羽化到像素的三个邻格的占用标记。四格均开放时可直接返回完整覆盖。遇到门槛时按原坐标读取各格的实测高程，维持潮池边沿和浪冠的混合。[潮池覆盖函数](../../world/weather/tide_pools.gdshaderinc)

在 Vulkan Forward+ 的 3840×2160 HDR 2D 隔离视口绑定 32×24 RG16F 门槛图。十二格门槛包括边、角和相邻格，分别跑 −0.200、−0.018、0、0.029、0.180 m 五种浪包络。视口包含图外岸带，单个场景内逐字节比较共 41,472,000 个像素，覆盖结果一致。地址演算另复核了 265,608 组网格尺寸和临界位置，采集范围包括原来的两侧夹取地址。

| 轮次 | GPU P50/P95 ms | 帧数 |
| --- | ---: | ---: |
| A1 | 0.221 / 0.222 | 90 |
| C1 | 0.160 / 0.161 | 90 |
| C2 | 0.160 / 0.161 | 90 |
| A2 | 0.221 / 0.222 | 90 |

每轮更换着色器后等待 12 帧。该视口只测门槛像素核及其绘制开销，P50 减少 0.061 ms。在实际场景中，覆盖面积、采样密度、MSAA 和同帧的其他海面分支会影响节省幅度。

## 港湾深度预通行

归档报告单测时，港湾检修坪面朝陆地，深度预通行的滚动窗口中位为 23.38 ms，透明阶段为 0.38 ms。南岸测试观察朝海机位的透明阶段。港湾机位需隔离植被、地形及设施贡献，再选择预算。当前深度预通行结论以原报告的分解为限。[港湾样本](watcher-performance-audit-2026-11-26.md#港湾检修坪单项对照)



## 复测入口

从性能审查证据包的 `fixtures/` 复制 `AuditPatrolFrame.gd` 和 `AuditViewportFrame.gd` 到测试 worktree 的 `tests/`。每轮使用同一 worktree、同一发布配置与下列参数，更换输出名后按 A1、B1、B2、A2 顺序运行。

```powershell
& .\tools\godot.ps1 --rendering-driver vulkan --disable-vsync --resolution 3840x2160 --audio-driver Dummy --gpu-profile --fixed-fps 60 --script res://tests/AuditViewportFrame.gd '--' '--scene=patrol' '--camera=player' '--sea=storm' '--size=3840x2160' '--warmup=90' '--frames=300' '--output=res://.godot/render-4kfixed-A1'
```

确认日志打印的相机目标为 3840×2160。PowerShell 启动器接收引号内的 `'--'`，从而将尺寸、预热和输出传给游戏脚本。用附件内的 `node render-summary.cjs .` 重算 4K 数据及引擎 GPU 阶段窗口。逐帧分位数取最近秩。首个引擎窗口含相邻帧，透明阶段只按窗口中位数对照。

复测潮池时，从附件复制 `AuditTideCoverage.gd` 到测试 worktree 的 `tests/`。让候选工作区的潮池 include 与基线在同一进程交替绘制。

```powershell
New-Item -ItemType Directory -Path .godot/render-A -Force
git show '0db7a2f:world/weather/tide_pools.gdshaderinc' | Set-Content -Encoding utf8 -LiteralPath .godot/render-A/tide_pools.gdshaderinc
& .\tools\godot.ps1 --rendering-driver vulkan --disable-vsync --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/AuditTideCoverage.gd
```

[复测原始记录和复算脚本](../media/full-performance-render-2026-11-27.zip)

## 交接记录

潮池覆盖已完成 Vulkan 像素核验收。集成快照 `613b436` 的 Vulkan [TidePoolRendering](../../tests/TidePoolRendering.cs) 正常退出，覆盖水深、暴雨排除、海水交接及 435 步洪退潮。海面反射和飞沫实验各有独立提交。港湾深度阶段的验收采用相同检修坪机位，保留该机位的 GPU 预算。
