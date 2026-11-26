# 昼夜升级的云采样与灯塔远光

| 派工项 | 约定 |
| --- | --- |
| 分支与起始提交 | `codex/daylight-cloud-compositor`，`773760e` |
| 可写范围 | 云合成器、蓝噪声烘焙与验证 |
| 集成入口 | 站点天光的云采样选项 |
| 状态 | 已验证 |

## 云采样

`CloudRenderEffect.JitterSampling` 支持原有交错梯度噪声和时空蓝噪声。启用蓝噪声时，每个视图以四个棋盘格相位为一组，从 32 张 32² 标量切片连续取样。环境时钟停止时停留在当前切片，快速推进时仍逐切片前进。采样模式变化会重新追踪，避免沿用另一个模式的历史。同一切片的纹素以无插值方式读取，量化值取其区间中点。

蓝噪声图使用公开论文描述的空隙与簇能量模型，由项目脚本生成。空间核只影响同一切片，时间核只影响同一像素的其他切片。两者均使用周期边界。运行 `node world/weather/cloud_rendering/authoring/bake_cloud_blue_noise.mjs` 复现无损灰阶图。 [论文](https://research.nvidia.com/publication/2022-07_spatiotemporal-blue-noise-masks)

## 光束合成

云与远雨的受光留在 `PostSky`，云的棋盘格历史只记录云体状态，转子照明在重建时使用当帧光束。距离上限从灯塔截锥和每眼位置计算，每个视图只算一次。空气中的远束积分和透镜光斑在 `PostTransparent` 可利用已经绘制的透明层，镜像与普通视口仍各按既有阶段合成。把这两段统一到同一个回调会改变透明窗前后的光束交接。

## 验证

`CloudBlueNoiseTest` 检查 256 个秩值的完整覆盖、时空低频能量和暂停取样。无界面测试通过，最低非零频率处的空间和时间能量分别为白噪声基准的 0.010 与 0.079。RTX 4060 / D3D12 Forward+ 在同一个 2× MSAA 奇数高度视口验证了画面切换、暂停像素稳定和原模式的逐字节恢复。同一后端的 `CloudVolume` 通过视点移动、云层平移、上下层视锥与前景遮挡验证。

```powershell
& .\tools\godot.ps1 --headless --import --build-solutions
& .\tools\godot.ps1 --headless --script res://tests/CloudBlueNoiseTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --disable-vsync --script res://tests/CloudBlueNoiseTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --disable-vsync --script res://tests/CloudVolume.cs
```
