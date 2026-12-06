# 音频与声场

`WatchStation` 的 `Soundscape/Immersion` 持有一套运行时总线和声部预算。室外风浪与雨声独立于拍岸、船艏拍水、浮标钟和雷声的音效电平。脚步、门、胸挂卡扣和工位进入近身总线，根据听者所在空间送往相应的短混响。听者在驾驶棚内时，工作艇发动机切换到棚内混响。屋顶和玻璃雨还可经室内环境总线传入。空气声和无线电统一经过浸没滤波，水下底声和入出水经过独立水声总线。[总线与滤波](../../world/soundscape/ImmersionAudio.cs) · [输出设置](../../world/soundscape/ImmersionAudio.Output.cs)

```mermaid
flowchart LR
    State[环境和交互] --> Voices[声部预算]
    Voices --> Exterior[室外声与门洞]
    Voices --> Near[近身声与空间混响]
    Voices --> Radio[无线电]
    Voices --> Water[水声]
    Exterior --> Air[空气声与浸没滤波]
    Near --> Air
    Radio --> Air
    Air --> WorldMix[世界音效母线]
    Water --> WorldMix
    WorldMix --> Mix[游戏音效母线]
    Music[非剧情空间配乐] --> Mix
    Mix --> Master[Master]
```

## 声场和时间

- 灯塔石梯、值班室、灯室、工作艇驾驶棚和主岛海洞配置声学区。门的实际开度影响室外高频和门框内的风浪声像。房间离开后，已经发声的混响尾音可在原总线上衰减。[空间配置](../../world/soundscape/ImmersionAudio.Space.cs) · [门洞](../../world/soundscape/AcousticPortal.cs)
- 持续的远海声跟随海况。主岛岸线用海面位移和波峰上升速度推算触岸时间，Kittiwake 与 LEGACY 岸标用航行海面采样。16 米网格将近处撞击归并到四组声源，礁石、沙滩和桩脚各有不同音色。浮标倾动驱动有阻尼的撞锤，在墙钟时间内限制重复敲击。[海岸求解](../../world/weather/Surf.cs) · [撞击声部](../../world/soundscape/shore/ShoreAcoustics.cs) · [浮标撞锤](../../world/soundscape/BuoyClapper.cs)
- 雷声波前以 343 米每环境秒传播。队列以站点局部坐标保存声源，航行原点迁移时仍保持相对位置。海岸采样和瞬态冷却同时受墙钟约束。环境暂停时停住环境循环与传播。8× 以上合并连续风浪和雨声的参数更新，限制同一帧的调度量。[波前规则](../../architecture/Watcher.Domain/Acoustics/AcousticWavefronts.cs) · [雷声装配](../../world/soundscape/thunder/StormThunder.cs)
- 声部预算为 32 路，环境底轨、世界事件和近身重点声有 8、16、8 路预留，空位可借用。声源按听者距离、响度及事件类别参与排序。远处循环保留相位，回到听距后续播。回收等待混音器跨过旧声部的结束斜坡。[分配规则](../../architecture/Watcher.Domain/Acoustics/AcousticVoicePolicy.cs) · [播放调度](../../world/soundscape/AcousticVoices.cs)

## 设置与制作

外海雾团用局部密度降低环境底声的高频，浮标钟和实体作业提示继续走各自的声路。下放水听器会压低发动机声并打开鲸鸣收听，收起后回到普通驾驶混音。鲸喷气、海豹入水、箱角撞击及挂筒等来物声用现有世界和近身声部预算。[外海声源](../../game/voyage/offshore/OffshoreSound.cs)

外海巨构的低频共振随浪高、风和距实体轮廓的距离变化。喷孔低鸣和礁区雾钟使用现有世界声部与方向字幕。平台甲板下的雨声按顶盖遮蔽渐弱。黑礁内手持电台试音使用无线电总线叠加沙声，离开后恢复。[外海声源](../../world/voyage/obstacles/VoyageObstacleAudio.cs) · [礁区航行](voyage.md#北海区巨构与礁险)

暂停菜单的声音页设置主音量、环境、音效、对白、配乐、自然或夜间动态范围与声音字幕。游戏混音在峰值限制器前提升 4 dB，限幅器设为 −2 dBFS。主音量 100% 使用该输出电平。夜间在游戏混音总线启用压缩。无线电试音使用设备频段与轻度饱和，同时降低环境与配乐总线的人声频段；非剧情空间配乐经独立 `MusicBus` 直连输出母线以避开室内与水下滤波，在无线电或近身对白期间平滑避让 −4.5 dB 并在近雷时瞬时让位。空气声与水声统一汇总至 `WorldMixBus`，暂停世界或窗口失焦时保持模拟即刻冻结，同时由常驻处理的会话淡入淡出器将 `WorldMixBus` 与 `MusicBus` 经 0.42 秒二次幂感知曲线平滑降至静音后再暂停声流，恢复巡视时在 0.28 秒内平滑淡回并续接对话位置；守望员倒地时以同等淡出曲线仅衰减 `WorldMixBus`、保持 `MusicBus` 持续循环不中断，并在最近检查点睁眼苏醒时平滑淡回世界声场。界面与辅助页可限制为必要声音，并调整背景和大小、来源和方向提示。字幕独立于总线音量，可在静音时提示必要事件。[音频设置](../../game/audio/AudioPreferences.cs) · [输出混音](../../world/soundscape/ImmersionAudio.Output.cs) · [会话淡入淡出](../../world/soundscape/ImmersionAudio.SessionFade.cs) · [撤离配乐调度](../../game/narrative/EvacuationMusicDirector.cs) · [字幕](../../game/audio/AcousticCaptions.cs)

04 台值班室的接收机使用同一无线电总线播放七号台通联。接收机播放英文试音，简中字幕显示实际口播，七号台身份由游戏内的台站标识显示。字幕随音频播放进度推进，暂停会同时停住语音和静电。供电波动改变静电和信号指针，完整收听后可在接收机确认并记录。录音为 hgl 的《Testing 1 2 3 4》，按 CC BY 3.0 剪辑并转换成单声道。[固定接收机](../../game/narrative/StationRadio.cs) · [原始录音](https://freesound.org/people/hgl/sounds/157781/) · [许可](https://creativecommons.org/licenses/by/3.0/)

新增素材先登记事件 ID、当前资源路径、替换位置与许可，再用表中指定的插槽替换。脚步、浪击、退水、浮标和试音的音源由强类型资源定义。外海浮标的瞬态通过世界音效总线，参与同一声部预算。运行 `& .\tools\check_audio_assets.ps1 -Release -WriteNotice` 可以核对启用条目并生成随发行包存档的素材署名。[素材需求表](../audio-requirements.csv) · [录音筛选与试听](../audio-sourcing.md) · [声音库](../../world/soundscape/acoustic_bank.tres)

## 回归

用 [Godot 入口](../validation.md#基础命令) 执行固定 60 Hz 和 Dummy 音频。路由测试比较同一信号在三条路径的 PCM，还检查门的开启和转身对高频与声像的影响。声部测试单独验证 120 个请求的预算、回收、热路径分配和循环相位。结合暴雨、雷声、涉水、撤离五段配乐和设置场景检查正式调用入口。[路由](../../tests/AudioRoutingTest.cs) · [声部](../../tests/AcousticVoiceBrokerTest.cs) · [配乐](../../tests/EvacuationMusicTest.cs) · [暴雨](../../tests/StormAcousticsTest.cs) · [雷声](../../tests/ThunderPropagationTest.cs) · [涉水](../../tests/CoastalTraversal.cs) · [设置](../../tests/PatrolSettingsTest.cs)

Windows 安装相应导出模板后，可从发行包复现同一泊位的 1×、20×、0× 和恢复到 1× 的采样。`audit` 记录被测音频回调的主线程用时、分配及声部计数。`audio-probe` 在 `user://` 写入 Master 总线的 32 位浮点 WAV。`squall` 工况在首段 1× 采样中触发近雷与试音。可追加 `night-mix` 选择夜间动态，或用 `audio-only` 暂停主视口 3D 绘制以排查混音。PCM 报告依赖 Python 和 NumPy，按 ITU-R BS.1770-5 计算 48 kHz 双声道响度及过采样峰值。[PCM 工具](../../tools/measure_audio_pcm.py) · [ITU-R BS.1770-5](https://www.itu.int/rec/R-REC-BS.1770-5-202311-I/en)

```powershell
.\watcher.exe --rendering-driver d3d12 --resolution 1920x1080 --audio-driver WASAPI -- voyage-replay audio-probe audit squall limit-60
.\watcher.exe --display-driver headless --audio-driver WASAPI -- voyage-replay audio-probe audit squall limit-60
python tools/measure_audio_pcm.py "$env:APPDATA/Godot/app_userdata/watcher/audio_squall_1x.wav" --max-true-peak -1
```

独立的原生短 IR 实验提供离线对照、导出回调计时和 Windows WASAPI 进程回环。测试结果、口径与剩余发行验收见实施记录。[原生实验](../../prototypes/audio_convolution/README.md) · [实施与验证](../tasks/audio-architecture.md)
