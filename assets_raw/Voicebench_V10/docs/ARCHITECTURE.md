# V0.7 实现边界与架构

## 代码层

```
web/base.html       现有 V0.6 兼容 UI，含 schema 2 模型与 VoicePack
web/production.js   生产中心 / 真实请求 / 导演预览 / 质检与编辑 / 备份
web/production.css  新增面板样式
voicebench/server.py  仅 localhost HTTP；静态资源、same-origin JSON/媒体 API
voicebench/probe.py  原 V0.6 只读连接检查
voicebench/queue.py  SQLite WAL、任务快照、优先级、Provider 上限、崩溃恢复
voicebench/providers.py  HTTP TTS + 实验性 GPT-Live WebSocket
voicebench/director.py  本地规则 + 模型结构化建议
voicebench/asr.py  可选本地 whisper.cpp
voicebench/audio.py  WAV 解析、QC、另存编辑、SHA256 BlobStore
```

## 真实任务生命周期

`queued → running → done | failed | uncertain`；`queued → cancelled`。每个任务的参数冻结；任务 ID 用于提交幂等，同项目同表演版本仅允许一个活动任务。远端超时及进程退出后的运行中任务标为 `uncertain`，由用户核对后显式创建新任务。队列重启默认暂停。生成文件先写临时文件、fsync 后原子重命名，再提交任务状态。进程异常可能留下未引用文件，不自动删除。完成的 job 不是候选，前端显式收入后根据 `vbjob_<job id>` 去重，记录原文本和角色，以旧版验收规则检查 stale 候选。原始数据及每个编辑副本独立哈希。

## API 合约（本地同源）

| HTTP | Path | 用途 |
|---|---|---|
| GET | `/api/v7/health` | 服务状态 |
| GET | `/api/v7/jobs?project=...&offset=...&limit=...&status=...` | 队列分页、计数、估算占用 |
| GET | `/api/v7/job?project=...&id=...` | 单任务冻结快照 |
| POST | `/api/v7/submit` | project/items/budget/cloud_limit，批量入队 |
| POST | `/api/v7/pause` | 暂停/继续全局派发 |
| POST | `/api/v7/cancel` | 仅取消 queued |
| POST | `/api/v7/director` | 规则或模型建议，明确付费确认 |
| POST | `/api/v7/audio` | PCM/媒体二进制上传、转换、内容存储与质检 |
| POST | `/api/v7/edit` | blob 哈希、编辑参数，返回新哈希和质检 |
| GET | `/api/v7/media/<sha256>` | 本地 WAV 文件 |
| POST/GET | `/api/v7/backup` | 项目元数据快照 |
| GET | `/api/v7/projects` | 磁盘元数据恢复列表 |
| POST | `/api/connection-check` | 保留 V0.6 只读检测 |

未引入 FastAPI/React/Node 构建依赖：为保持 Mac 双击即跑及 V0.6 兼容，本轮选择 Python 标准库 HTTP + 旧 UI 扩展，按独立模块拆分。后续可逐步迁移至 FastAPI + React，不必现在重写功能。任务队列是 SQLite 真实数据，浏览器中仍有旧编辑模型和模拟队列，不能称作全量服务端数据迁移。

## 风险与优先事项

1. GPT-Live 是会话式语音，不是确定性离线 TTS；无单次输出完成事件，启发式切段必须人工试听。真实试音前验证账号权限、模型、音色，独立小批，监控用量。
2. Fish/Live 的真实服务请求均未使用 API Key 实测；不能把 mock 通过当成真实云端可用。付费任务的估算保护不替代供应商账单限制。
3. 当前后台任务无法强制取消已经发送的远端请求；API 超时可能已经发生推理/扣费，保留 uncertain。
4. 多候选版本、原始音频、文件媒体完整包可沿用 VoicePack；真实队列仍只保存在 SQLite。当前生产数据和旧浏览器资产跨电脑备份的完整方案为完整 VoicePack + 停机复制数据目录。
5. 规则导演不是模型智能推理；模型导演需要服务实际返回有效 JSON。质检未实现音色向量和情绪模型；可选本地 ASR 未实机验证。
