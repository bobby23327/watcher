# 云墙从远海形成，低雾横扫水面

同机对照使用正式航行场景，保留油画、体积雾、海面倒影和工作艇探照灯。旧画面来自 `38c54ab` 的 Windows 发布包，使用相同的相机、天气和取样脚本。天空测量固定在下午两点。正常航程从上风方 8 km 外开始，以 8 m/s 接近 04 号灯塔，16 分 40 秒后过塔。

## 复测机位

- **远海入场。** 启动前及第 0、1、22.5、45、90 环境秒，固定工作艇外侧全景机位。每次冻结同一环境时刻并让时域缓存稳定，再读回原生 1080p。
- **仰视云边。** 在相机到前锋约 175 米处，分别斜向锋面和沿锋仰看。每个视角都有晴空对照片，用同一构图区分天空、薄边与云腹。
- **墙内能见度。** 相机位于水面上方约 1.8 米，船和灯的方向保持固定。在三个时刻开关真实船灯，观察同一段光束穿过雾带，另取实际放电帧。雾的透光会随局部风带移动，几何仍由场景深度遮挡。
- **帧时。** Windows 独立 Release，D3D12、原生 1920 × 1080、2× MSAA、默认油画。测量整帧时使用实际模拟速度，与捕捉图片分开运行。

```powershell
& .\.godot\voyage-export\watcher.exe --rendering-driver d3d12 --resolution 1920x1080 --disable-vsync --audio-driver Dummy --fixed-fps 60 '--' voyage-replay cloud-wall wall-study
& .\.godot\voyage-export\watcher.exe --rendering-driver d3d12 --resolution 1920x1080 --disable-vsync --audio-driver Dummy '--' voyage-replay cloud-wall wall-timing audit
```

单独拍摄可在 `wall-study` 后添加 `onset-only`、`rim-only` 或 `mist-only`。输出在运行时的 `user://cloud-wall-replay/refinement/`。整帧采样与云通道测量细节见[上一版回放](cloud-wall-replay.md)。
