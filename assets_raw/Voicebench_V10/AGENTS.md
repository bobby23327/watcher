# Voicebench 多 Agent 协作约定

当前交付是源码目录，不含用户的远程 Git 仓库。推荐首次解压后在目录内 `git init`，建立基线提交，再由 Codex 创建独立 worktree 分支。以下为可独立分配的五个模块（本次没有真正启动子 Agent）。

| 分工 | 独占主要文件 | 下一阶段验收 |
|---|---|---|
| A · 导演 | `voicebench/director.py`, `web/director_core.js`, `web/director_studio.js`, `web/director_studio.css` | 真实本地/云端文本模型评测、跨场景多处引用的节点选择、模型调用预算、导演建议持久化 |
| B · 调度 | `voicebench/queue.py`, `voicebench/scheduling.py`, `voicebench/providers.py`, `web/scheduler.js`, `web/scheduler.css` | 真实 Provider 长时间并发压测、生成与质检 Worker 解耦、会话复用（仅支持时）、真实费用对账 |
| C · 质检 | `voicebench/asr.py`, `voicebench/audio.py` 中 QC 函数 | 真实 Whisper 测试、对齐误差评估、可选音色基准、失败原因可解释 |
| D · 音频编辑 | `voicebench/audio.py` 中 process 与 encode、独立编辑 UI | 区间拖拽、A/B 同位置试听、撤销记录、正式 48kHz PCM 导出配置 |
| E · 基础设施 | `voicebench/server.py`, `storage.py`, `maintenance.py`, `credentials.py`, `observability.py`, `web/backend.*`、测试、打包 | 服务端规范化资产 CRUD、增量媒体检查点、事件流、Mac/Safari/Keychain E2E |

共享文件 `web/production.js`、`web/base.html` 和 API 契约由主分支整合；多个 Agent 不要同时直接修改同一文件。先创建独立模块和测试，再由集成者接入 UI。禁止覆盖原 V0.6 ZIP、API key 落盘、未确认的云端调用、静默降级/自动换音色、自动验收未通过的语音。任何 schema 迁移必须对已有 schema 2/VoicePack v1 进行兼容测试；未知远端任务绝不能自动重发。各 Agent 的交付需含复现步骤、测试日志、剩余限制与变更说明。

V0.10 已引入版本化数据库迁移、完整项目检查点、离线磁盘备份与恢复；不得把浏览器草稿当作磁盘已提交状态。维护 `docs/BACKEND.md` 与 `/api/v10` 兼容接口，新增迁移必须在旧版本数据库、故障注入与恢复测试中验证。
