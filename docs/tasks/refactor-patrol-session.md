# 巡视会话与可选导览

| 派工项 | 约定 |
| --- | --- |
| 分支与起点 | `codex/watcher-refactor-session`，`1932c73` |
| 可写范围 | F5/F6 装配、导览界面和相机、设置预览、巡视风暴绑定及其场景回归 |
| 协作依赖 | 角色提供显式移动输入和落脚事件。天气提供按分量修改与预览重放命令。 |

## 入口与扩展

[IslandVisit](../../game/island_visit.tscn) 在每次访问中持有自己的后处理资源、油画笔触参数和比较状态。角色、设置预览和导览镜头引用此资源。导览界面卸载后再装入会从该会话读取画面设置。

[F5](../../game/main.tscn) 启动时装入站点、玩家和设置。开发版首次进入导览时，`Main.DeveloperSurveyPath` 指定的场景装入当前访问实例。路径留空即可制作只含正式巡视的入口。[F6](../../survey/island_survey.tscn) 在同一站点上直接实例化[导览模块](../../survey/survey_module.tscn)。

新增机位编辑 [viewpoints.tscn](../../survey/viewpoints.tscn)。`WalkFromEye` 控制从当前机位步行，其他机位共用模块中的 `DefaultWalkStart`。天气按钮名称、预设和数字快捷键顺序来自站点的 `Weather.Previews`。替换 HUD 时先从模块移除旧节点，再将就绪的新 `FieldDisplay` 添加为模块子节点并调用 `AttachDisplay`。

## 回归入口

`StationSmoke` 涵盖 F6、地面与水下编辑输入隔离、界面替换后的时钟/天气/灯塔命令。`PlayerPatrol` 涵盖 F5 延迟装配、原位返回和卸载后重新装入导览。`PatrolSettingsTest` 在禁用开发模块的 F5 场景中验证设置、预览镜头、撤销及持久化。

```powershell
dotnet build watcher.csproj
godot --headless --path . --fixed-fps 60 --script res://tests/StationSmoke.cs
godot --headless --path . --fixed-fps 60 --script res://tests/PlayerPatrol.cs
godot --headless --path . --fixed-fps 60 --script res://tests/PatrolSettingsTest.cs
```

在含角色和天气实现的隔离验证副本中，`dotnet build` 为 0 警告、0 错误。上述三个回归以及 `CoastalWindTest`、`SceneContacts` 均通过 Godot 4.7.2 无界面验证。`StationSmoke` 对重复设备标识的预期错误也已触发。
