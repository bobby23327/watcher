# 海岸草甸与风剪松

| 派工项 | 约定 |
| --- | --- |
| 负责人 | quarters |
| 分支与起始提交 | `codex/coastal-woodland`，`b647a5d` |
| 可写范围 | `world/island/woodland/` 和本记录 |
| 依赖 | 主岛的玄武岩碰撞帽面、巡检道路和设施基坪布局。场景从根节点接收海况。 |

## 调整与接入

[woodland.tscn](../../world/island/woodland/woodland.tscn) 与主岛使用同一局部原点。站点通过 `IWindReceiver.SetWind` 向草叶和松冠传递实际风向与风速。风速归零时停止摆动。单独实例化林地时也可直接设置风，或用 `SetWeather` 选择预设的默认风。

- Inspector 支持指定岩体资源、播种种子、草甸覆盖范围、每平方米的播种密度及暴雨风载。移动 `PineSites` 中的标记后，点 **Replant woodland** 可重铺植被。生长区由 [MeadowField.cs](../../world/island/woodland/MeadowField.cs) 中的背风盆地控制。
- 草皮沿实际柱顶的三角面铺设。盐蚀外唇留白，草皮向边缘减薄，暴露的小断面显示泥炭。草、树干和根须随当前碰撞网格在场景加载时落地。步道、设施用地和通往西南吊桥的走廊均有预留。运行期间由 GPU 处理风动。
- 草本按网格分别进入 MultiMesh，包括紧丛、倒伏和空心三种羊茅、滨草、海石竹以及从泥炭边缘探出的枯草。松树的主干碰撞从可见主干的同一条弯曲轴线和截面烘焙，随树身旋转缩放。
- 可修改 [BakeSpecies.cs](../../world/island/woodland/BakeSpecies.cs) 中的树种高度、弯斜程度及随机种子，重新生成 [species](../../world/island/woodland/species/) 内的网格及主干碰撞。

```shell
godot --headless --path . --script res://world/island/woodland/BakeSpecies.cs
```

## 西坡步道样区

进入开发导览，选择「西坡风剪松」可看到 `HollowPine`，按 `G` 可以走近草丛。步道下方的西南洼地按同一片迎风程度分布调节草高、疏密和草皮枯色。倒伏羊茅集中在中等暴露处，中心稀疏的矮丛生长在更暴露的位置。共享草本模型使用连续的叶片法线与顶点色，花头和穗轴连接处共用风权重。

样树将内层松针合并成有厚度的针簇，枝梢保留细针。整棵可见模型从 39,660 降到 17,914 个三角面。草叶沿二次曲线弯曲，叶片 UV 的横轴跨越叶宽，纵轴从根部走到叶尖。薄边使用背光，花茎与花冠共用连接处的风权重。

西坡草皮在岩柱边缘连续收窄，局部回退露出岩面，局部顺着石缝伸展。泥炭断面有一圈很薄的圆肩，枯叶从圆肩内侧落脚，再向外低垂。主岛岩面地衣沿柱顶实测三角面生长，边缘逐渐贴近平面。

[纹理烘焙器](../../world/island/woodland/BakeMeadowTextures.cs)生成一组覆盖 1.05 米的 512 × 512 地表图。苔芽、枯茎和泥炭颗粒的分布与起伏一起生成，再从同一高度场烘焙坡度图。湿泥、苔团和枯茎各有自己的粗糙度与吸水响应。草叶使用单独的 64 × 128 纵纹图。三张图都启用 mipmap。

```shell
dotnet build watcher.csproj
godot --headless --path . --script res://world/island/woodland/BakeMeadowTextures.cs
godot --headless --path . --script res://world/island/woodland/BakeSpecies.cs -- --west-hollow
godot --headless --path . --script res://world/island/authoring/BakeIsland.cs -- --mainland-vegetation
godot --headless --path . --import
```

初轮样区在同机位调整了草丛分布和风剪松剪影。

![西坡风剪松与草甸同机位对照，左为调整前，右为调整后](../media/west-hollow-vegetation.jpg)

本轮近景在 Godot 4.7.2 Forward+ / D3D12 下拍摄。下图左右均为岛时 12:45，机位和测试侧光一致。自然背阴、油画滤镜、暴雨湿面和塔外俯视另行复查。主岛逐丛接地验证覆盖 2,031 丛草，其中有 76 丛边缘枯草。20,811 个不同位置的地衣顶点均能投影到岩面，高出岩面约 0.8～18 毫米。

![西坡草叶弧线、草皮和岩面地衣的同机位前后对比](../media/west-hollow-surface.jpg)

## 初版验收与交接

Godot 4.7.2 / Forward+ D3D12 实机预览了主岛全景、背风林地近景与俯视。使用同轮主岛地形验收，主岛共 2,202 丛，其中羊茅 1,722 丛、滨草 375 丛、海石竹 105 丛。逐丛核对，草根均在允许生长的岩面上，根部高度距岩石为 0.003～0.067 米。五棵树共 45 条横向射线全部击中各自树干。三个海况下草叶风移幅度依次为 0.0725、0.25、0 米。一次完整重新铺植约 0.29 秒。

| 树木标记 | 根部局部坐标 (x, y, z)，米 |
| --- | --- |
| HollowPine | (-12.90, 14.36, 13.84) |
| WestRidge | (-18.64, 24.17, -6.30) |
| NorthLee | (11.36, 23.38, -8.30) |
| EastBank | (17.12, 18.87, 6.47) |
| ShelteredSapling | (-7.06, 14.36, 14.18) |

初版使用 GDScript 完成烘焙、场景加载、D3D12 渲染与物理射线检查。当前工程使用 C#，迁移过程见[C# 脚本迁移记录](csharp-migration.md)。
