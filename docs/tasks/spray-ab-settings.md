# 巡视画质中的拍岸浪花分辨率

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 巡视画质设置 |
| 分支与起点 | `codex/spray-ab-settings`，`3469f54` |
| 范围 | 主场景的浪花引用、画质页、配置读写、设置回归 |
| 依赖 | `Surf.Resolution` 和 `Surf.SprayResolution` |

从巡视界面按 Esc，选择「设置 → 画质 → 拍岸浪花」即可切换巡视镜头的全分辨率和半分辨率。调整立即生效，「取消」恢复打开设置时的分辨率，「完成」或 Esc 保存到 `quality/shore_spray_resolution`。旧配置首次读取时选择全分辨率。灯塔预览使用独立镜头。

设置回归入口为 `godot --headless --path . --script res://tests/PatrolSettingsTest.cs`。用例覆盖旧配置、取消、切换两种模式、保存以及重新打开配置。着色器、上采样、GPU 计时与边缘截图在集成工作树验证。
