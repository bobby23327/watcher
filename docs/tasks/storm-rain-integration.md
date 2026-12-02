# 贴崖雨、降雨遮挡与扫光雨墙

| 派工项 | 约定 |
| --- | --- |
| 负责人 | rain |
| 分支与起点 | `codex/storm-rain`，`d997a20` |
| 可写范围 | 雨粒子、风接收材质、站点风雨装配、雨幕与灯束、雨层回归 |
| 依赖 | 站点现有风障高度测绘、风网格、灯塔聚光和可移动门。使用同一工作区之外的玩家反馈改动可独立集成。 |

## 接入

近、中景雨在粒子着色器中按当地风向、塔身尾流和地形压力连续调整速度。迎风障壁同时使雨滴减小水平速度、增加向上速度。两层继续使用各自的寿命、出生箱、终端落速与观察距离。[粒子](../../world/weather/rain_motion.gdshader) · [风接收接口](../../world/weather/wind/WindEffects.cs)

相机沿雨滴速度做正交投影，覆盖垂直于雨向的 64 米宽截面。256² R16F 纹理保存不透明深度。观察点位移达到 2 米或雨向改变约 4° 时更新投影。静态几何与 `MovingRainOccluders` 登记的活动几何各有一张缓存。相机只读取几何的专用渲染层，沿用原本的网格、材质、蒙皮与裁剪。开门只更新活动层；最后一个活动遮挡退出视锥时再清除一次旧轮廓。合成每个像素的两层反向深度最大值，雨滴与地表继续读取原有的一张纹理。通用材质通过 `LayeredRain.BindPrecipitationCover` / `UnbindPrecipitationCover` 订阅，在世界坐标读取 `precipitation_exposure`。地图外使用原有登记遮蔽体。该深度只用于图形表现，角色受风与玩法继续读取本地暴露度。[捕获](../../world/weather/PrecipitationCover.cs) · [遮挡采样](../../world/weather/precipitation_cover.gdshaderinc)

三层风向平流雨带调制远帘、近处体积消光、粒子可见度和灯束积分点。局地雷雨先按云柱范围裁剪。低风速或低雨率跳过雨墙计算，岛时暂停冻结相位。[密度函数](../../world/weather/squall_sheets.gdshaderinc) · [灯束](../../world/lighthouse/beacon_beam.gdshader)

## 验证

- `dotnet build watcher.csproj` 成功，0 警告、0 错误。
- 在 RTX 4060 Laptop 的 Forward+ / D3D12，运行 `& .\tools\godot.ps1 --fixed-fps 60 --audio-driver Dummy --script res://tests/LayeredRainTest.cs`，退出 0。640×360 下横移 0.15 米，近、中景的相关峰分别移动 10 与 2 像素。
- 实际缓冲读回验证了风雨射线在屋檐背后受挡、旁边仍暴露。观察点固定，移动屋檐后旧阴影消失。远帘对开阔背景与近墙的平均亮度影响分别是 0.2456 与 0.0000。24 m/s、100 mm/h 时让三层雨墙扫过固定的 10 米黑靶，靶心绿色通道均值在 0.000–0.453 之间变化。
- 640×360 固定帧测试验证图形行为。1080p / 1440p 使用同机位成对录制的整帧 GPU 硬件时间戳，另记录每次遮雨图重画的 GPU 成本。[整包与重画预算](storm-gpu-budget.md)

雨墙密度减至原来的 70% 后重跑同一 Forward+ 用例，开阔背景与近墙的差值为 0.2039 / 0.0000，固定 10 米靶的绿色通道均值为 0.000–0.422，近中景视差仍为 10 / 2 像素。海雾保留 60%，灯室雾反光实测中，薄雾和浓雾对天花板的红通道贡献分别为 0.0040 和 0.0068；遮光后归零。

## 2026-12-02 体积雨帘密度复测

以 `35684d84` 的雨帘着色器为基线。在 `main` 当前工作区替换 `DistantCurtain` 的普通雨密度曲线和阵风峰值。两侧共用其余场景与资源。近处保留常驻薄雨，12–48 米逐渐加强。阵风层降低峰值，再用既有风带扰动分出疏密。强度归零仍无雨，保留遮雨查询、雨帘外缘和实验雨场的交接。最大对照负载为一块全画面雨帘叠加站点海雾和灯塔光束，覆盖正式 WATCH 午夜暴雨场景。[着色器](../../world/weather/rain_curtain.gdshader) · [现行指南](../guides/storm-effects.md#降雨湿面与可见风)

配对使用 i9-13900H、RTX 4060 Laptop、驱动 591.86、Godot 4.7.2 .NET Debug、Forward+ D3D12、原生 1920×1080、2× MSAA、SDR 输出、默认油画和 Dummy 音频。直接在正式 `main.tscn` 中固定午夜、相机、浪钟、雨相和粒子种子；关闭 VSync。截图用固定 60 Hz，不在计时窗口读回图像。三张强雨图固定为 24 m/s、100 mm/h，并在 −4°、0°、+4° 三个转子角度采集。另对拍 40 mm/h 与隐藏雨帘的对照。强雨三张图中塔身边缘的 SDR 亮度差从 −0.0071 至 −0.0004 改为 0.0257 至 0.0329。40 mm/h 改后海面样区亮度为 0.1352，隐藏雨帘为 0.0935。示例截图与逐轮样本位于 `.godot/rain-curtain-sweep/`。[配对夹具](../../tests/RainCurtainSweep.cs)

640×360 的 `LayeredRainTest` 图形回归通过，含静态屋檐与活动遮挡、干眼位看向局地雨区以及停雨。强雨的 10 米黑白标靶在最浓的采样帧保留无雨参考的 63.1% 对比。扫过固定黑底的绿色通道均值为 0.016–0.263，仍有可见的阵风变化。开阔背景与近墙的雨帘差值分别为 0.2554、0.0035。[标靶与遮挡回归](../../tests/LayeredRainTest.cs)

画面对照、构建和图形回归通过。提交时 GPU 配对仍在等待共享运行名额，性能判定为数据不足。2026-12-02 用户确认先直接提交本轮改动。

从仓库根目录复拍。`--baseline` 使用同场景的原雨帘着色器，移除该参数并换标签采候选。`--paired` 在同一进程以 A1、B1、B2、A2 的顺序替换着色器，每轮重新预热，每个角度采 120 帧根视口 GPU 与整帧墙钟。相对指标使用巡岛门禁，默认 1080p 的 16.7 / 22.2 ms 绝对预算仍单列。此固定雨相回放针对 GPU 和扫光画面，发布帧时使用另一次真实运行。[性能规约](../guides/performance-rules.md#预算与失败条件)

```powershell
$rainEvidence = '.godot/rain-curtain-sweep'
New-Item -ItemType Directory -Force -Path $rainEvidence | Out-Null
git show '35684d84:world/weather/rain_curtain.gdshader' | Set-Content -Encoding utf8 "$rainEvidence/baseline.gdshader.txt"
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 --audio-driver Dummy --disable-vsync --fixed-fps 60 --script res://tests/RainCurtainSweep.cs '--' --label=before --baseline
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 --audio-driver Dummy --disable-vsync --fixed-fps 60 --script res://tests/RainCurtainSweep.cs '--' --label=after
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 --audio-driver Dummy --disable-vsync --script res://tests/RainCurtainSweep.cs '--' --label=1920x1080 --paired
```
