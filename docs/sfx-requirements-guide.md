# 《碧海之巅》非人声音频素材需求指南

本文配套可直接用 Excel 打开的非人声音效采买与制作总表（带 BOM 的 UTF-8 CSV），面向音效搜集、现场拟音（Foley）与外包采买。采购表有 139 行，运行时台账有 115 行。扣除两项无线电人声试音后，台账中仍有 41 个非人声 `in_use` ID 未回填到采购表的 `existing_requirement_id`。[采购表](sfx-production-sheet.csv) · [运行时台账](audio-requirements.csv) · [人声配音](voice-direction.md)

[音频与声场架构](guides/audio.md) · [现役录音与扩充试听](audio-sourcing.md) · [主线剧情与解谜设计](gdd/narrative.md)

## 总览统计

以下数量及动作类型沿用采购表当前字段，运行中已启用的素材和替换位置以运行时台账及绑定为准。[采购表](sfx-production-sheet.csv) · [运行时台账](audio-requirements.csv)

### 按采购／制作批次

| 批次 | 目标范围 | 条数 | 说明 |
| :--- | :--- | ---: | :--- |
| `B1_CORE_PATROL` | 海洋海岸、天气落雨、玩家步态／攀爬／游泳／呼吸衣料、胸钩与随身装备 | 63 | 决定玩家前 15 分钟巡岛质感；优先替换占位与补齐基础动作 |
| `B2_BOAT_VOYAGE` | 工作艇柴油机全工况、拍浪进水、驾驶台机械件、航标网、外海生态与漩涡 | 27 | 已接入多组实录母带，后续按工况试听并扩充变体 |
| `B3_STATION_PROPS` | 风暴绳桥、防风门、锈箱、补给箱、固定柴油机、五工位与打卡机 | 20 | 优先替换木箱碎裂声及三个工位复用的绳桥声 |
| `B4_MAINLINE_MERIDIAN` | 潮洞涌浪、风暴压颤电晕、巨构与黑礁预警、主线磁带／灯架／异象声纹、留声机与氛围铺底 | 23 | 对应 Project Meridian 五幕与 [音乐目录](../game/narrative/data/music_catalog.json) |
| `B5_SPACE_IR` | 6 组空间卷积脉冲响应（石梯、值班室、灯室、驾驶棚、防波堤、海蚀洞） | 6 | 用于替换或校准参数室内混响，目标 RT60 为 0.4–1.8 s |

### 按模块与处理类型

| 处理类型 (`action_type`) | 条数 | 含义与排期策略 |
| :--- | ---: | :--- |
| `REPLACE_PLACEHOLDER` | **8** | 采购建表时标为错配或占位的条目，先核对现行绑定 |
| `UPGRADE_SYNTH` | **60** | 采购建表时为合成素材安排的实录或拟音升级 |
| `NEW` | **58** | 采购建表时为动作、设施或主线设计新增的需求 |
| `KEEP_OR_EXPAND` | **13** | 采购建表时已达到基准的实录，可扩充至 4–6 个变体 |

优先级分布：**`P0` 35 条**（核心体验与明显听觉短板）、**`P1` 82 条**（完整实景与交互细度）、**`P2` 22 条**（锦上添花细节、留声机唱片与空间 IR）。

13 个大类分布：环境与天气（21）、工作艇与航行（15）、随身装备与工具（15）、玩家移动与肢体（14）、海洋与海岸（10）、建筑门桥与容器（10）、航标与巨构（9）、站点设备与五工位（9）、外海奇观与生态（8）、主线硬件与异常声纹（8）、拟物唱片与氛围音乐（8）、玩家生理与衣料（6）、空间脉冲响应 IR（6）。

## 现役实录与待替换素材

木桩拍水已使用两条单声道现场录音。工作艇的怠速、负载、启动、船艏撞浪、艇体破浪、桨水、雨刮与继电器、泵、汽笛和锚链均使用已入库的母带。海鸥已用起飞、巡航、停栖三条录音，外海巨构则使用结构共振、喷孔预警和礁区雾钟录音。[岸声来源](../world/soundscape/shore/recordings/SOURCES.md) · [工作艇声场](../game/voyage/boat/BoatFeedback.cs) · [海鸥播放](../world/weather/gulls/GullCalls.cs) · [巨构播放](../world/voyage/obstacles/VoyageObstacleAudio.cs)

以下素材仍需替换，采购表记录了目标位置和检索词。

| 问题点 | 现状（源码核实） | 总表对应 `asset_id` |
| :--- | :--- | :--- |
| 补给木箱碎裂 | 复用木地板脚步声 `wood_02.wav`，台账标为 `placeholder`。[木箱场景](../world/interaction/supplies/breakable_supply_crate.tscn) | `supplies.crate.break` |
| 6× 单筒望远镜伸缩与卡位 | 复用绳桥 `lashing_slip.wav` 和胸钩 `hook_snap.wav`。[望远镜](../game/keeper/items/TelescopeSounds.cs) | `keeper.telescope.draw` · `keeper.telescope.seat` |
| 测深、声学仪器、柴油工位 | 仍分别复用 `hemp_draw.wav`、`lashing_slip.wav`、`board_joint.wav`。[运行台账](audio-requirements.csv) | `facility.sounding.action` · `facility.instruments.action` · `facility.diesel.action` |
| 湿沙与浅水涉水靴步 | 4 条合成脚步均为 `placeholder`。[声音库](../world/soundscape/acoustic_bank.tres) | `foot.sand.left/right` · `foot.shallows.left/right` |

## 统一技术与混音约束

1. **格式与响度**：母带统一 **WAV PCM 48 kHz / 24-bit**，运行入库按需转 16-bit WAV（短瞬态/循环）或 48 kHz Ogg Vorbis（长氛围铺底）。点声源单次瞬态峰值控制在 **−4 dBFS 至 −8 dBFS** 之间，留足动态余量给游戏混音总线的限幅器与夜间压缩。
2. **干声与声道原则**：所有可空间定位的近身动作、脚步、工具、设备、浮标、浪击均优先**近录干声单声道（`mono`）**，禁止在素材里预烧大厅混响，由游戏内 `NearBus` 与空间混响/IR 统一赋予房间感；远海浪底、开阔风底与动态氛围铺底使用**立体声（`stereo`）**。
3. **1960 年代北境海事写实气质**：拒绝好莱坞低频爆炸、电子 UI 提示音、科幻激光/伺服音与刻意惊悚配乐。所有可测异常声纹（深槽压力脉动、搪瓷杯微共振、外缘折射静电）保持物理仪器记录质感。
4. **给关键玩法线索留出频段**：氛围音乐与长环境底声必须主动避让 **340–3200 Hz**（`RadioBus` 无线电人声频段），并在混音试听时确认不会掩盖磁针触盖轻叩、4 秒延迟回波报头、浮标雾钟和水听器脉冲。

## 采购后的标准入库与验收流程

1. **用总表筛选与检索**：在 Excel 中打开 [sfx-production-sheet.csv](sfx-production-sheet.csv)，先按 `priority = P0` 和 `batch = B1_CORE_PATROL` 筛选，直接复制 `search_keywords_en` 到 Freesound / Pro Sound Effects / Soundly 或发给拟音师。
2. **试听与留存授权**：对照每行 `audition_and_design_notes` 与 `avoid_notes` 试听筛选，**同步记录作者、作品页 URL、许可协议（优先 CC0 / 商用免版税 / 可署名 CC BY，避开 NC）与剪辑时间段**。
3. **替换并登记正式台账**：将剪辑定稿的音频放入 `target_path_or_slot` 对应路径，同步更新 [audio-requirements.csv](audio-requirements.csv) 的路径、时长、来源和许可字段（若为拟物唱片或氛围铺底，同时更新 [music_catalog.json](../game/narrative/data/music_catalog.json) 的 `status` 为 `in_use`）。
4. **执行工程校验**。运行 `& .\tools\check_audio_assets.ps1 -Release` 核对生效音频的绑定、路径与署名，校验通过后用 `-WriteNotice` 生成发行署名。按音频回归检查路由、声部预算、暴雨声学和实际播放。[校验脚本](../tools/check_audio_assets.ps1) · [音频回归](guides/audio.md#回归)

### 待对账的发布项

- `radio.station_seven.speech` 是 `-Release` 的首个绑定阻塞。台账将它登记为场景绑定，`StationRadio` 实际按 `transmissions.json` 在运行时加载。[接收机](../game/narrative/StationRadio.cs) · [通联目录](../game/narrative/data/transmissions.json)
- 复合母带须为每个需署名的次级 CC BY 来源登记作者、作品页、许可版本和剪辑说明，供发行署名汇总。目前巨兽出水破浪和跃前沸腾的主来源登记为 CC0，母带分别含有 Filo_Rossi 和 TheDweebMan 的 CC BY 4.0 录音。[巨兽母带来源](../game/voyage/leviathan/audio/SOURCES.md) · [运行时台账](audio-requirements.csv)
