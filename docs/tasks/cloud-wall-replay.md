# 终局云墙的实景与帧时回放

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 云墙回放 |
| 分支与起始提交 | `codex/cloud-front-replay`，基线 `eb6dc2c` |
| 可写范围 | 云 GPU 夹具、正式航行回放的云墙工况及本记录 |
| 依赖 | 天气前锋、局地受光、并行雷暴和体积渲染 |
| 状态 | 已落地，实测结果随集成记录 |

## 判读画面

正式航行回放从 `game/main.tscn` 装配岛、玩家与工作艇。场景保留油画、海面倒影、体积雾和显示曲线，以相同全景机位拍摄晴海、距离站点 2.2 km 的锋面、两团小雷暴、大小单体同场、墙后静暗与一次真实放电。贴水沿锋段改用驾驶员镜头并实际开船。前锋按 8 m/s 推进，剧情太阳时固定为 14 时，供天气局部遮光比较。工作艇和测点使用实际海图坐标。

档案保存在运行时打印的 `user://cloud-wall-replay` 目录。对照 `clear.png`、`approach.png`、`interior.png`，观察岛屿、晴海反光和永久覆盖后的暗海。回放另将同机位画面缩为 48 × 27，检查天空上方七行的平均 SDR 明度已降到晴海画面的 55% 以下。该量是显示亮度回归门槛。云架的造型、闪电是否照出深度以及人工灯的可读性仍以完整彩色输出判断。

`clear-sea.png` 与 `split-sea.png` 使用同一高位侧视镜头，观察海图东距 5.07 km 的两处开阔水面，均在岛心云影缓存之外。两处水平位置相隔 1.26 km，位于锋面两侧，到镜头的光程接近。从同一像素窗口读回各自的游戏显示明度，比较云墙来前和来后的比值。锋前海面须保留至少 45%，墙后海面的相对保留率须比锋前至少低 8 个百分点。

## 测量游戏整帧

从工作区根目录执行发行版航行回放。导出方法见[群岛航行](../guides/voyage.md#导出预设)。

```powershell
& .\.godot\voyage-export\watcher.exe --rendering-driver d3d12 --resolution 1920x1080 --disable-vsync --audio-driver Dummy '--' voyage-replay cloud-wall audit
```

回放使用原生 1920 × 1080、2× MSAA、正常模拟时钟和独立设置。每段稳定 60 帧后采 240 个连续整帧，报告 P50、P95、P99、最大值与根视口 GPU。启用到首次绘制单采 12 帧。云内雷击从实际放电通知计时，到首个可辨认脉冲为止。图像读回和 PNG 压缩发生在对应采帧结束后。整帧指标写在 `user://voyage-replay-metrics.log`，加 `audit` 留存逐帧 CSV。参考门槛及冷热缓存区分见[航行性能复测](../guides/voyage.md#release-性能复测与回放参数)。

追加 `wall-day` 会在正常时钟测量结束后释放剧情天光，以 20× 走完一个完整岛日，恢复 1× 后读回下一日下午的实景 `interior-next-day.png`，用同一明度门槛核对永久遮蔽。

## 测量云通道

独立 HDR 视口的光照与后期设置沿用[体积云 GPU 回放](cloud-render-replay.md)。`wall` 选择四个工况，分别是正面、沿锋移动、覆盖内部与固定的云内闪光。也可将 `wall` 替换为单个名字 `WallFront`、`WallGrazing`、`WallInterior` 或 `WallFlash`。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --disable-vsync --script res://tests/CloudRenderReplay.cs '--' '.godot/cloud-wall-gpu' timing wall
node tools/cloud_replay_report.mjs timing .godot/cloud-wall-gpu
```

每个工况预热 48 帧，随后记录 120 组 GPU 追踪、合成和 MSAA 解析时间戳。用 `images` 代替 `timing` 可读回线性浮点图和 PNG 预览。该独立视口用于定位云通道开销，正式场景的海面、局地照明和整帧开销由航行回放采集。
