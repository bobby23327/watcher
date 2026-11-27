# 双岛与近岸探索

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 整岛集成、导览、涉水和游泳由协调者负责。地貌、潮滩与海床、植被、活动桥、桥声和水下光学各有独立工作区与任务记录。 |
| 分支与起始提交 | `codex/coastal-integration`，`b647a5d` |
| 组件入口 | [岛屿场景](../../world/island/island.tscn)、[整站场景](../../world/watch_station.tscn)、[现行调试相机](../../game/debug/camera/DebugCamera.cs) |

主岛西巡检线分出一段石阶，下到海拔 15 米的桥头。木桥净跨 23.35 米，端头固定，中部随风横摆并在角色落脚处下沉。过桥后可沿副岛石阶登上海拔 20.7 米的瞭望台。南岸从补给码头转入贝砂滩，潮线外的沙纹延伸到水下的海带丛和落石带。

## 玩法接入

- 通过 `WatchStation.require_fixture(&"coastal_rope_bridge")` 取得吊桥。`sample_deck_position(t)` 返回从主岛到副岛的实时桥面世界坐标，`t` 取 0 至 1。
- 进入步行模式时启用角色承载，脚底的实际支承面接收重量。退出步行模式时释放支承，桥面卸载回弹。
- [SurveyWalker](../../game/locomotion/SurveyWalker.cs) 使用 `configure_water(station.sea_height_at)` 接入与浮标相同的波面。坡上涉水、海面漂浮和主动潜水共用角色碰撞体。浮游时按 `Q` 下潜、空格上浮。
- 水下镜头、天气响应和设备可直接随整站实例使用。[各组件的调整和烘焙入口](../project.md)列出地形、林地、海床与索桥的独立参数。

## 整岛验证

[路线回归](../../tests/CoastalTraversal.cs)在 Jolt 中驱动实际角色，从主岛石阶跨桥到副岛瞭望台并折返，再从码头涉水到近岸海床，潜水、出水并登岸。原有设施与塔内路线由 [StationSmoke.cs](../../tests/StationSmoke.cs) 覆盖。

在 Windows 的 Godot 4.7.2 中，两套路线上述检查均为零失败。桥端三块木板平跨岩阶前缘，整岛实走使用 0.24 米的抵达半径。潜水测试从沙滩游到 `(-12, 44)` 的近岸水域，当地海床海拔约 −6.12 米。[Forward+ 实录](../media/twin-islands.mp4)包括桥上行走与停步、风暴横浪、风剪松、沙湾和近岸海带。
