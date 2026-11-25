# 南湾碎浪截面与实景回放

| 项目 | 约定 |
| --- | --- |
| 负责人 | Codex |
| 独立分支 | `codex/wave-profile-bay` |
| 场景与着色输入 | 只读使用站点、FFT、已有近岸波包、浪脊追踪器和海床 |
| 前后对照 | `16a5da0` 是首版 Wave Profile；游戏原有浪唇仍可在冻结场景中单独切换 |

## 实景动图

[南湾连续海面](../media/south-bay-breaker.webp) · [首版 Wave Profile 与本版](../media/south-bay-breaker-comparison.webp) · [游戏原有浪唇与本版](../media/south-bay-breaker-native.webp)

录像使用游戏的岛屿、海面、飞沫与风雨。固定镜头下，波钟以物理 60 Hz 前进，每三步录一组，7 秒共 140 组。每组内部冻结模拟，使用相同相机、FFT 快照、浪脊位置与能量，依次绘制首版、本版和游戏原有浪唇，再恢复海面。两版 Wave Profile 使用相同的归一化浪龄。全景保留 800 × 450 的原始构图，左右对照固定裁切同一块海面。约第 4.8 秒，首版的黑色凸起和本版前倾的白水浪缘差别最明显。

录像中有 74 帧出现沙湾候选浪脊。抽样隐藏本版浪唇时，最多有 1,756 个像素可辨。首版与本版的最大差异出现在第 95 帧，为 5,980 个像素。游戏原有浪唇与本版的最大差异为 3,560 个像素。没有沙湾事件的 66 帧中，二者的背景均通过逐像素检查。以上采用任一 RGB 通道差值达到 8/255 的阈值。

冻结检查另有三张游戏原有浪唇（左）和本版（右）的同机位对比。[起浪](../media/wave-profile-rise.png) · [卷唇](../media/wave-profile-barrel.png) · [落水与滚沫](../media/wave-profile-wash.png)

在 worktree 根目录运行。实时观看按实际时钟推进，无需逐帧回读。直接打开 `bay.tscn` 可进入冻结检查模式，Tab 切换游戏原有浪唇与本版，左右键和空格控制截面进度。

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
$bay = 'res://prototypes/wave_profile/bay.tscn'
$live = @('--rendering-driver', 'd3d12', $bay, '--', '--wave-profile-live')
& .\tools\godot.ps1 @live
```

## 形态与开销

- 用已提交的测深图烘焙南湾 64 × 64 米的有符号岸距图，单格 1 米。R 记录离岸米数，GB 记录向海梯度，A 结合岩石覆盖与坡度筛出适用的浅滩。现有波包和浪脊提供相位与实例，浪向、岸距与浅水破碎条件决定是否翻卷。一起抵达沙湾的不同浪列保留各自的位置和浪龄。
- 截面由 4 段相切 Bézier 曲线构成。后缘贴水，前缘先脱离载波，再向前绕卷、下砸。随后一段低矮滚沫向岸铺开。沿浪脊的低频相位偏移让破碎点从一侧传向另一侧，位移和斜率来自同一条曲线。
- 64 × 128 的 RG16F 表仅存顶点位移。另一张 RGBA8 线性表的 RG 存截面导数，解码为 `(2 * RG - 1) * 4`；B 存泡沫源强，A 存薄壁的等效光学厚度比例。片元一次读取斜率、泡沫和厚度，结合毛细波与气泡细纹，在薄壁保留透射，在翻卷内侧压暗。两张截面图共占 64 KiB 未压缩纹素，另有 32 KiB 静态岸距图。
- 每个浪唇保留截面方向的 13 段，沿岸方向由 29 段降为 15 段，每个实例由 754 个三角形降为 390 个。沙湾内 0.8 米的载波采样跨度在两个 FFT 级联的全增益区，可跳过逐顶点求主海面网格间距。云影在顶点采样并沿浪唇插值。实时观察中，同一沙湾的入射浪唇共享一次 MultiMesh 绘制。
- 局部退沫跟当前浪脊的寿命消退，海面背景继续播放原有泡沫输运。演示没有给玩法浮力或全域泡沫历史加入新的源项。

重新烘焙距离、位移和光学数据时，工具会检查曲线边界、循环首尾、有限值、量化后的切线误差与生产截面采样间隔下的折返。

```powershell
& .\tools\godot.ps1 --headless --script res://prototypes/wave_profile/bake_profile.gd
```

## 复现录制和计时

首次准备首版对照资源。仅录像和计时需要归档。实时场景与冻结交互直接使用版本库中的资源。

```powershell
git archive --format=zip -o .godot/wave-profile-reference.zip 16a5da0 -- prototypes/wave_profile/profile_lip.gdshader prototypes/wave_profile/section.res prototypes/wave_profile/section_slopes.res
Expand-Archive -LiteralPath .godot/wave-profile-reference.zip -DestinationPath .godot/wave-profile-reference -Force
$bay = 'res://prototypes/wave_profile/bay.tscn'
$common = @('--rendering-driver','d3d12','--audio-driver','Dummy','--disable-vsync','--fixed-fps','60')
$film = $common + @('--resolution','800x450',$bay,'--','--wave-profile-motion')
& .\tools\godot.ps1 @film
python prototypes/wave_profile/encode_replay.py
$timing = $common + @('--resolution','960x540',$bay,'--','--wave-profile-timing')
& .\tools\godot.ps1 @timing
```

编码器使用 Pillow 和 NumPy。原始配对帧、模拟时钟与 GPU 样本保存在 `.godot/wave-profile-comparison/`。计时窗口不回读图像。完整沙湾和仅保留同机位浪唇与方向光的视口各执行两组顺序相反的四块配对。每块先等 20 帧再采 64 个 GPU 时间戳，每种材质、每个视口各 256 个样本。

## GPU 实测

在 NVIDIA GeForce RTX 4060、D3D12 Forward+、960 × 540 上回放同一冻结浪脊。下表为视口渲染的 GPU 毫秒数。单浪唇的隔离视口包含清屏、方向光和材质绘制，完整沙湾包含场景其余渲染工作。

| 测量范围 | 首版 P50 | 本版 P50 | 首版 P95 | 本版 P95 |
| --- | ---: | ---: | ---: | ---: |
| 单浪唇视口 | 0.0600 | 0.0540 | 0.0630 | 0.0570 |
| 完整沙湾视口 | 4.4105 | 4.4220 | 4.4635 | 4.5795 |

单浪唇视口的中位耗时低了 10%。整湾中位耗时增加 0.012 毫秒，P95 增加 0.116 毫秒。这一镜头的局部节省没有转化成整帧提速。录制、图像回读和其他可见的 Godot 测试均与计时错开。[原始 GPU 样本](../media/wave-profile-gpu.csv)
