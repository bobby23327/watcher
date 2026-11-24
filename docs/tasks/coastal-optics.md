# 沿岸水下光学

| 派工项 | 约定 |
| --- | --- |
| 负责人 | coastal-optics |
| 分支与起始提交 | codex/coastal-optics，b647a5d |
| 可写范围 | world/weather/submersion/、ocean.gdshader 的岸线与背面接点、本记录 |
| 依赖 | WatchStation.sea_height_at 提供实际浪高。协调者装配 Submersion，海滨及副岛负责人提供水线。 |

## 目标与验收

在全岛运行相机入水和出水、切换相机与移除组件，检查原相机环境及降水可见性恢复。深水的对比与可视距离随深度衰减。斜视与仰视能看见动态浪底，天气切换可在水下进行。复核南滩与副岛岸沫。

## 接入与验证

- 将 `res://world/weather/submersion/submersion.tscn` 实例化为 `WatchStation/Submersion`。玩法可读取 `is_submerged`、非负米数 `depth_below_surface`，或订阅 `immersion_changed(submerged)`。海面两侧各留 6 厘米迟滞，可在检查器调节。
- `continental_shelf.tres` 可调整浅水/深水能见度、过渡深度和散射色。组件使用当前眼点的实际浪高。主相机保留自己的环境覆盖，水下相机读取该环境的实时照明。水下观察时第 19 渲染层临时用于排除雨、反重力雨和飞沫。切换相机、出水和释放组件均恢复主视图绘制和粒子节点原图层。
- `coastal_optics.gdshaderinc` 提供副岛实测形状、沙湾水线折线和采用水气临界角的浪底着色。沙湾水线与海床碰撞采点对齐，在 X = −10 米时其 Z = 34.75 米。
- Godot 4.7.2 的 D3D12 Forward+ 整岛实拍验证沙湾岸涌、浅海锚环、海床/藻丛与仰视浪底。探针在两台相机间切换、重复入水、换天气并释放模块，环境、图层和状态检查零失败。水深 3.79 与 23.26 米时取到的雾密度分别为 0.059 和 0.092。仓库 `tests/StationSmoke.cs` 无界面运行零失败。

## 穿越水线的声音与镜头

同一镜头连续穿过波面时，`CoastalSubmersion.SurfaceCrossed` 发布入水方向与强度。潜入强度取自眼点相对波面的速度，出水挂水量取决于浸没时间和深度。导览瞬移或重新放置玩家镜头时调用 `CameraRelocated`，让下一次采样重新确定镜头所在介质。

- **半浸没。** 镜头贴到浪面时，从近裁剪面的四角取样。取样使用 FFT 和近岸波位移后的海面网格三角形。水线随浪坡、镜头俯仰和侧倾移动。水上部分保留实时天空、岸景和降水，水下部分独立渲染海床、浪底和随天气变化的水雾。两侧在贴近镜头的水膜内渐变，失焦只沿水线法向作用于附近的景物轮廓，过渡宽度随画面高度缩放。眼点的 6 厘米迟滞继续控制穿水信号。[双视图](../../world/weather/submersion/WaterlineView.cs) · [水线合成](../../world/weather/submersion/waterline_view.gdshader)
- **入水。** 下潜带动镜头周围短暂折射，并卷入两档大小的气泡。气泡沿世界向上方向在画面中的投影运动。掠过小浪时气泡更稀、消散更快，快速下潜时冲击最长约 0.82 秒。出水时水膜先从中央打开，底边和两侧的挂珠、细流随后排干。
- **水线扫过镜头。** 入水、出水和波浪越过静止镜头时，刚被水线扫过的区域短暂失焦，约 0.22 秒恢复。静止的水线保留柔边，镜头瞬移会清除残留。镜头材质复用已有的场景拷贝，96 × 54 的单通道贴图只在有新区段被扫过时上传。
- **水线厚度。** 湿镜头材质的 `meniscus_width_heights` 按画面高度调节弯月面的厚度，默认 0.008。沿浪面的局部法线，水膜从空气侧透明过渡到水侧的青绿色暗部，再渐隐到水下实景。暗部随镜头侧倾和波面转动。
- **浪底与水下开销。** 掠射方向进入全反射区时，浪底颜色随海床底质、光在水中的行程和环境光变化。水下相机保留海床、波纹和镜头笔触，仅水面正面计算接触白沫。水下远裁剪面取水雾将对比度衰减至千分之一的距离。
- **穿水时的渲染预算。** 水下目标按主视图线性尺寸的 75% 绘制，低渲染比例继续生效，总量上限为 1280 × 720 像素。水下视图使用 FXAA，局部光源阴影图集上限为 1024。首次使用前后台绘制一帧，完全离水后停止绘制并保留缓冲。再次穿水直接复用，分辨率变化时按新预算调整。
- 使用图形版 Godot 运行 `godot --path . --fixed-fps 60 --disable-vsync --script res://tests/WaterlinePerformance.gd` 可复测帧耗时。基准使用正式玩家入口，固定海况并单独移动镜头，分别记录首次入水、半浸没、水下静止、转身、出水和重复穿越时的首帧、中位数、P95 和最大耗时。默认使用现有显示配置。追加 `-- --reference` 可在本次进程切换为统一窗口和渲染比例，追加 `-- --live-sea` 可让海浪和天气正常运行。以日志输出的实际渲染尺寸对照结果。
- 在 RTX 4060 Laptop GPU 上，以 4552 × 2560、1.25 倍主渲染比例和 4× MSAA 复测，启用局部模糊后，固定海况下首次入水帧由 3085 ms 降至 25 ms。加入水线颜色渐变后的动态风浪测试中，水下静止、转身和半浸没的中位帧耗时分别为 11.4、10.6 和 34.3 ms，同次水上为 32.7 ms，连续穿水的 P95 为 32.3 ms。
- **往返首帧。** 玩家和导览保留原有的天空与体积雾。完全浸没时主视图暂停 3D 绘制，海雾需要刷新时只向主视口提交当前相机可见的灯光和雾体。水下相机独立绘制海床与远景散射色。图形回归比较初次露出天空、完全出水及再次快速出水时的首帧和同机位稳定帧，同时检查反方向入水有无白闪。[水线视图](../../world/weather/submersion/WaterlineView.cs) · [逐帧回归](../../tests/WetLensRender.cs)
- 使用下方图形回归的 `--capture` 参数可对照两组同机位实拍。`.godot/wet-lens-exit-first.png` 和 `.godot/wet-lens-exit-settled.png` 对比出水瞬间与随后稳定的天空。`.godot/wet-lens-contact.png` 和 `.godot/wet-lens-refocused.png` 对比水线掠过与 0.24 秒后复焦的海床。
- 在 `Submersion/WetLens` 调整 `HoldSeconds` 和 `DrySeconds`。充分浸没后，默认出水挂水 1.4 秒，接着用 4.2 秒渐隐。弯曲的水流沿两侧缓缓下行，支流汇入主流，沿途的小珠被带走。中心椭圆视区的水滴稀疏。材质参数 `dispersion_pixels` 控制湿边的轻微色散，默认 0.65 像素。短暂掠过浪尖会缩短挂水时间。镜头层位于底片颗粒和导览界面之间。[镜头场景](../../world/weather/submersion/submersion.tscn) · [折射着色器](../../world/weather/submersion/wet_lens.gdshader)
- 环境声在每个站点独立的音频总线上随潜深降低截止频率。风与岸浪另有音量衰减，浮标钟与柴油机保留空间定位。耳边的低频水流、气泡和两种穿水声各自混音。水流底声使用可循环音轨。[水下混音](../../world/soundscape/ImmersionAudio.cs) · [音源生成脚本](../../world/soundscape/source/render_audio.mjs)
- 运行 `tests/CoastalTraversal.cs` 检查实际潜水、上岸时的滤波与挂水状态。图形回归命令为 `godot --path . --fixed-fps 60 --script res://tests/WetLensRender.cs`。它先在实景比较主镜头和双视图合成的像素，再在固定背景上核对入水气泡、水流运动、中心可读性、湿边色散和完全干燥，并复核重复潜水与切换机位。追加 `-- --capture` 会在 `.godot/` 保存 `wet-lens-contact.png`、`wet-lens-plunge.png`、`wet-lens-submerged.png`、`wet-lens-emerge.png`、`wet-lens-runoff.png` 五张实景及挂水对照帧。加入 `--sequence` 可在 `.godot/wet-lens-frames/` 中取得六秒逐帧预览。
