# 角色输入、落脚与支承

基线 `1932c73`，工作分支 `codex/watcher-refactor-contacts`。巡逻、勘察和脚本调用共用 `SurveyWalker.AdvanceMotion`。输入快照、入水与离水阈值、步态和搁浅持续时间位于 `architecture/Watcher.Domain/Locomotion`。角色适配层从 Godot 读回位移、支承形状和接触位置。

- `SurveyWalker.Planted` 发布鞋底实际命中的落脚事件。声效单独接收步态，悬空的单侧脚可用身体支承面补全声音。两者在同一物理步内计算。
- `SetLoadBearing` 启停静载。角色按实际地板向 `IFloorLoadReceiver` 注册，桥面只汇总本桥的站立者。新落地帧只向选定支承形状发送一次落地标记，墙体仍收到普通接触。
- `GroundSurface` 配置材质和漂流物搁浅支承。软地可装配 `SedimentFootprints` 或 `TurfFootprints` 并绑定局部材质，接收器退出会恢复材质参数。沙地可以选择海岸沉积范围。
- 验证包括 4 项纯 C# 测试、同帧碰墙落地、重叠平台承重、原桥静压与跳落、漂流物搁浅再漂浮、沿岸涉水和巡逻。D3D12 检查原沙滩的冲刷、泥炭压痕、第二片沙地独立装配与解绑。正式巡逻留下的 8 个可见足迹中有 2 个被浪完全抹去，3 个保留完整深度。
