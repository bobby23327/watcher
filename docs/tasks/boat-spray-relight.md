# 工作艇水束受光与拍浪喷溅

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 工作艇飞沫 |
| 分支与起始提交 | `codex/boat-spray`，`61a02e6` |
| 可写范围 | 工作艇飞沫脚本、材质、烘焙图集及飞沫回归 |
| 依赖 | 船体拍浪事件由航行运行时传入，风、表面流和实际浪高继续由工作艇统一采样 |
| 状态 | 已实施·暂缓签收 |

## 目标与验收

正常航行的舷外水束和越浪水冠能随灯光方向变化，在不同船姿与天气下保持船壳、风挡和后甲板的遮挡。细珠与雾仍使用原来的弹道和图集。一次船首拍浪从左右发出各一束水冠，随后自行退去，不会停留在甲板。

## 实现

- [烘焙入口](../../game/voyage/boat/spray/bake_launch_spray.py)复用岸浪的弹道体素、消光和光流求解，生成两种独立的艇首水形。各有 16 帧，单帧 128 × 128。三张线性图集分别保存流速、正向受光与覆盖、负向受光。光流在两个邻帧之间对齐覆盖，六向受光随当前灯的方向、衰减和颜色重新计算。
- [水束批次](../../game/voyage/boat/BoatBreakingSpray.Sheets.cs)使用八边裁切网格。其角部覆盖较少，所切范围约为整面片面积的 4.6%，32 个关键帧中被裁去区域的最大原始不透明度为 15/255。飞沫与大水束分别占 64、128 个实例。贴水泡沫仍由原批次绘制。三批均保留原点平移和已有的显示距离。
- 船首拍浪入队后，在下一个在场物理步消费，同步发出左右两侧水冠和水珠。两股使用相同接触时间，根部沿船首方向前移 0.70 米，以远离船底探针所在的船壳阴影。
- 默认沿用主视口全分辨率绘制。选用半分辨率时，仅水束上部交给共享岸浪捕获，水束根部、细珠、泡沫和水帘继续走全分辨率。海岸和船艇使用独立的捕获、备用机位和灯光图层，仍共用一个子视口及深度感知合成。

## 验证与交接

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatSprayRender.cs '--' '--capture'
```

Godot 4.7.2、D3D12 Forward+、RTX 4060 上，[飞沫回放](../../tests/BoatSprayRender.cs)通过。正常航行左右舷分别改变 7,361 与 6,915 个像素，将灯光限制在空中飞沫层时，右舷水束有 6,066 个像素重新受光。单侧越浪时，受浪侧变化 2,230 个像素，背浪侧为 0。拍浪恰好提交左右两束并在寿命结束后清空批次。引擎退出报告两个 ObjectDB 实例，进程退出码为 0。

### 全分与半分对照

[配对回放](../../tests/BoatSprayHalfRender.cs)冻结同一相机、船体和水束，在 2× MSAA 下对照。近处挡板使用与水束分离的实体深度。每轮切换先等待 5 帧，取 6 帧 GPU 时间的中位数，再按 12 组正反顺序配对。半分耗时合计主视口与共享捕获子视口，主视口包含深度上采样。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1280x720 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatSprayHalfRender.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 2560x1440 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatSprayHalfRender.cs '--' '--dense'
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --audio-driver Dummy --fixed-fps 60 --script res://tests/ShoreSpraySharedViewTest.cs
```

| 工况 | 全分 GPU P50 ms | 半分 GPU P50 ms | 配对增量 P50 ms | 挡板漏光 |
| --- | ---: | ---: | ---: | ---: |
| 1280 × 720，两束 | 0.647 | 0.870 | +0.200 | 0 / 10,400 px |
| 2560 × 1440，58 束重叠，首测 | 3.535 | 2.565 | −1.004 | 0 / 42,210 px |
| 2560 × 1440，58 束重叠，复测 | 3.846 | 1.840 | −0.992 | 0 / 42,210 px |

低覆盖时额外捕获和合成有固定成本，因此保留全分辨率默认。高覆盖的两次配对增量 P95 分别是 +0.084 和 −0.299 ms，整条航线的帧尾预算按正式回放确认。混合场景回归确认岸浪与船艇确实共用同一捕获，岸浪专用辅助相机不接收船艇水束，从场景卸载后恢复原掩码。岸浪双源回归与无界面构建通过。
