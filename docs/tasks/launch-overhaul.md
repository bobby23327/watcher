# 滑行工作艇与实体设备

| 派工项 | 约定 |
| --- | --- |
| 负责人 | Codex，独立分支集成 |
| 分支与起始提交 | `codex/launch-overhaul`，`9361499` |
| 范围 | 工作艇推进和驾驶台、环境与设备反馈、存档、回归、原生 1440p Release 实测 |
| 状态 | 已实施·暂缓签收 |

## 交付

- 深水平水无风满速 12 m/s，倒车 2 m/s。连续油门保持最后的杆位，机械过空挡后换向。打开驾驶台仍可转舵和推拉，发动机按钮停止推力并使油门归中。[驾驶与设备操作](../guides/voyage.md#驾驶台)
- 固定物理步共享船体、桨和操控件遥测。拍浪影响转速、振动、声音和前窗水滴。舱底进水按真实水重变化，排水、雨刮、点火和探照灯驱动同一套电气瞬态。[艇体遥测](../../game/voyage/boat/SurveyBoat.Helm.cs) · [船舱联动](../../game/voyage/VoyageRuntime.BoatSystems.cs)
- 前窗保持独立玻璃层，橡胶刮扫、水滴、雾和暖风由一个材质合成。船壳继续使用碰撞烘焙的精确剖面、水线和越舷格网。舱内保留后部敞开的通行空间。[玻璃](../../game/voyage/boat/windscreen/BoatWindscreen.cs) · [水线](../../world/weather/launch_waterline.gdshaderinc)
- 罗盘、铜质倾角仪及五个仪表共用贴图集，主颜色绘制分为三组。钥匙牌和海图共享船体惯性或相对风。手摇探照灯和配重雾笛有实体抓握点，近岸能听见雾笛回声，邻近海鸥响应笛声及加速。[驾驶室仪表](../../game/voyage/instruments/cabin/BoatCabinReadouts.cs) · [顶棚设备](../../game/voyage/instruments/deck_devices/BoatDeckDevices.cs)
- 第 10 版存档接续船体运动、设备和积水，续航从空挡开始。旧档采用默认设备状态，主动回泊恢复到系缆约束。[存档回归](../../tests/VoyageStorageRecoveryTest.Equipment.cs) · [在浪上读档](../../tests/WatchHillHullResumeTest.cs)

## 验证

固定步长深水静水用例中，满杆后 8、12 和 20 秒分别测得 11.00、11.79 和 11.99 m/s，稳态纵倾 3.75°。从 11.88 m/s 入空挡一秒后降至 9.75 m/s，全倒车稳定为 −1.98 m/s。以 12 m/s 正迎、偏转 30° 和采用 30 Hz 水面更新正迎 3.2 米浪峰，三个用例的最小船首干舷分别为 3.2、11.2 和 1.2 cm。300 L 盐水增加 307.5 kg，船体参考点下沉 6 mm、艉部桨盘下沉 50 mm。[物理回归](../../tests/SurveyBoatTest.cs)

驾驶台回归通过真实输入验证连续杆位、实体按钮和 IK，航线回归覆盖登艇、原点迁移、落水再登艇、两处目的地靠泊及海图边界。雨刮像素回归的雨滴 RGB 平均偏差为 0.1096，刮过后为 0.0124，玻璃上缘在底部风口除雾时的变化为 0.0019。船壳像素回归检查龙骨、船舱、舷缘和移动白沫。[驾驶回归](../../tests/KeeperDeviceControlsTest.cs) · [航线回归](../../tests/VoyagePatrol.cs) · [玻璃像素回归](../../tests/BoatWindscreenRender.cs) · [水线回归](../../tests/VoyageHullWaterlineTest.cs)

全设施脚本的站点按钮数量断言和旧海鸥脚本的岩台落栖用例也在起始提交复现。驾驶台专项、艇首与浮标停栖专项通过。测试使用 `Dummy` 音频输出，验证声源命令和时序，实机听感和手柄震感待体验。

## 1440p Release 验收

测量采用 Godot 4.7.2 .NET、Forward+ D3D12、RTX 4060 Laptop、驱动 591.86、Windows Release、2× MSAA、100% 3D 缩放，保留默认油画、体积雾、飞沫和海面反射。单独校验根纹理的实际尺寸以排除窗口拉伸。关闭垂直同步和帧率上限，逐帧记录墙钟、根视口 GPU、CPU、分配和流送。

```powershell
& .\tools\godot.ps1 --headless --export-release 'Windows Voyage' .godot/voyage-export/watcher.exe
& .\.godot\voyage-export\watcher.exe --rendering-driver d3d12 --fullscreen --resolution 2560x1440 --disable-vsync -- voyage-replay native-1440 squall departure-only audit
& .\.godot\voyage-export\watcher.exe --rendering-driver d3d12 --fullscreen --resolution 2560x1440 --disable-vsync -- voyage-replay native-1440 first-helm audit
```

基线固定暴雨舵位的默认画质，稳定采样窗 GPU P95 / P99 为 34.14 / 35.37 ms，墙钟 P99 为 44.95 ms。临时诊断隐藏主海面后 GPU P95 仍为 17.97 ms，显示默认海面之外的支出也接近整帧预算。诊断开关用于定位已有渲染支出。

| 集成回放 | 采样帧 | 墙钟 P95 / P99（ms） | 峰值（ms） | 根 GPU P95（ms） |
| --- | ---: | ---: | ---: | ---: |
| 暴雨出港，暖舵，40 mm/h | 1167 | 29.18 / 34.51 | 90.12 | 27.12 |
| 暴雨首次操作，前 10 秒 | 218 | 54.08 / 167.27 | 3406.86 | 29.89 |
| 海风首次操作，前 10 秒 | 316 | 29.18 / 82.50 | 2711.20 | 23.62 |
| 最终版暴雨首次操作，复用集成缓存 | 21 | 409.27 / 8512.96 | 8512.96 | 28.89 |
| 最终版暴雨出港，复用集成缓存 | 1951 | 33.84 / 41.40 | 133.93 | 28.07 |

前三轮从基线预热缓存起测。整机同时观测到其他 Godot 进程的负载。最终版暴雨出港中，未观测到其他 Godot GPU 活动的 276 帧，墙钟 P99 仍为 33.42 ms，根 GPU P99 为 26.55 ms。

最终版首次操作的最大帧记录到 8442.24 ms 主线程处理时间、4.08 ms 艇体物理步和 0 ms CLR 暂停，期间表面管线编译计数由 323 增至 336。现有回调分项仍无法定位具体模块。首次设备启用后的一秒内峰值为 409.27 ms。

基线与集成的动态出港速度不同，帧时差无法直接归因于新增设备。首轮暴雨出港艇体及设备固定步回调中位数 0.310 ms，按采样帧折算的 P95 约 0.623 ms。值类型遥测在该回调中传递，回调仍观测到每步 P95 约 788 B 托管分配。默认画质的 60 Hz 以及前十秒峰值门槛均未通过。
