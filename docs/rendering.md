# 渲染链路

场景先绘制环境、实体材质、透明物和光照，再做油画及显示处理，最后叠加水线、湿膜和界面。按现象打开对应专题。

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
    A["岛时、天气过程与灯塔转子"] --> B["反射视口与云影缓存"]
    A --> C["PostSky：体积云、远雨与天空"]
    A --> I["岸雾密度 Compute → Forward+ Froxel"]
    B --> D["三维不透明与透明场景（HDR 颜色与深度）"]
    C --> D
    I --> D
    E["表面厚涂与场景材质"] --> D
    D --> F["PostTransparent：飞沫或水下光学 → 远光散射 → 油画 → 灯芯与光晕"]
    F --> G["景深、辉光、色调映射与颜色校正"]
    G --> H["Canvas 层：-2 水线 / -1 暗部颗粒 / 0 离水湿膜 / 1 风雨镜头 / 2 暂停 / 8 设置"]
```

1. `IslandVisit` 装配站点和相机合成器。F5 从加载场景进入正式巡视，Debug 控制台复用当前岛和相机合成器。设置预览在开启期间使用独立 `SubViewport` 共享世界和合成器。[场景](../game/island_visit.tscn) · [设置预览](../game/settings/LighthousePreview.cs)
2. Forward+ 在 `PostSky` 合成可见云和远雨。局部岸雾密度交给原生体积雾受光并沿相机深度积分，随场景几何、阴影、海面和透明物进入 HDR 场景颜色。玩家默认镜头 FOV 74°、近裁面 0.06 m，玩家和调试镜头的远裁面为 8,000 m。[玩家场景](../game/player.tscn) · [云合成器](../world/weather/cloud_rendering/CloudRenderEffect.cs) · [岸雾](guides/storm-effects.md#拍岸飞沫与浪尖飞沫)
3. 空气视图在原生透明阶段绘制近景浪冠、水核和碎滴。若选择半分辨率，`PostTransparent` 按主场景深度叠入低分辨率水帘与柔边。灯塔远光在实体灯室流送前从常驻灯口积分，散射按深度上采样到 HDR 场景，再参与油画。亚像素灯芯、柔光晕与星芒在油画写回时加入。水下视图先用 HDR 颜色和深度做 RGB 吸收与散射，再进行油画合成。随后由引擎处理远焦、辉光、色调映射和颜色校正。[飞沫合成](../world/weather/shore_impact/ShoreSprayHalfView.cs) · [远光上采样](../world/lighthouse/offshore_composite.glsl) · [水下合成器](../world/weather/submersion/UnderwaterOpticsEffect.cs) · [油画合成器](../world/materials/oil_paint/OilPaintEffect.cs)
4. Canvas 层按水线 −2、暗部颗粒 −1、离水湿膜 0、风雨镜头 1、暂停 2、设置 8 绘制。半浸没在水线层合并两侧，稳定全潜显示独立的全分辨率水下目标，主视口保留空气雾缓冲。[水线分层](../world/weather/submersion/submersion.tscn) · [视口切换](../world/weather/submersion/WaterlineView.cs)

## 新增光效的合成顺序

新增光效先把场景照明、反射和空气散射合成到线性 HDR 颜色，再由油画取样并计算色块和笔触。独立的 `PostTransparent` 场景光通道排在 `OilPaintEffect` 前。需要保留峰值的灯芯和需要柔和过渡的镜头光晕在油画之后、色调映射之前合成。用固定机位和光源相位对照，确认场景光的笔触、灯芯峰值和光晕过渡。[灯塔与体积光](guides/lighting.md)

## 画质设置

正式巡视释放鼠标后打开设置。画质项包括 3D 渲染比例、抗锯齿、太阳软阴影、SSAO、雾网格、拍岸飞沫分辨率和灯塔远光。雾网格横向尺寸及深度层分别有 32、64、96、128 档，环境的雾视距独立配置。窗口模式、VSync 和帧率上限也写入 `user://settings.cfg`。[画质设置](../game/settings/QualitySettingsPage.cs) · [窗口设置](../game/settings/DisplaySettingsPage.cs) · [持久化](../game/settings/SettingsPanel.cs)

设置的不透明底板覆盖整个主视口时，主视口继续绘制界面并暂停 3D 绘制。独立预览按面板的实际像素尺寸实时绘制，并跟随所选画质。设置和水下覆盖分别持有 3D 暂停请求，最后一个请求结束时恢复原状态。[设置面板](../game/settings/SettingsPanel.cs) · [3D 绘制暂停](../world/Viewport3DSuspension.cs)

## 视觉分层排查速查

| 想区分的现象 | 快速排查手段 |
| --- | --- |
| 厚涂材质 vs 屏幕油画 vs 显示层 | 在控制台将环境倍率设为 `0×` 固定日照。`F3` 调参面板用分屏看原画与油画边界，`F4` 瞬时关闭全屏油画看材质本身与后续色调映射，`F2` 切 Rec.709 灰阶核对明度。[油画回归](guides/oil-paint.md#回归) |
| 近雾 vs 远光锥 vs 反弹光 vs 积水倒影 | 灯室南门侧望窗框看近场体积影，外海低机位看公里级远光锥，黄昏上副岛桥头看画外灯口在积水中的倒影，近崖看直接阴影区的体素反弹暖光；固定灯塔相位后切电源与滤色对照。[灯塔回归](guides/lighting.md#回归) |
| 云影 vs 天空反射 vs 浅水折射与潮池 | 固定日间时刻对照塔墙、崖面与海面的同一云影；沙湾退涨时用正面与掠射两角度比较同波相的水线、浅水焦散、湿砂和泡沫。[海岸回归](guides/coast.md#回归) · [云回归](guides/cloud-rendering.md#回归) |

复测与对照帧必须记录：**运行场景、观察相机、窗口及内部 3D 尺寸、MSAA、飞沫模式、天气过程或预设与种子、太阳时、环境倍率、波相、灯塔相位、HDR/SDR 输出状态**。像素回归用固定步进，玩家帧率对照用墙钟，完整方法见[构建与验证](validation.md)和[性能复测](guides/performance.md)。
