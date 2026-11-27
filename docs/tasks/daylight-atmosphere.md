# 昼夜升级 · 物理大气与地平线

| 项目 | 内容 |
| --- | --- |
| 起始提交 | `773760e` |
| 分支与负责人 | `codex/daylight-atmosphere`，大气子任务 |
| 范围 | 大气光学查找表、日轮折射、相位月轮、雨幕方向性和晨昏调色。场景选项及 Godot 原生雾的交接由集成分支负责。 |
| 状态 | 子任务实现和定向验证完成。 |

## 大气查找表

从场景的 `MaritimeAtmosphere` 选择 `Painted` 或 `Physical`。物理模式在四个 HDR 子视口生成并共享查找表。绘制先完成透射率，再生成各向同性多散射反馈，最后发布相机相关的两张表。首度生成前继续使用现有调色路径，普通更新限制为至少四个已绘制帧，太阳大幅跳时直接更新。

| 表 | 分辨率 | 采样内容 |
| --- | --- | --- |
| 透射率 | 160 × 48 | 由地球曲率和太阳天顶角决定光程，积分 Rayleigh、Mie 与臭氧消光。 |
| 多散射 | 32 × 32 | 16 个球面方向平均一次散射，用各向同性反馈近似后续散射。 |
| 天空方向 | 144 × 72 | 从当前观察高度沿方向积分入射散射，地平线附近的仰角编码更密。 |
| 空气透视 | 32 × 24 × 24 | 两个方向维度与二次深度分段，覆盖前景至 112 km。RGB 为入射散射，A 为标量透射率。 |

主天空、海面方向倒影、积云与远雨共用同一方位参数。相机查找表沿视线计算前景散射，云层以预乘透明度加上该光程的散射。局部体积雾继续由 Forward+ 的灯与 `FogVolume` 驱动。天空的背日粉带采用可控的色偏叠加，球面地球遮挡由光程求交负责。风暴和异常静海保留现有海况配色权重。实现参考 [Hillaire 2020](https://sebh.github.io/publications/egsr2020.pdf)，保留本工程的天气和色彩取舍。[光学参数](../../world/weather/atmosphere/optics.gdshaderinc) · [查找表生成](../../world/weather/atmosphere/lookups.gdshader) · [运行时管理](../../world/weather/atmosphere/MaritimeAtmosphere.cs)

## 日月、方向性雨幕与晨昏调色

- 日轮视觉折射分别调整上下边缘。太阳低于地平线时按可见缘剪裁，太阳的几何高度继续供真实方向光和云影使用。日轮抬升量随高度变化。海平线的平均折射量可参考[美国海军天文台定义](https://aa.usno.navy.mil/faq/RST_defs)。[盘面折射和天气混合](../../world/weather/atmosphere/appearance.gdshaderinc)
- 可选朔望月驱动月轮方向和亮度。月面的受光边界由月面法线与太阳方向逐像素求值，现有对日满月在 `lunar_cycle_active` 关闭时继续生效。[天体盘面](../../world/weather/maritime_sky.gdshaderinc)
- 远雨沿光线与观察方向的夹角求前向散射，并用同一空气透视表输运。Oklab 可用于黎明暖粉、日落金黄与蓝调的美术端点混色，散射仍在线性空间积分。[大气外观](../../world/weather/atmosphere/appearance.gdshaderinc) · [Oklab](https://bottosson.github.io/posts/oklab/)

## 远处不透明几何的空气透视

启用远场合成后使用独立的天空探针变体。半分辨率通道输出黑底，四分之一通道输出白底，Forward+ 将同一段原生体积雾应用到两张图。黑底读出近处散射，两者之差除以天空背景能量得到当前曝光下的原生雾透射。黑图匹配白图的采样网格后再求差，较高分辨率的黑图仍用于恢复灯雾散射。普通天空在 PostSky 云启用时也生成这对探针，供云边合成原生雾。[天空变体](../../world/weather/atmosphere/sky_probes.gdshader) · [探针合成](../../world/weather/atmosphere/opaque_aerial.gdshaderinc)

透明层之前，合成器对超过原生雾网格末端的不透明深度取样。先从全段空气透视中除去原生雾所覆盖的前段，再把远段的散射与透射按顺序放进已有近雾的线性颜色。硬件混合保持近雾散射，远空与场景色一起被近雾衰减。2× MSAA 按实际深度样本判断是否覆盖。局部雾网格内的几何和透明层继续走原生路径，天空仍由天空着色器和云合成器处理。物理合成接管普通场景距离雾时，关闭该环境的普通雾，保留原生体积雾。[合成回调](../../world/weather/atmosphere/MaritimeAerialPerspective.cs)

## 验证

```powershell
& .\tools\godot.ps1 --headless --import --build-solutions
& .\tools\godot.ps1 --fixed-fps 60 --resolution 256x144 --script res://tests/PhysicalAtmosphereTest.cs
& .\tools\godot.ps1 --fixed-fps 60 --resolution 320x180 --script res://tests/OpaqueAerialPerspectiveTest.cs
```

Godot 4.7.2 D3D12 Forward+ 定向测试通过。日间向阳和背日查找表红通道分别约 0.743、0.364，近、中、远三段透射率分别为 1.0000、0.5508、0.1909。地平线样条上几何日轮的中心、直径为 73、57 像素，折射后为 125、49 像素。覆盖查找表生成、日间向阳差异、透射率变化和恢复现有调色模式。该测试以低分辨率读回单项验证，整帧成本由集成验证记录。[定向测试](../../tests/PhysicalAtmosphereTest.cs)

远处不透明几何测试在关闭 MSAA 和 2× MSAA 时读回相同值。只有原生体积雾时，远卡的绿色散射为 0.2168，合上空气透视后仍为 0.2168。空气透视增加的蓝光被前景雾从 0.2212 衰减到 0.0919。近卡与天空验证保持原色，测试天空能量设为 1.7。[合成顺序测试](../../tests/OpaqueAerialPerspectiveTest.cs)
