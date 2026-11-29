# 终局云墙的实景与帧时回放

从工作艇望向 04 号灯塔，云架先掠过塔尖，随后阴影才扫到船边。下面的连续实机帧覆盖 94 环境秒，按 20 倍速播放。本次基线记录来自提交 `38c54ab`，当时从 6 km 外接近灯塔需要 12 分半。当前默认值与显现过程见[天气运行说明](../guides/weather-runtime.md#终局云墙)。

![从工作艇看云墙缓慢越过灯塔，连续实机帧加速 20 倍播放](../media/cloud-wall/cloud-wall-passage.webp)

正对来向可以看清上下叠压的云架。绕到侧面，同一道锋线把阳光下的海面和云下暗水分开。进入腹地后，旋转塔灯照过低云，间歇放电短暂显出云腹起伏。[正面云架](../media/cloud-wall/cloud-wall-approach.webp) · [过塔近景](../media/cloud-wall/cloud-wall-shelf.webp) · [远海阴影分界](../media/cloud-wall/cloud-wall-shadow.webp) · [云内闪电](../media/cloud-wall/cloud-wall-flash.webp)

## 发布版实测

Windows 独立 Release，Godot 4.7.2 Forward+、D3D12、RTX 4060 Laptop。原生 1920 × 1080、2× MSAA、默认油画和体积雾，关闭垂直同步。正式航行场景每种稳定工况连续采 240 帧，整帧时间包含 CPU 和 GPU 等待。表内单位均为毫秒。首次着色器准备发生在进场期间，以下计时从可操控场景开始。

| 正式航行工况 | 整帧 P50 | 整帧 P95 | 整帧 P99 | 单帧最大值 | 根视口 GPU P95 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 晴海对照 | 9.99 | 13.44 | 14.31 | 16.36 | 9.21 |
| 云墙逼近 | 9.98 | 14.41 | 14.98 | 15.11 | 9.39 |
| 云墙与两团小雷暴 | 10.13 | 13.96 | 15.70 | 16.88 | 9.87 |
| 云墙与小雷暴、超级单体 | 10.69 | 12.49 | 13.84 | 36.36 | 10.70 |
| 沿锋驾驶工作艇 | 9.33 | 14.57 | 16.24 | 16.99 | 9.22 |
| 墙内航行 | 10.64 | 15.45 | 16.99 | 18.89 | 10.07 |

六个稳定工况均满足整帧 P95 ≤ 16.7 ms、P99 ≤ 22.2 ms。事件启用后的头 12 帧最慢为 10.87 ms，首次实际放电到可见脉冲期间最慢一帧为 28.91 ms。两者均在 33.3 ms 的启用和放电门槛内。大小单体并存时有一帧耗时 36.36 ms，该帧记录了 26.98 ms 的托管垃圾回收暂停，其余 239 帧均低于 15 ms。

海图东距 5.07 km 的两个水面测点，在同一机位分别保留晴天显示亮度的 45.45% 和 0.97%。此时镜头已经位于云墙后方约 528 m，仍能看见锋前的反光。站点附近同机位的天空平均显示亮度从 0.719 降至 0.076，覆盖后的画面包含塔灯照亮的低云。再运行一个完整岛日，下午同位置仍在阴影里，此时镜头距锋面后方约 12.4 km。

### 云通道实测

同机原生 1080p、2× MSAA 的独立 HDR 视口记录云追踪、合成与 MSAA 解析之和。下表每行 120 帧，单位为毫秒。四个工况的 P95 均低于云通道的 3.6 ms 预算。

| 视角 | 云 GPU P50 | 云 GPU P95 | 云 GPU P99 |
| --- | ---: | ---: | ---: |
| 正看云架 | 0.590 | 0.664 | 0.679 |
| 沿锋移动 | 0.677 | 0.701 | 0.705 |
| 看向云墙内部 | 0.529 | 0.544 | 0.553 |
| 墙内持续可见的闪光 | 0.517 | 0.537 | 0.542 |

同机位沿锋开关对照依次为关、开、开、关，每轮 360 帧。四轮 P95 依次为 0.921、0.699、0.726、0.898 ms。合并同状态各 720 帧，关闭时 P95 为 0.905 ms，开启时为 0.715 ms。此视角的不透明云层遮住了后方天空，其他视角的开销以表中各自实测为准。压缩包收录正式场景、独立云通道、四轮配对的逐帧 CSV 和过塔距离序列。[逐帧数据](../media/cloud-wall/cloud-wall-timings.zip)

## 判读画面

正式航行回放从 `game/main.tscn` 装配岛、玩家与工作艇。场景保留油画、海面倒影、体积雾和显示曲线，以相同全景机位拍摄晴海、距离站点 2.2 km 的锋面、两团小雷暴、大小单体同场、墙后静暗与一次真实放电。贴水沿锋段改用驾驶员镜头并实际开船。前锋按 8 m/s 推进，剧情太阳时固定为 14 时，供天气局部遮光比较。工作艇和测点使用实际海图坐标。用 `voyage-replay cloud-wall` 进行截图与像素验收，日志写在 `user://cloud-wall-visual.log`。

档案保存在运行时打印的 `user://cloud-wall-replay` 目录。对照 `clear.png`、`approach.png`、`interior.png`，观察岛屿、晴海反光和永久覆盖后的暗海。回放另将同机位画面缩为 48 × 27，检查天空上方七行的平均 SDR 明度已降到晴海画面的 55% 以下。该量是显示亮度回归门槛。云架的造型、闪电是否照出深度以及人工灯的可读性仍以完整彩色输出判断。

`clear-sea.png` 与 `split-sea.png` 使用同一高位侧视镜头，观察海图东距 5.07 km 的两处开阔水面，均在岛心云影缓存之外。两处水平位置相隔 1.26 km，位于锋面两侧，到镜头的光程接近。从同一像素窗口读回各自的游戏显示明度，比较云墙来前和来后的比值。锋前海面须保留至少 45%，墙后海面的相对保留率须比锋前至少低 8 个百分点。

多团雷暴的观测结束后，镜头移到岛东南海图点（280，220）。同一根锋面继续推进到距站约 170 米。镜头对准灯塔左下方，右侧岩冠和塔身提供尺度。正式回放自动写入原生 1080p 的 `shelf-still/shelf-over-tower.png`，随后在同一根锋面下切到沿锋驾驶位。

## 测量游戏整帧

从工作区根目录执行发行版航行回放。导出方法见[群岛航行](../guides/voyage.md#导出预设)。

```powershell
& .\.godot\voyage-export\watcher.exe --rendering-driver d3d12 --resolution 1920x1080 --disable-vsync --audio-driver Dummy '--' voyage-replay cloud-wall wall-timing audit
```

纯计时使用原生 1920 × 1080、2× MSAA、正常模拟时钟和独立设置。实景摄影、远海像素测量和斜视机位的快进在独立运行中执行。沿锋驾驶和永久覆盖的计时工况直接从相应的有符号距离启动真实前锋。每段稳定 60 帧后采 240 个连续整帧，报告全部样本的 P50、P95、P99、最大值与根视口 GPU。启用到首次绘制单采 12 帧。云内雷击从实际放电通知计时，到首个可辨认脉冲为止。整帧指标写在 `user://voyage-replay-metrics.log`，加 `audit` 留存逐帧 CSV。参考门槛及冷热缓存区分见[航行性能复测](../guides/voyage.md#release-性能复测与回放参数)。

在实景截图命令中追加 `wall-day`，可在拍完墙内日光对照后释放剧情天光，以 20× 走完一个完整岛日，恢复 1× 后读回下一日下午的实景 `interior-next-day.png`，用同一明度门槛核对永久遮蔽。

## 固定步长的近锋实机序列

```powershell
& .\.godot\voyage-export\watcher.exe --rendering-driver d3d12 --resolution 1920x1080 --disable-vsync --audio-driver Dummy --fixed-fps 60 '--' voyage-replay cloud-wall wall-motion
```

`wall-motion` 单独运行相同的东南斜视机位，关闭视口计时和性能审计。天气从 650 米外实际推进至同一取景距离。保留原生 1080p 油画与色调映射，读回游戏显示颜色后缩到 768 × 432。固定 60 Hz 模拟，岛上环境为 20×，每 6 个绘制帧保存一张，共 48 张，第一张到最后一张跨 94 环境秒。每张的环境时刻与站点、镜头的锋面距离见 `user://cloud-wall-replay/shelf-motion/frames.csv`，同目录 `frame-000.png` 至 `frame-047.png` 可直接编成动画。日志独立保存在 `user://cloud-wall-motion.log`。

## 测量云通道

独立 HDR 视口沿用体积云 GPU 回放的光照与后期设置。`wall` 选择正面、8 km 外仰视、沿锋移动、从内缘望出、贴海看云底、覆盖内部与固定云内闪光。也可将 `wall` 替换为单个名字 `WallFront`、`WallTower`、`WallGrazing`、`WallExit`、`WallBelly`、`WallInterior` 或 `WallFlash`。[体积云 GPU 回放](cloud-render-replay.md)

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --disable-vsync --script res://tests/CloudRenderReplay.cs '--' '.godot/cloud-wall-gpu' timing wall
node tools/cloud_replay_report.mjs timing .godot/cloud-wall-gpu
```

每个工况预热 48 帧，随后记录 120 组 GPU 追踪、合成和 MSAA 解析时间戳。用 `images` 代替 `timing` 可读回线性浮点图和 PNG 预览。`WallBelly` 额外在相同锋面位置和机位保存 12 秒后的云底。该独立视口用于定位云通道开销，正式场景的海面、局地照明和整帧开销由航行回放采集。

沿锋开关配对在同一进程内连续采集 A1、B1、B2、A2。四轮均从相同眼位开始，沿晴天海面以每帧 0.2 米横移，只改变锋面启用状态。每轮重置历史、预热 48 帧，再采 360 帧。逐帧图形帧号和三个阶段的 GPU 耗时保存在各自的 `WallGrazing-A1.csv`、`-B1.csv`、`-B2.csv` 和 `-A2.csv`。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --disable-vsync --script res://tests/CloudRenderReplay.cs '--' '.godot/cloud-wall-pair' timing wall-pair
node tools/cloud_replay_report.mjs timing .godot/cloud-wall-pair
```
