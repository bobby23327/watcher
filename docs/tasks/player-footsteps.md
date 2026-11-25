# 自由巡视的脚步声与地面痕迹

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 玩家脚步声 |
| 分支与起始提交 | `codex/player-footsteps`，`b647a5d` |
| 写入范围 | `game/footsteps/` 和本记录 |
| 依赖 | 游戏控制器提供相对承载面的移动距离和脚下水深。整岛集成负责标记木桥与砂地的碰撞体或其祖先。 |

将 [Footsteps](../../game/footsteps/footsteps.tscn) 作为表现组件，通过导出属性 `Source` 绑定角色。角色完成每个物理步后更新步态，声音组件监听 `StrideTaken`。角色原点位于脚下。移动距离取角色主动行进的实际水平位移，排除平台载着角色移动的距离。水深为当地水面高度减角色脚底高度，负值表示脚底在水面之上。

石面使用短促的鞋跟撞击和鞋底摩擦。木板带有短暂的板材共鸣，砂地有两段压砂声，脚下超过 7.5 厘米的浅水覆盖地面的声音。命中的碰撞形状、碰撞体或其祖先可通过 `ground_surface` 元数据引用 `GroundSurface` 资源。最近一层声明决定石、木、砂声学材质与货物搁浅支承。脚步和落雨读取同一命中形状。没有指定声学材质的地面使用石面声音。起步走出 0.36 米后有第一步，后续步距随步速从 1.18 米增至 1.62 米。左右脚采样交替，分别保留尾音。腾空、游泳和站定时停止计步。

## 南湾沙滩与主岛泥炭

从码头西侧下滩，沿沙坡走到浅水再回头。松散干沙的印边较宽，潮湿细沙保留鞋跟和防滑槽。在背风草甸，踩过的位置会透出颜色较深的泥炭。压痕通过地表法线、颜色和粗糙度表现，碰撞仍沿原地形。

`SurveyWalker.Planted` 在步声触发的同一个物理帧提供左右脚、鞋尖朝向、步速和实际接触位置。软地碰撞体可挂入 `SedimentFootprints` 或 `TurfFootprints`，再用 `SurfaceMesh` 绑定场景独有的绘制材质。现有岛屿在沙质海床和覆盖玄武岩的草皮上接收压痕。每个正式巡视场景保存最近 128 次软地落脚，导览切换后仍可回看。海床按每个脚印位置的实际浪高累计冲刷量，退水后保留剩余深度。环境时钟控制冲刷速度。

鞋底轮廓、鞋纹和边缘隆起可在 [boot_relief.gdshaderinc](../../world/island/tracks/boot_relief.gdshaderinc) 调整。水深与侵蚀速度的关系在 [FootprintField.cs](../../world/island/tracks/FootprintField.cs) 中。

下图从左到右依次为沙地初次落脚、部分冲刷、完全冲平和泥炭压痕。前三幅使用相同机位和光照。

![沙地逐步冲平与泥炭压痕的 Forward+ 实拍](../media/ground-tracks.png)

## 重建与验证

在仓库根目录运行 `node game/footsteps/source/render.mjs` 可重建八个 32 kHz 单声道音频。两次生成的对应文件 SHA-256 相同，八个采样的哈希各异。Godot 4.7.2 的无界面导入成功。

独立物理场景使用角色碰撞体和一块平地验证起步距离、零位移、左右脚交替、通过碰撞体与祖先分别判定材质、浅水优先、空中及游泳静音。实时物理运行报告零失败。

整岛联测在门廊、风暴索桥和南湾沿岸触发了四类采样。Windows WASAPI 下用独立总线采集脚步，单次巡岛峰值为 −4.7 dBFS。无界面回归同样检查选用的采样，跳过音频设备播放。

地表画面对照和正式场景的岸线回归需要 Forward+ 图形设备。追加 `-- --capture` 可将实拍图保存在工程的 `.godot/` 目录。

```shell
godot --path . --fixed-fps 60 --rendering-method forward_plus --script res://tests/GroundTracksTest.cs
godot --path . --fixed-fps 60 --rendering-method forward_plus --script res://tests/GroundTrackShoreTest.cs
```

Godot 4.7.2、D3D12 Forward+ 及 RTX 4060 Laptop GPU 下，正式玩家从南湾走入浅水时留下 8 个脚印。随后 6 秒内，海浪冲平 2 个，较高处的 2 个保留全部深度。岸线回归附加 `-- --profile` 可测量 128 个潮间带脚印的一次完整 CPU 更新。本机 50 次热采样的中位数为 0.99 毫秒，P95 为 1.05 毫秒，统计口径包括实际波面查询与纹理更新提交。
