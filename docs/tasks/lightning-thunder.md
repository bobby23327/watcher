# 海岛的空间雷声

| 派工项 | 约定 |
| --- | --- |
| 负责人 | audio_review |
| 分支与起始提交 | `codex/lightning-thunder`，`c4e773a` |
| 可写范围 | `world/soundscape/`、本记录与雷声专项回归 |
| 依赖 | 同一个 Weather 实例通过 `LightningDischarged(Vector3, int)` 发布世界坐标与递增的事件序号。 |

## 传播与混音

海面放电时，声音从事件的世界坐标以 343 米/环境秒向外传播。每帧按当前相机位置检查声波是否到达。环境暂停时，传播距离与已经开始的声音一起冻结。恢复或快进后，录音保持原始音高。相同序号的复闪只产生一声雷鸣，尚在传播的雷声会在风暴结束后继续到达。

近雷叠加短促裂响与低沉的滚雷，两层都从落点传来。雷声专用总线提升起音并限制瞬态峰值。风雨声的并行压缩由该总线里实际播出的声音驱动，最深约 3 dB。随距离增加，裂响比低频更快消退。滚雷的声像略宽，听者转头时仍能分辨方位。进塔时高频裂响的音量降得更多，潜水时同一座岛的室外音频总线会按照水深压低高频。快进时最多保留四次放电的声部。18 公里以外的雷鸣退出混音。

## 录音来源

使用 CC0 录音。以下时间均为作者提供文件中的起止秒，成品为 48 kHz 单声道 Ogg Vorbis，关闭循环。全部片段剪去前置空白，平滑接入和收尾，编码前单段峰值校准到 −2.5 dBFS。[CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/)

| 游戏音效 | 来源与许可 | 剪辑与处理 |
| --- | --- | --- |
| crack_short、crack_split | Fission9，《Thunderclap》，Freesound，CC0。使用该作品公开的 HQ Ogg 预听源。[作者与许可](https://freesound.org/people/Fission9/sounds/534023/) | 0.93–1.86 秒、2.13–3.39 秒，从两次短促爆裂切入。合并左右声道，165 Hz 高通。 |
| roll_short | Joseph SARDIN 与 Axeline T.，《Thunder #2》，BigSoundBank，CC0。[作者与许可](https://bigsoundbank.com/thunder-2-s3113.html) | 原始 24 位单声道 WAV 的 0.70–5.03 秒，28 Hz 高通。 |
| roll_broad | Joseph SARDIN 与 Axeline T.，《Thunder #3》，BigSoundBank，CC0。[作者与许可](https://bigsoundbank.com/thunder-3-s3114.html) | 原始 24 位单声道 WAV 的 0.70–10.40 秒，28 Hz 高通。 |
| roll_long | Joseph SARDIN 与 Axeline T.，《Thunder #5》，BigSoundBank，CC0。[作者与许可](https://bigsoundbank.com/thunder-5-s3116.html) | 原始 24 位单声道 WAV 的 0.56–14.85 秒，28 Hz 高通，保留多次低频起伏。 |

## 验证与交接

Godot 4.7.2 .NET 已完成五段音频的导入。解码后时长为 0.93–14.29 秒，峰值为 −2.96 至 −2.33 dBFS。专项回归验证了 686 米的约两秒延迟、进塔衰减、重复序号去重、20× 自然音高、0× 暂停、移动中的监听者与水下混音总线路由。

```shell
godot --headless --audio-driver Dummy --fixed-fps 60 --path . --script res://tests/ThunderPropagationTest.cs
```

正式整岛录制使用放电事件驱动声源。机位距海面落点约 483 米，1×、30 fps 的成片中，约第 3 秒开始放电，第 4.5 秒听到近雷。录制时单独读取雷声声部，核对了实际开始播放的帧与空间位置。[带声实录](../media/offshore-lightning.mp4)
