# 工作艇驾驶越浪与水线

| 派工项 | 约定 |
| --- | --- |
| 负责人 | helm |
| 分支与起始提交 | `codex/boat-helm`、`61a02e6` |
| 可写范围 | 驾驶越浪、水帘、近裁面浪高批量查询、共享镜片湿膜、浸没音频和对应回归 |
| 依赖 | 航行运行时接入共享海面、镜片湿膜和气氛音频，沿用海面与水帘缝合规则 |
| 状态 | 已验收 |

## 行为与边界

- 驾驶越浪接触阶段最高每秒采样 30 次。16×9 网格记录近裁面对应的带符号水深，顶点从当前镜头近裁面计算，保留滚转。CPU 在网格内重用已定位的海面三角形并沿相邻三角形追踪。水面深度的像素梯度用于弯月遮罩和白水距离。
- 弯月使用窄带场景折射、轻微色散与水唇高光。只有网格同时存在空气与水时才启用屏幕拷贝与折射绘制；越浪接触窗口关闭后只保留先前已开始的白水消退与湿膜。
- 水体覆盖度驱动短时音频低通。一次越浪达到镜片受水阈值时在覆盖区域注入一次共享湿膜，既有退水历史继续处理水痕。真实入水状态、潜深低通、入水音效与水下环境声仍由原有浸没系统维护。
- 水帘以共用海水消光系数和实时太阳、天光计算虚拟厚度透射。水帘仍写深度并完全遮住背景，帘顶与外海浪面的三角形接缝保持。深水封口跳过泡沫图集和流纹采样。

## 验证

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 800x450 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatWaveCurtainTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatSprayRender.cs
```

RTX 4060、Godot 4.7.2、D3D12 Forward+。水帘回归覆盖船首、双舷、船尾、滚转、海面盖住帘身与湿边接缝。批量近裁面查询与独立渲染水位查询的允许误差为 0.1 mm。喷溅回归覆盖相机切换、二次越浪、持续浸没期间的消退、镜片只受一次注水，以及接触消失后音频释放。专项回归验证效果和几何接缝，整条船的增量预算以航线配对为准。

[驾驶越浪](../../game/voyage/boat/BoatCrestSplash.cs) · [近裁面采样](../../world/weather/Ocean.VoyageHelm.cs) · [水下音频](../../world/soundscape/ImmersionAudio.cs) · [航行指南](../guides/voyage.md)
