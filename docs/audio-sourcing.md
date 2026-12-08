# 灯塔岛音频素材搜集与试听指南

先沿「塔内 → 门廊 → 岩岸」试听现役的远海、礁石拍浪、石缝退水和石面靴步，再按听感扩充。站在门廊，海应该听起来有距离。走到礁边，能指出刚才哪块石头挨了浪。转身回塔，从同一双靴子的落脚声就能听出已经进屋。

## 现役素材

7 路风水文件以 75% 实录、25% 程序声的振幅比例离线混合，成品均为 48 kHz WAV。风底 `wind.wav` 为 18 s 双声道，定向阵风 `wind_gust.wav` 为 18 s 单声道。其余五路是入水 `plunge.wav`、出水 `resurface.wav`、14.2 s 海面雨 `sea.wav`、6.2 s 艇体破浪 `hull_surf_loop.wav` 和 5.1 s 桨水 `propeller_scrub_loop.wav`，均为单声道。另有独立的双声道远海 `surf.wav`（20 s）和水下底轨 `water_bed.wav`（14 s）。[风水母带](../tools/build_wind_water_beds.py) · [75/25 混合脚本](../tools/blend_procedural_wind_water.py)

岸浪和桩脚使用独立的 3D 事件声库。礁石轻浪 3 条、重浪 3 条、岩缝退水 2 条、沙湾回洗 3 条、木桩拍水 2 条，均为 48 kHz 单声道实录片段。试听时沿栈桥转身，再走向礁石与沙湾，核对木桩方位和不同水声的起落。[岸声录音和母带](../world/soundscape/shore/recordings/SOURCES.md) · [3D 声源](../world/soundscape/shore/ShoreAcoustics.cs)

工作艇用上述破浪及桨水循环配合主机。正式驾驶发动机的基础音量由怠速 −28 dB 过渡到满功率 −13.2 dB，启动声为 −16 dB。试听从起动、怠速到加油的衔接，再改变航速和负载，辨认船体与桨水的空间位置。[工作艇水声母带](../tools/build_boat_water_audio.py) · [发动机与艇体混音](../game/voyage/boat/BoatFeedback.cs)

深海巨兽 8 个槽位均已使用 48 kHz、16-bit 单声道 PCM WAV。六个单次槽是出水破浪、跃前沸腾、落水冲击、尾拍、喷气和远鸣。两个循环槽是环浪轰鸣和潜没低鸣。水听器混音在下放与收起时采用 0.40 s 过渡。[八个槽位的文件与来源](../game/voyage/leviathan/audio/SOURCES.md) · [巨兽混音](../game/voyage/leviathan/VoyageLeviathanAudio.cs)

## 扩充巡岛基础素材

用现役版本做响度对齐的试听基准。表里的数量指可剪出的独立片段，一条录音里有四次间隔清楚的拍浪，就可以剪出四个变体。时长和数量是每轮入选候选的建议值。

| 要找的声音 | 可直接复制的英文关键词 | 建议带回 | 试听时留意 |
| --- | --- | --- | --- |
| **远海底声**，从门廊听海 | `distant coastal surf cliff field recording stereo` | 1 条立体声长录音，至少能剪出 60 秒连续底声 | 浪群从远处缓慢起伏，轻放时仍能听出是海。如果每轮都有同一声显眼的海鸥、船笛或近处大浪，循环后很容易被认出来。 |
| **礁石拍浪**，迎浪岩面 | `wave impact rock face close individual crashes` | 小浪、重浪各 3 次。单次约 1–5 秒，优先近录单声道 | 小浪要有短促的拍击，重浪能听见水体先砸实、继而碎开。两种力度调到相近响度后，仍应听出区别。舍弃带爆炸式低音或配乐的设计音效。 |
| **石缝退水**，浪头过后 | `water draining between rocks wave backwash close` | 3 段各约 2–8 秒，保留尾音 | 能听见水从连续的流动变成细碎的嘶声、气泡，再自然消退。尾部要留出足够空隙，以便下一次撞击由游戏决定。 |
| **石面靴步**，门廊与塔内共用 | `boots on stone isolated footsteps dry single steps` | 同一双鞋 4–6 步，尽量有左右脚、轻重差异，近录单声道 | 每步能单独剪开，听得出鞋跟落下和鞋底离地。选回声少的录音，让室内反射随位置加入。石面靴步可以先用工程现有版本作对照。 |

**三个试听起点。** 下列用途根据作者标注的录音位置、格式和许可选出。是否能剪出干净片段，需要戴耳机试听原始录音。

| 对应需求 | 作者与录音 | 第一遍听什么 |
| --- | --- | --- |
| 远海 | digifishmusic 在离水约 40 米处录制，约 3 分 16 秒，立体声，CC BY 4.0。[Waves On Rocks Tasmania](https://freesound.org/people/digifishmusic/sounds/54577/) | 从中间找一分钟，轻放时听海面有没有持续的远近起伏。 |
| 小浪与退水 | bruno.auzet 在法国布列塔尼贴近礁石录制，约 3 分 48 秒，立体声，CC0。[Ocean's quiet lapping on rocks](https://freesound.org/people/bruno.auzet/sounds/654444/) | 标出水拍过后能单独听到回流的时间段。试取一个声道，检查水声细节是否适合放在单块礁石上。 |
| 石面靴步 | Fission9 录了 6 个分隔开的登山靴脚步，48 kHz、24 bit、单声道，CC0。[Hiking Boot Footsteps on Stone](https://freesound.org/people/Fission9/sounds/521590/) | 挑出鞋重一致、起音略有不同的几步，按角色步速交替试听。 |

## 按地点补素材

巡岛基础素材的远近层次确认后，再按地点试听扩充。每次只加一种，听清它给这个地点增加了什么，再找下一种。

| 地点与声音 | 可直接复制的英文关键词 | 建议带回与筛选标准 |
| --- | --- | --- |
| 山脊、塔角、松林的风 | `open moorland wind steady` · `wind round stone corner gust` · `wind in pine needles close` | 开阔风底 1 条 60–120 秒，塔角阵风 3 次，近处松针 1 条 30–60 秒。三者应分别能听出宽而平的风、掠过墙角的窄啸、针叶摩擦。耳机里忽然出现的低频扑声常是风直吹话筒。 |
| 沙湾的进浪与回洗 | `small waves sandy beach swash backwash close` | 2–3 个完整来回。听水铺开后沿沙面慢慢收回。明显的滚石声会把沙湾听成卵石滩。 |
| 塔内与门洞的空间参考 | `small stone stairwell hand clap short reverb` · `stone room footsteps natural reverb` | 1 条实录参考即可。听掌声或一步靴声后，墙面反射持续多久。用现役远海底声和门洞开合对照室内混响。 |
| 灯室玻璃、柴油棚帆布、石阶上的雨 | `rain on window pane close` · `light rain on canvas awning` · `rain on stone paving close` | 每种材质先留 1 条 30–60 秒录音。玻璃有清脆小点，帆布发闷，石面有碎溅。优先同一场雨分别收音的素材，比较时容易保留相近雨势。 |
| 雨后的松枝与水洼 | `water dripping from pine branches after rain` · `single water drop shallow puddle` | 各留 4–6 个间隔清楚的滴答。末尾雨幕已经退去，才方便在游戏停雨后继续播放。 |
| 绳桥的受力声 | `hemp rope under tension creak` · `weathered plank flex creak` | 木板弯曲、麻绳拉紧各 3 次。选能与脚步分开剪辑的录音，角色停在桥上时也能单独播放风吹绳响。 |
| 栈桥、湿沙与浅水的脚步 | `boots on wooden dock footsteps` · `boots on wet sand footsteps` · `boots wading ankle deep water` | 每种地面各 4 步，尽量与石面选同一双鞋。木板有短暂空响，湿沙偏闷，浅水能听到鞋提起时带出的水。 |
| 港湾浮标与柴油机房 | `buoy bell single strike isolated` · `stationary marine diesel idle steady` | 浮标收轻、重敲各 2 次，听到余音自然消失。柴油机收 1 段 30–60 秒稳定怠速，节拍持续，便于从门外渐渐走近。 |
| 入水、水下、出水 | `water entry single splash` · `underwater coastal ambience hydrophone` · `breaking surface water drips` | 入水和出水各 2 次，水下底声 1 条。分别听扑水的起音、水下持续的涌动和离水后落下的几滴水。呼吸器节拍会让人误以为角色带了潜水装备。 |

浮标撞钟、方向风、门洞遮蔽和室内短混响已接入。石面与木面脚步已有实录，玻璃与檐沟雨声使用可复现的合成素材。通过需求表定位当前绑定，再沿试听路线比较候选和现用版本。[音频架构](guides/audio.md) · [素材需求表](audio-requirements.csv) · [桥体声音](tasks/coastal-bridge-audio.md)

## 下载之前怎么选

- **先选录音距离。** 远海和开阔风优先原生立体声。能指到具体物体的声音优先近录单声道，如浪击、钟、脚步。近录只有立体声版本时，分别听左右声道和合成单声道的效果，留下起音清楚、位置稳定的版本。
- **再看文件。** 优先原始 WAV 或 FLAC，同等听感下选 48 kHz、24 bit。干净的 44.1 kHz、16 bit 实录也值得留。长录音看中段能剪出多久，单次声从起音听到尾音。削波破音、明显的手持摩擦和截断的余响都记入淘汰理由。
- **核对用途。** Freesound 逐条标授权。希望保留商用选择时，可优先看 CC0，或选择能按要求署名的 CC BY。留存作者、作品页、许可版本及链接。使用 CC BY 时，在署名中标明所做剪辑等修改。带 NC 的条目用于商业发行需要另行取得许可。商业音效包还要分别确认游戏成品使用和原始文件共享的条款。[Freesound 授权说明](https://freesound.org/help/faq/) · [CC0 中文说明](https://creativecommons.org/publicdomain/zero/1.0/deed.zh-hans) · [CC BY 4.0 中文说明](https://creativecommons.org/licenses/by/4.0/deed.zh-hans)

**每找到一条，就复制下面这一行登记。** 长录音把可用时间段记到秒，下一次打开就能直接听到要比较的声音。

| 用途 | 作品名、作者、来源链接 | 许可版本、链接及署名要求 | 格式、声道、时长 | 可用时间段 | 听选结果与理由 |
| --- | --- | --- | --- | --- | --- |
| 礁石重浪 |  |  |  |  | 待听 |

## 把候选放回巡岛路线试听

1. **先比距离。** 把两条候选调到听起来一样响，闭眼从远海切到岩边。近录应当多出可辨认的水拍和细碎水花。只在大音量下显得有力量的候选，先放回备选。
2. **再比层次。** 轻放远海，把三次不同的拍浪依次放在同一侧，各接一段退水，中间留出空隙。闭眼能指对礁石方向、听出轻重，浪过后还能感到远海持续，就可以留下这一组。
3. **最后听重复和空间。** 让远海连续循环三遍，留意每圈都能认出的鸟叫、突响或接缝。保持远海播放，同一组脚步先听干声，再加一点短混响。如果回塔的那一步能听清鞋底和墙面反射，下次搜集就可以转向风、雨或港湾。
