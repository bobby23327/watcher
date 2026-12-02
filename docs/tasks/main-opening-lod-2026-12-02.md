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

## Windows Release 对照

两侧均以同一 Windows Voyage 预设无图形导出，实际运行使用 D3D12 图形窗口。图形 Shader Baker 导出在打包阶段异常退出。本组使用 1280 × 720、100% 3D 比例、2× MSAA、默认油画与天气、60 Hz 物理、实时墙钟、Dummy 音频和关闭 VSync。每轮以独立空档、同一份应用 ShaderRD 缓存副本启动，沿用系统驱动缓存。启动前连续三次检查整卡用量，要求 GPU 利用率不高于 35% 且显存占用不高于 5,000 MiB。第一张玩家画面取开场遮罩撤下后的首个完整绘制，15 秒窗口包含跨过终点的帧间隔。[正式入口用例](../guides/performance.md#release-正式开场)

| 轮次 | 场景就绪 s | 玩家首绘 s | 走动生效 s | 登船生效 s | 15 秒最长帧 ms | 观察帧数 | 超过 33 ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| A1 | 31.364 | 137.397 | 137.562 | 137.576 | 167 | 573 | 56 |
| B1 | 23.159 | 68.991 | 69.112 | 69.125 | 119 | 735 | 37 |
| B2 | 19.567 | 57.514 | 57.616 | 57.625 | 103 | 815 | 21 |
| A2 | 25.500 | 87.279 | 87.427 | 87.441 | 143 | 531 | 32 |

四轮均正常退出，游戏日志无错误。启动前最后一次整卡利用率依次为 26%、4%、2%、3%，整卡显存用量分别为 3,966、3,445、4,862、4,624 MiB。四轮保留整卡采样。两次 A 的走动时间相差约 50.1 秒。两次候选都比两次基线更早完成走动和登船，15 秒最长帧均缩短。候选从场景就绪到首次玩家画面仍需 37.947–45.832 秒，15 秒走动目标与 33.3 ms 长帧预算仍超限。原始 `stdout.log`、四轮 `runs.jsonl`、GPU 采样与 `summary.csv` 位于 `.godot/boot-opt-20261202/Warm-ABBA/`。

应用缓存为空时另有两个诊断样本。A 在 224.677 秒走动、224.689 秒登船，15 秒最长帧 903 ms，正常退出。B 在 301.720 秒走动、301.737 秒登船，15 秒最长帧 4,910 ms，之后触及 330 秒外层时限。该轮起跑时整卡已有 93%–99% 的负载。冷样本保存在 `main-A-probe` 和 `ABBA/B1`，暖缓存四轮用于比较。

## 复跑

在相应工作树导出同一预设。给每轮新建输出目录，先把同一份 `shader_cache` 副本放到输出目录下的 `release-profile/APPDATA/Godot/app_userdata/watcher/shader_cache`，然后以 A1、B1、B2、A2 顺序运行。

```powershell
New-Item -ItemType Directory -Path .godot/voyage-export -Force | Out-Null
& .\tools\godot.ps1 --headless --export-release 'Windows Voyage' .godot/voyage-export/watcher.exe
& .\tests\run_playthrough_audit.ps1 -Id release-boot-input `
    -ReleaseExecutable .godot/voyage-export/watcher.exe -OutputDirectory .godot/startup-input-a1
```
