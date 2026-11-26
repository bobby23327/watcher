# 灯塔屋檐的黑心白闪

从海上朝灯塔看，暴雨中的屋檐水幕有时只覆盖一个像素里的部分 MSAA 采样点。像素中心可能落在三角形外，着色器收到的下落比例就会超出顶点给定的 0 到 1。旧材质用这个比例计算粗糙度，边缘可以得到负粗糙度。将比例约束到设计区间后，水幕的粗糙度始终在 0.11 到 0.48 之间。[水幕材质](../../world/weather/rain_surfaces/runoff_curtain.gdshader) · [Direct3D 多重采样的插值规则](https://learn.microsoft.com/en-us/windows/win32/direct3d11/d3d10-graphics-programming-guide-rasterizer-stage-rules#multisample-anti-aliasing-rasterization-rules)

在同一机位、同一帧，仅恢复水幕的旧输入即可复现下表。场景颜色取自 GPU 的 HDR 缓冲，画面读数取自最终 SDR 截图。这个点在油画之前已经是 NaN，最终显示为黑心白晕。

| OpenWater，同一像素 (631, 137) | 旧水幕 | 修复后 |
| --- | --- | --- |
| 透明绘制前 | 有限 | 有限 |
| 透明绘制后、油画之前 | RGB 全为 NaN | RGB 全部有限 |
| 最终画面，中心 RGB | (1, 2, 4) | (73, 81, 92) |
| 最终画面，向右 4 像素 | (255, 254, 251) | (67, 76, 88) |

![相同机位、相同渲染帧的灯塔屋檐，左侧旧材质，右侧修复后](../media/msaa-eave-radiance.png)

另一次逐材质排查定位到不透明轮廓上的负色值。海鸥羽毛与林地叶片、松针使用顶点颜料，草皮侧缘使用覆盖和暴露权重。片元现在按各自的材质范围取值。原路线中，不透明阶段累计有 1,259 个像素帧至少一个颜色通道低于 −0.1，修复后为 0。

## 实机回归

Godot 4.7.2、Forward+、D3D12、GeForce RTX 4060。每组从灯室、岬角、门廊和外海各采 120 帧，同步移动视角、转动灯束，保留项目辉光和油画。三组均使用 SDR 窗口显示，检测的是显示映射前的 HDR 场景颜色。

| 分辨率 | MSAA | 透明绘制后 NaN 或 Inf | 不透明与透明阶段 RGB 任一通道低于 −0.1 |
| --- | --- | --- | --- |
| 1280 × 720 | 2× | 0 | 0 |
| 1280 × 720 | 4× | 0 | 0 |
| 1920 × 1080 | 2× | 0 | 0 |

以下命令运行 720p 2× 的四机位回归。测试在两个绘制阶段扫描全屏，按异常像素计数。恢复水幕与羽毛的旧取值后，这个测试会在不透明阶段检出负色值，并在透明阶段检出一个非有限像素。[回归测试](../../tests/MsaaEdgeRadiance.gd)

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1280x720 --fixed-fps 60 --audio-driver Dummy --script res://tests/MsaaEdgeRadiance.gd
```
