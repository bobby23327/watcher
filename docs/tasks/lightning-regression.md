# 海岛雷电回归

起点为 `c4e773a`，分支为 `codex/lightning-regression`。回归接入 Weather 的放电事件，读取灯光、天空材质和多实例几何。独立工作区负责本记录、测试脚本及其 UID。雷暴实现和空间雷声由各自分支接入。

命令在仓库根目录运行。第一条检查角色和导览共用的 Weather 场景。第二条用 Forward+ 实例化整岛，为近海落雷、小雷雨和超级单体各保存一对同机位的放电与熄灭画面。

```shell
godot --headless --path . --fixed-fps 60 --script res://tests/StormLightningTest.cs
godot --path . --resolution 1280x720 --disable-vsync --fixed-fps 60 --script res://tests/StormLightningTest.cs -- --capture-lightning
```

验收覆盖暴雨触海高度、复击复用分段几何、每场放电的事件数、环境暂停、两种远海对流云内亮区的移动，以及切回海风时的渐灭。时序回归在 15、30、60 FPS 和 20× 快进下逐帧采样，检查首击渐亮、余辉衰减和最后一个可见帧的亮度。

截图保存在 `user://lightning-regression`。每对画面共用机位、岛时和曝光，以 0.035 个 SDR 编码单位的亮度提升判定一个采样点被照亮。近海测试要求超过 1% 的采样点达到该门槛，远云测试要求超过 0.1%。

在 RTX 4060 Laptop 的 D3D12 Forward+ 实录中，30 fps 的云底取样区在首击前约为 29 个灰阶码值，逐帧升至 38、55、93、125 和 143。复击后先降至 87、73、61、52 和 45，再回到夜空底色。声轨为引擎输出的 48 kHz 立体声。[近海落雷实录](../media/offshore-lightning.mp4)
