# 沿岸水下光学

| 派工项 | 约定 |
| --- | --- |
| 负责人 | coastal-optics |
| 分支与起始提交 | codex/coastal-optics，b647a5d |
| 可写范围 | world/weather/submersion/、ocean.gdshader 的岸线与背面接点、本记录 |
| 依赖 | WatchStation.sea_height_at 提供实际浪高。协调者装配 Submersion，海滨及副岛负责人提供水线。 |

## 目标与验收

在全岛运行相机入水和出水、切换相机与移除组件，检查原相机环境及降水可见性恢复。深水的对比与可视距离随深度衰减。斜视与仰视能看见动态浪底，天气切换可在水下进行。复核南滩与副岛岸沫。

## 接入与验证

- 将 `res://world/weather/submersion/submersion.tscn` 实例化为 `WatchStation/Submersion`。玩法可读取 `is_submerged`、非负米数 `depth_below_surface`，或订阅 `immersion_changed(submerged)`。海面两侧各留 6 厘米迟滞，可在检查器调节。
- `continental_shelf.tres` 可调整浅水/深水能见度、过渡深度和散射色。组件使用当前眼点的实际浪高。相机的环境覆盖独立保留，水下照度读取原环境的实时照明。水下观察时第 19 渲染层临时用于排除雨、反重力雨和飞沫。切换相机、出水和释放组件均恢复相机环境、可见层和各粒子节点原图层。
- `coastal_optics.gdshaderinc` 提供副岛实测形状、沙湾水线折线和采用水气临界角的浪底着色。沙湾水线与海床碰撞采点对齐，在 X = −10 米时其 Z = 34.75 米。
- Godot 4.7.2 的 D3D12 Forward+ 整岛实拍验证沙湾岸涌、浅海锚环、海床/藻丛与仰视浪底。探针在两台相机间切换、重复入水、换天气并释放模块，环境、图层和状态检查零失败。水深 3.79 与 23.26 米时取到的雾密度分别为 0.059 和 0.092。仓库 `tests/StationSmoke.cs` 无界面运行零失败。
