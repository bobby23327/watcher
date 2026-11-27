# 南岸暴雨 4K 透明阶段复测

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 4K 渲染子任务 |
| 分支与起始提交 | `codex/storm-followup-render`，`a206f16` |
| 范围 | 海面地平线混合、远海天空缓存、浪击余雾深度采样 |
| 状态 | 实验 |

## 海面地平线与天空缓存

海面地平线雾在 300 m 内的混合权重为零。试验版在该权重下跳过大气辐射计算。航行远海反射在天空缓存已绑定且反射射线竖直分量达到 0.045 时完全使用缓存，试验版在该范围跳过解析大气。[海面着色](../../world/weather/ocean.gdshader)

以相同场景分别加载 `a206f16` 和试验版海面着色器。在同一 Godot 4.7.2 .NET 进程内冻结 15:00 的南岸暴雨和波钟 6.133 s，使用 RTX 4060、驱动 610.88、Vulkan Forward+、原生 3840×2160、HDR 2D 和 2× MSAA。各轮记录 90 个 GPU 样本。每个机位切换材质后额外预热，根视口中的引擎标记限定透明阶段区间。

| 机位与轮次 | 根 GPU P50 / P95，ms | 透明阶段 P50 / P95，ms |
| --- | ---: | ---: |
| 南岸 A1 | 35.00 / 35.86 | 11.69 / 13.44 |
| 南岸 B1 | 35.04 / 35.73 | 11.69 / 13.35 |
| 南岸 B2 | 35.22 / 36.28 | 11.77 / 13.27 |
| 南岸 A2 | 35.51 / 38.55 | 11.87 / 13.49 |
| 远海 A1 | 58.23 / 65.15 | 23.20 / 26.33 |
| 远海 B1 | 28.58 / 29.20 | 13.91 / 14.53 |
| 远海 B2 | 28.95 / 32.76 | 14.03 / 14.66 |
| 远海 A2 | 26.08 / 29.08 | 12.62 / 14.60 |

南岸的 A/B 和 A/A 重复画面 SDR 读回逐字节相同。远海 A/A 有 0.101% 的抽样点出现背景波动。剔除背景漂移点后，A/B 没有达到 8/255 的重复性像素变化。独立半浮点函数回放在 Painted、缓存未绑定的工况下检出 2／196,608 个地平线像素差异，最大颜色差为 0.00048828125。本轮没有稳定的阶段提速，海面候选作为实验保留在附件中。

## 岩岸余雾深度读取

全分辨率余雾原先从屏幕读取不透明深度，再检验射线与余雾椭球的交集。试验版先检验交集，椭球代理矩形内、椭球体外的片元可跳过深度读取。命中的射线再按原式裁剪，积分位置、密度和写出深度沿用原来的四步公式。半分辨率捕获仍由合成阶段提供实际深度。[余雾椭球与积分](../../world/weather/shore_impact/coastal_spray_mist.gdshaderinc)

采用单个冻结余雾体实测。Vulkan 上在 768×432、2× MSAA 的子视口比较五组正交、透视及遮挡工况，覆盖全分辨率和半分辨率两套材质。1,658,880 个半浮点 RGB 像素逐字节一致。随后在 3840×2160、2× MSAA 下用同一子视口和镜头执行 A1→B1→B2→A2，每轮记录 96 个 GPU 样本。

| 余雾轮次 | 视口 GPU P50 / P95，ms |
| --- | ---: |
| A1 | 1.188 / 13.870 |
| B1 | 1.083 / 12.726 |
| B2 | 1.170 / 11.757 |
| A2 | 0.926 / 11.132 |

两轮对照的波动覆盖试验差值，A2 的 P50 和 P95 均最低。标准 [ShoreVolumeRender](../../tests/ShoreVolumeRender.gd) 图形回归通过。余雾提前退出保留为实验。

## 复测入口

附件包含比较脚本、原始 GPU 样本和两项试验补丁。在 `a206f16` 的独立工作树内将附件夹具和基线着色器放到 `.godot/storm-followup-render/`，再分别应用对应的试验补丁。海面夹具沿用 [SouthBayRefractionAB](../../tests/SouthBayRefractionAB.gd) 的场景和数据检查以及 [透明阶段 GPU 时间戳](../../tests/SouthBayScreenTiming.gd)。余雾夹具沿用 [ShoreVolumeRender](../../tests/ShoreVolumeRender.gd) 的测试场景。

```powershell
& .\tools\godot.ps1 --rendering-driver vulkan --disable-vsync --resolution 3840x2160 --audio-driver Dummy --gpu-profile --fixed-fps 60 --script res://.godot/storm-followup-render/AuditOceanHorizon.gd '--' '--comparison=ocean-optics' '--mode=paired' '--size=3840x2160' '--frames=90'
& .\tools\godot.ps1 --rendering-driver vulkan --disable-vsync --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://.godot/storm-followup-render/AuditMistSpan.gd
```

[复测脚本、补丁、原始数据和日志](../media/storm-followup-render-evidence.zip)
