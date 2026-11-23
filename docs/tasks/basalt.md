# 玄武岩岛体与巡检石阶

| 派工项 | 约定 |
| --- | --- |
| 负责人 | basalt |
| 分支与起始提交 | `codex/basalt`，`8654058` |
| 可写范围 | `world/island/`、本记录 |
| 依赖 | 海面标高 0 米，南为 +Z，东为 +X。设施使用协调者指定的基坪标高。 |

## 入口和调整

将 [island.tscn](../../world/island/island.tscn) 实例化于世界原点。灯塔、测候掩体、听音碗、悬桥、东塔、机房及码头由各自的设施场景实例化。

- `ColumnarBasalt`、`FescueLichenAndSalt` 与 `LighthouseApron` 是可独立选择的网格。岛体使用不规则截面、分段断口和偏斜柱轴。高度控制湿润玄武岩与盐蚀岩面的过渡。根节点的 `set_weather(mode)` 能开启异常态的油膜色。
- 五个巡检方向各有一个可独立复用的 [路线场景](../../world/island/routes/)。每条路线分设石阶、锻铁栏柱与链环、电缆以及坡面碰撞。五束线路共 17 根电缆。每个 `.tres` 线路配置都支持在 Inspector 修改测点、栏杆侧别、电缆数和石料种子。
- [site_layout.gd](../../world/island/authoring/site_layout.gd) 配置基坪、柱簇包络和步道宽度。标高为灯塔 22 米、北侧 18 米、西侧 15 米、东侧 19 米、机房 13 米、码头 2 米。坡道中心线、石阶、缆线与地形开槽共用线路资源。
- [materials](../../world/island/materials/) 包含可独立替换的岩面、石阶、金属与植被材质。
- 在仓库根目录执行以下命令可从配置重新烘焙。游戏和编辑器直接读取压缩的原生网格与碰撞，场景实例化时无须重新生成。

```shell
godot --headless --path . --script res://world/island/authoring/bake_island.gd
```

## 验收与交接

- Godot 4.7.2 下完成烘焙，D3D12 Forward+ 实机离屏渲染确认岩体、环坪、分叉石阶、链栏、线路、植被均可见，着色器编译通过。
- 在五条路线中心线作 400 次物理射线检测，全部命中，最高表面与设计坡面偏差最多 0.25 米。六个设施基坪中心均命中。步道及基坪静态体加入 `island_walkable` 组。海面及悬桥甲板的物理体由其所属组件管理。
- `--headless --import` 完成资源扫描。当前设备上的 Mono 编辑器提示缺少 .NET SDK 9.0.22，本模块使用 GDScript，烘焙、渲染与物理验证均已执行。
