# 体积云渲染提交与视口生命周期

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 渲染子任务 |
| 工作分支与起点 | `codex/perf-nov26-render`，`dfbc67c` |
| 修改范围 | 云合成器、云 GPU 提交、定向回放 |
| 集成依赖 | 协调者将改动带入包含在途画面修改的主工作区，并在同一份场景与资源上对照 |

### 渲染线程开销

云层使用两份历史纹理交替读写。原实现每次画一个视图，都再为当次的追踪和合成准备描述符。紧凑历史格式每视图每帧构建 9 个追踪绑定和 5 个合成绑定，兼容格式分别为 7 和 4 个。Godot 缓存底层描述符，但创建传参用的 `RDUniform`、数组、字符串和跨语言查询仍发生在每次绘制。

现在每个视图按写入相位存两个提交记录。颜色、深度、半分辨率尺寸、视图层、着色器或反射类型改变时，重新获取历史纹理、描述符和 framebuffer。相同附件也会检查两个描述符及 framebuffer 的有效性，覆盖 Godot 清理纹理上下文的情形。相机切换和天气跳变继续使用原有历史失效规则。天气、镜头常量和 compute、draw、MSAA resolve 仍按原顺序提交。[视图历史](../../world/weather/cloud_rendering/CloudRenderEffect.cs) · [GPU 提交](../../world/weather/cloud_rendering/CloudRenderGpu.cs)

每个活跃视图多持有一份含两个值类型记录的托管数组。记录只保存尺寸、分类和 Godot 缓存所拥有的 RID，随该视图的历史一起淘汰。退场时在渲染线程释放 shader、buffer 和 sampler，并清空历史。命中时每帧少构建 11 或 14 个描述符，省去 4 或 6 张历史纹理的名称构造与查找，以及一次 framebuffer 缓存查询。GPU 纹理的格式、数量、采样数及云追踪步数均保持原配置。

### 复查

2026-11-26 在 RTX 4060、D3D12、Godot 4.7.2 .NET 上，冻结主工作区与集成版的云场景分别得到 **11,861.2 和 8,742.6 B/帧**，每帧全进程托管分配少 **3,118.6 B（26.3%）**。五次原始像素哈希逐项一致。重新进树之后，同一视口移除云合成器，90.42% 的像素至少一个 RGB 通道变化超过两个色阶。局部分配窗口仅含天空、相机和测试驱动。

在装好同一份场景、导入和程序集的 A、B 工程中分别运行以下命令。专用夹具用 32 帧预热、120 帧记录全进程托管分配；然后比较初始、奇数尺寸、关闭与恢复 MSAA，以及组件退场再进场五幅图像的原始字节 SHA-256。最后移除云合成器，用清空云层后的画面验证进场恢复确实画出可见云。反射方向和天空遮挡另由两项正式回归覆盖。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --disable-vsync --fixed-fps 60 --script res://tests/CloudBindingReplay.gd
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --script res://tests/CloudVolume.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --audio-driver Dummy --fixed-fps 60 --script res://tests/SeaSkyReflectionTest.cs
```
