# 南湾海底折射

南湾主海面的正面读取不透明场景颜色。折射方向取宏观波面法线，原像素的水下深度给出初始出射路径。偏移位置同时检查重建深度、四个采样纹素的深度连续性和潮池门槛。无有效偏移时使用原像素，极浅水逐步打开偏移。适用范围随南湾边界、观察距离、水柱深度和掠射角渐退。[取样与校验](../../world/weather/ocean_refraction.gdshaderinc)

海底色按折射视线光程和现有 RGB 消光系数衰减，经 `1 − Fresnel` 合入海面。表面覆盖仍由岸线与潮池共同决定。切换区先按覆盖混合原海面与内含海底颜色的新海面，再输出透明度，让底色只合成一次。水下视图继续通过实际波面和近裁面水线切换。[主海面合成](../../world/weather/ocean.gdshader) · [沿岸水下光学](coastal-optics.md)

## 复测

在仓库根目录准备基准着色器，随后运行正式巡视场景中的图形对照。A 读取基准海面着色器，B 读取同一工作区的生产海面着色器。两者使用同一场景、相机、模拟状态和其余资源。[对照脚本](../../tests/SouthBayRefractionAB.gd)

```powershell
New-Item -ItemType Directory -Force .godot/south-bay-refraction | Out-Null
git show dfbc67c:world/weather/ocean.gdshader | Set-Content -Encoding utf8 .godot/south-bay-refraction/baseline.gdshader
& .\tools\godot.ps1 --rendering-driver d3d12 --disable-vsync --fixed-fps 60 --resolution 640x360 --audio-driver Dummy --script res://tests/SouthBayRefractionAB.gd '--' --size=1920x1080 --mode=paired --frames=96
```

计时采用 A/B/B/A 顺序，每个采样窗前预热。画面采用 A/B/A 顺序，剔除两张 A 之间漂移超过 `2/255` 的抽样像素，再统计 A/B 色差至少 `8/255` 的像素。场景读取、引擎纹理复制、透明绘制与后处理的增量共同反映在根视口 GPU 时间中。

## 实机结果

Godot 4.7.2、Forward+、D3D12、RTX 4060。1080p 原生渲染使用 2× MSAA，同一机位的两个采样窗合计每版 192 帧。下表使用各版合并样本的最近秩百分位，四个近岸机位的 A 重复画面在所用阈值内无漂移。

| 机位 | A GPU P50 / P95，ms | B GPU P50 / P95，ms | 可重复画面变化 |
| --- | ---: | ---: | ---: |
| 浅滩 | 14.074 / 17.939 | 15.047 / 19.224 | 18.444% |
| 礁边 | 20.812 / 25.856 | 21.358 / 25.034 | 8.622% |
| 涨潮淹没西坑 | 19.267 / 22.247 | 19.145 / 24.316 | 62.375% |
| 退潮后独立积水 | 18.495 / 20.680 | 16.672 / 19.309 | 4.572% |

各机位两段 A 的 GPU P50 相差 0.75–1.23 ms。浅滩和礁边在本轮分别增加 0.97 和 0.55 ms 的中位帧时间。各机位的差值应结合重复基准的波动一起解读。原始采样保存在 `.godot/south-bay-refraction/1920x1080-2x/paired.json`。

1080p 的干砂礁边抽样区最大色差为 `1/255`。退潮后独立水池内部 4,070 个样本完全一致，画面差异位于仍与外海连通的区域。涨潮首次验证发现屏幕下缘接缝和贝壳重影，改为平滑缩短偏移并从通过校验的位置取一次色后，两项在原机位消失。960 × 540、4× MSAA 复查中，干砂和独立水池抽样区最大色差均为 `1/255`。

进出水对照覆盖入水前、半浸没、完全浸没、出水首帧和出水恢复。1080p 的入水前及半浸没在 `8/255` 阈值下无可重复变化。水下气泡与出水挂水使两次 A 的完整画面存在漂移，因此完全浸没与出水的 A/B 图片用于查看合成与状态是否正常。原始截图和对照图位于 `.godot/south-bay-refraction/1920x1080-2x` 与 `.godot/south-bay-refraction/960x540-4x`。

`TidePoolRendering` 和 `WetLensRender` 均在 D3D12 上通过。前者覆盖两个实测潮池门槛的涨退切换、孤立水深和干湿过程。后者覆盖半浸没合成、直接入水、出水首帧、快速再出水和换机位。三组入水探针新增白像素均为零。[潮池测试](../../tests/TidePoolRendering.cs) · [进出水测试](../../tests/WetLensRender.cs)

## 水深驱动的模糊

视线水程从 0.75 m 到 3.8 m 逐步打开模糊，上限为 LOD 2。水柱小于 0.22 m 时保留 LOD 0，向 0.72 m 渐变。采样前对 Mip 双线性覆盖的完整 LOD 0 深度范围做校验，两个级别分别覆盖 4 × 4 与 8 × 8 纹素。遇到前景、深度陡变、无效折射或屏幕边界时回退到受保护的较低级别。该路径和清晰折射共用一个场景颜色采样。[模糊权重与深度覆盖](../../world/weather/ocean_refraction.gdshaderinc)

在仓库根目录运行下列两组命令。第一组用编译时的 LOD 0 基准与动态 LOD 做 A/B。第二组固定 LOD 0 材质，在同一生产镜头交替分配单级和完整屏幕颜色纹理，以分离引擎拷贝和 Mip 生成。这组控制统一关闭远景景深，因为它也会读取屏幕颜色缓冲的高层。生产 A/B 保留景深。[A/B 脚本](../../tests/SouthBayRefractionAB.gd) · [阶段计时脚本](../../tests/SouthBayScreenTiming.gd)

```powershell
$common = @('--rendering-driver', 'd3d12', '--gpu-profile', '--disable-vsync', '--fixed-fps', '60', '--resolution', '640x360', '--audio-driver', 'Dummy', '--script', 'res://tests/SouthBayRefractionAB.gd', '--', '--size=1920x1080')
& .\tools\godot.ps1 @common --comparison=depth-blur --mode=paired --frames=48
& .\tools\godot.ps1 @common --comparison=copy-control --mode=timing --frames=24
```

RTX 4060、Forward+ D3D12、1920 × 1080、2× MSAA。生产 A/B 每版采 96 帧。控制组每种纹理分配采 48 帧。时间戳显示生产 A、B 的颜色缓冲均为 10 级，控制组交替得到 1 级和 10 级。记录 `Copy Screen Texture → Copy Depth Texture` 和 `Render 3D Transparent Pass → Resolve` 区间。[Godot 4.7.2 的屏幕拷贝与 Mip 循环](https://github.com/godotengine/godot/blob/4.7.2-stable/servers/rendering/renderer_rd/renderer_scene_render_rd.cpp#L323)

| 机位 | 单级场景色拷贝 P50 / P95，ms | Mip 生成 P50 差 / P10 差，ms | 生产 A → B 透明 P50 / P95，ms |
| --- | ---: | ---: | ---: |
| 浅滩 | 0.055 / 0.753 | 0.682 / 0.059 | 7.355 / 11.370 → 7.521 / 12.400 |
| 礁边 | 0.062 / 1.363 | 0.749 / 0.670 | 3.821 / 5.720 → 3.934 / 5.459 |
| 涨潮淹没西坑 | 0.059 / 2.230 | 0.793 / 0.059 | 5.846 / 10.012 → 6.340 / 9.883 |
| 退潮后独立积水 | 1.208 / 2.462 | 0.099 / 0.057 | 3.658 / 6.598 → 3.552 / 5.047 |

Mip 列是两组相同分位点的差值，估计完整链中高层生成的耗时。控制组的根视口时间明显波动，P10 差取各组靠近低耗时端的样本，礁边在该分位仍有明显波动。生产 A/B 的拷贝加 Mip 段 P50 分别为 `0.111 → 0.112`、`0.714 → 0.727`、`0.700 → 0.693` 和 `0.696 → 0.693 ms`。这组数据的变化主要出现在透明阶段。原始数据在 `.godot/south-bay-refraction-blur/1920x1080-2x/paired.json` 和 `copy-control/timing.json`。

1080p 同波相画面中，涨潮淹没处的贝壳纹理变柔和。干礁边的 1,133 个抽样像素和退潮后独立潮池内部的 4,015 个抽样像素在 A/B 间完全一致。入水前和半浸没画面在 `8/255` 阈值下无可重复变化。完全浸没与出水的完整画面对比继续受气泡与挂水的重复帧差异影响。对照图和放大的贝壳细节在 `.godot/south-bay-refraction-blur/1920x1080-2x`。

960 × 540、4× MSAA 复测中，干礁边的 312 个抽样像素和独立水池的 1,036 个抽样像素均一致。`TidePoolRendering` 和 `WetLensRender` 再次通过，湿镜头检查的首个分水线帧、跨入水面和直接下潜均检出零新增白像素。[潮池回归](../../tests/TidePoolRendering.cs) · [湿镜头回归](../../tests/WetLensRender.cs)
