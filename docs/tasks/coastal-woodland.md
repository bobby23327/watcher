# 海岸草甸与风剪松

| 派工项 | 约定 |
| --- | --- |
| 负责人 | quarters |
| 分支与起始提交 | `codex/coastal-woodland`，`b647a5d` |
| 可写范围 | `world/island/woodland/` 和本记录 |
| 依赖 | 主岛的玄武岩碰撞帽面、巡检道路和设施基坪布局。场景从根节点接收海况。 |

## 调整与接入

[woodland.tscn](../../world/island/woodland/woodland.tscn) 与主岛使用同一局部原点。将世界的 `weather_changed` 信号连接至其 `set_weather`。静海时草叶和针枝停止摆动。

- Inspector 支持指定岩体资源、播种种子、草甸覆盖范围、每平方米的播种密度及暴雨风载。移动 `PineSites` 中的标记后，点 **Replant woodland** 可重铺植被。生长区由 [MeadowField.cs](../../world/island/woodland/MeadowField.cs) 中的背风盆地控制。
- 草皮沿实际柱顶的三角面铺设。盐蚀外唇留白，草皮向边缘减薄，暴露的小断面显示泥炭。草、树干和根须随当前碰撞网格在场景加载时落地。步道、设施用地和通往西南吊桥的走廊均有预留。运行期间由 GPU 处理风动。
- 羊茅、滨草和海石竹分别使用一个 MultiMesh。三种风剪松原型含弯折主干、裸枝、叉状树梢和层叠的立体针簇。各树的主干碰撞从同一条弯曲轴线和递减截面烘焙，随树身旋转缩放。根须与针冠留出通行空间。
- 可修改 [BakeSpecies.cs](../../world/island/woodland/BakeSpecies.cs) 中的树种高度、弯斜程度及随机种子，重新生成 [species](../../world/island/woodland/species/) 内的网格及主干碰撞。

```shell
godot --headless --path . --script res://world/island/woodland/BakeSpecies.cs
```

## 验收与交接

Godot 4.7.2 / Forward+ D3D12 实机预览了主岛全景、背风林地近景与俯视。使用同轮主岛地形验收，主岛共 2,202 丛，其中羊茅 1,722 丛、滨草 375 丛、海石竹 105 丛。逐丛核对，草根均在允许生长的岩面上，根部高度距岩石为 0.003～0.067 米。五棵树共 45 条横向射线全部击中各自树干。三个海况下草叶风移幅度依次为 0.0725、0.25、0 米。一次完整重新铺植约 0.29 秒。

| 树木标记 | 根部局部坐标 (x, y, z)，米 |
| --- | --- |
| HollowPine | (-12.90, 14.36, 13.84) |
| WestRidge | (-18.64, 24.17, -6.30) |
| NorthLee | (11.36, 23.38, -8.30) |
| EastBank | (17.12, 18.87, 6.47) |
| ShelteredSapling | (-7.06, 14.36, 14.18) |

当前 Mono 编辑器导入时提示本机缺少 .NET SDK 9.0.22。此场景使用 GDScript，物种烘焙、场景加载、D3D12 渲染与物理射线已执行。
