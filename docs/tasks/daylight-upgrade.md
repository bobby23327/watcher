# 昼夜光照、海天反射与颜料升级

本任务以 `773760e` 为基线，在 `codex/daylight-upgrade` 独立分支集成。连续太阳高度和低角度云影使用正常站点入口。其余光学、采样与显示模式可独立选择。
场景启动时读取下列导出属性。

## 场景配置

| 节点 | 属性 | 用途 |
| --- | --- | --- |
| `Weather` | `SkyReflectionQuality` | `StaggeredGgx` 启用普通刷新分片与粗糙度预滤波。 |
| `Weather` | `DirectionalSkyBlend` | 天空漫反射辐照度混入量。可从 0.25 开始对照塔墙、礁石与水面。 |
| `Weather` | `SolarCarrier` | `IslandSample` 给原生受光路径提供岛心近似。`Unoccluded` 跳过白天 GPU 读回，用云盖估计间接光。接入投影的材质直接乘局部透射率，原生材质与雾接收未遮挡载光。 |
| `MaritimeAir` | `AtmosphereMode`、`PhysicalOpaqueAerialPerspective`、`RefractSolarDisc`、`PerceptualTwilightPalette`、`RainScatteringDirectionality` | 分别配置大气查找表、远处实体空气透视、差分折射、美术调色和雨雾前向散射。原生局部体积雾继续处理体积照明。物理远景合成关闭后，普通距离雾采用天空颜色。 |
| `MaritimeAir` | `SheetLightningShadows`、`SolarContactStrength`、`SolarFirstCascadeMeters` | 片状闪电可选正交单级联。接触效果沿光向取样近深度，作用于已着色的不透明画面。比较首级调整时，同时检查石阶细影和远处崖影。 |
| `MaritimeAir` | `CloudJitter` | 可选时空蓝噪声。保持棋盘格重用、场景深度和 MSAA 样本合成。 |
| `MaritimeAir` | `DisplayMode`、`PainterlyFinish`、`ProtectOpaqueSpecular` | 选择共享 AgX、暗视觉近似、亮点保留和颜料混色。不透明材质可另启用原生镜面分量，显示设备映射由 Godot 处理。 |
| `Weather/Clock` | `MoonMode` | `Synodic` 让月向、月相和大小潮随保存的环境秒变化。`LockedFullMoon` 使用默认满月与潮汐。 |

接触效果补充小尺度暗影。几何阴影继续处理视口外遮挡、体积雾和聚光。远束与云雨共享光型，透明物之后的扫光和耀斑在透明合成后绘制。

## 验证入口

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/LunarCycleTest.cs
& .\tools\godot.ps1 --fixed-fps 60 --resolution 640x400 --script res://tests/SolarContactShadowTest.cs
& .\tools\godot.ps1 --fixed-fps 60 --resolution 640x400 --script res://tests/DaylightUpgradeTest.cs
```

`DaylightFrameAudit.gd` 沿用巡岛整帧夹具的参数，固定岛岸机位并停用航行流送。使用 `--daylight=reference`、`reflectance` 或 `lightning` 选择单一变量。`audit.json` 附有片状闪电状态。`daylight-viewports.json` 按渲染帧记录实际绘制的云影、反射、方向天空和大气子视口 GPU 时间。时间戳异步回收，可比较开销分布。

```powershell
$trial = 'reference'
$destination = Join-Path $PWD ".godot/daylight-audit/$trial"
$godotArgs = @('--gpu-profile', '--rendering-driver', 'd3d12', '--audio-driver', 'Dummy',
    '--disable-vsync', '--fixed-fps', '60', '--resolution', '160x90',
    '--script', 'res://tests/DaylightFrameAudit.gd', '--', '--case=storm',
    '--warmup=480', '--frames=1000', "--daylight=$trial", "--output=$destination")
& .\tools\godot.ps1 @godotArgs
```

RTX 4060、D3D12 Forward+、原生 1920×1080、2× MSAA 的暴雨岸线采样完成两轮，每轮 1,000 帧。参考轮未启用 GPU profiler，预滤波轮启用了 profiler，且与短时图形验证部分重叠。这两轮不能用于判定整帧收益。启用 profiler 的一轮捕获到 379 帧方向图绘制、78 帧预滤波和 56 帧云影绘制。按各自实际绘制帧统计，目标子视口 GPU P95 分别为 0.21、0.03、0.08 ms。该计量不包含主视口水材质取样，默认仍使用 `Immediate`。

在集成场景同时开启了物理大气、云抖动、月潮、接触阴影、分片倒影和方向天空补光进行回归。关闭 MSAA 和使用 2× MSAA 的两次远景空气透视读回一致。雾的近处发光保持 0.2168，远处散射经过前景雾后从 0.2212 降至 0.0919。接触效果在两档下分别暗化 84 和 107 个像素。实际 HDR 显示设备尚未验证，显示分支使用引擎内的线性缓冲轨迹对照。

分项记录见 [灯塔与月潮](daylight-fixtures.md)、[云影](daylight-cloud-shadows.md)、[大气](daylight-atmosphere.md)、[倒影](daylight-reflection.md)、[云合成](daylight-cloud-compositor.md) 和 [颜料](daylight-paint.md)。
