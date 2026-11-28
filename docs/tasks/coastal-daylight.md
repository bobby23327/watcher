# 海岸天光与云缘

以 `2ffa486` 为画面基线，在正式巡视场景固定相机、天气预览、种子和岛时。先用实机帧制作两张概念板，再以同一组机位复拍。日轨、云层和采样三条支线从该基线独立工作，最终在主工作区验证。

## 光色目标

第一张概念板按阅读顺序对应西侧海面清晨、港内石拱正午、外海午后暴雨和东侧海面日落。石拱朝上的石床接暖白直射，洞内保留冷色天空反光。低角度日光在朝日云缘和波峰上显色，背光的岩体仍能读出层次。

![海岸天光概念板](../art-direction/coastal-daylight/daylight-concepts.png)

第二张概念板对应异常静海、局地雷阵雨、超级单体和乳状云。静海的明暗靠倒影分开，雷阵雨保留云团下方的雨区，超级单体用砧顶与云底的明度差来读形。

![海上天气概念板](../art-direction/coastal-daylight/weather-concepts.png)

## 同机位实拍

左列为基线，右列为调整后的画面。07:21 和 16:39 的太阳高度由 2.55° 变为 3.17°，12:00 由 21° 变为 61°。清晨和黄昏的水平光向沿用原海岸方位。变化随太阳高度和云量连续计算，预览、剧情时间和日常时钟使用同一个日月方向。[七时段同一机位](../art-direction/coastal-daylight/day-arc.jpg) · [其余四种天气的实拍](../art-direction/coastal-daylight/weather-comparison.jpg)

![晨光、正午、暴雨和夕照的同机位实拍](../art-direction/coastal-daylight/coast-comparison.jpg)

窗岛的石灰岩现在能从云层和地平线采得有方向的天空光。凹入的洞壁受烘焙天空可见度约束，外露的石床随太阳直射和局部云影变化。晴天的远雾较薄，云影、海面反射和岩面的明暗共享时钟与天气。[天光实现](../../world/weather/MaritimeLight.cs) · [石灰岩](../../world/island/window_station/limestone.gdshader) · [油画默认参数](../../world/materials/oil_paint/OilPaintProfile.cs)

## 云纹与运动

关闭油画后，原版的亮云边缘仍能看到规则斜纹。对比原生天空、体积云合成和最终画面后，调整了射线步进的区间、密度细节的过滤以及近远云层的随机采样。下图上半部固定光色，只替换采样，下半部为巡视相机的最终输出。远处云边仍有细颗粒。

![同光色采样与最终实机云缘局部](../art-direction/coastal-daylight/cloud-edges.png)

RTX 4060 Laptop、D3D12 Forward+、1920×1080、2× MSAA，分别回放 36 帧未经过油画处理的晴云。固定镜头让风推动云缘，慢转镜头让云缘经过像素网格。[回放夹具](../../tests/CloudRenderReplay.cs) · [测量脚本](../../tools/cloud_replay_report.mjs)

| 回放 | 帧间平均亮度差，调整前 → 后 | 首帧跨 12 像素的局部对比，调整前 → 后 |
| --- | --- | --- |
| 固定镜头随风 | 0.00521 → 0.00358 | 0.05187 → 0.05119 |
| 缓慢转动镜头 | 0.00633 → 0.00460 | 0.05187 → 0.05126 |

## 复拍

每轮输出 29 张 1280×720 SDR PNG，包括七个岛时、六种天气、云层分通道截图和连续八帧。夹具加载 `game/main.tscn`，使用正式巡视合成器，关闭航行流送以固定岸景。暴雨预览在开场闪电后的视觉适应结束后取图。原始帧写入 `.godot/coastal-daylight/before` 或 `.godot/coastal-daylight/after`。[截图夹具](../../tests/CoastalDaylightReferences.gd)

```powershell
$captureArgs = @('--rendering-driver','d3d12','--audio-driver','Dummy','--disable-vsync',
    '--fixed-fps','60','--resolution','1280x720','--script','res://tests/CoastalDaylightReferences.gd','--','after')
& .\tools\godot.ps1 @captureArgs
```

回归覆盖月潮与日轨、剧情时间、天气切换、日轮透云、实体云影、海天倒影和油画近景笔触。[云渲染回归](../guides/cloud-rendering.md#回归) · [油画与显示](../guides/oil-paint.md)
