# 多 agent 协作流程

## 职责与模型

主对话担任协调者，负责总体方案、架构设计与核心算法设计，确定模块边界、共享接口、关键取舍和验收标准。协调者跟踪任务依赖和整体进度，审阅子任务交付，负责集成与端到端验证。

子 agent 承担边界清楚、可独立验收的简单或中等任务，例如独立排查、局部实现和专项验证。启动子 agent 时统一使用 GPT-6.2 Sol，推理强度设为 Max。派工参数为 `model: "gpt-6.2-sol"`、`reasoning_effort: "max"`、`fork_turns: "none"`。派工说明随任务提供必要的上下文。

## 何时并行

| 任务形态 | 处理方式 |
| --- | --- |
| 单一模块、共享场景集中修改，或步骤必须串行 | 指定一位负责人，从定位做到验证。 |
| 独立复现、差异审阅、日志或实验数据分析 | 有可并行的工作时派只读子任务。需要验证指定版本时给出提交、工作目录和输出目录。 |
| 可分别验收的独立实现 | 按文件划分写入范围。共享接口先约定签名和集成顺序，同一场景、资源与 `project.godot` 各指定一位负责人。 |

有多个适合委派的独立任务时，优先在同一对话中并行派工。首批派出能立即开始的任务，下游等所需接口可用后再启动。评估并行收益时计入交接、重复阅读和集成成本。[Codex 子 agent 指南](https://learn.chatgpt.com/docs/agent-configuration/subagents#triggering-subagent-workflows)

## 派工与交接

协调者按[文档入口](README.md)确认专题与契约，明确写入路径和当前在途工作。任务说明应包含执行所需的用户决策、参考图或调试记录。同一职责的追加验证交给已有上下文的负责人。

派工可直接复用下面四行。一个路径和一个验收入口足够时，就从这两项开始。

```text
任务与负责人 | 目标、交付物、负责人、基线 SHA、工作目录
边界与依赖 | 允许写入的路径或只读、前置提交、共享接口或资源负责人
阅读入口 | 专题锚点、入口文件或符号、影响结果的用户决定
验收 | 命令或观察条件，所需日志、截图或测量证据
```

子 agent 在指定目录核对基线和状态，从入口定位调用方。搜索用 `rg -n` 加目录，PowerShell 未安装 `rg` 时可用 `git grep -I -n -e '<pattern>' -- <paths>` 搜索已跟踪文件。用 `git diff <base>...HEAD -- <path>` 查看本次差异。需要设计原因、历史参数或实测基线时查任务和决策索引。遇到共享文件冲突、契约变更或同一失败阻塞下游时，立即报告给协调者。[任务索引](tasks/README.md) · [决策索引](decisions/README.md)

```text
交付 | 完成或受阻、分支、提交号或只读结论
变更 | 关键文件或行号与行为变化
验证 | 命令、实际结果和日志或证据路径
依赖与余项 | 集成顺序、待验证事项或需要的决定
```

长日志、完整 diff 和采帧输出留在工作区，通过路径和定位行交接。协调者取变更证据用于集成，已有结论直接引用。需要持久保留的跨模块交付、审批、性能基线、实验与可复用验收证据，使用[任务模板](tasks/TEMPLATE.md)，由协调者指定归档和主题索引负责人。日常局部修正可用提交与交接记录。长期接口和行为变化仍同步现行指南，重大取舍登记[决策索引](decisions/README.md)。

## Worktree 和验证

默认使用现有工作区。确需隔离并行写入或独立验证时，先检查现有 worktree 的分支、基线、状态和负责人，再决定是否新建。必须新建时，使用派工中明确的基线提交。下面的例子使用当前 `HEAD` 快照，路径在仓库旁。

```powershell
& .\tools\worktree_status.ps1
$base = git rev-parse --verify HEAD
git worktree add -b codex/settings-menu ../watcher-settings-menu $base
git -C ../watcher-settings-menu status --short --branch
git -C ../watcher-settings-menu rev-parse HEAD
```

若 Codex 的写入权限仅覆盖当前仓库，可在仓库内已有 `.gdignore` 的专用目录下建 worktree，如 `.godot/worktrees/`，避免 Godot 扫描副本。需要查找现有目录时，`& .\tools\worktree_status.ps1 -Match 'codex/settings-*'` 只列出匹配项。`-Base` 可改用其他集成目标，可达性以 Git 提交祖先关系为准。长时间保留的分支在交接中记录用途。

每位负责人检查自己的提交范围，执行[按改动选择的验证](validation.md#按改动选用例)，可用[验证入口](validation.md#快速验证入口)保留完整日志。协调者统一运行依赖集成后才有意义的用例。同一 worktree 中将导入、构建与 Godot 用例顺序执行。不同 worktree 的功能验证可并行，正式性能采样按配对顺序进行。[并行验证与导出包启动](validation.md#并行验证与导出包启动)

## 集成与收尾

协调者审阅每个交付分支的文件范围和关键接口，按依赖顺序将验证通过的改动纳入本地 `main`，并确认 `main` 已包含本次交付。先定位已检出 `main` 的工作区，再检查分支和工作区状态，保留在途改动。以下命令在 `main` 所在工作区运行。

```powershell
git status --short --branch
git log --oneline main..codex/settings-menu
git diff --stat main...codex/settings-menu
git diff main...codex/settings-menu -- game/settings
git merge codex/settings-menu
git merge-base --is-ancestor codex/settings-menu main
```

合并冲突时与文件负责人核对意图。合并后复查跨任务的场景引用、接口和受影响回归，改动文档时运行文档校验。只有在确认交付已集成、工作区干净、证据已保存且负责人已停用后，才释放 worktree。`git worktree remove` 与 `git branch -d` 保留 Git 的安全检查。使用挑拣或压缩合并时，先核对交付提交的等价改动和待保留证据。

```powershell
git -C ../watcher-settings-menu status --short
git merge-base --is-ancestor codex/settings-menu main
git worktree remove ../watcher-settings-menu
git branch -d codex/settings-menu
```

## 比较协作效率

用验收范围相近的任务比较单 agent 与并行方式。记录整轮墙钟、参与者、首次可验收时间、重复验证次数和集成返工。客户端提供用量时，汇总主 agent 和子 agent 的输入总量、其中的缓存输入，以及输出总量。只有主对话用量时注明观测范围，另记派工与回传长度、日志行数和重复读取文件数作为辅助指标。比较前固定验收命令、引擎缓存冷热状态和硬件负载。
