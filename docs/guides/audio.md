# 音频与声场

`WatchStation` 的 `Soundscape/Immersion` 持有总线和声部预算。工程无 `default_bus_layout.tres`。站点入树时以 `Master` 为终点动态创建总线，名称附实例 ID。下图省略后缀，各子总线向上一级发送。`LeviathanSubmerged` 由航行巨兽音频创建并接入站点的 `WaterEffects`。[站点总线](../../world/soundscape/ImmersionAudio.cs) · [输出总线](../../world/soundscape/ImmersionAudio.Output.cs) · [室内总线](../../world/soundscape/ImmersionAudio.Space.cs) · [巨兽水下总线](../../game/voyage/leviathan/VoyageLeviathanAudio.cs)

```text
Master
└─ Diegetic
   ├─ WorldMix
   │  ├─ WorldAir
   │  │  ├─ Exterior
   │  │  │  ├─ Ambience
   │  │  │  │  └─ Wind
   │  │  │  ├─ WorldEffects
   │  │  │  │  └─ Foghorn
   │  │  │  └─ Thunder
   │  │  ├─ ShelterAmbience
   │  │  ├─ Local
   │  │  │  ├─ Stone / Wood / Glass / Wheelhouse / Cave
   │  │  │  └─ KeeperEffort
   │  │  ├─ Radio
   │  │  └─ KeeperVoice
   │  ├─ Water
   │  └─ WaterEffects
   │     └─ LeviathanSubmerged
   └─ Music
```

室外风浪和雨声独立于拍岸、船艏拍水、浮标钟与雷声的音效电平。脚步、门、胸挂卡扣和工位按听者所在空间进入 `Local` 或对应的短混响，听者在驾驶棚内时发动机切入 `Wheelhouse`。屋顶和玻璃雨可经 `ShelterAmbience` 传入。男主呼吸与用力声走 `KeeperEffort → Local`，音效设置只在 `Local` 应用一次 `Effects` 增益，避免双重增益。空气声和无线电经 `WorldAir` 的浸没滤波，水下底声与入出水分别走 `Water` 和 `WaterEffects`。`Music` 独立直送 `Diegetic`，避开室内混响与浸没滤波。[总线与滤波](../../world/soundscape/ImmersionAudio.cs) · [增益设置](../../world/soundscape/ImmersionAudio.Output.cs)

## 声场和时间

- 灯塔石梯、值班室、灯室、工作艇驾驶棚和主岛海洞配置声学区。门的实际开度影响室外高频和门框内的风浪声像。房间离开后，已经发声的混响尾音可在原总线上衰减。[空间配置](../../world/soundscape/ImmersionAudio.Space.cs) · [门洞](../../world/soundscape/AcousticPortal.cs)
- 持续的远海声跟随海况。主岛岸线用海面位移和波峰上升速度推算触岸时间，Kittiwake 与 LEGACY 岸标用航行海面采样。16 米网格将近处撞击归并到四组 3D 声源，礁石、沙滩和木桩各用独立录音。浮标倾动驱动有阻尼的撞锤，在墙钟时间内限制重复敲击。[海岸求解](../../world/weather/Surf.cs) · [撞击声部](../../world/soundscape/shore/ShoreAcoustics.cs) · [浮标撞锤](../../world/soundscape/BuoyClapper.cs)
- 雷声波前以 343 米每环境秒传播。队列以站点局部坐标保存声源，航行原点迁移时仍保持相对位置。海岸采样和瞬态冷却同时受墙钟约束。环境暂停时停住环境循环与传播。8× 以上合并连续风浪和雨声的参数更新，限制同一帧的调度量。[波前规则](../../architecture/Watcher.Domain/Acoustics/AcousticWavefronts.cs) · [雷声装配](../../world/soundscape/thunder/StormThunder.cs)
- 声部预算为 32 路，环境底轨、世界事件和近身重点声有 8、16、8 路预留，空位可借用。声源按听者距离、响度及事件类别参与排序。远处循环保留相位，回到听距后续播。回收等待混音器跨过旧声部的结束斜坡。[分配规则](../../architecture/Watcher.Domain/Acoustics/AcousticVoicePolicy.cs) · [播放调度](../../world/soundscape/AcousticVoices.cs)

## 设置与制作

外海雾团用局部密度降低环境底声的高频，浮标钟和实体作业提示继续走各自的声路。下放水听器会压低发动机声并打开鲸鸣收听，巨兽水下声在 0.40 s 内过渡到水听器混音。收起后回到普通驾驶混音。鲸喷气、海豹入水、箱角撞击及挂筒等来物声用现有世界和近身声部预算。[外海声源](../../game/voyage/offshore/OffshoreSound.cs) · [巨兽混音](../../game/voyage/leviathan/VoyageLeviathanAudio.cs)

外海巨构的低频共振随浪高、风和距实体轮廓的距离变化。喷孔低鸣和礁区雾钟使用现有世界声部与方向字幕。平台甲板下的雨声按顶盖遮蔽渐弱。黑礁内手持电台试音使用无线电总线叠加沙声，离开后恢复。[外海声源](../../world/voyage/obstacles/VoyageObstacleAudio.cs) · [礁区航行](voyage.md#北海区巨构与礁险)

暂停菜单的声音页设置主音量、环境、音效、对白、配乐、自然或夜间动态范围与声音字幕。`Diegetic` 峰值限制器预增益为 4 dB，限幅为 −2 dBFS。主音量 100% 使用该输出电平，夜间在同一总线启用压缩。辅助设置可只显示必要声音的字幕，并调整字幕背景、大小、来源和方向提示。字幕独立于总线音量，可在静音时提示必要事件。[音频设置](../../game/audio/AudioPreferences.cs) · [字幕](../../game/audio/AcousticCaptions.cs)

`Radio` 依次经过高通、低通及驱动量为 0.09 的 Atan 饱和，通带为 340–3200 Hz。无线电或近身对白活跃时，`Ambience`、`ShelterAmbience` 和 `Music` 的 EQ 索引 5–7 降至 −5 dB。`Music` 另做 −4.5 dB 的整体避让，近雷还可增加最多 2.5 dB 的衰减。[输出混音](../../world/soundscape/ImmersionAudio.Output.cs)

暂停或窗口失焦时，模拟立即冻结，`WorldMix` 与 `Music` 以 0.42 s 的二次振幅曲线淡至静音后暂停声流。恢复巡视时在 0.28 s 内淡回并续接对白。守望员倒地时，`WorldMix` 以同样的 0.42 s 淡出，配乐持续播放。检查点睁眼时，世界声场在 0.55 s 内恢复。[会话淡入淡出](../../world/soundscape/ImmersionAudio.SessionFade.cs) · [倒地与睁眼](../../game/Main.KeeperVitals.cs) · [撤离配乐调度](../../game/narrative/EvacuationMusicDirector.cs)

04 台值班室的接收机使用同一无线电总线播放七号台通联。接收机播放英文试音，简中字幕显示实际口播，七号台身份由游戏内的台站标识显示。字幕随音频播放进度推进，暂停会同时停住语音和静电。供电波动改变静电和信号指针，完整收听后可在接收机确认并记录。录音为 hgl 的《Testing 1 2 3 4》，按 CC BY 3.0 剪辑并转换成单声道。[固定接收机](../../game/narrative/StationRadio.cs) · [原始录音](https://freesound.org/people/hgl/sounds/157781/) · [许可](https://creativecommons.org/licenses/by/3.0/)

新增素材先登记事件 ID、当前资源路径、替换位置与许可，再用表中指定的插槽替换。脚步、浪击、退水、浮标和手持试音由强类型资源定义。外海浮标的瞬态通过世界音效总线，参与同一声部预算。[素材需求表](../audio-requirements.csv) · [录音筛选与试听](../audio-sourcing.md) · [声音库](../../world/soundscape/acoustic_bank.tres)

| 工具 | 用途 |
| --- | --- |
| [process_raw_sounds.py](../../tools/process_raw_sounds.py) | 实录音效母带、无缝循环与雷声编码 |
| [process_sound2_leviathan.py](../../tools/process_sound2_leviathan.py) | 深海巨兽 8 个槽位及 `sound2` 环境素材母带 |
| [build_wind_water_beds.py](../../tools/build_wind_water_beds.py) · [build_boat_water_audio.py](../../tools/build_boat_water_audio.py) | 风水底轨、入出水及艇体破浪和桨水循环 |
| [build_shore_rain_audio.py](../../tools/build_shore_rain_audio.py) · [blend_procedural_wind_water.py](../../tools/blend_procedural_wind_water.py) | 岸浪与海面雨声母带，以及 7 路风水文件的离线 75/25 混合 |
| [process_evac_music.py](../../tools/process_evac_music.py) · [measure_audio_pcm.py](../../tools/measure_audio_pcm.py) | 撤离音乐母带、循环衔接，以及运行采样的响度与峰值校验 |

发布校验使用 `& .\tools\check_audio_assets.ps1 -Release`。当前首个阻塞项是 `radio.station_seven.speech`。台账将它登记为场景绑定，实际由 `StationRadio` 从 `transmissions.json` 取路径并在运行时加载。校验因场景中没有对应的音频资源绑定而退出。绑定校验通过后可加 `-WriteNotice` 生成发行署名。[校验脚本](../../tools/check_audio_assets.ps1) · [固定接收机](../../game/narrative/StationRadio.cs) · [通联目录](../../game/narrative/data/transmissions.json)

## 回归

用 Godot 入口执行固定 60 Hz 和 Dummy 音频。路由测试比较同一信号在三条路径的 PCM，还检查门的开启和转身对高频与声像的影响。[基础命令](../validation.md#基础命令) · [AudioRoutingTest](../../tests/AudioRoutingTest.cs)

| 工况 | 用例 |
| --- | --- |
| 120 个声部请求的预算、回收、热路径分配和循环相位 | [AcousticVoiceBrokerTest](../../tests/AcousticVoiceBrokerTest.cs) |
| 雾号首次到达、周期、距离与艇发动机启动接续 | [LighthouseFoghornTest](../../tests/LighthouseFoghornTest.cs) |
| 撤离五段配乐、暂停续播和倒地／睁眼淡变 | [EvacuationMusicTest](../../tests/EvacuationMusicTest.cs) |
| 正式入口的设置恢复、声场与总线路由 | [Wave1BRegressionTest](../../tests/Wave1BRegressionTest.cs) · [PatrolSettingsTest](../../tests/PatrolSettingsTest.cs) |
| 暴雨声学、雷声波前和涉水 | [StormAcousticsTest](../../tests/StormAcousticsTest.cs) · [ThunderPropagationTest](../../tests/ThunderPropagationTest.cs) · [CoastalTraversal](../../tests/CoastalTraversal.cs) |

Windows 安装相应导出模板后，可从发行包复现同一泊位的 1×、20×、0× 和恢复到 1× 的采样。`audit` 记录被测音频回调的主线程用时、分配及声部计数。`audio-probe` 在 `user://` 写入 Master 总线的 32 位浮点 WAV。`squall` 工况在首段 1× 采样中触发近雷与试音。可追加 `night-mix` 选择夜间动态，或用 `audio-only` 暂停主视口 3D 绘制以排查混音。PCM 报告依赖 Python 和 NumPy，按 ITU-R BS.1770-5 计算 48 kHz 双声道响度及过采样峰值。[PCM 工具](../../tools/measure_audio_pcm.py) · [ITU-R BS.1770-5](https://www.itu.int/rec/R-REC-BS.1770-5-202311-I/en)

```powershell
.\watcher.exe --rendering-driver d3d12 --resolution 1920x1080 --audio-driver WASAPI -- voyage-replay audio-probe audit squall limit-60
.\watcher.exe --display-driver headless --audio-driver WASAPI -- voyage-replay audio-probe audit squall limit-60
python tools/measure_audio_pcm.py "$env:APPDATA/Godot/app_userdata/watcher/audio_squall_1x.wav" --max-true-peak -1
```

独立的原生短 IR 实验提供离线对照、导出回调计时和 Windows WASAPI 进程回环。测试结果、口径与剩余发行验收见实施记录。[原生实验](../../prototypes/audio_convolution/README.md) · [实施与验证](../tasks/audio-architecture.md)
