# 工作艇弯曲尾迹与船首波纹

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 工作艇尾迹 |
| 分支与起始提交 | `codex/boat-wake` 从 `61a02e6` 开始 |
| 范围 | 船端尾迹状态、GPU 平流、主海面合成、定向回归 |
| 依赖 | 正式航行发布插值船姿与推进状态，`Ocean` 发布水面光学 |

## 历史与海面

桨盘沿实走轨迹连续发射白水。推进指令、入水桨盘和船首方向控制强度与前后方向。最近约 2.4 米白水与较老尾迹共用主海面浪形。表面泡沫受当地水流、风漂和尾迹横向扩张控制，水下气泡随水流移动，衰减比表面慢。[尾迹状态](../../game/voyage/boat/BoatWake.cs) · [输运 compute](../../game/voyage/boat/boat_wake_transport.glsl)

船周 128 米方格用两张 256² RGBA16F 纹理交替写入，30 Hz 固定步，每帧最多排一个更新，渲染线程队列上限八步。格元的绝对海图地址取模，平移时用前后两个合法范围保护重叠，入域格看不到历史。渲染用当前局部原点换算水面位置，因此原点迁移无需搬移纹理。近船波纹以两种随对水速度变化的波长调制表面法线，浪高、浮力和水帘仍由共享海面采样。[渲染桥接](../../world/weather/Ocean.VoyageWake.cs) · [泡沫与波纹取样](../../world/weather/launch_wake.gdshaderinc)

## 验收

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatWakeTransportTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatWakeOceanTest.cs '--' capture-wake
```

Godot 4.7.2 .NET 的无界面编译通过。RTX 4060、D3D12 Forward+ 的 GPU 回读夹具通过负坐标取模接缝、滑窗重叠、大步跳转清除、转弯前后的发射位置、风流引起的表层漂移、次表层气泡留下的时间和原点迁移投影。此夹具只读回测试缓存，正式海面直接采样显存。[回归脚本](../../tests/BoatWakeTransportTest.cs)

真实海面夹具在定相位海面上跑两段直角航迹，然后切换尾迹材质输入。RTX 4060、D3D12 Forward+ 下，前段、后段和转角内侧的归一化 RGB 通道平均绝对差分别为 `0.1201`、`0.3301` 和 `0.0094`。在活跃尾迹下平移原点后，两段的画面差为 `0.0002` 和 `0.0000`。`capture-wake` 将 PNG 保存到本地 `.godot` 目录。[渲染回归](../../tests/BoatWakeOceanTest.cs)
