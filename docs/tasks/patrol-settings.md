# 巡视设置与灯塔实景预览

在正式巡视中按 **Esc → 设置**。每次打开会记录当时的显示与画质参数，选项改变后立即生效。点击「完成」或按 `Esc` 会保存到 `user://settings.cfg`，再回到巡视菜单。点「取消」会恢复进入时的值。下次启动正式巡视时加载已保存的分类。

| 分类 | 可调项目 |
| --- | --- |
| 显示 | 窗口模式、窗口分辨率、垂直同步、帧率上限。独立窗口提供窗口化、最大化、无边框和独占全屏。全屏使用显示器分辨率，窗口化时可以选择可用尺寸。 |
| 画质 | 3D 渲染比例、多重采样抗锯齿、日光阴影过滤、环境光遮蔽质量、体积雾精度。渲染比例仅影响 3D 画面，菜单按窗口分辨率绘制。 |

编辑器嵌入运行时，窗口模式和尺寸由编辑器管理。可以在独立游戏窗口试用这两项。垂直同步的实际效果取决于驱动和显示器刷新率。

## 添加音频或操作分类

1. 创建以 Godot `Control` 为根的分类场景，让脚本实现 [ISettingsPage](../../game/settings/ISettingsPage.cs)。每个分类在 `ConfigFile` 中使用独立的节名。
2. `Capture` 读取当前运行值并写入快照，`Edit` 从快照填充控件。用户修改控件时发出 `Edited`，`Write` 将控件选值写回配置，`Apply` 将该分类的值应用到游戏。遇到缺失的键时沿用当前值，遇到非法值时抛出异常。
3. 在[设置面板场景](../../game/settings/settings_panel.tscn)的 `Pages` 下实例化分类场景，节点名即为标签名。面板统一处理即时预览、取消、保存和下次加载，保存时保留其他分类已有的键。

固定相机取[主场景](../../game/main.tscn)里的 `SettingsView` 机位，位置与视线相对 `LighthouseSite`。它与玩家共用同一座岛的时间和天气，独立视口同步 3D 渲染比例与 MSAA。关闭设置后停止绘制预览并缩小其缓冲区。

## 验证与交接

- 设置功能起点为 `c4e773a`，集成分支为 `codex/patrol-settings`。显示分类、画质分类、面板与巡视入口分别装配，交互回归见 [PatrolSettingsTest](../../tests/PatrolSettingsTest.cs)。
- 编译后运行 `godot --headless --fixed-fps 60 --path . --script res://tests/PatrolSettingsTest.cs` 检查预览、取消、保存、重新加载和返回菜单后的焦点。
- 用图形设备运行同一脚本可检查固定相机的实际输出。在 SDR 模式追加 `-- --capture-settings`，可将面板截图写入 `.godot/patrol-settings-preview.png`。
- Godot 4.7.2 .NET 的独立分支已通过完整构建、无头资源导入和 `PlayerPatrol` 路线回归。当前工作区也已通过构建与设置专项无头、D3D12 实机回归。当前工作区的 `PlayerPatrol` 在潜水阶段仍检查玩家相机是否更换 Environment，正在开发的水下画面使用独立视口，这条断言失败。
