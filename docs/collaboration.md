# 多 agent 协作流程

## 分工与开工

协调者先收集本轮任务，通过[总索引](index.md)核对相关专题、跨模块契约与在途事项，按文件划分写入范围，并把任务标识、负责人、起始提交和验收条件发给参与者。分支中的任务记录要到合并后才对主线可见，派工时就要核对各方的写入范围。两个任务依赖同一接口时，先约定接口和集成顺序。

从主工作区为每项并行任务创建独立 worktree。以下以任务 `settings-menu` 为例，目录建在仓库旁，避免 Godot 扫描到另一份工程。

```shell
git worktree list
git worktree add -b codex/settings-menu ../watcher-settings-menu main
cd ../watcher-settings-menu
git status --short --branch
git rev-parse HEAD
```

负责人将[任务模板](tasks/TEMPLATE.md)复制为 `docs/tasks/settings-menu.md`，记录起始提交和派工约定，在该 worktree 编辑、运行和验证。每个任务使用自己的标识、分支名和目录名。

## 修改与交接

1. 遇到写入范围重叠，由双方确定同一文件的负责人，更新任务记录。涉及场景或资源迁移时，由负责人一起更新引用。
2. 提交前检查 `git status --short`、`git diff` 和暂存区差异 `git diff --cached`。资源变更执行[无界面导入](validation.md#基础命令)。行为变更按[改动选用例](validation.md#按改动选用例)和任务验收条件记录结果。
3. 将变更和验证结果写入任务记录并登记到[任务索引](tasks/README.md)对应的主题索引。影响长期用法的变更同步更新 `docs/guides/` 专题，重大技术取舍使用[决策模板](decisions/TEMPLATE.md)登记到[决策索引](decisions/README.md)。
4. 修改任何文档、索引或模板后，从 worktree 根目录运行 `& .\tools\check_docs.ps1` 并确认通过，再将分支名、交付提交号、依赖和待验证事项交给协调者。

## 集成与收尾

协调者在主工作区确认当前分支为 `main`、工作区干净，按依赖顺序审阅并合并任务。下面的命令均从主工作区执行。

```shell
git status --short --branch
git log --oneline main..codex/settings-menu
git diff main...codex/settings-menu
git merge codex/settings-menu
```

合并发生冲突时，协调者与相关负责人核对文件意图。合并后重新运行受影响的验证及 `& .\tools\check_docs.ps1`，特别检查跨任务的场景引用和接口。确认工作已合入、任务 worktree 中没有未提交的交付内容，且负责人已结束使用，再释放工作区。

```shell
git worktree remove ../watcher-settings-menu
git branch -d codex/settings-menu
```
