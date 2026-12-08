# 渲染链路

Forward+ 先绘制不透明几何与天空，再分阶段合成大气、透明物和相机介质效果。场景经过油画与显示处理后，叠加水线、湿膜和界面。

| 要改的画面 | 实现与验证 |
| --- | --- |
| 表面厚涂、屏幕油画、色调映射、暗部颗粒、模型边缘白闪 | [厚涂、油画与显示](guides/oil-paint.md) |
| 太阳与月亮、体积云、云影和海面天空倒影 | [天气与云](weather-and-volumetric-clouds.md) · [云渲染](guides/cloud-rendering.md) |
| 主灯投影、近雾、公里级远束、局部反弹光 | [灯塔与体积光](guides/lighting.md) |
| 海面、碎浪、泡沫、反射、浅水折射与潮池 | [海面、海岸与潮池](guides/coast.md) |
| 近中远雨、拍岸飞沫、半浸没和镜片湿膜 | [风雨、飞沫与镜头](guides/storm-effects.md) |
| 场景几何、材质接地、植被与道具 | [岛体与资产](guides/assets.md) |

## 绘制顺序

```mermaid
flowchart TD
    R["反射视口、云影缓存与局部体积雾"] -.-> A["不透明几何与天空（HDR 颜色与深度）"]
    A --> B["PostSky（可选太阳接触阴影、大气透视、体积云与远雨）"]
    B --> C["原生透明几何"]
    C --> D{"PostTransparent"}
    D -->|空气| E["半分辨率飞沫（启用时）"]
    E --> F["灯塔远光散射（启用时）"]
    D -->|水下| G["水下光学"]
    F --> H["油画合成"]
    G --> H
    H -->|空气| I["灯芯与光晕（远光启用时）"]
    I --> J["景深、辉光、色调映射与颜色校正"]
    H -->|水下| J
    J --> K["Canvas 层（-2 至 100，见下表）"]
```

1. `IslandVisit` 装配站点和相机合成器。F5 从加载场景进入正式巡视，Debug 控制台复用当前岛和相机合成器。设置预览在开启期间使用独立 `SubViewport` 共享世界和合成器。[场景](../game/island_visit.tscn) · [设置预览](../game/settings/LighthousePreview.cs)
2. Forward+ 绘制不透明几何与天空后，按启用状态在 `PostSky` 处理太阳接触阴影、大气透视、体积云和远雨，再绘制原生透明物。局部岸雾密度交给原生体积雾受光并沿相机深度积分，随场景几何、阴影、海面和透明物进入 HDR 场景颜色。玩家默认镜头 FOV 74°、近裁面 0.06 m、远裁面 2,400 m。调试预设镜头的远裁面为 8,000 m。[合成器装配](../world/weather/MaritimeLight.cs) · [云合成器](../world/weather/cloud_rendering/CloudRenderEffect.cs) · [玩家场景](../game/player.tscn) · [调试镜头](../game/debug/camera/DebugCamera.cs) · [岸雾](guides/storm-effects.md#拍岸飞沫与浪尖飞沫)
3. 空气视图在原生透明阶段绘制近景浪冠、水核和碎滴。半分辨率飞沫模式在 `PostTransparent` 按主场景深度叠入水帘与柔边。随后灯塔远光散射按深度上采样到 HDR 场景，实体灯室流送前从常驻灯口积分。油画取样已加入远光的场景颜色，写回时再叠加亚像素灯芯、柔光晕与星芒。水下视图在透明绘制后用 HDR 颜色和深度做 RGB 吸收与散射，再交给油画。两条路径随后由引擎处理景深、辉光、色调映射和颜色校正。[飞沫合成](../world/weather/shore_impact/ShoreSprayHalfView.cs) · [远光上采样](../world/lighthouse/offshore_composite.glsl) · [水下合成器](../world/weather/submersion/UnderwaterOpticsEffect.cs) · [油画合成器](../world/materials/oil_paint/OilPaintEffect.cs)

### CanvasLayer 栈

正式玩家视图从低到高按下表绘制。半浸没时在水线层合并空气与水下画面。稳定全潜时水下相机直接绘制到主视口，水线层暂停合成。[水线分层](../world/weather/submersion/submersion.tscn) · [会话合成](../game/Main.Presentation.cs)

| 层 | 内容 |
| ---: | --- |
| `-2` | 水线 |
| `-1` | 暗部颗粒 |
| `0` | 离水湿膜 |
| `1` | 风雨镜头 |
| `2` | 冻结雾化帧与望远镜视图 |
| `3` | 胸挂及航行提示 |
| `4` | 环境声音字幕与值班簿墨底 |
| `5` | 焦点堆栈、操作上下文、目标、剧情字幕、侧通知、值班簿内容与尾声、暂停墨底 |
| `6` | 暂停控件 |
| `7` | 受伤、生命徽标与闭眼睁眼 |
| `8` | 设置墨底与检查光标 |
| `9` | 设置控件及预览 |
| `30` | 全局模态 |
| `100` | 开场遮罩与首次启动卡 |

## 新增光效的合成顺序

新增光效先把场景照明、反射和空气散射合成到线性 HDR 颜色，再由油画取样并计算色块和笔触。独立的 `PostTransparent` 场景光通道排在 `OilPaintEffect` 前。需要保留峰值的灯芯和需要柔和过渡的镜头光晕在油画之后、色调映射之前合成。用固定机位和光源相位对照，确认场景光的笔触、灯芯峰值和光晕过渡。[灯塔与体积光](guides/lighting.md)

工作艇掌舵航行时，玩家镜头关闭远景景深，以分辨海上的远岛和灯塔。查看驾驶台时使用原有的仪表对焦，离舵后恢复岸上镜头属性。海雾继续按天气和距离衰减。[实机对照](tasks/coastal-light-ab-2026-12-03.md)

## 港湾与旧岛的图元预算

[CoastGeometryBudget](../tests/CoastGeometryBudget.cs) 使用正式巡视场景的航行流送。在 1080p Forward+ 下，以固定机位分别采样 WATCH 港湾、旧岛泊位、步道、桥、灯塔、副岛及海上视角。每处稳定后记录连续 30 帧，逐帧检查全局图元不超过 500,000、绘制调用不超过 500，并保存主视口可见与阴影计数、节点数及 SDR 截图。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 --audio-driver Dummy --fixed-fps 60 --script res://tests/CoastGeometryBudget.cs '--' --output=res://.godot/coast-budget
```

用 `--squall` 或 `--night` 查看冻结的暴雨或夜间工况。对比旧提交时用 `--report-only` 导出超预算样本。此夹具记录固定机位的提交峰值，航行过程和墙钟帧时另见[航行性能复测](guides/voyage.md#release-性能复测与回放参数)。

## 画质设置

正式巡视释放鼠标后打开设置。选择画质预设或单项参数后，点击「试用画质」整批刷新。保存提交草稿，放弃回退已试用的画质。窗口模式与尺寸切换后有 15 秒确认窗口，确认时单独回写窗口配置，超时回退。VSync 和帧率上限随普通设置保存。D3D12 隐藏 VSync 的 `Adaptive` 选项，读写配置时将旧 `Adaptive` 值迁为 `Enabled`。[画质设置](../game/settings/QualitySettingsPage.cs) · [窗口确认](../game/settings/SettingsPanel.Dialogs.cs) · [显示设置](../game/settings/DisplaySettingsPage.cs) · [持久化](../game/settings/SettingsStorage.cs)

Debug 渲染页通过「保存此组」把油画参数存到本机。下次进入巡视时自动加载。[油画预设](guides/oil-paint.md#油画预设)

| 画质预设 | 3D 内部比例 | MSAA | 太阳软阴影 | 雾网格 | 拍岸飞沫 | SSAO | 空气 SSR | 灯塔远光 |
| --- | ---: | --- | --- | --- | --- | --- | --- | --- |
| 性能 | 75% | 关 | `SoftLow` | 32×32 | 半分辨率 | `Medium` | 开 | `High` |
| 平衡（默认） | 85% | 2× | `SoftUltra` | 64×64 | 半分辨率 | `Medium` | 开 | `High` |
| 品质 | 100% | 2× | `SoftUltra` | 64×64 | 全分辨率 | `Medium` | 开 | `High` |

单项组合不匹配预设时显示「自定义」。预设定义同时用于发行回放。[预设定义](../game/settings/RenderQuality.cs) · [发行回放](guides/voyage.md#release-性能复测与回放参数)

「画质 → 日光阴影过滤 → 性能（固定半径）」是独立的阴影选项。太阳角径设为 0°，模糊系数为 2，固定半径 PCF 使用 `SoftHigh` 方向阴影采样和 4096² 图集，以减轻太阳转动时的边缘跳动。远离遮挡物的投影会更硬，潮洞的局部日光亮斑也会改变。选择其他阴影选项或取消预览时，设置重新应用对应的太阳角径和模糊参数。旧配置沿用保存的阴影档位。[太阳阴影](guides/lighting.md#灯源与光学职责) · [设置回归](../tests/PatrolSettingsTest.cs)

### 海墨界面与画质预览

按下暂停键立即冻结模拟。等待一次无提示的完整世界帧，在 GPU 将其锁存为线性颜色并运行两趟雾化，再由会话挂起主视口 3D。抓帧失败时回收本次分配并用海墨背景打开暂停菜单。设置与值班簿沿用暂停背景。主视口和水线共享挂起所有权，进入调试或恢复巡视时释放会话的请求。[GPU 锁存](../game/ui/PauseFrameCapture.cs) · [3D 绘制暂停](../world/Viewport3DSuspension.cs)

独立灯塔预览在打开时从站点锚点取景。峰顶分区尚未载入时，预览请求该分区，巡视模拟保持暂停。峰顶就绪、窗口、输出模式或画质变化触发重绘，尺寸上限为 960×540，每次最多连续绘制 8 帧并保留最后一帧。关闭预览后停止绘制，视口缩回 2×2。菜单的海墨可继续流动，设置项和预览内容留在稳定的画面平面。对照验收分别记录冻结捕获、UI 合成和独立预览。[预览视口](../game/settings/LighthousePreview.cs) · [GPU 捕获回归](../tests/PauseFrameCaptureTest.cs)

模态弹窗、暂停浮卡、设置双岛、值班簿、首次启动卡、交互提示与侧边通知共用程序化深海墨迹。墨迹由圆角书法轮廓、2D Simplex 双层域扭曲 `fbm3 + fbm5`、冷压纸纹、毛细回渗暗线和飞溅墨滴构成。模态弹窗以 `easeOutQuart` 展开 1.35 s，以 `easeInQuart` 消散 0.65 s，内容错峰显现。默认色为 `Abyssal`，危机确认为 `Crimson`。[深海动态墨迹弹窗](../game/ui/liquid_modal/README.md) · [墨迹引擎](../game/ui/ink/InkModalController.cs)

对白和无线电字幕使用带描边与轻投影的底部文字。任务、提示与值班簿新记录从右上侧滑入。对白或剧情字幕活跃时，新侧条进入队列。对白刚开始时，已露出不超过 0.05 s 的侧条退回队首，露出超过 0.05 s 的侧条继续计时。对白和字幕均结束后，空闲的侧条通道等待 0.4 s 再显示待发通知。任务条显示 9.6 s，提示和记录条各显示 7.6 s。[通知队列](../game/ui/story/NarrativeOverlay.cs)

墨迹质量跟随画质预设。暂停与设置通过独立的墨底 `CanvasLayer` 异步消散，墨迹风向风势取自巡视实时事件，无障碍偏好控制墨色浓度、字号、减弱动态及闪光减弱。开场并行准备中英文字形，D3D12 在开场遮罩下于根视口预绘 `frost_ink_modal`、`frost_ink_aperture`、`pause_scene` 与正式弹窗。[D3D12 烘焙自检](guides/d3d12-shader-baking.md)

界面合成用专用视口配对测量。空闲 Canvas 保持 0 次绘制与 0 个 `_Process` 回调，测量使用正式控件、程序化着色器与值班簿详情。冻结帧复制、两趟雾化和独立 3D 预览分别计时。[界面预算用例](../tests/SeaInkBudget.cs)

在 RTX 4060 Laptop 上以 D3D12、1920×1080、2× MSAA、HDR 2D 配对测量，全部 10 项工况通过预算门禁：微交互与纯文字底部字幕 `+0.0133 ms`（预算 `0.45 ms`）、右上侧边任务/记录通知 `+0.0947 ms`（预算 `0.55 ms`）、暂停浮卡 `+0.3659 ms`、设置双岛 `+0.7041–0.7091 ms`（预算 `1.60 ms`）、操作页叠加三抉择模态弹窗 `+0.6638 ms`（预算 `0.85 ms`）、值班簿详情 `+0.6947 ms`（预算 `1.60 ms`），空闲 Canvas 恒为 `0–0` 绘制。

独立运行的实景灯塔 3D 预览（747×420）采样 64 帧，GPU P50/P95/P99 为 `5.2183/6.4584/7.4383 ms`。2560×1440 暂停捕获夹具各采样 40 次，帧复制 GPU P50/P95/P99 为 `0.1618/0.1935/1.0148 ms`，双趟雾化为 `0.6226/1.3804/1.4633 ms`。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 2560x1440 --script res://tests/PauseFrameCaptureTest.cs '--' --measure
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 --audio-driver Dummy --script res://tests/SeaInkPatrolTest.cs '--' --measure-preview
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 960x540 --audio-driver Dummy --fixed-fps 60 --script res://tests/SeaInkPatrolTest.cs '--' --storm-night --capture
```

## 视觉分层排查速查

| 想区分的现象 | 快速排查手段 |
| --- | --- |
| 厚涂材质 vs 屏幕油画 vs 显示层 | 在控制台将环境倍率设为 `0×` 固定日照。`F3` 调参面板用分屏看原画与油画边界，`F4` 瞬时关闭全屏油画看材质本身与后续色调映射，在渲染页切换 Rec.709 灰阶核对明度。[油画回归](guides/oil-paint.md#回归) |
| 近雾 vs 远光锥 vs 反弹光 vs 积水倒影 | 灯室南门侧望窗框看近场体积影，外海低机位看公里级远光锥，黄昏到副岛仪器区外平台看画外灯口在积水中的倒影，近崖看直接阴影区的体素反弹暖光。固定灯塔相位后切电源与滤色对照。[灯塔回归](guides/lighting.md#回归) |
| 云影 vs 天空反射 vs 浅水折射与潮池 | 固定日间时刻对照塔墙、崖面与海面的同一云影；沙湾退涨时用正面与掠射两角度比较同波相的水线、浅水焦散、湿砂和泡沫。[海岸回归](guides/coast.md#回归) · [云回归](guides/cloud-rendering.md#回归) |

复测与对照帧必须记录：**运行场景、观察相机、窗口及内部 3D 尺寸、MSAA、飞沫模式、天气过程或预设与种子、太阳时、环境倍率、波相、灯塔相位、HDR/SDR 输出状态**。像素回归用固定步进，玩家帧率对照用墙钟，完整方法见[构建与验证](validation.md)和[性能复测](guides/performance.md)。
