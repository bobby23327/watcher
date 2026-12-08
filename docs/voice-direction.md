# 《碧海之巅》英文干声配音导演手册

录音棚使用 [逐句录音表](voice-recording-sheet.csv) 按演员批次、通联 ID 和 Cue # 检索。英文为演出文本，中文字幕用于校对意思和上屏时长。下列英文情景和导演批注可直接交演员。所有新录项最终按一个通联交一条英文干声音轨，自语音轨中的两句为独立变体。

本手册的 23 条英文棚录音轨均为 `planned`。现役音轨包括旧七号台试音，以及撤离篇 12 条英文和 12 条简中合成语音。男主 30 项人声效已接触发器，93 个 WAV 变体仍待录。[通联目录](../game/narrative/data/transmissions.json) · [男主人声效表](keeper-vocal-sfx-sheet.csv) · [人声效配置](../game/narrative/data/keeper_vocal_sfx.json)

## 录音与交付

| 项目 | 交付规格 |
| --- | --- |
| 母带 | 48 kHz / 24-bit / 单声道线性 PCM WAV。整条选版做一次增益校准，样本峰值 −3 dBFS。保留未处理的原始录音和选版。 |
| 房间与底噪 | 开录前用当次麦距、增益录至少 3 秒室内底声，确认 RMS 低于 −60 dBFS。使用防喷罩，保持声轴和坐姿，句头与词尾都要有可剪的余量。 |
| 干声 | 禁止自加无线电失真、磁带噪声、混响、风雨、机械声、回声和音乐。关掉录制链上的门限、自动增益和有声染的动态处理。搭声用另一轨监听，交付 WAV 内只留演员的声音及必要的自然气息。 |
| 录版 | T01 通读整段，T02 保持节拍补一版更贴近实际作业的读法，T03 补难字、气息和数字。标 4 Takes 的段落另录一次关键句与前后接句。录音师报 ID、Cue #、Take 后留空，场记及倒数只保存在分版工作轨。 |
| 文件 | 交付路径按每张脚本卡的 `target_wav`，目录为 `res://game/narrative/voice/en/`。小写、下划线分词、扩展名 `.wav`。例如 `tx_holt_01_tide_cave.wav`。分版文件在棚内工作目录加 `_t01`、`_t02`，交选版时去掉后缀。 |
| 时间码 | 每个文件独立从 0.00 s 起算。新录音预留 0.20 s 头部净空及末句后约 0.30 s 尾空。录音表提供预计字幕首尾，剪好干声后按成品波形把句口、落尾和相邻间隙同步到录音表、手册及游戏时间轴。导入时保留 WAV 的前导时间与非循环设置。 |
| 审听 | 串听同一角色的台号、数字、词尾和麦距。按成品时间轴审听两次，先听干声和中文上屏，再连同现有载波、风浪与仪器声试听。人工核对四秒间隔、压力数字和磁倾动作。 |

### 游戏端效果链

| 通道 | 混音侧处理 |
| --- | --- |
| `station_radio` / `handheld_radio` | 现有 `RadioBus` 先经 340 Hz 高通、再经 3200 Hz 低通，随后使用驱动量 0.09 的 Atan 失真。接收机载波、起落与静电由运行时单独混入。堡垒复发的两次来句已经写入同一干声音轨的时间轴，混音按各段调整接收质感。 |
| `field_tape` | 磁带播放链按计划由游戏端施加轻度带宽收窄与饱和，带底、机芯声和少量走带漂移使用独立声部。走带变化保留数字、辅音和字幕落点，空间感随播放器位置进入声场。 |
| `keeper_remark` | 近口、低声但有声带支撑的本地自语。保留临场环境声；混音时维持磁针触盖、雾钟及水听器脉冲的可辨性。 |

[现行 RadioBus](../world/soundscape/ImmersionAudio.Output.cs) · [接收机载波](../game/narrative/StationRadioOutput.cs) · [音频与声场](guides/audio.md)

## 选角档案

### Maren Lindholm · Coast Station Seven

- **年龄 / 声线**　36 岁。女中音或偏低的女声，声带接触稳，齿音干净。Voice reference is a northern British coast station duty officer. Use a light North Sea coastal colouring and keep the call sign, letters and digits equally legible.
- **岗位 / 性格**　值班长，先看时钟再看表格，口吻克制，信任可核对的记录。She speaks to another trained operator over a limited circuit. Slight changes of weight distinguish the fields of a report. Warmth appears briefly in the last sign-off when she considers the person climbing the tower.
- **表演红线**　避开舞台播音、刻意悬疑、情绪性提速和喊话。Record the original watch as she lived it. The listener's storm, the stale UTC and the replay belong to what happens years later.

### Arthur Holt · Former WATCH 04 keeper

- **年龄 / 声线**　52 岁。中低男声，有磨损感，辅音实，气息自然。Light North Sea or east-coast Scottish port English. A little regional colour in vowels is welcome. Keep units, instrument names and final consonants immediately readable.
- **岗位 / 性格**　老守望员兼仪器技师。手在干活，趁能看清读数时按下磁带机。He is making a work note to himself or leaving a job for the relief. A short thought or intake goes at a natural break. A quiet cough can be caught as a separate pickup between phrases when the cold warrants it.
- **表演红线**　避开海盗腔、粗哑造型、对空讲述故事和用换气模仿风浪。保留像看仪器般自然的短停顿，名词、动作和数值始终清楚。

### Keeper · Incoming WATCH 04 keeper

- **年龄 / 声线**　选角听感 30–45 岁。性别不限，使用低中音区，声音近、轻且可辨。Plain British maritime English with understated coastal colour. Each thought should fit an ordinary breath.
- **岗位 / 性格**　新任守望员，一边操舵或拿仪器，一边把刚看到的事低声落到一个动作上。The breath settles into a decision. Let the vowel carry enough voice to be heard against normal sea noise.
- **表演红线**　避开英雄腔、刻意耳语、痛呼和向听众解释剧情。每个变体都留给同一次实际操作，句尾收干净，把听觉让回海况和仪表。

### 报读与连续性

| 读项 | 录音口径 |
| --- | --- |
| WATCH 04 | 台号统一说 `WATCH Zero Four`。第七海事岸台话筒前说 `Coast Station Seven`，字幕显示沿用既有台名。 |
| UTC 与气压 | UTC 逐字母读 U T C。分钟数和气压按各卡的英文词逐字读。`millibar` 是角色使用的年代用语，中文字幕以等值的百帕显示。风力按蒲福级数读，潮相按观察处的潮尺理解。 |
| 人名与地名 | 本次棚内约定 `Maren Lindholm` 读 MAH-ren LIND-hohlm，`Kittiwake` 读 KIT-ih-wayk。`Wrack` 同 rack，`Shoal` 与 coal 押韵，`Meridian` 读 muh-RID-ee-un。 |
| 英文标记 | `[0.35s pause]` 为句内停顿，`[eyes on the glass]` 为动作，`[quiet exhale]` 为允许留下的轻气息。下划线之间的字为轻重音。演员仅说标记外的英文。 |
| 堡垒复发 | `tx.stn07.act3_fortress_echo` 的 Cue 1 从 0.20 s 起，Cue 2 从 4.20 s 起。回句保留 Cue 1 的吸气、词宽和断句，低一点的 Four 是唯一微偏。四秒按两次 WATCH 的词头测。 |
| 自语变体 | 录音棚逐句独立报板。游戏选中一条自语后以该条的 `textKey` 匹配同音轨中的 cue。各 WAV 内的两段时间分别标记变体，两段之间给足剪辑余量。 |

[Met Office 海事报文术语](https://weather.metoffice.gov.uk/guides/coast-and-sea/glossary) · [NOAA 水下声学观测](https://oceanexplorer.noaa.gov/technology/acoustics/)

## 场景连续性与可验证线索

Meridian 是北境海事局和地球物理署在 1960 年代末布设的虚构实验中继网。远海测站、富磁礁体、旧岸台短波及 WATCH 04 的光学同步由玩家逐步连起来。Maren 的声音来自旧播报和中继复发。Holt 记录的是接班前的实际作业。Keeper 只对眼前可确认的事低声作出判断。

| 幕次 | 玩家能交叉查验的细节 |
| --- | --- |
| 1 · WATCH 04 | 旧联报为 06:00 满潮、1008 百帕、三级西北风、无云。用值班钟、港口潮尺、气压表及窗外风雨核对记录时效。Holt 记录 −0.6 米的洞槛露出读数，实际进出仍看潮向、涌浪和高岩台。 |
| 2 · SPIT、平台、KITTIWAKE | 退潮见旧四号标与扭断的链端。沿平台内侧支腿与流尾复核挂筒，在接收窗里拿 06:00 重报与第二路载波比对。Kittiwake 的浮筒、岸塔和镜内分划提供独立参照。 |
| 3 · 海堡、LEGACY、WRACK | 背浪处用秒针量两次呼号起音。旧瞭望哨可读同一张验测单的盖章、紫外墨迹和分栏，浮标堆则用离铁栏前后的磁倾找出剩磁仪芯。 |
| 4 · SHOAL、东深槽、黑礁、外海 | 用残标环礁的两处视点配望远镜分划定搜寻扇区。漂航熄机后用水听器与秒表复查脉冲间隔，再与两趟磁倾测线及静海杯纹对照。远海记录匣把这些读数与岸台纸带、断桥测线和边界折射联系起来。 |
| 5 · WATCH 04 灯室 | 先稳住供电。玩家可并读 LEGACY 的旧验测单、光束扫过的时刻与远端回读，再用琥珀、紫外、红外实际操作滤架。停播录音提供当年读数和最后一句叮嘱。只有收到光学回读的工况使用尾声应答。 |

海图制作核对以 WATCH 为原点、东为正 X、南为正 Z。SPIT 在 WATCH 以东约 0.87 km，平台一号在东南约 0.99 km，KITTIWAKE 在南方约 1.66 km，LEGACY 在西南约 1.41 km，WRACK 在东偏北约 1.62 km。海堡一号在 LEGACY 北偏东，`magnetite-02` 在北偏东，`magnetite-01` 在东偏南，`magnetite-03` 是南侧黑礁。倾覆勘测船在南侧黑礁以外的偏东一侧。台词使用相对地标和仪表读数，航线距离留作制作核对。

[北海区海图](../world/voyage/north_reach.tres) · [巨构与黑礁布点](../world/voyage/obstacles/layout/north_reach_obstacles.tres) · [东深槽测区](../world/voyage/north_reach_hydrography.tres) · [站点与关卡](gdd/station.md)

## 录音脚本卡

每行的起止秒数都以目标文件的起点为基准。脚本卡及录音表采用同一套英文标记、字幕和句注。建议 WPM 以实际有声词组计，句间净空及指定句内停顿另留。

| 演员 | 新录音轨 | Cue 数 | 英文词数 | 预计文件合计（s） |
| --- | --- | --- | --- | --- |
| Maren Lindholm | 9 | 39 | 300 | 160.65 |
| Arthur Holt | 8 | 36 | 430 | 244.22 |
| Keeper | 6 | 12 | 72 | 42.64 |
| 合计 | 23 | 87 | 802 | 447.51 |

英文词数按干净字幕统计，缩写、连字符词和带撇号的词各按一个词计。时长含每条头尾净空、句间停顿、自语变体及堡垒复发。下表从新录批次开始。

### `tx.stn07.act1_routine`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `A_MAREN` · Maren Lindholm |
| 幕次／地点 | 第 1 幕 · WATCH 04 watch room |
| 通道／状态 | 固定电台 `station_radio` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_stn07_act1_routine.wav` |
| 录音前情 | You are at the Coast Station Seven desk reading the dawn observations to WATCH 04. Your sheet includes WATCH 04's high-water report and a clear sky. Years later the listener has a storm and a low tide outside the window. |
| 情绪弧线 | Check in → read the sheet → ask for a clock comparison. |
| 语速与节奏 | 134 WPM · 常规句间净空约 0.32 s |
| 麦距与气息 | 18 cm, 15° off axis, even breath. |
| Avoid | Play the dawn you observed. Keep the clock and tide free of irony or a knowing pause. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–3.95 | [on the second hand] WATCH _Zero Four_, this is Coast Station Seven. | WATCH Zero Four, this is Coast Station Seven. | 守望零四，这里是第七海事岸台。 | Say Zero Four as two even beats. Drop gently on Seven as if the other station already knows your voice. |
| 2 | 4.27–8.42 | WATCH reports high water at _zero six hundred_ UTC. | WATCH reports high water at zero six hundred UTC. | 守望台报，协调世界时 06:00 满潮。 | Place high water plainly, then read the four-digit time at a steady rate. Say the letters U T C separately. |
| 3 | 8.74–12.04 | Barometer _one zero zero eight_ millibars, steady. | Barometer one zero zero eight millibars, steady. | 气压 1008 百帕，平稳。 | Make all four digits readable over a bad circuit. Bring steady down to the same pitch as Barometer. |
| 4 | 12.36–15.21 | Wind northwest force _three_, sea slight. | Wind northwest force three, sea slight. | 西北风，三级，轻浪。 | Keep the wind vector together. Give three a clean end, then reset for sea slight. |
| 5 | 15.53–17.48 | Visibility _good_, no cloud. | Visibility good, no cloud. | 能见度良好，无云。 | Read good as a category on the form. Give cloud a short, settled ending. |
| 6 | 17.80–20.20 | Report your _clock error_, over. | Report your clock error, over. | 请报你台钟差，完毕。 | Put the weight on clock error. Separate over with a small release of air and leave space for a reply. |

### `tx.stn07.act2_platform_bleed`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `A_MAREN` · Maren Lindholm |
| 幕次／地点 | 第 2 幕 · Platform 01, radio pocket |
| 通道／状态 | 手台 `handheld_radio` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_stn07_act2_platform_bleed.wav` |
| 录音前情 | You are running a routine comparison over two circuits. Later the same check bleeds into a handheld set among the platform legs. The operator there can compare the time with the watch room log and hear a second carrier under the first. |
| 情绪弧线 | Identify the circuit → repeat the time → finish the check. |
| 语速与节奏 | 132 WPM · 常规句间净空约 0.30 s |
| 麦距与气息 | 18 cm, 15° off axis, supported consonants. |
| Avoid | Keep the whole fragment intelligible. The mix supplies fading and bleed. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–3.05 | WATCH Zero Four, _Coast Station Seven_. | WATCH Zero Four, Coast Station Seven. | 守望零四，这里是第七海事岸台。 | Keep the spacing from the dawn call. Carry the consonants through the station name with the same breath. |
| 2 | 3.35–6.20 | _Zero six hundred_ UTC, time check. | Zero six hundred UTC, time check. | 协调世界时 06:00，校时。 | Match the earlier time read, especially the onset of zero and the length of hundred. |
| 3 | 6.50–10.75 | Platform watch, log each _carrier_ as it comes up. | Platform watch, log each carrier as it comes up. | 平台值班员，各路载波一出来就记下。 | Address a second operator with a small reset. Put carrier ahead of log in emphasis. |
| 4 | 11.05–15.30 | Hold your tuning till the _weaker_ carrier drops, over. | Hold your tuning till the weaker carrier drops, over. | 弱载波消失以前，保持当前调谐，完毕。 | Keep weaker audible with a slight lift. Let drops and over fall separately without trailing off. |

### `tx.stn07.act3_fortress_echo`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `A_MAREN` · Maren Lindholm |
| 幕次／地点 | 第 3 幕 · Fortress 01, lee water |
| 通道／状态 | 手台 `handheld_radio` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_stn07_act3_fortress_echo.wav` |
| 录音前情 | The original trial uses the sheltered water by the sea fort. You speak one call at the desk. The listener at the fort hears the same call four seconds after its first onset. Two cue slots capture that return with a small inflection change. |
| 情绪弧线 | Give the clearance → repeat the exact timing → resume the test instruction. |
| 语速与节奏 | 142 WPM · 常规句间净空约 0.34 s |
| 麦距与气息 | 18 cm, 15° off axis, same stance on both calls. |
| Avoid | Keep both calls at the same level. Avoid a ghost voice, audible surprise or a second electronic echo. |
| Takes | 4 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–3.30 | [clean call] WATCH Zero Four, hold in the _lee_. | WATCH Zero Four, hold in the lee. | 守望零四，在背浪处待命。 | Land lee cleanly. Mark the onset of WATCH for the editor and preserve the full breath through Four. |
| 2 | 4.20–7.30 | [match Cue 1, slightly lower on Four] WATCH Zero Four, hold in the _lee_. | WATCH Zero Four, hold in the lee. | 守望零四，在背浪处待命。 | Match the first cue's word lengths and breath. Let Four settle a little lower, then return to the original contour on hold. |
| 3 | 7.64–10.74 | Mark each call on the _seconds hand_. | Mark each call on the seconds hand. | 按秒针记下每次呼叫的时刻。 | Give seconds its full first syllable. The instruction should register as a normal stopwatch task. |
| 4 | 11.08–14.63 | Keep the set open through the _gap_, over. | Keep the set open through the gap, over. | 间隔中保持接收，完毕。 | Keep gap short with a clear final consonant. Over follows at the same working volume. |

### `tx.stn07.act3_legacy_archive`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `A_MAREN` · Maren Lindholm |
| 幕次／地点 | 第 3 幕 · LEGACY, sub-island lookout |
| 通道／状态 | 固定电台 `station_radio` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_stn07_act3_legacy_archive.wav` |
| 录音前情 | A relief operator at the old lookout has a stamped test sheet and a boat still in the channel. You have the optical test schedule in front of you and need an entry in the lookout log before the next sweep. |
| 情绪弧线 | Call the lookout → keep navigation safe → ask for a timed entry. |
| 语速与节奏 | 126 WPM · 常规句间净空约 0.38 s |
| 麦距与气息 | 18 cm, 15° off axis, quiet open vowels. |
| Avoid | Leave the marked sheet to the listener. Avoid a coded whisper or a lecture about filters. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–3.70 | _Legacy lookout_, this is Coast Station Seven. | Legacy lookout, this is Coast Station Seven. | 旧双岛瞭望哨，这里是第七海事岸台。 | Treat Legacy lookout as one address. Finish Seven on a narrow falling pitch. |
| 2 | 4.08–8.53 | Keep _amber_ showing while the boat's in the channel. | Keep amber showing while the boat's in the channel. | 艇还在航道里，先保持琥珀灯。 | Give amber two clean syllables. Let channel carry the everyday reason for the instruction. |
| 3 | 8.91–13.81 | On the test sheet, check the ink _under_ the stamp. | On the test sheet, check the ink under the stamp. | 看验测单上，盖章下面那层墨迹。 | Keep a small turn at the comma. Tilt the emphasis toward under with a precise change of pitch. |
| 4 | 14.19–18.64 | Log the return against the lamp's _next_ sweep, over. | Log the return against the lamp's next sweep, over. | 按灯的下一次扫过来记回讯时刻，完毕。 | Use one breath up to sweep. Mark next with consonants and give the reply slot after over. |

### `tx.stn07.act4_aurora_drift`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `A_MAREN` · Maren Lindholm |
| 幕次／地点 | 第 4 幕 · North Reach, black-reef survey leg |
| 通道／状态 | 手台 `handheld_radio` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_stn07_act4_aurora_drift.wav` |
| 录音前情 | You are calling a night survey with an auroral arc overhead. The boat has a shore mark available when the dial drifts. The observations must line up in the books at the end of the run. |
| 情绪弧线 | Mark the minute → give conditions → ask for repeatable readings. |
| 语速与节奏 | 130 WPM · 常规句间净空约 0.32 s |
| 麦距与气息 | 18 cm, 15° off axis, fuller voice through the numbers. |
| Avoid | Keep the aurora an item on the report. Avoid awe, a heroic lift on shore mark or urgency added to the last cue. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–4.05 | WATCH Zero Four, _two three four zero_ UTC. | WATCH Zero Four, two three four zero UTC. | 守望零四，协调世界时 23:40。 | Give every digit the same weight so the first two stay distinct. Close the last letter of UTC cleanly. |
| 2 | 4.37–7.77 | Aurora overhead, visibility _good_ below the arc. | Aurora overhead, visibility good below the arc. | 头顶有极光，光弧下方能见度良好。 | Read overhead as an ordinary sky observation. Place good lightly in the second clause. |
| 3 | 8.09–11.49 | Take your reference from the _shore mark_. | Take your reference from the shore mark. | 用岸标作方位参照。 | Put shore mark on a single stress group. Let reference pass in connected speech. |
| 4 | 11.81–15.66 | Log the needle's _dip_ on each pass, over. | Log the needle's dip on each pass, over. | 每趟经过都记下磁针的下倾，完毕。 | Keep dip short and unblurred. Each pass should have the same weight as any other instruction. |

### `tx.stn07.act4_dead_calm`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `A_MAREN` · Maren Lindholm |
| 幕次／地点 | 第 4 幕 · East Trough, abnormal dead calm |
| 通道／状态 | 手台 `handheld_radio` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_stn07_act4_dead_calm.wav` |
| 录音前情 | You are reading an earlier sea trial to the launch. The anemometer still registers west force five while the sea observation is smooth. The watch room has a cup on a shelf and the launch has a listening log. |
| 情绪弧线 | Read the conflicting observations evenly → request two independent checks → sign off. |
| 语速与节奏 | 126 WPM · 常规句间净空约 0.42 s |
| 麦距与气息 | 18 cm, 15° off axis, normal low-effort airflow. |
| Avoid | Keep the discrepancy in the readings. Avoid a whisper on smooth or a frightened inhalation. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–4.65 | WATCH Zero Four, wind west force five, sea _smooth_. | WATCH Zero Four, wind west force five, sea smooth. | 守望零四，西风五级，海面平静。 | Use three even report groups. Let smooth finish as matter of fact as wind west. |
| 2 | 5.07–9.02 | Check the cup on the _shelf_ for vibration. | Check the cup on the shelf for vibration. | 看看架上的杯子有没有震动。 | Land shelf in one beat and keep the end of vibration audible. Give it the same attention as a gauge. |
| 3 | 9.44–12.94 | Note the far horizon if it _lifts_. | Note the far horizon if it lifts. | 远处海平线若有抬升，记下来。 | Let lifts carry the change and stop on the final s. No upward question at the end. |
| 4 | 13.36–18.26 | Keep the surface log _separate_ from the listening log, over. | Keep the surface log separate from the listening log, over. | 海面观测和水下听测分开记录，完毕。 | Give the two instances of log equal length, with one small stress on separate. |

### `tx.stn07.act4_boundary_warning`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `A_MAREN` · Maren Lindholm |
| 幕次／地点 | 第 4 幕 · North Reach, outer chart limit |
| 通道／状态 | 手台 `handheld_radio` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_stn07_act4_boundary_warning.wav` |
| 录音前情 | You are broadcasting a survey limit notice to working boats. Crews near the edge report a wavering horizon and unreliable equipment. You need them to keep sea room for the turn. |
| 情绪弧线 | Announce the notice → give a visual check → make the turn practical. |
| 语速与节奏 | 138 WPM · 常规句间净空约 0.30 s |
| 麦距与气息 | 18 cm, 15° off axis, firm unforced breath. |
| Avoid | Maintain working urgency. Avoid distress-call volume and leave the helmsman time to respond. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–3.80 | All stations, Coast Station Seven, _survey limit_ notice. | All stations, Coast Station Seven, survey limit notice. | 各台注意，这里是第七海事岸台，现通报勘测水域边界。 | Give each address its own beat, then put survey limit on a single breath. |
| 2 | 4.10–8.60 | If the horizon _bends_, check the last fixed mark astern. | If the horizon bends, check the last fixed mark astern. | 海平线若有扭曲，回看船尾方向最后一个固定标志。 | Lift bends by a fraction, then follow the rest down. Let astern finish intelligibly. |
| 3 | 8.90–12.50 | Turn inside the line with _room_ to spare. | Turn inside the line with room to spare. | 留足掉头余地，在界线以内转向。 | Keep turn a firm verb at speaking level. Give room enough length to register as the practical constraint. |
| 4 | 12.80–16.40 | Recheck your bearing _clear_ of the limit, out. | Recheck your bearing clear of the limit, out. | 退出边界附近后，复核方位，通联结束。 | One smooth drop through clear of the limit. Set out apart with a closed ending and no invitation to reply. |

### `tx.stn07.act5_cloudwall_final`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `A_MAREN` · Maren Lindholm |
| 幕次／地点 | 第 5 幕 · WATCH 04, lantern room |
| 通道／状态 | 固定电台 `station_radio` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_stn07_act5_cloudwall_final.wav` |
| 录音前情 | This is Coast Station Seven's last scheduled transmission before the Bureau closes the station. A severe gale is outside and one watch launch may still be out. You have been through the tower in weather like this and remember what the steps are like. |
| 情绪弧线 | Read the last observations → close the station on procedure → spare a word for the person on watch. |
| 语速与节奏 | 122 WPM · 常规句间净空约 0.38 s |
| 麦距与气息 | 18 cm, 15° off axis, room for a small final breath. |
| Avoid | Keep full breath support through the closure. No farewell speech, broken voice or relief before the last word. |
| Takes | 4 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–5.25 | All stations, Coast Station Seven, _one seven four zero_ UTC. | All stations, Coast Station Seven, one seven four zero UTC. | 各台注意，这里是第七海事岸台，协调世界时 17:40。 | Use the same spacing as the survey minute. Let the timestamp complete the heading. |
| 2 | 5.63–9.23 | Barometer _nine seven six_ millibars, falling quickly. | Barometer nine seven six millibars, falling quickly. | 气压 976 百帕，快速下降。 | Separate the digits with even articulation. Read quickly as part of the pressure tendency. |
| 3 | 9.61–13.21 | Southwest force _nine_, visibility poor in rain. | Southwest force nine, visibility poor in rain. | 西南风，九级，雨中能见度差。 | Keep force nine level and give poor in rain a brief downward finish. |
| 4 | 13.59–18.64 | This station _ceases service_ at the end of this transmission. | This station ceases service at the end of this transmission. | 本次通联结束后，本台撤编停播。 | Allow one firm stress on ceases service. Finish transmission with the same formality as the first call. |
| 5 | 19.02–24.07 | Keep the harbour light burning while there's a _boat_ out. | Keep the harbour light burning while there's a boat out. | 只要还有艇没回来，港灯就亮着。 | Let boat take a little more time than the surrounding words. Keep the instruction useful and address whoever is at the board. |
| 6 | 24.45–28.75 | WATCH Zero Four, [0.45s pause] mind the _steps_. [0.25s pause] Out. | WATCH Zero Four, mind the steps. Out. | 守望零四，楼梯上当心。通联结束。 | After the call sign, use a small real pause before mind. Ease the edge of steps by a fraction and close on Out in your normal voice. |

### `tx.stn07.act5_epilogue_response`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `A_MAREN` · Maren Lindholm |
| 幕次／地点 | 第 5 幕 · WATCH 04, lantern-room receiver |
| 通道／状态 | 固定电台 `station_radio` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_stn07_act5_epilogue_response.wav` |
| 录音前情 | You are logging a routine optical return during a bench test years earlier. The old relay can deliver this response if its readback circuit is still receiving the lamp. The new keeper has their own clock and may be hearing it for the first time. |
| 情绪弧线 | Acknowledge the station → register the optical return → hand the log back to the receiver. |
| 语速与节奏 | 124 WPM · 常规句间净空约 0.38 s |
| 麦距与气息 | 18 cm, 15° off axis, spare and even. |
| Avoid | Keep the response procedural. Avoid playing a reunion, a voice coming back to life or a verdict on the keeper's filter. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–3.25 | WATCH Zero Four, _Coast Station Seven_. | WATCH Zero Four, Coast Station Seven. | 守望零四，这里是第七海事岸台。 | Start as if already on duty. Match the dawn call's volume and leave a short opening for the reply. |
| 2 | 3.63–5.73 | Optical test return _received_. | Optical test return received. | 收到光学测试回讯。 | Keep received on an ordinary fall. The emphasis confirms reception and stops there. |
| 3 | 6.11–10.11 | Log the return on your _own_ clock, over. | Log the return on your own clock, over. | 请按你台的时钟记录回讯，完毕。 | Give own a light stress. Finish with the same reply slot as an ordinary test. |

### `tx.holt.01_tide_cave`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `B_HOLT` · Arthur Holt |
| 幕次／地点 | 第 1 幕 · WATCH 04, tide cave |
| 通道／状态 | 现场磁带 `field_tape` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_holt_01_tide_cave.wav` |
| 录音前情 | You have reached the dry ledge during the ebb and can see the gauge and the wet lip of the cave together. Your recorder is in your free hand. Put the reading on tape while you can still see it, then add what you saw at the bar on the way in. |
| 情绪弧线 | Name the job → check the gauge → remember the old buoy. |
| 语速与节奏 | 118 WPM · 常规句间净空约 0.44 s |
| 麦距与气息 | 14 cm, 25° off axis, one quiet breath between observations. |
| Avoid | Keep the tide reading exact. Avoid a pirate voice, loud handling of the recorder or instructions delivered to an audience. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–3.40 | [settle the recorder] Holt, WATCH Zero Four, _cave_ check. | Holt, WATCH Zero Four, cave check. | 霍尔特，守望零四，记一下潮洞情况。 | Say your name and station through one easy breath. Cave is the reason you stopped to record. |
| 2 | 3.84–10.09 | The sill showed at _minus zero point six_ metres on the gauge. | The sill showed at minus zero point six metres on the gauge. | 潮尺到负 0.6 米，洞口石槛才露出来。 | Keep minus fully voiced. Read the decimal as if checking it a second time with your eyes. |
| 3 | 10.53–15.78 | Give the _wash_ a moment to drain off the lip. | Give the wash a moment to drain off the lip. | 等涌上来的水从石槛上退干净。 | Leave some weight on wash, then let lip end cleanly. You are watching the water move as you speak. |
| 4 | 16.22–23.47 | If the mark starts to cover, use the _high ledge_ on the way out. | If the mark starts to cover, use the high ledge on the way out. | 水要是开始漫过标线，出去时就踩高处的岩台。 | Take starts to cover in one thought. Slightly lean on high ledge and keep the final words moving. |
| 5 | 23.91–31.66 | [remember the approach] On the way in, the bar _east_ of the light was showing on the ebb. | On the way in, the bar east of the light was showing on the ebb. | 来的时候，灯塔东边的沙脊正在落潮里露出来。 | Keep On the way in light as you remember the approach. Put the useful weight on east and let ebb settle. |
| 6 | 32.10–38.35 | Old Four was high and dry there, its chain _twisted_ clean through. | Old Four was high and dry there, its chain twisted clean through. | 旧四号标搁干在那儿，链条拧断了。 | Say Old Four as one familiar name. Give twisted a brief tightening and leave through low. |

### `tx.holt.02_spit_buoy`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `B_HOLT` · Arthur Holt |
| 幕次／地点 | 第 2 幕 · SPIT, stranded buoy on the ebb |
| 通道／状态 | 现场磁带 `field_tape` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_holt_02_spit_buoy.wav` |
| 录音前情 | You are halfway along the exposed sand on the east side of WATCH. You can get a good look at an old mark on its side between washes. Your recorder is under your coat flap. |
| 情绪弧线 | Locate the bar → inspect the fitting → leave a service note. |
| 语速与节奏 | 120 WPM · 常规句间净空约 0.40 s |
| 麦距与气息 | 13 cm, 25° off axis, one unforced intake at the hardware. |
| Avoid | Keep the old buoy distinct from the working marks. Avoid mystery on the number or a posed imitation of wind. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–5.85 | Spit bar, _east_ of the watch light, showing on the ebb. | Spit bar, east of the watch light, showing on the ebb. | 浅潮沙嘴在守望灯的东面，落潮露出来了。 | Treat east as a quick bearing by eye. Ease onto ebb after the last comma. |
| 2 | 6.25–13.40 | Old Number Four's on its side, with the _chain_ twisted through at the shackle. | Old Number Four's on its side, with the chain twisted through at the shackle. | 旧四号浮标横倒着，锚链在卸扣那儿给拧断了。 | Keep Four distinct from the watch call sign. Make the first syllable of shackle clear with a light fall on through. |
| 3 | 13.80–18.45 | [look into the eye] The wear's all round the _inside_ of the eye. | The wear's all round the inside of the eye. | 磨痕在吊环内侧，整整一圈。 | Read eye as the eye of the fitting. Let inside carry the observation and keep the end unhurried. |
| 4 | 18.85–27.00 | I hung the receiver lead and my sketch in a tube on the platform's _inside leg_. | I hung the receiver lead and my sketch in a tube on the platform's inside leg. | 我把接收机引线和草图装进一个挂筒，挂在平台内侧支腿上。 | Pronounce lead to rhyme with need. Put the weight on inside leg as you recall where you lashed it. |

### `tx.holt.03_kittiwake`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `B_HOLT` · Arthur Holt |
| 幕次／地点 | 第 2 幕 · KITTIWAKE, lookout desk |
| 通道／状态 | 现场磁带 `field_tape` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_holt_03_kittiwake.wav` |
| 录音前情 | You have stepped into the Kittiwake lookout and set the scope on the sill. The notebook is open and the buoy is still visible through rain. The next watch will compare your sight with a reading on the set. |
| 情绪弧线 | Put the place on tape → fix a reference → remember the two stops. |
| 语速与节奏 | 121 WPM · 常规句间净空约 0.39 s |
| 麦距与气息 | 15 cm, 25° off axis, settled indoor voice with a little fatigue. |
| Avoid | Avoid reading the notebook aloud or selling the place names. Keep practical advice in the same voice as the observation. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–4.80 | [still at the glass] Kittiwake lookout, the _float's_ still showing through the rain. | Kittiwake lookout, the float's still showing through the rain. | Kittiwake 瞭望哨，雨里还能看清浮标。 | Say Kittiwake as KIT-ih-wayk. Let float's briefly stand clear of the surrounding syllables. |
| 2 | 5.19–12.29 | Put the tower on a _division_ in the glass before you turn the set. | Put the tower on a division in the glass before you turn the set. | 先用镜里的刻线对住塔，再转动测向机。 | Give division a short stress and say turn the set as the second operation in the same breath. |
| 3 | 12.68–19.28 | The set was easier to hear in the _lee_ of the old fort. | The set was easier to hear in the lee of the old fort. | 到了旧海堡背浪面，接收机就听得清些。 | Land lee without a wink. End fort while you are still looking out through the glass. |
| 4 | 19.67–25.77 | My _filter sheet_ is in the old lookout across the Legacy bridge. | My filter sheet is in the old lookout across the Legacy bridge. | 我的滤镜记录单在旧双岛过桥那边的瞭望哨。 | Make filter sheet sound like a familiar piece of paperwork. Keep the bridge at the tail of the thought. |

### `tx.holt.04_legacy_optics`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `B_HOLT` · Arthur Holt |
| 幕次／地点 | 第 3 幕 · LEGACY, sub-island lookout |
| 通道／状态 | 现场磁带 `field_tape` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_holt_04_legacy_optics.wav` |
| 录音前情 | You are in the old lookout with a damp test sheet on the bench. You have tried the three filters before. A boat is still on the approach, so the navigation light matters while you make the note. |
| 情绪弧线 | Observe the traffic → check old markings → remember the offshore test → put away the kit. |
| 语速与节奏 | 114 WPM · 常规句间净空约 0.48 s |
| 麦距与气息 | 14 cm, 25° off axis, low air with a single natural intake. |
| Avoid | Treat each filter as a different piece of equipment. Avoid announcing a sequence or putting a special voice on Infrared. |
| Takes | 4 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–4.55 | Leave _amber_ in while there's anybody coming in. | Leave amber in while there's anybody coming in. | 还有艇往里走，琥珀滤镜就先留着。 | Use a small stress on amber. Let the two in endings feel like ordinary workshop speech. |
| 2 | 5.03–10.98 | [tip the sheet] The old ink came up under _ultraviolet_, right beneath the stamp. | The old ink came up under ultraviolet, right beneath the stamp. | 紫外光一照，旧墨迹就显出来了，就在印章底下。 | Say ultraviolet clearly in one breath. Drop into right beneath as you find the spot on the paper. |
| 3 | 11.46–17.41 | The far cell picked up _infrared_ with mist on the glass. | The far cell picked up infrared with mist on the glass. | 玻璃起雾的时候，远端光电管收到了红外。 | Keep cell small and carry infrared through three clear syllables. Let the mist be a condition of the test. |
| 4 | 17.89–23.84 | I packed the old pickup in a dead float at _Wrack_. | I packed the old pickup in a dead float at Wrack. | 旧拾波头让我收在浮木礁湾一个废浮标里了。 | Say Wrack like rack. Put a light weight on dead float and leave Wrack low and certain. |

### `tx.holt.05_wrack_magnet`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `B_HOLT` · Arthur Holt |
| 幕次／地点 | 第 3 幕 · WRACK, buoy graveyard |
| 通道／状态 | 现场磁带 `field_tape` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_holt_05_wrack_magnet.wav` |
| 录音前情 | You have several dead floats and their loose caps in reach on the wet stones. The brass compass is out. You are trying to tell which pull comes from the pickup and which comes from the scrap around it. |
| 情绪弧线 | Notice the pull → remove nearby iron from the test → report what still pulls. |
| 语速与节奏 | 116 WPM · 常规句间净空约 0.42 s |
| 麦距与气息 | 13 cm, 25° off axis, spare breath, shoulders still. |
| Avoid | Keep the comparison physical and quick. No reaction to the needle as if it had moved by itself. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–4.80 | Wrack, [0.3s pause] needle's pulling even with the _set off_. | Wrack, needle's pulling even with the set off. | 浮木礁湾。测向机已经关了，磁针还是被带偏。 | Read Wrack while you steady the lid. Put set off on the same pitch and let off end cleanly. |
| 2 | 5.22–11.07 | Hold the brass compass _level_ and well clear of the rail. | Hold the brass compass level and well clear of the rail. | 把黄铜指南针拿平，离铁栏杆远些。 | Put the emphasis on level with a relaxed mouth. Let rail finish as a reminder made from experience. |
| 3 | 11.49–17.34 | The caps pull it sideways, but this one pulls it _down_. | The caps pull it sideways, but this one pulls it down. | 铁盖把针往旁边扯，这只却是往下拽。 | Keep both directions in one comparison. Drop the pitch gently on down and hold just long enough to register. |
| 4 | 17.76–22.76 | [quiet exhale] It still pulled with the coil _off its supply_. | It still pulled with the coil off its supply. | 线圈断了电，针还是被它往下拉。 | Let the air go just before It. Keep supply fully voiced so the fact lands as a result. |

### `tx.holt.06_deep_trough`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `B_HOLT` · Arthur Holt |
| 幕次／地点 | 第 4 幕 · East Trough, survey launch |
| 通道／状态 | 现场磁带 `field_tape` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_holt_06_deep_trough.wav` |
| 录音前情 | You have reached deep water at the edge of the shelf. There is sea room to drift, the engine is off and the hydrophone is in your hand. Record what differences the next watch can actually check. |
| 情绪弧线 | Watch the drift → quiet the boat → compare several beats. |
| 语速与节奏 | 116 WPM · 常规句间净空约 0.46 s |
| 麦距与气息 | 14 cm, 25° off axis, breath held steady against imagined roll. |
| Avoid | Avoid acting the pulses or using a murmur to suggest a monster. Record the spoken note with clean gaps for the game mix. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–7.05 | When the bottom falls away on the _sounder_, check you've room to drift. | When the bottom falls away on the sounder, check you've room to drift. | 测深一过陆架边缘，先看有没有足够的地方让船漂。 | Make sounder crisp. Give the room to drift a natural release as you look up from the sounder. |
| 2 | 7.51–14.91 | Get her in neutral and shut the _engine_ down before you lower the hydrophone. | Get her in neutral and shut the engine down before you lower the hydrophone. | 挂空挡，熄了机，再往下放水听器。 | Read neutral and shut down as separate operations. Land the first syllable of hydrophone lightly. |
| 3 | 15.37–20.17 | The diesel covers that low _thud_ while she's running. | The diesel covers that low thud while she's running. | 柴油机一运转，那下低沉的响声就听不见了。 | Use a short closed vowel on thud and keep the rest of the thought moving across the water. |
| 4 | 20.63–28.88 | Time a few beats with the _watch_, [0.35s pause] then try again after she's drifted a bit. | Time a few beats with the watch, then try again after she's drifted a bit. | 拿表记下几声的间隔，等艇漂一段再测一遍。 | Let the pause feel like checking whether the watch is ready. Give again a little more air to mark the repeat. |

### `tx.holt.07_black_reef`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `B_HOLT` · Arthur Holt |
| 幕次／地点 | 第 4 幕 · SHOAL sighting point and the southern black reef |
| 通道／状态 | 现场磁带 `field_tape` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_holt_07_black_reef.wav` |
| 录音前情 | You started with the glass on the high rock at Shoal and made another sight before taking the boat out. The direction finder wandered over the southern black reef. You are adding the second pass to the work tape. |
| 情绪弧线 | Rebuild the shore check → record the dip → give the last sight of the survey ship. |
| 语速与节奏 | 119 WPM · 常规句间净空约 0.41 s |
| 麦距与气息 | 14 cm, 25° off axis, quiet intake before the compass observation. |
| Avoid | Keep the bearings in the instruments. Avoid numbers that guide the boat straight there and avoid imitating the glass tap. |
| Takes | 4 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–8.40 | From the high rock at Shoal, pick the _same edge_ of each reef in the glass. | From the high rock at Shoal, pick the same edge of each reef in the glass. | 在残标环礁的高岩上，用镜子找每处礁同一侧的边。 | Say Shoal to rhyme with coal. Give same edge one stress so the next sight has a fixed reference. |
| 2 | 8.81–17.01 | Count the _divisions_ against the notch in the skyline and take another sight from farther along. | Count the divisions against the notch in the skyline and take another sight from farther along. | 用天际线上的缺口数分划，再沿岸挪一段重看。 | Make divisions and another sight equally audible. Let the long sentence flow like work you have repeated. |
| 3 | 17.42–23.62 | When the direction finder wanders, watch the _dip_ on the brass compass. | When the direction finder wanders, watch the dip on the brass compass. | 测向机开始乱跑，就看黄铜指南针下倾了多少。 | Let wanders pass lightly and articulate dip. Finish compass without upward suspense. |
| 4 | 24.03–30.23 | The needle hit the glass on _both_ passes, same patch of water. | The needle hit the glass on both passes, same patch of water. | 两趟磁针都碰了玻璃，就在同一片水上。 | Give both a little time. Speak same patch of water like a note added when you see the log. |
| 5 | 30.64–38.34 | The survey ship was lying _beyond_ the southern reef the last time I saw her. | The survey ship was lying beyond the southern reef the last time I saw her. | 我上回看见勘测船，她停在南边那处黑礁的外侧。 | Use a small shift on beyond, then give the rest of the line the calm of an old observation. |

### `tx.holt.08_final_handoff`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `B_HOLT` · Arthur Holt |
| 幕次／地点 | 第 4 幕 · Survey wreck 01, recorder case |
| 通道／状态 | 现场磁带 `field_tape` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_holt_08_final_handoff.wav` |
| 录音前情 | You are aboard the survey ship before it is lost, copying its reel and log onto your pocket recorder. Your own bearings and timings are on the bench. You'll stow the copy in the recorder case for the next watch. |
| 情绪弧线 | Read what's on the page → align the recordings → leave one job for the relief. |
| 语速与节奏 | 108 WPM · 常规句间净空约 0.52 s |
| 麦距与气息 | 15 cm, 25° off axis, a tired low register with firm consonants. |
| Avoid | Keep the evidence in the objects on the bench. Avoid a confession, a plot summary or an urgent instruction to choose a filter. |
| Takes | 4 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–5.90 | [check the page] The bridge cable in the survey book is marked _Meridian_. | The bridge cable in the survey book is marked Meridian. | 勘测簿上，跨海桥的电缆标着子午线。 | Say Meridian as muh-RID-ee-un. Give the name the sound of a label you have just read. |
| 2 | 6.42–14.32 | Seven's closing call is on the reel, with that same _break_ in the carrier. | Seven's closing call is on the reel, with that same break in the carrier. | 磁带上有七号台的撤编播报，载波在同一个地方断了一下。 | Keep Seven's short. Let break carry the recognition and keep your level through carrier. |
| 3 | 14.84–23.34 | The test pulse on the chart sits under the _same reefs_ as my dip marks. | The test pulse on the chart sits under the same reefs as my dip marks. | 图上试验脉冲的位置，跟我记下磁倾的那几处礁对得上。 | Give same reefs a small lift with a relaxed breath. Let dip marks sound like a working pencil notation. |
| 4 | 23.86–30.66 | The tower's return has its _own column_ beside the harbour light entry. | The tower's return has its own column beside the harbour light entry. | 塔的回讯另有一栏，就在港灯那项旁边。 | Distinguish return and harbour light through spacing. Put the weight on own column as a detail for the next watch. |
| 5 | 31.18–36.88 | Get the feed _steady_ before you start up the tower. | Get the feed steady before you start up the tower. | 先把供电稳住，再上塔。 | Put steady close after feed. Drop into the final phrase as an ordinary job left for your relief. |

### `tx.keeper.boundary_calm`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `C_KEEPER` · Keeper |
| 幕次／地点 | 第 2 幕 · North Reach, outer limit under normal way |
| 通道／状态 | 可选自语 `keeper_remark` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_keeper_boundary_calm.wav` |
| 录音前情 | You are at the edge of the chart with room to turn. The bow is still running straight. These are two alternatives for an ordinary approach to the limit. |
| 情绪弧线 | Read the edge → decide → put your attention back on the helm. |
| 语速与节奏 | 129 WPM · 常规句间净空约 0.64 s |
| 麦距与气息 | 11 cm, 30° off axis, voiced to yourself. |
| Avoid | No sigh of defeat, admonition or second reply to yourself. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–3.35 | _Chart limit_. [0.2s pause] Time to turn back. | Chart limit. Time to turn back. | 到航区边界了。该转向了。 | Make Chart limit the quick read from the chart. Give turn back the air of the next action. |
| 2 | 3.99–7.14 | The chart _ends_ here. [0.2s pause] Head back. | The chart ends here. Head back. | 再往前就出海图了。回去吧。 | Let ends settle on the first fall. Put Head back in the same low register with the tempo of taking the helm. |

### `tx.keeper.boundary_urgent`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `C_KEEPER` · Keeper |
| 幕次／地点 | 第 4 幕 · North Reach, outer limit under strain |
| 通道／状态 | 可选自语 `keeper_remark` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_keeper_boundary_urgent.wav` |
| 录音前情 | You need room to turn while the instrument picture is deteriorating. In the first alternative you are hurt and need both hands settled. In the second the voyage is urgent and you catch the limit just in time. |
| 情绪弧线 | Get your body or the boat in hand → make the turn → stop talking. |
| 语速与节奏 | 137 WPM · 常规句间净空约 0.64 s |
| 麦距与气息 | 11 cm, 30° off axis, light supported breath. |
| Avoid | Keep the injury in the breath. Avoid a groan, a raised warning voice or an extra word after the turn. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–3.15 | _Steady_. [0.2s pause] Get the boat turned around. | Steady. Get the boat turned around. | 撑住。得先把船掉个头。 | Let Steady be one contained breath. Keep the second phrase supported without pushing around. |
| 2 | 3.79–7.59 | _Turn now_. [0.15s pause] We can't go any farther out. | Turn now. We can't go any farther out. | 快转向。这时候不能再往外走了。 | Put the urgency into the early onset of Turn. Keep the rest at ordinary helm volume. |

### `tx.keeper.magnetic_first`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `C_KEEPER` · Keeper |
| 幕次／地点 | 第 3 幕 · WRACK and outer reefs, first compass dip |
| 通道／状态 | 可选自语 `keeper_remark` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_keeper_magnetic_first.wav` |
| 录音前情 | The brass compass has dipped and the radio is unreliable. You can still hear the boat and see the headland. Capture two alternative reactions to the first useful sign of a local field. |
| 情绪弧线 | Notice the tilt → give yourself a check → watch for change. |
| 语速与节奏 | 125 WPM · 常规句间净空约 0.64 s |
| 麦距与气息 | 11 cm, 30° off axis, low contact in the voice. |
| Avoid | Avoid wonder or speaking the line as an explanation of the magnetic field. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–2.25 | [eyes on the brass] That needle's pulling _down_. | That needle's pulling down. | 针往下沉了。 | Keep That needle's light. Use a small pitch drop on down, as if following it with your eyes. |
| 2 | 2.89–5.89 | Try the _headland_ for a bearing. | Try the headland for a bearing. | 拿岬角对一下方位。 | Bring headland forward and let bearing trail naturally as you look up. |

### `tx.keeper.magnetic_heavy`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `C_KEEPER` · Keeper |
| 幕次／地点 | 第 4 幕 · Black reefs, inside the strong magnetic pull |
| 通道／状态 | 可选自语 `keeper_remark` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_keeper_magnetic_heavy.wav` |
| 录音前情 | The dip is hard enough to tap glass. On the injured alternative, hold your wrist still long enough to read it. On the urgent alternative, give the reef room before trying again. |
| 情绪弧线 | Catch the severe pull → give one practical order → clear the breath. |
| 语速与节奏 | 134 WPM · 常规句间净空约 0.64 s |
| 麦距与气息 | 11 cm, 30° off axis, breath through a braced stance. |
| Avoid | Do not vocally imitate the tap. Keep the effort in the onset and the consonants. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–3.50 | Hold the compass _level_ against the roll. | Hold the compass level against the roll. | 船在摇，指南针拿平。 | Begin Hold as you brace the wrist. Keep level on the breath and release roll with a small fall. |
| 2 | 4.14–6.99 | Back off till the needle _clears_. | Back off till the needle clears. | 先退开，等针离开表玻璃。 | Give Back off a prompt start. Put the smallest extra length on clears as if waiting to see the result. |

### `tx.keeper.dead_calm`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `C_KEEPER` · Keeper |
| 幕次／地点 | 第 4 幕 · East Trough, abnormal dead calm |
| 通道／状态 | 可选自语 `keeper_remark` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_keeper_dead_calm.wav` |
| 录音前情 | The sea has flattened but the hull still carries vibration. You are listening through the floor before you check the interval. Capture two separate reactions to the same condition. |
| 情绪弧线 | Register the new sound → pick one thing to measure → leave space to hear it. |
| 语速与节奏 | 119 WPM · 常规句间净空约 0.64 s |
| 麦距与气息 | 12 cm, 30° off axis, low clean voice at the listening level. |
| Avoid | Avoid a frightened whisper. Keep the gaps free of any vocalised imitation of the pulse. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–3.35 | No swell, but the _hull's_ humming. | No swell, but the hull's humming. | 浪涌没了，船壳还在嗡嗡响。 | Let No swell go by on a low fall. Stress hull's and let humming end softly without turning into a hum. |
| 2 | 3.99–7.14 | Get a _time_ on that pulse. | Get a time on that pulse. | 给那阵脉动计个时。 | Bring time forward as the new job. Keep pulse short and stop so the sound has space. |

### `tx.keeper.cloudwall`

| 录音项 | 内容 |
| --- | --- |
| 批次／演员 | `C_KEEPER` · Keeper |
| 幕次／地点 | 第 5 幕 · WATCH 04, home approach under the cloud wall |
| 通道／状态 | 可选自语 `keeper_remark` · `planned` |
| 目标文件 | `res://game/narrative/voice/en/tx_keeper_cloudwall.wav` |
| 录音前情 | Rain is beginning to take the land out of view. The harbour light and the rock window can still be used as marks. Capture two alternative thoughts while you hold the boat on the approach. |
| 情绪弧线 | Find a mark → steady the approach → keep your eyes out. |
| 语速与节奏 | 133 WPM · 常规句间净空约 0.64 s |
| 麦距与气息 | 12 cm, 25° off axis, one controlled breath. |
| Avoid | Keep both alternatives at the helm. Avoid a shout into the wind or a delivery that sounds like an order to another player. |
| Takes | 3 |

| Cue # | 预计起止（s） | 英文演出稿 | 英文字幕 | 中文字幕 | 逐句导演批注 |
| --- | --- | --- | --- | --- | --- |
| 1 | 0.20–2.60 | The harbour light's still _showing_. | The harbour light's still showing. | 港灯还能看见。 | Keep the first phrase low. Release showing on a small fall as your eyes confirm there is still light. |
| 2 | 3.24–6.09 | Keep the _rock window_ lined up. | Keep the rock window lined up. | 对住岩窗，别偏。 | Read rock window as one landmark. Let lined up land low and quick as you take in the approach. |

## 录音回收与配置核对

- **现役试音**　`station-07.radio-check` 保留既有 `in_use` 录音及 0.23–3.86 s 的单句时间码。英文为 “Testing, one, two, three, four.”，中文字幕为“试音，一、二、三、四。”。其授权和原始署名沿用 [现役录音来源](../game/narrative/voice/SOURCES.txt)。
- **可选自语**　四组按 90 秒冷却，各自轮转。`voyage-boundary.03`、`magnetic-anomaly.03`、`dead-calm.02`、`cloudwall.02`、`cloudwall.injured` 目前只有文本，`transmissionId` 供归组。将来录音接入时按选中的 `textKey` 寻找同键 cue，无匹配时显示该变体的字幕。
- **事实来源**　现行值班簿目录有 6 项。七号台试音 `station-07.callsign` 和灯塔点亮 `evac.tower-awake` 共用 `station_no_7.webp`。三项中继核心记录 `evac.core-legacy`、`evac.core-kittiwake`、`evac.core-spit` 各有插画。撤离终局发出警报后记入 `evac.warning-sent`，来源为 WATCH 04 电报台，使用独立插画。[调查事实](../game/narrative/data/narrative_catalog.json) · [撤离终局](../game/narrative/EvacuationDirector.cs)
- **入库**　选版审听后将 Cue 时间同步至游戏表。完成 Godot 导入、字幕键与文件时长校验后，将已到位音轨改为 `in_use`，按 [音频需求和署名登记](audio-requirements.csv) 核对素材记录。计划中的唱片和氛围条目同样待实物到位后入库。

[本地化文本](../game/narrative/data/story_text.csv) · [通联及时间轴](../game/narrative/data/transmissions.json) · [调查事实](../game/narrative/data/narrative_catalog.json) · [音乐条目](../game/narrative/data/music_catalog.json)
