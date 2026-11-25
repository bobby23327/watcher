# 午夜扫海光的实机回归

| 派工项 | 约定 |
| --- | --- |
| 负责人 | visual_test |
| 分支与起始提交 | `codex/beacon-sea-visual`，`f28d612` |
| 可写范围 | [海面扫光测试](../../tests/BeaconSeaSweep.cs)、配套 UID 和本记录 |
| 依赖 | 正式玩家相机、旋转主灯、海面采样与 SDR 捕获。集成灯光后在同一机位复测。 |

## 目标与验收

相机从南偏东的外海回望，画面同时收进灯室、双岛与近处的波峰。测试在午夜海风中暂停环境，依次拍下琥珀光扫过、转开 75°、换为紫色以及同相位关灯的画面。以塔为原点，在灯正前方 46–94 米、两侧各 4 米的范围取 441 个水面点，按每一点的实际浪高投影至画面。

在同一片水面上，四分之三分位的红通道增量需比转开和关灯分别高至少 0.045，紫色滤镜的蓝通道需比琥珀和关灯分别高至少 0.020。另拍一组关闭辉光与体积雾、隐藏灯束及透镜光晕的对照，单独检查海面受到照明时的红通道增量。数值为范围 0–1 的 SDR 显示编码。

## 复测

```shell
dotnet build watcher.csproj
godot --headless --path . --import
godot --path . --resolution 960x540 --disable-vsync --fixed-fps 60 --audio-driver Dummy --script res://tests/BeaconSeaSweep.cs
```

图像保存在本地 `.godot/beacon-sea/`，其中 `Facing.png`、`Past.png`、`Violet.png` 和 `Off.png` 保留正式场景的显示效果。

起始提交在 Godot 4.7.2 .NET、D3D12 Forward+、RTX 4060 上实拍。灯室已发亮，水面取样区的红通道 P75 增量为 0.000，低于验收下限。
