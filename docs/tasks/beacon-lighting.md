# 灯塔雾光、反弹光、倒影与 HDR

正式游戏与开发导览共用 `WatchStation`。用门廊南侧第一级石阶、菲涅尔灯室和外海低机位可以复查四项效果。

| 观察位置 | 观察方法与实现入口 |
| --- | --- |
| 灯室南门与环廊 | 暴雨时停在门边，从侧面看灯束经过窗框。海雾随风移动，灯室附近另有 20 Hz 的三维雾流，南门允许雾进入，玻璃、屋面和楼板阻挡气流。聚光的阴影决定雾里的明暗。局部雾的侧向散射还能微弱照亮顶棚。[雾场与体积光](beacon-fog.md) · [灯室雾流](beacon-flow.md) · [雾向表面散射](beacon-mistlight.md) |
| 近崖与灯室顶棚 | 黄昏看下倾光掠过岩柱，午夜从室内看屋檐。灯照到的盐蚀面、岩面与石灰贡献不同的间接光。两份 VoxelGI 数据存储表面几何与反射率，旋转、换色与断电在运行时更新。改变塔的几何或近崖烘焙资产后需要重烘。[体素与光学验证](beacon-bounce.md) |
| 南阶与外海 | 从南阶较高一侧低头看积水，再在静海低机位横移观察塔影。水洼与海面各按自己的高度捕获画外场景。普通湿石由粗糙度、天空与屏幕空间反射共同决定。海面和远景晶壁接受视点与表面之间的体积光。[湿面与静海](beacon-reflections.md) |
| 灯芯、雷暴与深色浪谷 | 亮度在场景线性空间中进入多尺度辉光。SDR 使用 ACES 与颜料曲线，支持 HDR 的 Windows 输出切换到 AgX。比较灯芯附近细节和窗格外的暗海时可用 F4 暂停油画处理。[输出模式、辉光与测量](beacon-hdr.md) |

## 重拍与复测

使用 Godot 4.7.2 .NET。先构建程序并完成资源导入。无界面测试校验玩家运行状态，以下图形测试需要真实的 Forward+ 渲染设备。

```shell
dotnet build watcher.csproj
godot --headless --path . --import
godot --headless --path . --fixed-fps 60 --script res://tests/StationSmoke.cs
godot --path . --resolution 1920x1080 --disable-vsync --fixed-fps 60 --script res://tests/BeaconLightingPatrol.cs
godot --path . --resolution 1920x1080 --disable-vsync --script res://tests/BeaconLightingPatrol.cs -- --benchmark
```

固定步进的图像保存在本工程 `.godot/beacon-patrol/`。脚本使用正式玩家相机，固定观察位置、岛时、转子角度和海况，按 SDR 显示编码保存 PNG。性能模式另外在灯室暴雨、外海暴雨和外海静海各运行 30 秒，分别打印整帧 P50/P95/P99 与主视口 GPU P95。GPU 时间不等于整帧时间，镜像视口和模拟也会占用设备。
