# 叙事配置与本地化

叙事内容集中在 `game/narrative/data/`。文案通过 Godot 翻译表查键，通联用所选音轨的句级时间轴，值班簿用事实 ID 查标题、来源、正文和插画。固定接收机开局选择 `station-07.radio-check`，听完整段后玩家可手动记入 `station-07.callsign`。[主线与 Fact ID](../gdd/narrative.md#海图与主线事实) · [固定接收机交互](../../game/ui/StationReceiverInteraction.cs) · [值班簿绑定](../../game/Main.Narrative.cs)

## 五张配置表

| 文件 | 根结构与用途 |
| --- | --- |
| [story_text.csv](../../game/narrative/data/story_text.csv) | `keys,zh_CN,en`。每行一个文案键，供人名、字幕、事实条目及唱片标题共用。以 UTF-8 无 BOM 保存。 |
| [objectives.csv](../../game/narrative/data/objectives.csv) | `id,phase,parent_id,fact_id,order,zh_CN,en,notes`。定义左上角常驻第一人称当前目标与多目标子项（UTF-8，兼容带 BOM；Godot `keep` 导入，运行时直读，改完文字直接生效）。 |
| [transmissions.json](../../game/narrative/data/transmissions.json) | `schemaVersion`、`defaultVoiceLocale`、`transmissions`、`remarkGroups`。保存通联通道、音轨和分语种 Cue，以及 Keeper 自语条件。 |
| [narrative_catalog.json](../../game/narrative/data/narrative_catalog.json) | `schemaVersion`、`facts`。定义调查事实、场所、来源、值班簿文本与油画及写入前置。 |
| [music_catalog.json](../../game/narrative/data/music_catalog.json) | `schemaVersion`、`records`、`stems`。登记留声机唱片、氛围和短乐句的资源及触发契约。 |

三个 JSON 使用 `schemaVersion: 1` 和 camelCase 字段名。开局由 `NarrativeCatalogLoader.Load()` 读取事实与通联 JSON，在首次构建目录时登记给 `InvestigationJournal`。音乐目录由 `LoadMusic()` 单独读取，撤离篇左上角目标表由 `LoadObjectives()` 直接读取 `objectives.csv` 并按已知阶段与事实 ID 做快速失败校验。布局或数据错误在加载或资源校验时暴露，修改表后重启运行会话以重读目录。[运行层加载器](../../game/narrative/NarrativeCatalogLoader.cs) · [领域解析与校验](../../architecture/Watcher.Domain/Investigation/NarrativeCatalog.cs) · [目标表解析](../../architecture/Watcher.Domain/Investigation/ObjectiveCatalog.cs)

### `story_text.csv`

首列是大小写固定的键，随后每列一个 Godot locale。字段内有逗号或双引号时，整格用双引号包住，内部双引号写成 `""`。一条 Cue 对应一个物理 CSV 行。中英文译文都填实，按原话保留呼号、数字、单位与停连。键在剧情表和现有界面表之间保持唯一，旧的 `UI_STATION_SEVEN*`、`RADIO_STATION_07_RADIO_CHECK` 与 `UI_KEEPER_REMARK_BOUNDARY_*` 由界面表提供。[界面翻译表](../../game/ui/ui_text.csv)

```csv
keys,zh_CN,en
TX_EXAMPLE_PRESSURE,气压在降，完毕。,"Pressure falling, over."
```

### `transmissions.json`

| 对象 | 字段与约束 |
| --- | --- |
| 根 | `schemaVersion` 为 1，`defaultVoiceLocale` 为 `en`。生产表同时维护 `transmissions` 与 `remarkGroups`。 |
| `transmissions[]` | `id` 唯一，`act` 是从 1 起算的幕次，`channel` 用 `station_radio`、`handheld_radio`、`field_tape` 或 `keeper_remark`。填已有 `speakerKey`。可选的 `factOnComplete` 引用事实 ID，若登记证据，`sourceId` 填该事实的确切来源。 |
| `voices[locale]` | 每段都含默认语种的条目。字段为 `audioPath`、`status`、`cues`。已录音导入且能在游戏播放的音轨用 `in_use`，制作中的目标条目用 `planned`。播放入口要求所选音轨为可加载的单次播放资源。 |
| `cues[]` | `startSeconds`、`endSeconds` 为同一实际干声文件从零开始的秒数，`textKey` 指向已登记的字幕。每句起点大于等于 0，终点大于起点，下一句起点至少等于上一句终点。按实际文件时长截齐，句间可留空。 |
| `remarkGroups[]` | `kind` 对应 `PlayerRemarkKind` 枚举名（共 26 组，涵盖海图边界、磁异常、静海、云墙、常规航海、深海巨兽、疯狗浪、漩涡与器具自语），组名唯一。`cooldownSeconds` 为正数，`calmLines` 至少一条，可配 `injuredLine`、`storyUrgentLine`。各句 `id` 唯一，`textKey` 查文案，可用 `transmissionId` 关联已有通联。 |

接收机依据真实播放位置更新 Cue。播完且事实前置满足后，`factOnComplete` 才使「记录」可用。调用 `SelectTransmission(id)` 可在未播放时换段，重置上段的收听完成状态。手台、磁带及自语可按相同目录注册素材，现场触发和播放各自由对应装配调用。Keeper 的已接入自语使用组别、冷却及语句轮转出字幕。[固定接收机状态](../../game/narrative/StationRadio.cs) · [音轨与 Cue](../../game/narrative/StationRadioOutput.cs) · [Keeper 自语](../../game/narrative/PlayerRemarks.cs)

固定接收机的首条通联沿用既有 ID、来源、默认音轨及场景绑定。

```json
{
  "id": "station-07.radio-check",
  "act": 1,
  "channel": "station_radio",
  "speakerKey": "UI_STATION_SEVEN",
  "factOnComplete": "station-07.callsign",
  "sourceId": "watch-04.receiver",
  "voices": {
    "en": {
      "audioPath": "res://game/narrative/voice/station_seven_en.wav",
      "status": "in_use",
      "cues": [
        { "startSeconds": 0.23, "endSeconds": 3.86, "textKey": "RADIO_STATION_07_RADIO_CHECK" }
      ]
    }
  }
}
```

### `narrative_catalog.json`

| `facts[]` 字段 | 用途 |
| --- | --- |
| `id`、`act` | 稳定的唯一事实 ID 和幕次。已发布 ID 作为存档键使用。 |
| `sourceId`、`locationId` | 来源与场所的标识。记录时用精确的 ID 与来源组合。地点标识供内容及现场绑定对照。 |
| `titleKey`、`sourceKey`、`bodyKey` | 值班簿标题、来源和正文的翻译键。 |
| `artPath` | 已导入的 `res://` 插画资源。换画更新本字段。 |
| `requires` | 已确认事实 ID 的数组。无前置用 `[]`。每个引用都要能找到，整个依赖图须无环。 |

航程事实保留 `id`、来源和当时的剧情分钟。`RecordFact` 校验 ID 与来源，前置未满足或重复时返回 `false`。还原时会校验对应事实仍登记在表中。更新一篇值班簿正文、图片或翻译键时沿用原 ID 和来源，旧档会读取更新后的展示。12 项主线事实及有兼容约束的 `station-07.callsign`、`watch-04.receiver` 见主线表。[事实前置与存档校验](../../architecture/Watcher.Domain/Investigation/InvestigationJournal.cs) · [航程存档事实字段](../../game/voyage/persistence/VoyageJournalState.cs)

### `music_catalog.json`

| 对象 | 字段与约束 |
| --- | --- |
| `records[]` | 唱片 `id` 在数组内唯一，`titleKey` 查翻译，`diegeticSource` 为 `gramophone`，`unlockLocation` 填拾取或开场可用位置，填写 `audioPath`、`status`。 |
| `stems[]` | 音乐层 `id` 在数组内唯一，`trigger` 为供播放调度绑定的事件名，`loop` 为布尔值，`fadeInSeconds`、`fadeOutSeconds` 为有限非负秒数，填写 `audioPath`、`status`。 |

两类条目在 `in_use` 时要求可找到的音频路径，预约保留的条目用 `planned`。目录读取与资源校验已接入，唱片拾取、落针、天气铺底及短乐句的运行接线以具体事件装配为准。[主线音乐触发映射](../gdd/narrative.md#留声机唱片与动态氛围铺底)

### `objectives.csv`

定义撤离篇左上角常驻第一人称目标与子项清单，由 [ObjectiveCatalog](../../architecture/Watcher.Domain/Investigation/ObjectiveCatalog.cs) 直接解析并由 [ObjectiveTrackerHud](../../game/ui/story/ObjectiveTrackerHud.cs) 渲染（完成后划除并刷新，取代右上角原有的 `Task` 瞬时任务卡；右上角仅保留 `Tip` 操作提示与 `LogEntry` 值班簿新记录）。[objectives.csv.import](../../game/narrative/data/objectives.csv.import) 显式声明 `importer="keep"`，避免 Godot 误作翻译表导入，并已在 [export_presets.cfg](../../export_presets.cfg) 中纳入 Windows Voyage 导出。

| 列 | 用途与约束 |
| --- | --- |
| `id`、`order` | 唯一条目 ID 与正整数排序键（同级按 `order`、`id` 排序）。 |
| `phase` | 精确匹配 `EvacuationPhase` 枚举名；每个阶段最多一条主目标（`parent_id` 为空）。 |
| `parent_id`、`fact_id` | 子项填写所属主目标的 `id`（仅支持一级子项且 `phase` 须与父项一致）并绑定唯一 `fact_id`（如 `evac.core-legacy`），运行时随 `InvestigationJournal` 自动判定勾选与划除。 |
| `zh_CN`、`en`、`notes` | 必填的中英文第一人称短句及可选策划备注；兼容 `{interact}` 等既有按键占位符并随输入设备动态格式化。 |

## 字幕语言与配音选择

- **字幕**由界面 locale 决定。中文为 `zh_CN`，英文为 `en`，切换后用相同 `speakerKey` 和 `textKey` 查当前语言。Godot 的翻译回退 locale 为 `zh_CN`，验收时逐列核对两种语言的实际翻译。
- **配音**独立于界面语言。固定接收机当前请求 `UiText.VoiceLocale` 的 `en`，表中 `defaultVoiceLocale` 也为 `en`。默认实际效果为英文干声加中文字幕，英文界面读取英文字幕。
- **未来新增配音**在同一通联的 `voices` 下增加语种键，如 `fr_CA`。使用该语种录音及逐句重切的时间轴，同义句继续引用同一文案键。声音选择先去掉首尾空白，把 `-` 归一为 `_` 并忽略大小写，依次查完整语种、主语言码、默认语种。例如请求 `fr-CA`，查 `fr_CA` → `fr` → `en`。回退以键缺失为条件。命中的音轨若为 `planned`，当前播放入口会报错。待录音期间用默认音轨试听，完成导入与验收后再请求新语种。
- **未来新增字幕**为 CSV 增加如 `fr` 的列，填齐条目，导入生成 `story_text.fr.translation` 并登记到 `project.godot` 的 `locale/translations`。如果还要把该语言暴露给设置菜单，扩展现有界面语言选项和对应 UI 文案。配音语言选择同样独立于 CSV，由调用者设置请求的 locale。

[语言入口](../../game/ui/UiText.cs) · [项目翻译登记](../../project.godot) · [按语种查音轨](../../architecture/Watcher.Domain/Investigation/NarrativeModels.cs)

## 在已绑定的入口零代码更新内容

在 Windows 用 Voicebench 可直接从撤离配音表按 Cue 生成中英文试音。角色卡按表中演员批次关联，为同一角色的全部台词提供音色和性格设定。每句可调整前后文，统一的演法在角色卡和全局导演说明中设置。试听 WAV 落在 Voicebench 的 `Output/`，正式录音仍按下面的干声流程验收和导入。[Voicebench Windows 工作台](../../assets_raw/Voicebench_V10/README.md#windows-启动)

1. **写稿与登记**。先查主线 Fact、现场来源和幕次，给新事实、通联、配音项及文本分配稳定 ID。把字幕、说话人和事实文本录入 CSV，把新事实、依赖与插画登记进事实目录。沿用旧来源的文字改写保留原条目 ID。用通联 ID 与 Cue 序号对齐演出稿、录音棚表及游戏字幕。[配音导演手册](../voice-direction.md) · [主线录音棚配音表](../voice-recording-sheet.csv) · [撤离片段配音表](../evac-voice-recording-sheet.csv) · [撤离片段侧边提示表](../evac-side-hints-sheet.csv) · [男主人声效表](../keeper-vocal-sfx-sheet.csv)
2. **登记通联**。在 `transmissions` 填事件已绑定的通联 ID、通道、说话人和默认 `en` 音轨。绑定可入簿的事实时同时核对 `factOnComplete` 和 `sourceId`。若通联仅供听取，省略 `factOnComplete`。已知自语组可直接更换、增加轮转条目和调整冷却。填写 `planned` 可先纳入本地化及配音准备。
3. **接收干声**。按 48 kHz、24-bit 单声道 WAV 交录音，保留干净的语句边界和必要停连。新录音放 `res://game/narrative/voice/<locale>/<file>.wav`，在合格的实际文件上切 Cue 逐句计时。电台滤波、载噪及空间混音由游戏处理。监听确认后更新路径和 Cue，切为 `in_use`，登记录音来源与授权。现有试音 WAV 由场景直接引用，试听新通联时可保留该资源及原登记供兼容检查。[固定接收机场景](../../game/narrative/station_radio_output.tscn) · [音频来源记录](../../game/narrative/voice/SOURCES.txt) · [音频需求台账](../audio-requirements.csv)
4. **导入与打包**。用 Godot 导入剧情 CSV、插画和音轨。检查 `story_text.zh_CN.translation`、`story_text.en.translation` 已登记，确认 `objectives.csv.import` 保持 `keep`，并确认 Windows Voyage 导出包含三张由 `FileAccess` 读取的 JSON 与 `objectives.csv`，以及按 `res://` 动态加载的已导入 WAV、音乐和插画。使用新导出包按对应入口复核双语字幕、左上角目标与声音。[导出预设](../../export_presets.cfg) · [Windows Voyage 导出](voyage.md#导出预设)
5. **验收**。用下面的回归检查文本、有效 Cue 区间和资源。人工核对实播和存读，尤其是新录音语种改变时，字幕是否保持和实际选择的音轨同步。

四表可以直接扩写已知来讯、值班簿条目、自语轮转和素材登记。固定接收机的正式入口目前只选首条通联。在加入可操作的磁带机、现场采样、音乐调度或结局逻辑时，由对应玩法装配引用新 ID。目录回归当前把事实总数校验为 12。扩充主线之外的事实时，需同步主线统计口径与测试覆盖范围。[五幕现场入口](../gdd/narrative.md)

## 回归

在要验证的工作树根目录运行。先导入和编译，再用项目的 Godot 入口运行三个无头测试。音频发行检查按实际素材的来源及授权验收。[构建与验证](../validation.md#基础命令)

```powershell
dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj

& .\tools\godot.ps1 --headless --import
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --headless --script res://tests/NarrativeCatalogTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/ObjectiveTrackerTest.cs
& .\tools\godot.ps1 --headless --script res://tests/StationRadioTest.cs
& .\tools\godot.ps1 --headless --script res://tests/VoyageStorageRecoveryTest.cs

& .\tools\check_audio_assets.ps1
& .\tools\check_docs.ps1
```

| 回归 | 核对要点 |
| --- | --- |
| `dotnet test` | 检查目录字段与版本、重复 ID、前置环和未知引用、音轨语种回退、Cue 顺序、目标 CSV 解析校验与事实写入约束。[目录单测](../../architecture/Watcher.Domain.Tests/Investigation/NarrativeCatalogTests.cs) · [目标表单测](../../architecture/Watcher.Domain.Tests/Investigation/ObjectiveCatalogTests.cs) · [调查领域单测](../../architecture/Watcher.Domain.Tests/Investigation/InvestigationJournalTests.cs) |
| `NarrativeCatalogTest.cs` | 检查两种 locale 的键、插画资源、已启用的音轨与 Cue 边界、全部 26 组自语轮转、30 项男主人声效、侧边提示占位符、主线事实写入及快照恢复。[目录资源回归](../../tests/NarrativeCatalogTest.cs) |
| `ObjectiveTrackerTest.cs` | 检查 `objectives.csv` 实表加载、按键占位符格式化、左上角完成划除与刷新状态机、Act 2 子项独立勾选、减少动态效果降级、热路径零托管分配及 D3D12 视觉采样。[左上角目标回归](../../tests/ObjectiveTrackerTest.cs) |
| `StationRadioTest.cs` | 检查实际接收机播放、字幕键、暂停与取消、压降信号、听完整段后手动记录一次，以及重播。[固定接收机回归](../../tests/StationRadioTest.cs) |
| `VoyageStorageRecoveryTest.cs` | 检查既有航程、旧调查存档、带天气及船况的事实快照、无效来源和损坏文件的备份恢复。[航程恢复回归](../../tests/VoyageStorageRecoveryTest.cs) · [调查快照用例](../../tests/VoyageStorageRecoveryTest.Journal.cs) |
| `check_audio_assets.ps1` | 检查已登记音频与绑定、路径和授权。发行时再用 `-Release` 核对上包音频来源。[音频素材校验](../../tools/check_audio_assets.ps1) |
| `check_docs.ps1` | 检查相对链接、锚点、指南 H1 与「回归」章节，以及指南在文档库和总索引的登记。[文档校验](../../tools/check_docs.ps1) |
