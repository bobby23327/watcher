# 南湾碎浪截面对照

| 项目 | 约定 |
| --- | --- |
| 负责人 | Codex |
| 分支与起点 | `codex/wave-profile-bay`，`4641376` |
| 实验范围 | `prototypes/wave_profile/`、本记录和对照图 |
| 场景依赖 | 只读实例化起始提交中的观测站、海面、测深图和现有浪唇 |

## 回看南湾

从 worktree 根目录启动独立场景。镜头先在南湾迎浪沙洲附近等待，遇到向岸传播且强度达到门槛的浪脊后，固定波钟、天气、相机以及该浪脊的实例参数。两种材质使用同一张生产用局部网格，保留同一片基础海面、泡沫与岛屿背景。Tab 切换现有浪唇与 Wave Profile，左右键逐步调整截面阶段，空格连续播放截面。连续播放用于检查起浪、翻卷及收口，站点的载波保持在采样瞬间。

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --fixed-fps 60 res://prototypes/wave_profile/bay.tscn
```

## 截面数据

U 方向含 64 个截面采样，V 方向含 128 个非循环生命周期采样。首末行均回到静水形状，采样坐标对齐首末纹素中心。四段三次 Bézier 曲线定义卷唇，浅化抬升与前倾按各自的时间包络演进。两端回接承载水面，截面展宽沿用原版实例的宽度。

| 资源 | 线性通道及单位 |
| --- | --- |
| `section.res`，RGBA16F | RG 为前向和竖向位移，乘实例宽度后为米。B 为白沫生成权重。A 为美术设定的等效光学厚度，乘宽度后为米 |
| `section_slopes.res`，RG16F | 两个位移通道相对 U 的解析导数，保留有符号数值。片元用它们重建卷唇法线 |

几何沿实例推进方向展开，最终竖向增益为 0.76。片元用厚度控制逆光透射，用同一张白沫源图和观测站的风浪细节扰动泡沫覆盖。场景放了一盏两组共用的冷色补光灯，以便在风暴阴影里辨认内壁。

```powershell
& .\tools\godot.ps1 --headless --script res://prototypes/wave_profile/bake_profile.gd
```

## 同机位抓图

在 GPU 空档运行。左右两幅分别为起始提交的原版材质和同一波相上的新截面。捕获程序另拍一帧隐藏浪唇的背景，确认 A 组浪唇对画面确有贡献，并在切回 A 后复查相机、波钟及像素稳定性。输出保存在此 worktree 的 `.godot/wave-profile-comparison/`。

```powershell
$bayArgs = @('--rendering-driver', 'd3d12', '--audio-driver', 'Dummy', '--disable-vsync',
    '--fixed-fps', '60', '--resolution', '960x540', 'res://prototypes/wave_profile/bay.tscn',
    '--', '--wave-profile-capture')
& .\tools\godot.ps1 @bayArgs
```

## 交接结果

在 RTX 4060、Godot 4.7.2 .NET Forward+ / D3D12 上，每组抓取 960 × 540 像素。取波钟 11.950 秒、中心 XZ 为 (-17.026, 44.881) 的入射浪脊，两组共享 6.39 米长、1.65 米宽的实例，镜头位于 (-11.526, 5.610, 50.065)。每幅对照左边是原版，右边是新截面。

| 阶段 | V | A/B 至少一个 RGB 通道相差 8/255 的像素 |
| --- | ---: | ---: |
| [起浪](../media/wave-profile-rise.png) | 0.32 | 8,433 |
| [翻卷](../media/wave-profile-barrel.png) | 0.58 | 10,613 |
| [退沫](../media/wave-profile-wash.png) | 0.84 | 5,170 |

翻卷相位相对隐藏浪唇的背景，A 组有 2,150 个可辨像素，B 组有 9,069 个。切回 A 复拍，两张 A 图超过同一色差阈值的像素为零。烘焙时另外核对位移边界、离散斜率和几何折返。按生产网格的 13 个截面间隔采样，满强度曲线的最小前向步长为实例宽度的 −0.108。

这组实景验证了固定载波上的截面形状、查表动画和自遮挡。浪唇前伸已经可辨，浪冠泡沫的边缘和末端轮廓仍偏硬。物理水线、落水事件、泡沫历史和整帧性能属于后续接入的验证范围。
