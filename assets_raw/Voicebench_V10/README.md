# Voicebench · Windows GPT-Live 配音台词

## Windows 启动

1. 双击 `Start_Voicebench_V10.cmd`。工作台在 [127.0.0.1:8766](http://127.0.0.1:8766/) 打开，需要 Python 3.10+ 和 `websocket-client`。已有 `.venv` 可直接使用。
2. 在工作台填入 OpenAI API Key，也可以沿用启动环境中的 `OPENAI_API_KEY`。页面输入的密钥在第一次生成时生效，随服务退出清除。
3. 仓库内启动时默认打开撤离配音表，也可以导入同结构的 UTF-8 CSV。「角色卡」按表中的演员批次自动建立。每个角色设一次 GPT-Live 音色 ID，填写性格与说话习惯。修改会自动保存并用于该角色的全部中英文台词。
4. 选英文或中文，点击一条台词调整情境。默认情境取同一通联的相邻台词，可以一键恢复。配音演法由角色卡和全局导演说明提供。
5. 点击单句的「生成」，或勾选后点击「生成所选」。生成结果可试听、下载，也可点击「打开 Output」查看所有 WAV。

`Config/` 保存导入的表格、模型、角色卡和导演说明。`Output/` 按语言和目标通联 WAV 分目录，每句 Cue 写入一份 WAV。重生成会替换同一版本的 Cue 文件。目录均位于 `Start_Voicebench_V10.cmd` 所在位置。Windows 启动脚本接受 `--data` 指定其他数据目录，`--no-open` 只启动服务，`--port` 指定本机端口。

首次在其他电脑安装 Live 依赖时，使用启动脚本选用的 Python 运行 `python -m pip install websocket-client`。

## V0.10 历史工作区

在 V0.8 完整工程上升级持久化调度、并发、限流、本地音频复用与预算保护。保持既有 SQLite / 媒体目录、API 路由和 schema 2 兼容；未调用真实付费 API，也未在 M1 Max 实机压测。

## V0.10 快速使用

- 在「高级工作区 → 本地数据与运维」查看服务状态、磁盘、队列和凭证来源，并保存完整磁盘检查点。项目历史可下载标准 VoicePack 或确认恢复。浏览器编辑草稿独立自动保存。
- `Maintenance_Voicebench_V10.command` 为离线运维菜单：完整性检查、备份、校验、恢复到新目录。先停止服务；恢复后从新版历史检查点导入编辑项目，真实队列保持暂停。
- V0.9 旧库自动迁移，保留旧音频和任务。迁移前自动备份 SQLite；升级前建议另外做完整 VoicePack 与整目录离线备份。不建议降级打开新版数据库。
- 新的脱敏轮转日志在 `~/.voicebench-v07/logs/service.log`。可选 macOS Keychain 读密钥（默认关闭）。详细说明见 `docs/BACKEND.md`。
- 后端仍为标准库 HTTP，保留所有旧版 UI。此次不调用真实付费 API；浏览器完整持久化、Mac/Safari、Keychain 实机授权尚待验证。

## Windows 启动历史工作区

1. 保留整个 Voicebench 目录的结构。工作台、队列和 PCM16 WAV 编辑需要 Python 3.10 或更高版本。已有项目虚拟环境 `.venv` 时可以直接启动。新机器可以安装 Python，确保 `py -3 --version` 或 `python --version` 可用。
2. 运行 `Start_Voicebench_V10.cmd --legacy`。它会启动本机服务并打开默认浏览器。也可以手动访问 http://127.0.0.1:8765/。保留启动窗口，结束时按 `Ctrl+C`。
3. 首页是「配音工作台」。选择角色、引擎和音色并保存配置。点击台词右侧的「生成」，或勾选多条后点击「生成所选」。当前批次立即进入派发，台词旁会显示状态与试听控件。

默认数据目录是 `%USERPROFILE%\.voicebench-v07`。如需切换目录或只启动服务，可在 PowerShell 中运行：

```powershell
.\Start_Voicebench_V10.cmd --legacy --data "D:\配音项目\Voicebench 数据" --no-open
```

启动脚本依次检查 `VOICEBENCH_PYTHON` 指定的 `python.exe`、项目 `.venv`、该用户的 Voicebench 专用虚拟环境、`py -3` 和 `python`。`VOICEBENCH_DATA` 也可指定数据目录，`--data` 优先。离线检查、备份与恢复见 [后端维护说明](docs/BACKEND.md#6-备份--校验--恢复)。

从 Mac 换机时，在旧机导出完整 VoicePack，在 Windows 浏览器导入。需要迁移真实任务历史和磁盘检查点时，一并执行完整离线备份和恢复。GPT-SoVITS 的参考音频应填服务端可访问的 Windows 绝对路径，例如 `D:\配音素材\参考.wav`。

## Mac 启动

1. 解压整份 ZIP，保留 `web/`、`voicebench/`、启动脚本的相对位置。先关闭占用 8765 的旧 Voicebench 服务。
2. 在解压目录中执行一次 `chmod +x *.command`，再双击 `Start_Voicebench_V10.command`。需要 Python 3.10+（优先使用已安装的 Miniforge）。本地队列、音频编辑与连接检测无需额外 Python 包。只监听 `127.0.0.1:8765`。
3. 打开 http://127.0.0.1:8765/。旧版若在同一地址使用，浏览器可复用原检查点；重要项目先从 V0.6 导出完整 VoicePack，再导入新版。旧版直接打开 HTML 的草稿不能假定自动迁移。
4. 在「配音工作台」配置角色并生成。通过「高级工作区」访问候选剪辑、生产中心、智能导演和项目备份。

## 从 Watcher 配音表生成

1. 首页点击「导入配音表」，选择 Watcher 的 `evac-voice-recording-sheet.csv`。选择语言及演员批次，再点击「导入并选中台词」。
2. 在右侧「配音配置」按演员保存引擎和音色。GPT-Live 从预设中选择音色，也可填写同项目可用的 `voice_…` 自定义 ID。GPT-SoVITS 填演员的参考音频路径、参考原文和语言。
3. 点击「生成所选」开始当前批次，云端按钮会标注计费。生成完成后可直接试听、下载 WAV 或收入候选。从高级工作区进入旧生产中心可查看完整历史和恢复此前暂停的队列。

英文使用 `en_script_directed` 的正文，方括号内的演法及下划线标出的重读进入导演指令。中文使用 `zh_CN_script`。导入保留演员批次、通联 ID、Cue 序号、建议版本数、预计时间和目标 WAV 路径，按 Cue 独立生成。首页沿用表中 P0、P1、P2。一份表可分别导入两个语种，再次导入内容相同的 Cue 会选中已有条目。

## V0.9 调度快速使用

- 生产中心新增「调度与资源」：全局 Worker、本地共享并发、五个 Provider 独立上限、近五分钟完成数、生成音频时长、平均排队和处理耗时及复用次数。统计来自 SQLite，而非模拟占位。
- 「调度设置」可设置全局 1–12 并发、共享本地 1–全局并发、各引擎 0–12 上限（0 停止派发）。默认全局 6，本地共享 1，适合一台 Mac 同时运行两个本地 TTS 服务的起点。降低并发不会取消已有请求。
- HTTP 429 或 GPT-Live 返回限流事件时记录冷却（指数退避 30–300 秒，尊重 Retry-After 至多 7 日），可选将有效并发减半。冷却结束后连续 5 次成功逐级恢复。失败或未知任务由用户核对后重新提交。
- 项目云端预估预算和累计派发上限持久化。入队参数只能收紧本次检查，不能提高已存上限；修改长期预算请使用调度设置。降预算后，已排队的超额云端任务等待，而本地任务仍可派发。首次从旧库迁移时按已有非取消任务的预占总和和次数创建保守上限，需要手动设置未来额度。
- 本地复用须每次显式勾选并填写模型版本标记。仅同项目、同参数、同参考文件内容、同版本标记且之前已技术质检通过的本地录音可复用；不会创建新表演，不适用于云端，重试强制新生成。更换模型权重、服务设置或参考音频后，应更新版本标记。缺失或损坏的缓存自动回退至真实本地请求。
- 置顶单个或本页等待任务，不打断执行任务。每四次成功领取任务中的一次允许优先选取已等待超过120秒的合格任务。支持按 Provider 或项目取消尚未派发的任务，释放相应预估占用。
- 同一磁盘目录仅允许一个 V0.9 服务运行；恢复后保持暂停。升级前关闭 V0.8，导出完整 VoicePack，并备份整个 `~/.voicebench-v07` 目录。旧版本不具备新版锁和预算策略，不要同时使用。

详见 `docs/SCHEDULER.md`。

## V0.8 智能导演快速使用

1. 打开左侧「智能导演」，选择全部、勾选台词、剧情、场景、角色或单句范围。已验收候选及导演锁定的台词一律跳过。
2. 「编辑表演基准」可按项目 → 角色 → 场景 → 单句配置，空字段继承上级。基准是可审阅的批量覆盖规则，不是动态修改既有台词；须分析、应用后才进入原工作台的生成指令。
3. 规则导演不收费；仅继承模式不调用模型；模型导演使用本地兼容 Chat Completions 或官方 Responses。云端每轮必须确认台词传输及可能费用。模型单请求最多 20 条，本轮最多 100 条；规则/继承本轮最多 500 条。中途停止只阻止后续批次，已发出的请求可能计费。
4. 自动邻句按实际剧情节点顺序获取（跳过等待、非人声音效和重复引用）。无唯一剧情位置时不会猜测；可以选定某个剧情对话，若同一对话内重复出现仍需手动引用。可选把邻句添加为文本参考，原有音频引用不被删除。
5. 展开差异和来源，勾选后应用。默认保留已有导演文字和节拍；单句基准可显式覆盖文字；数值仍可被建议调整。重要手工配置可锁定。应用前复查原台词、角色、导演参数、基准、邻句、引用和保护状态；过期建议被跳过。撤销最多保留最近五个批次并受约 1.5MB 历史目标限制（最新完整批次保留），不会覆盖后来手工调整或新验收的记录。
6. 进入原有声音资产工作台确认编译指令，再提交真实生成。导演分析本身不会生成音频、自动验收或改变已有录音。

详见 `docs/DIRECTOR_STUDIO.md`。新版仍默认读取 `~/.voicebench-v07`，这样不会遗失 V0.7 磁盘生成记录；先关闭旧版本服务，不要同时修改同一项目。切换版本前导出完整 VoicePack，并在服务停止后备份数据目录。真实队列仍采用 V0.7 的独立存储，未加入 VoicePack。

## 本地与云端 Provider

| Provider | 配置 | 状态 |
|---|---|---|
| GPT-SoVITS | `http://127.0.0.1:9880/tts`，服务器本机参考音频绝对路径、参考原文和语言 | HTTP 适配已实现，以本地模拟服务完成端到端验证 |
| 本地兼容 Speech | `http://127.0.0.1:8000/v1/audio/speech`，模型名和音色 | 只支持兼容 OpenAI Speech 合约的服务，不保证任意 VoxCPM 接口 |
| Fish Drama 3 | `FISH_API_KEY` 环境变量、真实 reference_id | 官方 HTTP 接口适配，未使用真实凭证测试 |
| GPT-Live | `OPENAI_API_KEY`，真实预设/自定义 Voice ID，独立会话 | 实验性 WebSocket 适配，协议测试替身通过，未实际付费试音 |

GPT-SoVITS 生成使用 `api_v2.py` 的 TTS 路由（常用端口 9880）。在 GPT-SoVITS 项目根目录使用 `python api_v2.py -h` 检查当前版本的参数，按本机硬件配置推理设备、权重和模型 YAML。启动 TTS 服务后，通过「引擎与设置」检测路由，然后提交一句短台词。

### 可选 GPT-Live 依赖和密钥

Windows 在 Voicebench 目录的 PowerShell 中安装 WebSocket 依赖。已有项目虚拟环境 `.venv` 时，直接执行第二行：

```powershell
py -3 -m venv .venv
& .\.venv\Scripts\python.exe -m pip install 'websocket-client>=1.8,<2'
```

如果只配置了 `python`，第一行可使用 `python`。临时填入的密钥仅由当前 PowerShell 及其子进程使用。以下命令需要 PowerShell 7.2 或更高版本：

```powershell
$env:OPENAI_API_KEY = Read-Host 'OpenAI API Key' -MaskInput
.\Start_Voicebench_V10.cmd --legacy
```

macOS 双击 `Install_Voicebench_Live.command`，在 `~/.voicebench-v07/venv` 安装 websocket-client。云端密钥由后端进程环境读取；不写入项目、队列、配置文件、VoicePack 或日志。macOS 可在 zsh 中运行：

```zsh
read -rs 'OPENAI_API_KEY?OpenAI API Key: '; echo
export OPENAI_API_KEY
./Start_Voicebench_V10.command
```

Fish 同理使用 `FISH_API_KEY`。也可以仅使用环境中已有的密钥。不要把密钥填到台词、备注、模型名或路径。诊断用的临时密钥不会自动成为生产密钥。

Live 不保证逐字朗读或准确的音频结束边界。当前以输入静音、输出 PCM 活动和转录片段估计结束时间，最长会话参数仅为应用层防护，关闭确认和网络异常可能产生额外时间与费用。历史音频参考和场景接续尚未实现，真实生成请求遇到这些配置会明确拒绝；请切换为独立生成及文本参考。OpenAI 文档：https://developers.openai.com/api/docs/guides/voice-websockets 。Fish 文档：https://fish.audio/drama-3/ 。

## 五个改进模块

- **导演**：规则导演（最多 500 条）、可选本地 OpenAI 兼容文本 API 或官方 Responses API（最多 20 条），均输出逐条可勾选的差异预览。模型结果验证 ID、数值范围和原文锚点。发送云端文本分析需明确确认，未纳入语音预算计数；不会自动修改台词。
- **调度**：可配置的 Provider 独立资源池、共享本地资源上限、持久化冷却与自适应并发、事件唤醒、任务置顶、防长期饥饿、显式本地复用、派发前预算二次检查。每批1000条、项目历史20000条。预算不是实际账单，失败/未知尝试保守计入。详见上述快速使用。
- **质检**：实际 PCM 峰值、RMS、削波比例、近似静音、时长及 RTF。Live 转录可做字符级差异（忽略标点），本地 ASR 可选。声音情绪、音色一致性未自动评分。质检不自动验收。按原快照重试或在转录差异时强化朗读约束；云端重试必须再次确认。
- **编辑/验收**：波形与频谱沿用旧版，新增裁剪区间、增益、淡入淡出、近似首尾静音移除并另存候选。生产中心可启用键盘验收：Space、方向键、A、R。当前编辑以数值和滑块为主，不是完整多轨 DAW。编辑演示音频仍保留演示标记。
- **工程化**：SQLite WAL 与按 SHA256 存储的 WAV 文件，参数快照、失败状态、重启恢复与项目元数据备份。浏览器关闭后服务进程继续执行；关闭终端服务停止接收任务，下次启动时之前的 `running` 任务标记 `uncertain`，不自动重复计费。生产队列和模拟队列明确分离。

### 可选本地 ASR

若已经安装 whisper.cpp 的 CLI 和模型，在启动终端中设置 `VB_WHISPER_BIN`（绝对路径或可执行命令名）与 `VB_WHISPER_MODEL`（本地模型路径），之后运行启动脚本。未配置、执行失败或无转录会明确标为未验证。此适配器使用 `whisper-cli -m ... -f ... -l auto -otxt -of ... -nt`，未在真实 whisper.cpp 模型上实测；版本不兼容时不阻塞 TTS 成品入库。

## 存储与迁移边界

默认数据：`~/.voicebench-v07/voicebench.sqlite3`、`~/.voicebench-v07/audio/`。可通过 `VOICEBENCH_DATA` 设置独立数据目录。生成前保存元数据快照。生产中心可下载旧项目的磁盘元数据 JSON，恢复项目 ID；不自动覆盖当前项目。

旧工作台的编辑元数据与既有导入媒体仍使用浏览器存储。新生成的音频与编辑副本放在磁盘内容库，VoicePack 导出时读取实际文件并写入包。**完整迁移仍需先收入所需结果、导出完整 VoicePack**；新版真实队列尚未并入 VoicePack 的 jobs.json，真实历史任务需要在服务停止后备份整份 `VOICEBENCH_DATA` 数据目录。不要只拷贝正在使用的 SQLite 主文件而遗漏 WAL。浏览器旧媒体仍须通过 VoicePack 备份。

音频处理接口单文件上限 32 MiB。导入非 PCM16 WAV 时需要 PATH 中的 FFmpeg（Windows 可用 `ffmpeg -version` 检查），音频转换为 PCM16 / 48 kHz / mono，转换时长上限 5 分钟。PCM16 源文件保留自身采样率和声道。原始候选和内容文件保留在磁盘中。

## 开发与测试

Windows 从 Voicebench 目录运行：

```powershell
.\Start_Voicebench_V10.cmd --help
py -3 -X utf8 -m unittest discover -s tests -v
node tests/test_director_core.js
```

macOS / Linux 使用：

```bash
python3 -m unittest discover -s tests -v
node --check web/production.js
node --check web/scheduler.js
node tests/test_director_core.js
```

本轮 16 个 Python 测试（8 个原核心、8 个调度专项）及 11 个导演数据层 Node 测试通过（其中 Live 为测试替身），真实本地 HTTP Mock 及 Chromium 测试桥接验证了提交、执行、收入候选、质检、编辑、导演建议、元数据备份和 VoicePack ZIP 导出/CRC。浏览器环境禁止直接访问 localhost，Mac/Safari、真实云端和真实本地模型还需实测。未进行长时间推理压测。

参见 `AGENTS.md`（五模块协作说明）与 `docs/ARCHITECTURE.md`。正式工程不需要改写整个现有前端才能继续迭代；先按模块发展，再逐步将全部编辑元数据迁移到 SQLite。
