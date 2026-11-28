# 随物体受光的海岸油画材质

以 `ae43062` 的普通巡视场景为基线，使用港内石拱、海上望岛、工作艇驾驶位和东侧夕照四个机位，对照已选定的手绘概念。目标是镜头移动时笔触留在物体上，改变岛时或局部灯光时，受光面、背光面和高光随之变化。[四机位概念图](../art-direction/painted-coast/comparison.jpg)

## 实机对照

左列是基线，右列是同天气、岛时和机位的运行结果。驾驶位捕获真实玩家的双手和工作的测向仪。石拱内侧的冷暖来自太阳入射方向、实际云透射和天光颜色，洞穴内收到的光量受地形天空可见度限制。塔墙、甲板、船漆、舵轮和手套保留各自的材质响应。[同机位对照](../art-direction/painted-coast/runtime-comparison.jpg) · [晨午暮与暴雨](../art-direction/painted-coast/runtime-weather.jpg)

关闭全屏油画，在正午把相机横移 7 m，又让船、玩家和相机一同移动 11 m。独立的固定港口镜头将岛时从 08:30 推到 16:39，连续记录 72 帧。关油画画面仍有笔触、明暗转折和随时间移动的阴影。[移动机位对照](../art-direction/painted-coast/runtime-materials.jpg) · [日轨实机动图](../art-direction/painted-coast/light-sweep.webp)

## 通用模型与原有材质

通用笔触在模型表面的局部空间或蒙皮 UV 中生成。两档笔面改变色彩和表面法线，随它们在画面里所占的大小进行平滑过滤。普通漫反射使用连续过渡的明暗色阶，金属和湿漆的高光继续由粗糙度、视线和光向计算。单独运行测试场景会从标准入口加载新模型，可以观察转动物件、调转日光和打开侧面点光源的结果。[通用材质指南](../guides/oil-paint.md) · [测试场景](../../tests/ModelPaintAcceptance.tscn)

![默认材质、上釉金属口瓶、陶器与实例石块在不同光源下的实机对照](../art-direction/painted-coast/generic-models.jpg)

在 RTX 4060 Laptop、D3D12、960×540 下，同一只轴对称釉瓶转过 90°，瓶身区域的平均 RGB 变化由原生材质的 0.000005 变为 0.01284。把物件、相机和光源一起平移，测得同一位置误差为 0。左右互换的方向光会反转球面两侧的明暗。切换至暖色点光源时，陶器采样区平均 RGB 变化为 0.333（各通道量程 0–1）。样品另覆盖运行时改色、切换法线贴图、空材质槽、多材质 glTF 与实例网格。

船和人物与站点共用云影缓存。登艇重挂、移动和装备入树时随所属巡视场景绑定。甲板的积水和云影更新同一份船实例材质。原有面积光、天空反射、绘制顺序和后续显示处理继续使用工程的渲染链路。[云影范围](../../world/weather/SeaCloudShadows.cs) · [甲板湿膜](../../game/voyage/VoyageRuntime.BoatEffects.cs)

正午实机中，拱洞左侧岩舌下方的 21×21 像素样本从 RGB (55, 65, 69) 变为 (18, 66, 88)，概念图同位置为 (14, 78, 102)。此前在岩面上放大高度微分产生的点阵已移除。晴天云隙、迎光云冠与云底来自同一三维密度场，部分远云边缘仍比概念图柔。独立的 1080p 慢转回放中，最终云形的局部对比和帧间色差都高于旧云形，不能仅凭静帧判断运动摩尔纹已消失。

在相同基线和集成版本中，完整 `RainSurfacePatrol` 均在干水池倒影断言处失败，完整 `KeeperDeviceControlsTest` 均在站点设备数量断言处失败。驾驶子用例、真实登艇握持与读数、船壳湿线、积水、云影与洞内天空可见度各自在独立回归中验证。

## 复拍

在 Windows 工作区先编译并导入。两次海岸/船舶捕获各生成 8 张和 4 张 1280×720 SDR 图，输出到 `.godot/painted-form/before` 或 `after`。用同一版测试脚本运行基线，生成基线时传 `before`。[实机夹具](../../tests/PaintedFormReferences.gd) · [日轨夹具](../../tests/PaintedFormLightSweep.gd)

```powershell
$render = @('--rendering-driver','d3d12','--audio-driver','Dummy','--disable-vsync','--fixed-fps','60','--resolution','1280x720')
& .\tools\godot.ps1 @render --script res://tests/PaintedFormReferences.gd '--' after coast
& .\tools\godot.ps1 @render --script res://tests/PaintedFormReferences.gd '--' after boat
& .\tools\godot.ps1 @render --script res://tests/PaintedFormLightSweep.gd
& .\tools\godot.ps1 @render res://tests/ModelPaintAcceptance.tscn
```
