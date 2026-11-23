# watcher

watcher 是一个 Godot 4.7 项目，目前包含工程配置和应用图标。主场景尚未设置。

## 本地打开

1. 在 Godot 4.7 的项目管理器中选择「导入」，选中仓库根目录的 `project.godot`。
2. 打开项目，等待编辑器完成首次资源导入。在文件系统面板中可以看到 `icon.svg`。

如果命令行中已配置 `godot`，可以在仓库根目录验证资源导入。Windows 上也可以用 Godot 安装目录中的控制台可执行文件替换 `godot`。

```shell
godot --headless --path . --import
```

## 开发入口

- 开始修改前，阅读 [仓库工程规范](AGENTS.md)。
- 了解引擎配置、并行开发流程或查找任务与决策记录，进入 [项目文档库](docs/README.md)。
