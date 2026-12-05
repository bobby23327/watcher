# 《灯塔守望》非人声音频素材需求指南

本文配套可直接用 Excel 打开的 [非人声音效采买与制作总表](sfx-production-sheet.csv)（UTF-8 with BOM，共 **139 条**），面向音效搜集、现场拟音（Foley）与外包采买。全表已与现有运行时台账 [audio-requirements.csv](audio-requirements.csv) 完成对账，**72/72 条非人声绑定全部覆盖**（其余 2 条人声试音归 [英文干声配音导演手册](voice-direction.md) 与 [逐句录音表](voice-recording-sheet.csv) 管理）。

[音频与声场架构](guides/audio.md) · [首批录音筛选与试听](audio-sourcing.md) · [主线剧情与解谜设计](gdd/narrative.md)

## 总览统计

### 按采购／制作批次

| 批次 | 目标范围 | 条数 | 说明 |
| :--- | :--- | ---: | :--- |
| `B1_CORE_PATROL` | 海洋海岸、天气落雨、玩家步态／攀爬／游泳／呼吸衣料、胸钩与随身装备 | 63 | 决定玩家前 15 分钟巡岛质感；优先替换占位与补齐基础动作 |
| `B2_BOAT_VOYAGE` | 工作艇柴油机全工况、拍浪进水、驾驶台机械件、航标网、外海生态与漩涡 | 27 | 目前大量为运行时/离线代码合成，换实录后航海质感跃升最大 |
| `B3_STATION_PROPS` | 风暴绳桥、防风门、锈箱、补给箱、固定柴油机、五工位与打卡机 | 20 | 重点解耦三处工位复用绳桥合成音、木箱碎裂复用脚步声的问题 |
| `B4_MAINLINE_MERIDIAN` | 潮洞涌浪、风暴压颤电晕、巨构与黑礁预警、主线磁带／灯架／异象声纹、留声机与氛围铺底 | 23 | 对应 Project Meridian 五幕与 [音乐目录](../game/narrative/data/music_catalog.json) |
| `B5_SPACE_IR` | 6 组空间卷积脉冲响应（石梯、值班室、灯室、驾驶棚、防波堤、海蚀洞） | 6 | 用于替换或校准参数室内混响，目标 RT60 为 0.4–1.8 s |

### 按模块与处理类型

| 处理类型 (`action_type`) | 条数 | 含义与排期策略 |
| :--- | ---: | :--- |
| `REPLACE_PLACEHOLDER` | **8** | 现行错配或占位素材（优先第一批清零） |
| `UPGRADE_SYNTH` | **60** | 现行由代码/脚本离线或运行时合成，换真实田野录音/Foley 带来质变 |
| `NEW` | **58** | 已有实机动作、设施或主线设计，但尚未接入任何音频文件 |
| `KEEP_OR_EXPAND` | **13** | 已有合格 CC0 实录，保留基准并扩充至 4–6 个变体避免循环听腻 |

优先级分布：**`P0` 35 条**（核心体验与明显听觉短板）、**`P1` 82 条**（完整实景与交互细度）、**`P2` 22 条**（锦上添花细节、留声机唱片与空间 IR）。

13 个大类分布：环境与天气（21）、工作艇与航行（15）、随身装备与工具（15）、玩家移动与肢体（14）、海洋与海岸（10）、建筑门桥与容器（10）、航标与巨构（9）、站点设备与五工位（9）、外海奇观与生态（8）、主线硬件与异常声纹（8）、拟物唱片与氛围音乐（8）、玩家生理与衣料（6）、空间脉冲响应 IR（6）。

## 重点排雷：仓库里最值得先换的 8 类隐藏占位与合成声

逐项核对运行层源码后，以下 8 处是当前最容易出戏或制约听感上限的短板，均已在总表中标出精确路径与检索词：

| 问题点 | 现状（源码核实） | 总表对应 `asset_id` |
| :--- | :--- | :--- |
| 补给木箱碎裂 | 竟复用木地板脚步声 `wood_02.wav`（`placeholder`） | `supplies.crate.break` |
| 6× 单筒望远镜伸缩与卡位 | [TelescopeSounds.cs](../game/keeper/items/TelescopeSounds.cs) 直接复用绳桥 `lashing_slip.wav` 和胸钩 `hook_snap.wav` | `keeper.telescope.draw` · `keeper.telescope.seat` |
| 五处观测工位交互 | 测深、声学镜、标定针塔、记录仪、柴油工位全部复用绳桥合成样本 | `facility.diesel.action` · `facility.sounding.action` · `facility.instruments.action` · `facility.mast.calibrate` · `facility.recorder.chart` |
| 浪打栈桥木桩 | 复用礁石轻浪 `rock_light.wav`（`placeholder`） | `shore.pile.impact` |
| 湿沙与浅水涉水靴步 | 4 条全为 `render.mjs` 离线合成占位（`placeholder`） | `foot.sand.left/right` · `foot.shallows.left/right` |
| 工作艇全套声场 | 柴油机循环、船艏拍浪、雨刮摩擦/继电器、舱底泵、气笛雾笛、锚机均由 C# 实时或脚本合成 | `boat.engine.loop` · `boat.impact.bow` · `boat.windscreen.wiper` · `boat.bilge.pump` · `boat.launch_horn` · `boat.windlass.motion` |
| 巨构共振、喷孔预警与海鸥 | [VoyageObstacleAudio.cs](../world/voyage/obstacles/VoyageObstacleAudio.cs) 与 [GullCalls.cs](../world/weather/gulls/GullCalls.cs) 使用 16–24 kHz 运行时正弦/配方合成 | `voyage.structure.resonance` · `voyage.reef.warnings` · `wildlife.gull.calls` |
| 玩家肢体、衣料与生理反馈 | 攀梯、蛙泳、跳落撞击、雨衣摩擦、墙栏支撑、呼吸/受伤/敷料/床铺目前全为空白 | `keeper.locomotion.*` · `keeper.oilskin.foley` · `keeper.hand.brace` · `keeper.body.*` |

## 统一技术与混音约束

1. **格式与响度**：母带统一 **WAV PCM 48 kHz / 24-bit**，运行入库按需转 16-bit WAV（短瞬态/循环）或 48 kHz Ogg Vorbis（长氛围铺底）。点声源单次瞬态峰值控制在 **−4 dBFS 至 −8 dBFS** 之间，留足动态余量给游戏混音总线的限幅器与夜间压缩。
2. **干声与声道原则**：所有可空间定位的近身动作、脚步、工具、设备、浮标、浪击均优先**近录干声单声道（`mono`）**，禁止在素材里预烧大厅混响，由游戏内 `NearBus` 与空间混响/IR 统一赋予房间感；远海浪底、开阔风底与动态氛围铺底使用**立体声（`stereo`）**。
3. **1960 年代北境海事写实气质**：拒绝好莱坞低频爆炸、电子 UI 提示音、科幻激光/伺服音与刻意惊悚配乐。所有可测异常声纹（深槽压力脉动、搪瓷杯微共振、外缘折射静电）保持物理仪器记录质感。
4. **给关键玩法线索留出频段**：氛围音乐与长环境底声必须主动避让 **340–3200 Hz**（`RadioBus` 无线电人声频段），并在混音试听时确认不会掩盖磁针触盖轻叩、4 秒延迟回波报头、浮标雾钟和水听器脉冲。

## 采购后的标准入库与验收流程

1. **用总表筛选与检索**：在 Excel 中打开 [sfx-production-sheet.csv](sfx-production-sheet.csv)，先按 `priority = P0` 和 `batch = B1_CORE_PATROL` 筛选，直接复制 `search_keywords_en` 到 Freesound / Pro Sound Effects / Soundly 或发给拟音师。
2. **试听与留存授权**：对照每行 `audition_and_design_notes` 与 `avoid_notes` 试听筛选，**同步记录作者、作品页 URL、许可协议（优先 CC0 / 商用免版税 / 可署名 CC BY，避开 NC）与剪辑时间段**。
3. **替换并登记正式台账**：将剪辑定稿的音频放入 `target_path_or_slot` 对应路径，同步更新 [audio-requirements.csv](audio-requirements.csv) 的路径、时长、来源和许可字段（若为拟物唱片或氛围铺底，同时更新 [music_catalog.json](../game/narrative/data/music_catalog.json) 的 `status` 为 `in_use`）。
4. **执行工程校验**：
   - 运行 `& .\tools\check_audio_assets.ps1 -Release -WriteNotice` 核对所有生效音频的绑定、路径与署名台账；
   - 按 [音频回归](guides/audio.md#回归) 运行路由、声部预算、暴雨声学与实际播放试听。
