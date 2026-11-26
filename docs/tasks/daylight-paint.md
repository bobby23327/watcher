# 昼夜光照的油画保光与显示模式

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 油画与显示子任务 |
| 分支与起始提交 | `codex/daylight-paint`、`773760e` |
| 可写范围 | `world/materials/oil_paint`、显示曲线、定向回归和本记录 |
| 依赖 | 灯光负责发布太阳高度，场景组装负责选择显示和油画模式 |

## 模式与画面

- `OilPaintEffect.FinishMode.Classic` 保留原合成。切到 `Maritime` 时，按相邻像素的相对亮度和深度连续性回填细小亮纹，保留高频水光和星点。输入是已经照亮的 HDR 场景，窄亮纹也可能来自发光材质或细泡沫。
- 可另外启用 `OilPaintEffect.ProtectOpaqueSpecular`，从 Forward+ 不透明通道读取真实镜面贡献。此项会请求额外的渲染附件和镜面合并。透明阶段沿用细节估计，透明物重叠时镜面缓冲仍描述不透明背景。[Godot 合成器接口](https://docs.godotengine.org/en/4.7/classes/class_compositoreffect.html#class-compositoreffect-property-needs-separate-specular)
- `Maritime` 的材质笔触按世界位置和深度估计的表面朝向铺设。天空按世界视线方向铺设。以相邻重建点的间距估算纹理细节级别，远景自然减弱。画布表面纹理锚定到场景坐标，笔刷对轮廓的跟随仍取自当前帧。
- `MaritimeGlaze` 增加三波段 Kubelka–Munk 颜料近似。在笔触层混合底色与冷暖颜料，然后恢复原明度。参数复用并置色差，光照、空气透射和高光保留各有计算路径。
- 夜色适应按太阳高度从 −4° 到 −15° 淡入，只轻微改变暗处的线性 RGB。黑色保持为黑。亮色信号和灯塔远光保持原色，后者在夜色适应之后加入。在分屏中，同帧的两侧使用一致的夜色权重。
- `MaritimeDisplayMode.SharedAgx` 让 SDR、HDR 都使用 AgX，并关闭限定于 SDR 的原生调色 LUT。可配合前述场景线性颜料模式使用。峰值亮度与输出编码由引擎按显示设备处理。`Legacy` 仍使用场景原 SDR 曲线和 HDR AgX。[Godot 显示环境](https://docs.godotengine.org/en/4.7/classes/class_environment.html#class-environment-property-adjustment-color-correction)

## 验收与交接

由 `MaritimeLight` 每帧向现有合成器发布太阳高度正弦。油画模式与显示模式为显式选择，旧存档可继续沿用原模式。下列夹具使用线性浮点视口检查暗红、暗青、黑位、亮琥珀和窄亮纹，并核对两条显示分支的状态及返回旧曲线的行为。

```powershell
& .\tools\godot.ps1 --headless --import --build-solutions
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/DaylightPaint.cs
```

RTX 4060、Godot 4.7.2、D3D12 Forward+ 实跑通过。窄亮纹相对原图的最大线性通道差从 0.4627 降至 0.0000。开启 2× MSAA 后，真正的镜面色卡从 0.4995 降至 0.0002，原生镜面附件合并前后的通道差为 0.0002。夜色检查覆盖暗红、暗青、白天还原及灯色与黑位保护。

真实 HDR 屏幕上的峰值亮度与正式巡视视口的 GPU 开销需要独立复测。
