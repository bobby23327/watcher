# Windows 巡视启动与出生岛细节流送

| 项目 | 内容 |
| --- | --- |
| 起点 | `38c54ab`，两份验证快照包含相同的在途角色与船舵资源 |
| 范围 | 开场使用的天空、海面倒影、体积云及海陆云影着色器，出生岛细节流送 |
| 验收 | 正式入口完成首个玩家镜头绘制，复核云层画面、视口重建和存档恢复。碰撞先就绪，细节模型随后装入 |

## 缩短编译路径

晴天和云墙分支共用一次云层合成。普通云带按雷暴和云墙表面分段积分，采样代码只展开一次。碎云与普通云的远近顺序、乳状云的自适应步长，以及不透明层提前结束的条件都参与同一遍历。天空、海面天空方向图与体积云追踪共用这些函数。[海上天空](../../world/weather/maritime_sky.gdshaderinc) · [雷暴与云墙分层](../../world/weather/storm_cell_layers.gdshaderinc)

海陆材质将云墙透光作为乘量，共用两级云影采样。覆盖区域的完全遮光和月光分支保留原来的提前返回。[两级云影](../../world/weather/solar_cloud_projection.gdshaderinc) · [云墙接收面](../../world/weather/cloud_wall_receiver.gdshaderinc)

对照试验将 `ResourceLoader` 的子线程选项打开。无图形加载虽提前返回，Godot 同时报告资源 RID 初始化及 `island_visit.tscn` 重复加载错误。正式入口沿用单个后台资源读取任务。[启动脚本](../../game/startup.gd)

## 进场后按位置补入细节

F5 从 `startup.tscn` 进入正式巡视时，港湾、工作艇、地形、塔身、设备控制和碰撞按原场景装配。灯塔门廊、书房和设备窗框、灯室方位、宿舍饰面及声镜盐霜的资源按路径存于各自锚点。镜头第一次完成绘制后，队列优先读取 96 米内最近的细节，游玩 5 秒后也会补齐远处细节。每次同时读取一个模型，每帧至多安装一个模型。退出巡视时未读完的请求继续回收，已挂入的模型随站点释放。[开场交接](../../game/startup.gd) · [站点队列](../../world/StationDetailStreaming.cs) · [模型锚点](../../world/StationDetailModel.cs)

直接打开场景、编辑器预览和反弹光烘焙会同步装入完整细节，供美术调整和固定机位回归使用。正式场景首帧测试检查碰撞齐备与细节资源缓存为空，再移到灯塔旁检查逐帧挂载。[反弹光场景装配](../../world/lighting/bounce/BounceSurfaces.cs) · [流送回归](../../tests/StationDetailStreamingTest.cs)

## 正式入口首帧

Windows、Godot 4.7.2 .NET、RTX 4060 Laptop、驱动 591.86，D3D12 Forward+。游戏窗口 1280 × 720，默认画质与 2× MSAA，Dummy 音频，关闭垂直同步。计时用正式开场、默认机位和岛时。

| 样本 | 加载画面 | 资源读完 | 场景就绪 | 首个不透明回调 | 体积云回调耗时 | 玩家首帧 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 原版，已有工程缓存 | 3.6 s | 66.7 s | 73.3 s | 210.3 s | 55.6 s | 267.2 s |
| 原版，重启 | 3.3 s | 17.6 s | 22.3 s | 132.5 s | 123.6 s | 259.9 s |
| 着色器优化，无项目着色器缓存 | 8.3 s | 68.7 s | 82.7 s | 202.1 s | 9.2 s | 214.0 s |
| 着色器优化，重启 | 2.3 s | 18.2 s | 21.4 s | 36.8 s | 8.3 s | 47.2 s |
| 着色器优化与细节流送，已有工程缓存 | 3.5 s | 35.5 s | 42.0 s | 59.4 s | 11.3 s | 84.4 s |

体积云回调列为首次回调的进入至退出墙钟，其余列为引擎启动后的累计时间。玩家首帧取玩家镜头的 `frame_post_draw`。重启样本从场景就绪到完成绘制由 237.6 s 降至 25.7 s。采集期间机器另有 Godot 进程活动，系统驱动缓存也没有清空。流送一轮开始时总 GPU 利用率为 21%。整段时间按本机样本记录，六项资源是否退出首帧前的依赖图由流送回归直接验证。

```powershell
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1280x720 --disable-vsync --audio-driver Dummy --script res://tests/StartupTiming.gd '--' --render-stages
```

Windows Shader Baker 的图形导出试验完成，烘焙资源包从约 193 MiB 增至 292 MiB。烘焙版启动计时在中止前尚未得到首个标记，发行预设沿用现行配置。[Godot Shader Baker](https://docs.godotengine.org/en/4.7/tutorials/performance/pipeline_compilations.html#shader-baker)

## 回归

Vulkan Forward+，1920 × 1080，2× MSAA，固定 60 Hz。在相同种子、镜头和光照下对照 27 张线性 HDR 读回，共 55,987,200 个像素。覆盖晴天、低太阳、阵雨、乳状云、超级单体、护栏剪影及四个云墙工况。RGB 最大通道差为 0.001221，任一张图中最多 175 个像素的 RGB 发生变化。乳状云、云墙内侧与云内闪光逐字节一致。[体积云回放](../guides/cloud-rendering.md#回归)

视口缩放、关闭和恢复 MSAA、退出再进入以及云运动和视差回归通过。D3D12 的陆地和海面云影检查通过。无图形的站点冒烟、旧版航程续档、暂停设置与回泊测试通过。[视口绑定](../../tests/CloudBindingReplay.gd) · [云运动](../../tests/CloudVolume.cs) · [陆地云影](../../tests/LandCloudShadowTest.cs) · [海面云影](../../tests/SeaCloudShadowTest.cs) · [旧档续航](../../tests/WatchSavedPatrolTest.cs) · [暂停与回泊](../../tests/PatrolPauseTest.cs)

无图形和 D3D12 的 F5 流送回归均确认六项模型在交出巡视时都未读入，随后每帧至多装入一个。塔身、宿舍和仪器的碰撞及通行回归通过。[流送回归](../../tests/StationDetailStreamingTest.cs) · [塔身](../../tests/TowerEnvelope.cs) · [宿舍](../../tests/QuartersCollision.cs) · [仪器](../../tests/InstrumentGeometry.cs)
