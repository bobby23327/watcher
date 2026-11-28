# 暴雨灯塔远光

从离塔约 1.45 km 的海上低机位拍摄改动前实景。ImageGen 用实景参考海上视距、风雨和冷色基调，自由设计云幕、海岸剪影和构图。概念目标是让亮芯照出前后叠置的雨幕，暖色反光沿许多独立浪面延伸。[生成时的实景参考](reference.png)

![ImageGen 绘制的暴雨灯塔概念](concept.png)

## 同机位实机

两组分别固定斜侧和近轴海面机位，分别离塔约 1.49 km 和 1.39 km。测试用 Godot 4.7.2 Forward+ D3D12、1600×900 SDR、100% 3D 比例、2× MSAA 和项目默认油画。种子 47149，岛时从 22:48 开始推进 70 帧后冻结，灯塔固定朝北。海上与灯塔位置的降雨均为 40 mm/h。

| 机位 | 改动前 | 改动后 |
| --- | --- | --- |
| 斜侧观察束芯和雨雾 | [实拍](shaft-before.png) | [实拍](shaft-after.png) |
| 近轴观察浪面反光 | [实拍](water-before.png) | [实拍](water-after.png) |

斜侧机位的远束裁取区域中，SDR 红通道第 95 百分位由 3 升至 126。近轴机位的浪面裁取区域由 2 升至 64。范围均为 0–255。断电时两处裁取区域的红通道第 95 百分位均为 2。海面亮纹随波形、观察角和灯塔相位变化。公里级像素回归另核对 3.2 km 处暴雨中的远束可见度。[远光回归](../../../tests/OffshoreBeaconTest.cs) · [现行光路](../../guides/lighting.md)

斜侧机位相对转子水平偏移为 X +1,020 m、Z −1,080 m，世界高度 9 m，FOV 48°，目标在转子北侧 300 m、低 8 m。近轴机位水平偏移为 X +175 m、Z −1,380 m，世界高度 8 m，FOV 44°，目标在转子北侧 180 m、低 8 m。

## ImageGen 提示词

使用内置 ImageGen，输入为上方实景参考。

```text
Use case: stylized-concept. Create a new wide landscape concept painting for the original maritime game Watcher. The attached image is a real Godot gameplay frame from the open sea in a squall. Use it loosely to understand the scale, water-level view, and cold offshore atmosphere. Invent your own striking composition, shoreline silhouette, lighthouse placement and storm structure. Show a brilliant warm-white lighthouse beam crossing a violent rain squall, seen from far out on the water. Give the beam genuine volumetric depth: a brilliant compact source, an extended concentrated inner shaft, soft spreading sides, foreground and receding rain curtains that alternately veil and reveal the light, and the ragged lower cloud or windblown sea mist catching light at different depths. It should feel as though the light has to travel through the storm. Carry a visible trail of broken amber and warm ivory reflections from the distant source through the rough water into the middle distance, catching many separate wave faces and some foam, with dark gaps between the flecks. Let the slate and deep-blue wet world remain legible in the shadows. Painterly maritime realism, layered oil-paint brushwork, broad atmospheric masses with purposeful small edges at the lamp and wave crests, natural storm scale. No lettering or UI. Compose freely, with a substantially different view and layout from the gameplay frame.
```
