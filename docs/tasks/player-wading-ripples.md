# 玩家涉水微扰实验

| 项目 | 约定 |
| --- | --- |
| 负责人 | Codex |
| 基线 | `codex/player-water-ripples`，起点 `4641376` |
| 写入范围 | `world/weather/wading/`、`tests/wading/`、本记录和配对测量数据 |
| 入口 | `tests/wading/wading_lab.tscn` 独立实例化站点、巡视角色和固定的玩家眼高相机 |

## 实验条件

256² 格网覆盖 16 × 16 m，每格 6.25 cm。三张 R16F 高度图合计 384 KiB。求解使用 60 Hz 的线性二维波动方程，传播速度 1.65 m/s，窗口最外侧 1.5 m 逐步吸收波纹。整数格寻址保留新旧窗口的交集，每次迭代分别校验两份历史的有效范围。休眠后首次写入及整窗传送均从零历史起步。

角色在陆行状态涉水时，用现成的 `SurveyWalker.WaterDepth` 和实际水平速度驱动一对迎水正压、背水负压。角色停步后余波继续传播，距离最后一次推动达到 4.5 秒时停止调度。环境暂停冻结高度场，正倍率下依真实游戏帧的 delta 推进，每个渲染帧封顶两步。低于 30 FPS 时舍弃超限积时。

实验只在本站点私有海面材质上，将高度场梯度叠入海面的片元法线。场景独立于正式入口。物理水位、FFT、潮池、泡沫和顶点几何均沿用基线。独立 worktree 从已提交版本创建，本轮测量使用该版本的站点和渲染设置。

## 复现

在独立 worktree 的 PowerShell 中运行。默认实验自动往返。手动模式可用巡视方向键在固定镜头下涉水。

```powershell
dotnet build watcher.csproj
& .\tools\godot.ps1 --headless --import
& .\tools\godot.ps1 --rendering-driver d3d12 res://tests/wading/wading_lab.tscn '--' '--manual'
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --script res://tests/wading/RippleGridRegression.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --script res://tests/wading/wading_playback.gd '--' '--manual'
& .\tests\wading\compare.ps1
```

对照脚本按关闭、开启、开启、关闭的顺序分别启动进程。在 1080p D3D12 Forward+ 和项目默认 2× MSAA 下，各预热 180 帧后采 240 帧。两种模式共享角色脚本、海面、相机和路线；关闭模式使用原版海面材质。整帧采相邻绘制完成的墙钟间隔，视口 GPU 时间取 Godot 根视口计数器。固定 60 Hz 只用于复现走位和波相。

开启组在计时结束后冻结场景，分别保存同一帧的原效果、关闭微扰法线及重复关闭画面。以 2 像素为步长，统计 RGB 欧氏色差大于 0.02 的位置。运行目录 `.godot/wading-comparison/` 保存逐帧 JSON、原始 PNG 和比较摘要。

## RTX 4060 实测

Godot 4.7.2 .NET，Debug，D3D12 Forward+。四次运行的固定相机位于 (−8.8, 1.575778, 33.5)，每次采样均包含 186 个涉水移动物理步。两次开启各调度 240 个求解步，关闭各为 0。下表单位为毫秒。[逐帧数据、日志与原尺寸冻结开关图](../media/player-wading-comparison.zip)

| 运行顺序 | 状态 | 整帧 P50 | 整帧 P95 | 根视口 GPU P50 | 根视口 GPU P95 |
| --- | --- | ---: | ---: | ---: | ---: |
| 1 | 关闭 | 6.440 | 7.464 | 5.494 | 6.154 |
| 2 | 开启 | 6.365 | 8.019 | 5.495 | 6.172 |
| 3 | 开启 | 6.135 | 7.937 | 5.611 | 6.180 |
| 4 | 关闭 | 6.241 | 7.680 | 5.495 | 6.247 |

两组配对中，开启后的整帧 P95 分别增加 0.555 和 0.257 ms，根视口 GPU P95 分别变化 +0.018 和 −0.067 ms。视口时间含整幅场景绘制，求解器的独立 GPU 指令耗时需另行计时。此表只描述独立实验场景。

两次冻结开关对照均有 5,727 / 518,400 个采样位置超过色差阈值，重复关闭为 0。独立 GPU 回归验证了负坐标纹理接缝处的迎水波脊与背水波谷、移动一格后的传播、连续两步跨整窗折返后的零历史。

角色回放还验证了涉水唤醒、0× 冻结、20× 下连续 12 个渲染帧只推进 12 步，以及角色停步后高度场休眠。C# 构建为 0 警告、0 错误。
