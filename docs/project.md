# 工程概况

| 项目 | 当前配置 |
| --- | --- |
| 工程名 | `watcher` |
| Godot 特性标记 | `4.7`、`Forward Plus` |
| Windows 渲染驱动 | `d3d12` |
| 3D 物理引擎 | `Jolt Physics` |
| 窗口拉伸 | 模式 `canvas_items`，宽高比策略 `expand` |
| .NET 程序集名 | `watcher` |
| 应用图标 | `res://icon.svg` |

以上配置来自 [project.godot](../project.godot)。当前尚无场景、业务脚本或自动化测试。添加首个主场景后，在这里记录入口，并更新[项目首页](../README.md)的启动方式。

## 资源与版本控制

- 源资源与对应的导入配置一同纳入 Git，例如 [icon.svg](../icon.svg) 和 [icon.svg.import](../icon.svg.import)。添加脚本或着色器时，将 Godot 生成的配套 `.uid` 文件一起提交，以便其他工作区解析相同的资源引用。
- 每个工作区在本地生成 `.godot/` 导入缓存。仓库的 [.gitignore](../.gitignore) 已排除该目录。
- [docs/.gdignore](.gdignore) 让 Godot 跳过文档目录，文档内的示例素材也不会进入资源扫描。
