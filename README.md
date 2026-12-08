<a href="https://2026gamejam.osgame.org/"><img src="https://atompie.osgame.org/api/v1/promotions/9/revisions/14/image?file_id=2963" alt="2026 开源游戏开发大赛" width="100%" /></a>

# 碧海之巅 · Summit of the Azure Sea

![Godot 4.7.2 .NET](https://img.shields.io/badge/Godot-4.7.2%20.NET-478CBF?style=for-the-badge)
[![代码许可 MIT](https://img.shields.io/badge/License-MIT-527A35?style=for-the-badge)](LICENSE)
[![原创资产 CC BY 4.0](https://img.shields.io/badge/Assets-CC%20BY%204.0-647B36?style=for-the-badge)](LICENSES/CC-BY-4.0.txt)

## 游戏介绍

**04 号灯塔**坐落在穿空巨壁的百米岩冠上。以第一人称扮演北海 **WATCH 04** 监测站守望员，在约 18–20 分钟的撤离战役中，迎着西南压境的巨型云墙驾驶工作艇归港、重启灯塔，再按任意顺序取回三座离岛的气象数据。云墙逼近时，返回黑塔接通应急旁路，连续发报 8 秒，把数据传给第七岸台。

在自由巡航模式下，你可在北海各岛屿间驾驶工作艇、巡查灯塔、观测天气、拍摄海景、收集数据，或在撤离战役中反复尝试不同的操作策略。

[![海上回望穿空巨壁、峰顶灯塔和内港](docs/media/twin-graybox/watch-window.webp)](docs/tasks/twin-graybox-review.md)

[新 WATCH 海图与实机走查](docs/tasks/twin-graybox-review.md) · [内港工作艇与设备](docs/media/twin-graybox/watch-harbour.webp) · [旧双岛 LEGACY 实录](docs/media/twin-islands.mp4)

### 实机画面

以下画面均取自当前版本真实游玩流程中可实际遭遇的天气、光影与航行状态：

| 巨型云墙逼近 | 超级单体风暴过境 |
| :---: | :---: |
| ![终局巨型云墙逼近穿空巨壁与04号灯塔](docs/media/readme/cloud-wall-approach.webp) | ![超级单体风暴砧云与雨幡逼近WATCH 04](docs/media/readme/supercell-watch.webp) |
| 午夜极光与菲涅耳灯塔远光| 第一人称工作艇驾驶 |
| ![午夜北海极光与04号灯塔远光](docs/media/readme/aurora-beacon.webp) | ![第一人称工作艇驾驶台与测向返航](docs/media/readme/helm-evac-voyage.webp) |

## 操作说明

1. **启动方式（Windows 10 / 11 x64）**　从 [GitCode 发行版](https://gitcode.com/WaitWaht114514/Watcher/releases) 下载 `SummitOfTheAzureSea-Windows-x64.zip`，完整解压后双击 `watcher.exe`。开发时用 **Godot 4.7.2 .NET** 和 **.NET 8 SDK**（Forward+ / D3D12）打开 `project.godot`，导入并构建后按 **F5**。F5 和发行版都由 `game/startup.gd` 默认启用撤离战役。有存档时恢复到存档落点。无存档时通过 `VoyageOpeningPlan.CreateEvacuationOpening` 进入 `Offshore`，玩家已在海图 `(-420, 680)` 的工作艇驾驶位，初速 `4.5 m/s`，测向指向 `WATCH`。[构建与验证](docs/validation.md) · [开局脚本](game/startup.gd)
2. **退出方式**　按 `Esc`（手柄 `Start`）打开暂停菜单，选择「保存并退出」。正常游玩时直接关窗也会调用 `SaveForExit` 免费保存。加载遮罩仍在、开局会话 `Session.Opening` 尚未完成落位或守望员倒地时，关窗直接退出并保留已有存档。切出窗口会自动暂停，回窗恢复。[退出保存](docs/guides/runtime.md#正式暂停与安全回泊)

| 动作 | 操作 |
| --- | --- |
| 环视 / 移动 / 快走 / 跳跃 / 下蹲 | 鼠标环视，`WASD` 移动，按住 `Shift` 快走，空格小跳，`Ctrl` 下蹲（手柄左/右摇杆、`B` 下蹲） |
| 游泳 / 潜泳 | 走入深水自动游泳，按住 `Shift`（手柄按下左摇杆）快游，`Q`（`B`）下潜，空格（`A`）上浮 |
| 场景交互 / 攀梯 / 推风门 / 锚机 | 默认 `F`（手柄 `X`）交互。按住 `F` 约 `0.22 s` 后可滚轮选候选，松键确认。保留默认 `F` 且 `E` 未被其他动作占用时，`E` 可直接交互或持键操作。手柄 `Y` 抓梯。 |
| 手持装备（对讲机 / 防风灯 / 望远镜 / 指南针） | 鼠标左、右键（手柄 `LT` / `RT`）使用对应手物品；`X`（十字键上）换手；`1` / `2`（十字键左/右）收放左右手装备；长按收纳键 0.5 秒放下物资；举镜或读指南针时滚轮切滤镜或旋方位圈。[手持物品](docs/guides/runtime.md#手持物品) |
| 胸前挂钩 | 步行按住 `Tab`（手柄 `Back`）查看四个胸钩。默认按住左、右键（`LT`、`RT`）伸出对应手，手到位后松键交接。设置「操作」页可切为点选模式。[胸前挂钩](docs/guides/runtime.md#胸前挂钩) |
| 驾驶台实体面板 | 驾驶时按住 `Tab`（手柄 `Back`）打开面板，以独立动作 `voyage_panel_press`（默认左键 / 手柄 `A`）按实体按钮。 |
| 工作艇操舵 / 油门 / 测向 | `W` / `S` 推拉油门、`A` / `D` 转舵（也可按住左右手使用键拖拽油门与舵轮）；`B`（手柄 `LB`）切换无线电测向目标；按住 `Tab` 点顶部离舵键起身 |
| 暂停 / 设置 / 值班簿 | `Esc`（手柄 `Start`）暂停，可查阅值班簿并在设置页实时预览灯塔外景调整显示、画质、声音、操作与辅助选项。[设置项说明](docs/tasks/patrol-settings.md) |

## 开源协议

| 范围 | 适用许可 | 署名 |
| --- | --- | --- |
| 项目原创代码、着色器与工程文件（`architecture/`、`game/`、`world/`、`tools/`、`tests/`、`project.godot`、`watcher.csproj`、`export_presets.cfg` 等） | [MIT](LICENSE) | WaitWaht114514 |
| 原创关卡与海图设计、程序化烘焙模型与贴图、离线合成音效、界面设计、文档及实机截图（`docs/media/readme/*.webp`、`docs/media/twin-graybox/watch-window.webp` 等） | [CC BY 4.0](LICENSES/CC-BY-4.0.txt) | 《碧海之巅 · Summit of the Azure Sea》，WaitWaht114514；再利用时注明[项目来源](https://gitcode.com/WaitWaht114514/Watcher)、许可及所作修改 |

## 第三方素材与组件

| 素材或组件 | 作者与来源 | 许可证或授权依据 | 使用位置及修改 |
| --- | --- | --- | --- |
| Godot 4.7.2 .NET 运行时、Jolt Physics 及引擎依赖 | [Godot Engine 及其贡献者](https://godotengine.org/license/) | [MIT](LICENSES/Godot-MIT.txt)（及[第三方声明](LICENSES/Godot-third-party.txt)） | Forward+ / D3D12 渲染、C# 脚本宿主与 3D 物理；Windows 发行模板另附项目原生开局状态与渲染补丁（见 `tools/native_startup/`） |
| .NET 8 运行时与 MSTest 测试框架 | [Microsoft / .NET Foundation](https://github.com/dotnet/runtime) | [MIT](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) | 游戏与纯领域层 `Watcher.Domain` 运行；MSTest 仅用于 `architecture/Watcher.Domain.Tests` 单元测试，不随游戏发行 |
| 霞鹜文楷 GB Lite v1.530 | [LXGW](https://github.com/lxgw/LxgwWenkaiGB-Lite/releases/tag/v1.530) | [SIL OFL 1.1](game/ui/skin/fonts/OFL-LXGWWenKaiGBLite.txt) | `game/ui/skin/fonts/LXGWWenKaiGBLite-*.ttf`，中文叙事正文、字幕与界面常规/强调文字 |
| 朱雀仿宋 v0.212 | [TrionesType](https://github.com/TrionesType/zhuque/releases/tag/v0.212) | [SIL OFL 1.1](game/ui/skin/fonts/OFL-ZhuqueFangsong.txt) | `game/ui/skin/fonts/ZhuqueFangsong-Regular.ttf`，中文大标题、值班簿条目名与 3D 铭牌 |
| Vollkorn | [Friedrich Althausen](https://github.com/FAlthausen/Vollkorn-Typeface) | [SIL OFL 1.1](game/ui/skin/fonts/OFL-Vollkorn.txt) | `game/ui/skin/fonts/Vollkorn-*.ttf`，英文标题、正文与字幕衬线 |
| B612 Mono 1.008 | [The B612 Project Authors](https://github.com/polarsys/b612) | [SIL OFL 1.1](game/ui/skin/fonts/OFL-B612.txt) | `game/ui/skin/fonts/B612Mono-*.ttf`，海事仪表、UTC 时刻、测向机与遥测等宽读数 |
| DINish v4.007 | [The DINish Project Authors](https://github.com/playbeing/dinish/releases/tag/v4.007) | [SIL OFL 1.1](game/ui/skin/fonts/OFL-DINish.txt) | `game/ui/skin/fonts/DINish*.ttf`，3D 机房铭牌、打卡钟表盘、罗经方位与浮标编号 |
| 海面泡沫纹理 `sea_foam.png` | [Emil Jerkovic (`emilje/godot-water-shader`)](https://github.com/emilje/godot-water-shader/blob/41816f5bd76030cafff51826fb8b44bb042d01e1/textures/sea_foam.png) | [MIT](world/weather/sea_foam.LICENSE.txt) | `world/weather/sea_foam.png`，参与海面泡沫与浪峰细节着色 |
| 第三方 CC BY 实录音效（12 项源录音） | Freesound 作者：`hgl`、`craigmaloney`、`hantorio`、`Adrian_Gomar`、`CosmicEmbers`（CC BY 3.0）；`InspectorJ`、`Benboncan`、`hykenfreak`、`Filo_Rossi`、`qopsinonstudios`、`beerbelly38`、`TheDweebMan`（CC BY 4.0）；完整逐条链接见[音频素材需求表](docs/audio-requirements.csv)、[语音来源](game/narrative/voice/SOURCES.txt)与[巨兽音效来源](game/voyage/leviathan/audio/SOURCES.md) | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/) / [CC BY 4.0](LICENSES/CC-BY-4.0.txt) | 剪辑、带限滤波、等功率无缝循环及混音烘焙至七号台试音、远海浪涌、锚链、近雷、船艏拍浪、高负载引擎、漩涡脉动、鲸鸣与巨兽音效 |
| 第三方 CC0 / 公有领域实录音效（39 项 CC0 源录音 + NOAA 公有领域） | Freesound、BigSoundBank（`Joseph SARDIN`、`DavidGreck`、`Fission9`、`Sadiquecat`、`Qvantor`、`felix.blume`、`qubodup` 等）及 NOAA Wikimedia Commons，逐条清单见[音频素材需求表](docs/audio-requirements.csv)与各目录 `SOURCES.md` | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) / Public Domain | 剪辑、重采样至 48 kHz 单声道并母带处理为脚步、礁石拍浪、退水、雷鸣、雾号、浮标、雨刮、舱底泵、海鸥、风声、水声及巨兽音效层 |

本项目全部海图关卡、建筑、工作艇、岛屿地形、油画与海洋着色器及玩法系统均为本次制作。按游戏内纳入发行的图像（157 个）、音频（141 个，已排除导出滤除的两条历史占位文件）与字体（9 个 `.ttf`）共 **307** 个独立素材文件统计，第三方素材共 **82** 个（1 张 MIT 海面泡沫贴图、72 条由第三方实录二次剪辑混音而成的音效文件、9 个 SIL OFL 1.1 开源字体文件），占比 **26.7%**（若不计开源字体文件，则图像与音频中第三方素材占比 **24.5%**）；其余 225 个素材文件为本项目程序化烘焙、离线合成及下方 AIGC 声明所列工具生成并经人工筛选处理的资源。未沿用既有商业游戏或过往项目的关卡与素材。

## AIGC 声明

| 工具或模型 | 生成或辅助的内容 | 人工修改与核对 |
| --- | --- | --- |
| OpenAI Codex / Claude / Antigravity | 按项目要求协助编写与重构 C# 玩法系统、领域模型、海洋/云雨/油画着色器、离线烘焙脚本、自动化测试与工程文档 | 人工确定玩法与视觉方向，经多轮实机游玩验证、画质对照、性能审计及文档检查迭代修正；本页全部实机截图均取自游戏实际运行 |
| Tripo Studio | 生成守望员角色分件（制服、头、雨帽、手套）、部分手持道具（海事对讲机、防风灯、胸钩等）及旧码头工具箱等 3D 模型灰模与网格 | 人工绘制正交参考图与实尺标准，手工及脚本修复袖口/领口/非流形边拓扑问题、57 骨蒙皮绑定及材质验收（见 [Tripo 管线](docs/guides/asset-pipeline.md) 与 [守望员模型记录](prototypes/keeper_models/README.md)） |
| Suno | 生成撤离篇 5 段阶段配乐与 2 段过渡短乐句原始音轨（`assets_raw/music/`） | 人工筛选并由 `tools/process_evac_music.py` 裁剪为 48 kHz Ogg Vorbis、相位对齐无缝循环、去直流并按 ITU-R BS.1770-5 校准响度，接入 `MusicBus` 对白避让混音 |
| Microsoft Edge Read Aloud（`edge-tts 7.4.2`） | 合成撤离篇中英文无线电警报与通联语音干声（`game/narrative/voice/zh_CN/`、`en/`） | 人工撰写与审校双语台本，重采样至 48 kHz 16-bit 单声道并实测逐句字幕时间轴（见 [语音来源](game/narrative/voice/SOURCES.txt)），游戏内经 `RadioBus` 滤波混音 |
| AI 图像生成工具 | 生成油画插画及若干组源贴图| 人工审定北境海事油画构图与色温；浅滩源图经 `bake_shoal_textures.gd` 烘焙为无缝平铺反照率、法线与 ORM 贴图并校核暗部反照率下限 |

## 开发入口

- [游戏设计文档（GDD）](docs/gdd/README.md)汇总核心体验、关卡、系统架构与各模块设计；修改代码或资源前请先阅读[仓库工程规范](AGENTS.md)。
- [整岛组合场景](world/watch_station.tscn)可直接实例化到后续玩法场景。[游戏主场景](game/main.tscn)的 `PlayerStart` 是初始标记及无战役内港夹具（如 `PlayerPatrol`）的入口，标记的局部 −Z 为初始视线。撤离开局和续档由航程落位接管。[开局落位](game/voyage/VoyageOpeningPlan.cs)
- 导入、构建与测试见[构建与验证](docs/validation.md)；按改动查专题指南、决策与任务归档，进入[项目文档库](docs/README.md)。

### 运行时调试控制台

Debug 构建按 **Esc 下方的反引号键**打开控制台（`Esc` 菜单也有入口），按 **Ctrl+K** 搜索定位控件；按反引号关闭，`Esc` 优先收起弹窗或清除搜索。航程保存天气预设、模拟岛时、环境进度及活动云墙；风雨覆盖、天光预览和环境倍率仅在当前运行内生效。实现边界与回归命令见[巡视与站点](docs/guides/runtime.md#运行时调试控制台)。

| 分组 | 操作 |
| --- | --- |
| 环境 | 选择天气过程与预设、岛时与天光、磁场、海况、岸浪或海上事件（可在「环境 → 天气 → 海上天气事件」预览终局云墙、外海雷暴与超级单体，以及海面漩涡、疯狗浪与深海巨兽）。[天气事件](docs/guides/weather-runtime.md#终局云墙) |
| 渲染 | `F3` 直达油画参数，`F4` 开关全屏油画；支持灰阶对照与分屏边界拖动。 |
| 镜头 | `F6` 一键进出自由飞行（鼠标环视、`WASD` 移动、空格上升、`Q` 下降、滚轮调速、`Shift` 临时加速），退出时就地恢复巡视；面板收起时按 `Esc` 退出调试视角。 |
| 地点传送 | 在「镜头 → 地点传送」点击地点标签直达目标，支持在对应地形加载前传送。 |
| 机位快捷键 | 在「镜头 → 机位快捷键」为 `Shift` / `Ctrl` / `Ctrl+Shift` + `F1–F12` 的 36 个槽位分配预设机位或自定义视角，自动保存到本机。 |
| 性能浮层 | `F2` 开关左上角性能与局地气象浮层（FPS、帧间隔、内存、显存、图元、绘制调用，以及雨量、风速风级、来风/吹向、阵风、遮蔽、岛时与云墙距离）。 |
| 诊断 | 查看最近最多 240 帧的帧间隔分位数、位置与航行状态，筛选并复制近期合并日志。 |
