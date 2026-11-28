# 岩岸强击的高扬水花

在既有主水柱、两侧水舌与近处碎喷上，强浪可以额外扬起一股较高的飞溅。图层来自本次生成的八张透明水花，包含窄柱、斜扇、分叉、陡壁水幕、多股直柱、指状扇、侧向射流和回钩。各层源图均为 768×512，根部统一在 UV (0.50, 0.95)。每层使用各自的实际面片宽高比，斜向水舌在根部另一侧留有透明余量。[八层贴图](../../world/weather/shore_impact/art/tall_spray_shapes.png) · [资源绑定](../../world/weather/shore_impact/CoastalSprayDraw.cs)

岩面迎浪驱动约 1.10–1.65 m 时开始渐入，驱动达到 2.60 m 且归一化能量达到 0.78 时获得完整权重。波钟和岩面位置共同固定本次撞击的形态与喷发延迟。在同一道浪里，镜头走近时仍会看到同一形态继续抬升、撕裂和回落。强浪高喷可持续约 2.5–3.1 秒。[触发、延迟与寿命](../../world/weather/shore_impact/coastal_surge.gdshaderinc)

飞溅从即时水线升起，顶部逐渐向海侧和下风向偏移。涨落轨迹、既有 48 帧的流速与方向光照、贴图内部水纹和回落时分开的细孔共同决定形状。完整与半分辨率渲染读取同一组源贴图。材质参数 `tall_spray_opacity` 可单独开关高喷，便于同机位、同浪龄比较。[飞溅运动](../../world/weather/shore_impact/coastal_tall_spray.gdshaderinc) · [上色与碎边](../../world/weather/shore_impact/coastal_spray_surface.gdshaderinc)

## 画面验收

固定 34 m 机位，在 512×288 画面中分别重放八种形态。驱动为 5.2 m、能量为 0.96 时，各股高喷在撞击后 1.10–1.80 秒达到可见峰值，之后回落。单独测得的浪花宽度为 49–151 像素。将同一窄柱的驱动从 2.65 m 提高至 5.20 m，其可见高度从 66 像素增至 104 像素。两组低驱动或低能量的对照中，高喷的可见像素均为零。[形态与运动回归](../../tests/ShoreTallSpray.gd) · [GPU 批次读回](../../tests/ShoreFringeBatchesTest.cs)

![同一击的早期上冲，以及八种新水花各自的峰值](../media/shore-tall-spray-comparison.png)

在正式巡逻场景里，迎岸驱动 2.93 m、能量 0.923 的自然浪击于波钟 19.883 秒抵达岩脚。固定在浪龄 1.25 秒，分别关闭、开启、恢复高喷，核对可重复的像素。800×450 的巡视机位中，浪尖从第 240 行升至第 155 行；斜视同一道浪时，上沿增加了 103 像素。[正式场景验证](../../tests/ShoreTallImpactReplay.cs)

![正式巡逻机位在同一时刻开启高喷前后](../media/shore-tall-patrol.jpg)

[查看同一道浪的起喷、碎裂与回落](../media/shore-tall-patrol.webp)
