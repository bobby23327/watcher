# Voicebench V0.10 本地后端工程化

## 1. 目标与兼容范围

基于 V0.9 原工程，而非另写演示程序。保留导演、任务调度、API 探测、候选录音、音频编辑、剧情、声音池、事件以及旧 VoicePack 读写。新功能使用 Python 标准库；可选 Live 依赖与以前相同。服务只监听 `127.0.0.1:8765`。数据库默认目录继续为 `~/.voicebench-v07`，无需移动旧音频。建议升级前保存完整生产 VoicePack，并停止旧服务执行独立磁盘备份；不要用旧版本打开迁移后的数据库。

## 2. 存储职责与目录

```
~/.voicebench-v07/
  voicebench.sqlite3       # 真实任务、预算、调度、元数据备份、完整检查点索引
  voicebench.sqlite3-wal   # SQLite WAL，运行中可能存在
  voicebench.sqlite3-shm
  audio/<sha256>.wav       # 生成和编辑得到的磁盘音频
  checkpoints/<sha256>.voicepack # 完整生产项目版本，原始音频不转码
  migration_backups/pre-v10-*.sqlite3 # 升级前数据库一致性快照
  logs/service.log         # 2 MiB × 当前 + 3 个轮转文件
  scheduler.lock           # 数据目录独占进程锁
  venv/                    # 可选 Live 依赖，不在磁盘备份中
```

编辑器当前仍使用 IndexedDB 草稿（无法使用时降级为内存），不是每一次表单修改都直接写入 SQLite。真实任务和生成的 WAV 由后端持久化；通过「本地数据与运维 → 保存当前项目」，将全部可移植的声音资产和当前编辑状态提交为完整磁盘检查点。检查点是显式操作，不会自动覆盖历史。已有 `/api/v7/backup` 继续保留供旧工作流保存轻量元数据，它不等于完整检查点。未来迁移成服务端权威的规范化实体表时，应分离项目 CRUD、媒体引用、变更记录与实时事件，不应在现有浏览器数据模型上双写无版本记录。

## 3. 模块边界

| 模块 | 职责 |
|---|---|
| `storage.py` | SQL 迁移、版本判断、事务前备份、VoicePack 校验、检查点版本比较及落盘 |
| `maintenance.py` | 离线整目录备份、SHA256 校验、SQLite quick_check、恢复新目录 |
| `credentials.py` | 进程环境与可选 macOS Keychain 只读访问 |
| `observability.py` | 本地脱敏日志、轮转及服务诊断 |
| `server.py` | 本机 HTTP、Origin 校验、有限请求并发、媒体 Range 流式传输、生命周期 |
| `queue.py` / `scheduling.py` | 真实队列、派发、预算及冷却；与旧 schema 兼容 |
| `web/backend.js` / `.css` | 运维、完整检查点历史、下载与恢复 |

API 维持旧 `/api/v7/*` 路径以兼容现有工作台，新运维功能以 `/api/v10/*` 暴露。没有增加数据库或 Redis 等外部服务，也没有要求重装 GPT-SoVITS。

## 4. 数据库与迁移

`PRAGMA user_version=10` 标记 V0.10 schema（之前为 0）。已有 jobs 表时先 `quick_check`，用 SQLite backup API 生成一致性副本，避免直接复制运行中 WAL 主文件。使用 `BEGIN IMMEDIATE` 执行 DDL；旧迁移中的 executescript 改为逐条执行，避免其隐式提交。迁移失败回滚，版本保持原值；拒绝打开高版本或未知版本。新旧数据库共享任务和媒体内容地址。WAL、`synchronous=FULL`、busy_timeout=15s、foreign_keys 开启；新版新增表尚无外键（项目标识由应用协议约束）。磁盘 WAV 在临时文件执行 `fsync` 后原子替换，POSIX 平台随后同步父目录。

## 5. 完整项目检查点

```
浏览器复制项目快照 → 原始媒体 ZIP STORE 封装 → 本机流式上传
 → ZIP 路径/文件大小/CRC/四层引用/敏感字段检查
 → 按 SHA256 原子发布文件 → SQLite 检查当前版本并提交索引
 → 成功返回新版本
```

- 每包上限 1 GiB，单文件 256 MiB，JSON 32 MiB，包内最多 20,000 条目。服务端分块 1 MiB 读取，不需要将完整包复制到 Python 堆内存。浏览器仍使用 Blob 封装；未做 1 GiB 极限实测。
- 支持选择其他历史项目、下载标准 VoicePack，以及通过原导入校验与确认界面恢复。浏览器存储可用时复用原先的导入事务；不可用时明确提示内存模式。
- 上传前后检查 `expected` 版本。版本冲突返回 409，不覆盖已有记录。网络断开后的提交结果可能已生效，先刷新历史确认再重试。
- 同字节完全相同的档案以同一 SHA256 文件复用；通常 UI 导出的时间戳不同，所以多次保存并不一定复用。不会自动删除历史，也没有做跨版本音频级增量快照，注意磁盘空间。界面显示最近 100 个版本及最多 200 个项目。
- 先写磁盘，再提交索引，因此中断可能留下无索引孤立文件；不会产生指向尚未发布文件的成功检查点。不会自动 GC 删除原始资产。完整磁盘备份保存合法内容地址文件，包括尚未引用的文件。
- 服务端检查结构/引用、ZIP CRC 与归档 SHA；完整 UI 导入还有原有细粒度 schema 检查。检查点不是实际音色、音质或授权认证。服务器下载检查大小；完整哈希审计通过离线 doctor/verify，前端导入另校验 CRC。
- VoicePack 含项目、原始媒体、模拟队列，不回滚真实生成队列，避免复活已付费任务。真正的整目录迁移包含真实任务、预算、调度和所有磁盘生成音频。

## 6. 备份 / 校验 / 恢复

先在旧版关闭服务之前保存完整生产 VoicePack（V0.10 可点完整检查点），再按 Ctrl+C 等服务与已开始请求退出。不要直接复制运行中的主 SQLite 文件。完整备份要求停止服务，持有数据目录独占锁，SQLite backup API 取一致性副本，再复制内容地址媒体与检查点，写入 `backup.json`，校验后才发布目标目录。不会覆盖已经存在的目录。备份不包含 API 密钥环境/钥匙串、模型权重、外部绝对路径参考文件、浏览器尚未提交草稿、可选虚拟环境和日志。用户自己写进自由文本的敏感信息不可能完全自动识别。

Windows 在完整工程目录的 PowerShell 中运行：

```powershell
py -3 -X utf8 -m voicebench.maintenance doctor
py -3 -X utf8 -m voicebench.maintenance backup "$env:USERPROFILE\Voicebench-backup"
py -3 -X utf8 -m voicebench.maintenance verify "$env:USERPROFILE\Voicebench-backup"
py -3 -X utf8 -m voicebench.maintenance restore "$env:USERPROFILE\Voicebench-backup" "$env:USERPROFILE\Voicebench-recovered"
.\Start_Voicebench_V10.cmd --legacy --data "$env:USERPROFILE\Voicebench-recovered"
```

使用项目虚拟环境时，可用 `& .\.venv\Scripts\python.exe` 替换命令开头的 `py -3`。使用 PATH 中的 Python 时，可用 `python` 替换。默认数据目录为 `%USERPROFILE%\.voicebench-v07`。运行中的服务与离线运维使用同一个数据目录锁。

macOS 双击 `Maintenance_Voicebench_V10.command` 打开运维菜单，也可在完整工程目录运行：

```sh
python3 -m voicebench.maintenance doctor
python3 -m voicebench.maintenance backup "$HOME/Voicebench-backup-2026-11-29"
python3 -m voicebench.maintenance verify "$HOME/Voicebench-backup-2026-11-29"
python3 -m voicebench.maintenance restore "$HOME/Voicebench-backup-2026-11-29" "$HOME/Voicebench-recovered"
./Start_Voicebench_V10.command --data "$HOME/Voicebench-recovered"
```

默认数据目录可通过 `VOICEBENCH_DATA` 或 `doctor/backup --data /path` 指定。目标必须不存在。恢复先校验源，再复制到临时目录，再校验一次；失败不发布。跨电脑恢复后到「本地数据与运维」选择对应项目检查点，确认导入到该浏览器。相同浏览器地址可能仍留有旧草稿，不能把它视作自动切换的数据目录。SoVITS 等 Provider 的外部参考路径需重设，密钥重新配置，先核对未知任务及余额再继续。恢复后队列默认暂停；崩溃时 running 一律标为 uncertain，不自动重新调用。

## 7. 安全及诊断

- 保持 Host / Origin / Sec-Fetch-Site 校验，无宽松 CORS。服务只监听 IPv4 回环地址，Windows 使用独占端口绑定。新上传只接受明确单一 Content-Length，不接受 chunked 上传；传输失败不提交。HTTP 处理并发上限 24，完整包上传最多 1，音频处理最多 2；这些是应用配置，不是压测结论。
- 原始音频和检查点的下载支持单区间 Range（206/416）、1 MiB 分块传输。关闭服务等本地 HTTP 工作线程退出，再结束队列；已发送的远端请求不保证可撤回。SIGTERM / Ctrl+C 优雅关闭，强制杀进程可能留下 uncertain。
- 日志包含受控路由名、请求 ID、状态码、响应头时间、任务 Provider、哈希化任务标识、异常类型；不记录请求体、查询参数、原始台词、密钥或远端错误正文。`X-Request-ID` 可用于查日志。异常详情有限，日志不是全量遥测系统。
- API Key 仅通过 `OPENAI_API_KEY`、`FISH_API_KEY` 环境变量或显式开启 Keychain 读取。普通启动不读取钥匙串；可在 macOS 的钥匙串访问中手动创建通用密码项，服务名称 `Voicebench.OpenAI` / `Voicebench.Fish`，账户可自行设定，密码为 API Key。启动 `VOICEBENCH_USE_KEYCHAIN=1 ./Start_Voicebench_V10.command`；环境变量优先。只在实际需要密钥时调用 `security find-generic-password -s ... -w`，密钥不出现在参数或 stdout 日志。允许系统访问授权。诊断状态只报告来源，Keychain on demand 不表示已验证。Mac 实机授权尚未验证。
- 生产密钥和临时连接诊断密钥不混用；免费诊断与付费生成继续分离。

## 8. API 契约

| 请求 | 功能 |
|---|---|
| GET `/api/v10/diagnostics` | 版本、WAL、磁盘、真实任务计数、检查点统计、凭证来源 |
| GET `/api/v10/generation-options` | 工作台使用的 Live 模型、预设音色和凭证来源 |
| GET `/api/v10/latest-jobs?project=...&rendition=...` | 最多 50 条表演版本的最新任务状态和音频索引，可重复传 `rendition` |
| GET `/api/v10/projects` | 各项目最新检查点 |
| GET `/api/v10/checkpoints?project=...` | 版本列表及 head |
| POST `/api/v10/checkpoint?project=...&expected=...` | octet-stream 完整生产 VoicePack，返回 revision / digest；409 冲突 |
| GET `/api/v10/checkpoint?project=...&revision=...` | 标准 VoicePack 下载，支持 Range |
| GET `/api/v7/media/<sha256>` | WAV 流式读取，支持 Range |

`POST /api/v7/submit` 可传 `start: true`，点击确认的批次在服务运行期间立即参与调度。服务暂停时，该标记只放行这次新建的任务；全局暂停和服务重启会收回放行。未传 `start` 的旧版客户端仍使用原来的入队流程。

## 9. 工程化验证与后续边界

`make test` 执行 Python 单元/集成、Node 导演测试、JS/Python/Shell 语法检查。Windows 命令见 [开发与测试](../README.md#开发与测试)。浏览器测试另需 Playwright、requests 和 Chromium，可用 `CHROMIUM_PATH` 指定浏览器可执行文件。独立 Voicebench 工程的 CI 定义覆盖 Linux、macOS 和 Windows。

本版没有将四层资产编辑表完全改为 SQLite CRUD，没有异步 SSE 事件总线、自动增量备份、HTTP 跨网络服务、完全插件化 Provider SDK、真实云端费用对账、独立音频 Worker、长时间真实 GPU 压测或自动转录质量增强。后续应在独立服务端资产仓储、内容级增量存储、可靠 outbox、Provider 插件注册和实时事件推送方向渐进迁移，而不是一次性推翻当前工作台。保持现有 VoicePack 格式不变，首先保护已完成作品。
