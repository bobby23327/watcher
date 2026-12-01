# 加宽外海丘脊与区域风雨响应

2026-12-01。开工基线为 `368e7b82`，正式丘高倍率为 1.6。现行调试与海面入口见[海面、海岸与潮池](../guides/coast.md#驾驶位下的宏观水丘)。

## 丘群与海况

正式种子 62417 在原 2,048 m 周期域内建立 12 组主脊、支脊和邻谷。限坡只将相交支撑内可达的斜率纳入邻丘预算，使大丘能在 24° 内保留高差。坡面上的短浪继续使用四带 FFT，谷底的丘形增益至少为 0.95。风雨从区域目标读入，丘场用自身的起落包络。存档接续包络的当前强度。

在 16、32、64、96 波秒用 4 m 网格逐组量取正峰 25% 的覆盖面积，取中位数。旧版为 12,728 m²，本版为 25,776 m²，面积达到 2.025 倍。用同一批丘组沿行进方向量取到邻谷的高差，干静、默认暴雨、26 m/s 与 60 mm/h 满幅的中位数分别为 8.162、17.726、29.150 m。[数值回归](../../tests/OceanHillMathTest.Trains.cs)

## 航行与渲染验证

- 固定驾驶位取得一条 224 m 的越丘路线。谷底看灯塔时，前方 24.93 m 的波面进入视线，灯口距离约 2,109 m。登上丘脊后，约 1,883 m 外的灯口视线重新打开。切换三个视图并迁移海图原点后，采样高程保持一致。[实景回放](../../tests/OceanHillReplay.cs)
- 实航回放按 1 倍浪钟取得 151 帧，工作艇行驶 334.14 m，艇身高程覆盖 −21.49 至 +20.27 m。开场水面挡住灯口，越丘后连通视线。[实航采样](../../tests/OceanHillReplay.Route.cs)
- 只启用短浪和细浪两带，在同一波时比较「完整海面减去仅宏观丘峦」与「仅波浪」的水面坡度，丘顶与谷底分别保留对照组 RMS 的 129.1% 和 95.0%。[短浪回归](../../tests/OceanHillWaterlineTest.ShortWaves.cs)
- 近岸 57,976 个受保护测深点的宏观权重与坡度均为零。极限配置下扫描近岸过渡，最高实测坡度 23.9796°。网格形变回归检查超过 4,600 万个 GPU 三角形，最小面积比为 0.27686。[岸区回归](../../tests/OceanHillCoastTest.cs) · [网格回归](../../tests/OceanGridWindingTest.cs)
- D3D12 合成水线的 CPU/GPU 最大高程差为 6.753 mm。使用 4 m 为步幅的有符号高程主值及半精度残差后，丘场回读最大差为 5.082 mm，跨主值边界的 ±41.998 m 样本与解析值相差最多 0.179 mm。[水线回归](../../tests/OceanHillWaterlineTest.cs) · [纹理回归](../../tests/OceanHillTextureTest.cs)
- 正式入口冷启动覆盖起升、稳定暴雨、回落、稳定海风及中途反转。五组航程共 15,625 对水位与坡度样本，各组读档首帧及后续 27 秒的差异均为零。[F5 风雨回归](../../tests/WatchHillWeatherResumeTest.cs)

## 同机位计时

RTX 4060、Forward+ D3D12、原生 1920 × 1080、2× MSAA。驾驶位的海图眼点和观察方向相同，每种视图采集 180 个主视口 GPU 帧和 72 次八点水位查询。表中是单对回放的数据。

| 视图 | 主视口 GPU P50 / P95 / P99，ms | 八点查询 CPU P50 / P95，ms |
| --- | --- | --- |
| 仅波浪 | 10.712 / 14.891 / 50.608 | 0.051 / 0.081 |
| 完整海面 | 11.417 / 13.431 / 61.923 | 0.128 / 0.174 |

完整视图捕获 32 次丘场烘焙。单次 GPU P50 为 0.019 ms，按每个显示帧平均为 0.0043 ms。[驾驶位计时](../../tests/OceanHillReplay.Timing.cs)

从工作树根目录使用 [Godot 入口](../../tools/godot.ps1)运行 D3D12。回放参数最后一项需要指定新的输出目录。

```powershell
& .\tools\godot.ps1 --headless --audio-driver Dummy --script res://tests/OceanHillMathTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 420x240 --audio-driver Dummy --fixed-fps 60 --script res://tests/OceanHillWaterlineTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 960x540 --audio-driver Dummy --fixed-fps 60 --script res://tests/OceanHillReplay.cs '--' capture res://.godot/hill-evidence/helm
```
