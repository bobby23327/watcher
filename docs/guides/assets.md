# 岛体、设施与编辑资源

本页汇总双岛地形、建筑、巡检线、悬索桥、接地装饰、风暴设施、海鸥模拟及对应编辑/烘焙入口。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [Island](../../world/island/Island.cs) · [CoastalDetails](../../world/coastal_detail/CoastalDetails.cs) · [CoastalRopeBridge](../../world/island/rope_bridge/CoastalRopeBridge.cs) · [Gulls](../../world/weather/Gulls.cs) |
| 主要代码目录 | `world/island/` · `world/coastal_detail/` · `world/lighthouse/` · `world/quarters/` · `world/harbour/` · `world/instruments/` · `world/storm_fixtures/` · `world/weather/gulls/` |
| 关联专题 | [贴图、材质与海岸着色规范](texture-material-rules.md) · [Tripo 资产制作与性能验收](asset-pipeline.md) · [巡视与站点](runtime.md) · [海面、海岸与潮池](coast.md) · [风雨、飞沫与镜头](storm-effects.md) · [音频搜集](../audio-sourcing.md) |
| 任务与决策索引 | [岛体与资产任务](../tasks/index/assets.md) · [岸边小物与漂浮物决策](../decisions/2026-11-24-shore-flotsam.md) |

## 组件与编辑入口

正式 WATCH 使用[穿空巨壁站点地形](../../world/island/window_station/window_island.tscn)。[布局与侵蚀烘焙](../tasks/twin-graybox-review.md)给出重建方法、岩窗剖面和各条路线的实走记录。下表中的玄武岩巡检线、旧悬索木桥和沙湾仍可在 LEGACY 航区查看。

| 组件 | 可以调整的内容 |
| --- | --- |
| [玄武岩和巡检线](../tasks/basalt.md) | 改线路资源中的测点、栏杆侧别和电缆数，重新烘焙关联的踏步、地形开槽及碰撞。 |
| [双岛地形](../tasks/coastal-relief.md)与[海滩、海床](../tasks/coastal-shelf.md) | 主岛山脊、鞍部、桥头和副岛登高路线由地形烘焙工具生成。沙湾形状、贝砂坡度和海床深度在独立的海岸剖面资源中调整。 |
| [海岸实体细节与接地过渡](../tasks/coastal-details.md) | 木桩附着、钢构漆片和焊道、岩缝碎砾及墙脚湿痕可随换模和场景调整局部重建。 |
| [草甸与风剪树](../tasks/coastal-woodland.md) | 草皮与主要树木按主岛岩面落地，随海况改变摆幅。 |
| [悬索木桥](../tasks/coastal-bridge.md)与[桥体音效](../tasks/coastal-bridge-audio.md) | 可独立调整锚点、净宽、节数和垂度。角色脚底与承重桥板实际接触时登记载荷，桥面与绳索声音据此响应。 |
| [水下视野](../tasks/coastal-optics.md) | 镜头越过实际波面触发 `CoastalSubmersion.ImmersionChanged`，可订阅该信号切换潜水音效或交互提示。 |
| [塔身与光学装置](../tasks/tower.md) | 单独摆放门廊、风廊、玻璃、棱镜等组件，或设置主灯供电、滤色、转速。 |
| [三层塔内设施](../tasks/quarters.md) | 按层调整家具、工作台及其子设备。在楼层内移动 `GuideEye` 和 `GuideTarget` 可直接修改对应调试机位。 |
| [声学镜和针塔](../tasks/instruments.md) | 调整镜碗俯角、针塔陀螺转速和风杯，独立摆放掩体、拉索等组件。 |
| [机房、栈桥与浮标](../tasks/harbour.md) | 替换绞盘、作业灯、柴油棚、补给品或浮标。浮体和空间钟声跟随同一处水面。 |
| [海面、海岸与潮池](coast.md) | 海谱、测深、破浪、白沫、远景冰墙与潮池的编辑入口。 |
| [拍岸浪花与湿面](storm-effects.md) | 拍岸水柱、泡沫补给、湿润与飞沫合成的装配及检查方式。 |
| [模型挡浪](../tasks/swell-runtime.md) | 岛岸、码头和防波墩会削弱背侧涌浪。给网格或其父节点添加 `wave_barrier` 组即可接入。模型移动、开缺口或被水淹没后，涌浪按距离逐步传入背侧。[防波墩实机对照](../media/breakwater-swell.mp4) |
| [海鸥](../../world/weather/Gulls.cs) | 银鸥按局部风、坡面升力与六个可见近邻飞行，沿崖或塔身滑翔，靠近栏杆和岩台时检查实际净空。近场巡岛玩家能引起注视与连锁惊飞。[动画与模拟说明](#海鸥飞行与表现) · [蒙皮与接地回归](../../tests/GullRigTest.cs) · [飞行与撤离回归](../../tests/GullFlightTest.cs) |

## 地形天光遮蔽

WATCH 潮洞与 Kittiwake 近景岸坡（含栈桥下的遮蔽）使用同一套[地形光照装配](../../world/lighting/skylight/TerrainSkylight.cs)。烘焙器从接收面的 `UV2` 采样，向上半球发射按入射角加权的射线，用完整的静态三角网格判断遮挡。它保存的是线性 R8 天光可见度。贴图和网格随近景场景预读、装配及释放，查询使用表面 UV，原点迁移无需重算。远景代理继续使用自己的材质和网格。

天空及天气实时决定漫射的亮度、颜色与云墙的局部变化。[着色接口](../../world/lighting/skylight/terrain_skylight.gdshaderinc)用几何可见度调制该漫射输入，实灯和日月直射继续在各自的光路中着色。略微遮挡的开阔面保持原亮度，遮蔽深处留有 11% 的漫射底光，近似首版烘焙省略的反弹。扩展天光方向或反弹时，可在现有资源中新增可选数据并复用 `UV2` 和漫射接口。

1. 给独立的近景地形场景加一个名为 `TerrainSkylight` 的直接子节点并绑定对应脚本。用 `ReceiverRoots` 指定接收网格，用 `OccluderRoots` 指定同一场景里参与遮挡的静态岩体、地面和固定结构。遮挡范围应包含接缝另一侧会挡住天光的网格。
2. 地形材质包含着色接口，在 `fragment()` 给 `IRRADIANCE` 赋值 `terrain_skylight(UV2, sky_fill)`。已有自定义天空漫射的材质传入当前的 `sky_fill`。使用 Godot 环境光的材质传入 `vec4(0.0)`。导入的地形可用 Godot 的「静态光照贴图」生成 UV2 并保留 LOD 和阴影网格。生成式网格由烘焙器按 `TexelMeters` 展开。
3. 从 worktree 根目录运行通用烘焙命令。第一次指定输出 `.res` 路径，并把文件赋给节点的 `Data`。以后修改网格、UV2 或静态遮挡时重新运行，命令从 `Data` 读取输出路径。

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --headless --script res://world/lighting/skylight/authoring/BakeTerrainSkylight.cs '--' res://world/island/window_station/window_island.tscn
& .\tools\godot.ps1 --headless --script res://world/lighting/skylight/authoring/BakeTerrainSkylight.cs '--' res://world/voyage/island/kittiwake_coast.tscn
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 864x486 --audio-driver Dummy --fixed-fps 60 --script res://tests/TerrainSkylightRender.cs '--' --capture
```

回归逐段比对 WATCH 的洞口、洞中、避潮台和开阔坡面，并使用实际航行原点和近景分区槽对照 Kittiwake 原点迁移前后的首帧。[图像回归](../../tests/TerrainSkylightRender.cs) · [航行流送](voyage.md#流送缓存与原点迁移)

## 双岛小区与装置预留

穿空巨壁之前的 WATCH 版本用港湾检修坪、东坡石台、北岬风口、灯塔和西鞍草凹串起主岛巡检路。以下资源记录那一版的装配与检查入口。

| 编辑内容 | 入口 |
| --- | --- |
| 安装点位置、朝向、净空与表面 | [主岛 DeviceSites](../../world/island/regions/main_device_sites.tscn) · [副岛 DeviceSites](../../world/island/regions/satellite_device_sites.tscn) |
| 小区之间的测点与接路 | [IslandRegions](../../world/island/authoring/IslandRegions.cs) |
| 人工地坪、挡墙与桥头岩檐 | [RegionWorks](../../world/island/authoring/RegionWorks.cs) |
| 岩壁和石坪的笔触错位与尺度变化 | [Coastal brush](../../world/island/materials/coastal_brush.gdshaderinc) |
| 整站点位、实走和环境读数校验 | [IslandRegionsTest](../../tests/IslandRegionsTest.cs) · [Forward+ 固定机位](../../tests/TwinIslandRegionRender.cs) |

安装锚点的原点在底面中心，局部 −Z 朝向操作侧。每处按标注净空加 1.2 米操作带成形，地形植被沿地坪和步道边缘布置。变更点位或路径后依次运行 `BakeIsland`、`BakeLittoral`、`BakeCoastalBed` 和 `BakeWindObstacles`，再用 Forward+ 运行站点 `BakeHabitat`。同步核对 [海图轮廓](../../world/voyage/north_reach.tres) 和 [调试机位](../../game/debug/camera/viewpoints.tscn)。

地坪烘焙合成装置场景根和锚点的水平平移与偏航。砌石装置使用与 `Finish` 对应的地坪配方。旧岛护栏按实际线段与门区的相交范围裁剪，修改门区后一起重烘护栏碰撞、链条与线缆。[锚点烘焙](../../world/island/authoring/RegionSiteSurvey.cs) · [开口裁剪](../../architecture/Watcher.Domain/Routes/RailingClearance.cs)

## 海鸥飞行与表现

- **运动与动作**：位置由空速加局部风推进，拍翼负荷和侧倾以空速计算。正常天气借坡面升力盘旋，暴雨迎风边拉升边拍翼，异常静海受惊后低空急飞。栏杆和岩台优先检查低进拉起曲线，净空不足时改走高位进近。落脚以姿态和脚底为准，起飞由 `takeoff` 的 `toe_off` 标记控制离地；在[银鸥场景](../../world/weather/gulls/silver_gull.tscn)的 `AnimationPlayer` 时间轴可调七段动作。
- **工作艇与浮标**。WATCH 的浮标灯顶和工作艇左舷船首护栏可落脚。每个空闲栖点最多引导一只准备休息的海鸥从近岸进近，其余继续盘旋。鸟跟随落脚处升沉和倾侧，迁移原点时保留飞行或栖停状态。小艇航速不超过 **0.65 米/秒**时开放进近，加速到 **0.90 米/秒**时已栖停的鸟沿原动作蹬离。雾笛触发 **24 米**内的近栖惊飞，进入着陆轨迹的鸟会重新拉起。[移动栖点](../../world/weather/gulls/Gulls.DeckPerches.cs) · [落栖和惊飞回归](../../tests/GullDeckPerchTest.cs)
- **决策与避障步长**：每个物理帧更新 4 只鸟的巡航决策。整个巡航位移在地形高度图及灯塔包络均留有净空时可跳过精确扫掠，进近、落脚和离地仍检查碰撞。时钟倍率超过 4× 时，最大子步从 1/24 秒改为 1/12 秒，受阻时探测两个避障方向。
- **贴墙脱离**。翼缘受阻且地面速度接近零时，海鸥检查侧向、垂直及后退路线，沿有净空的方向逐步加速。脱离期间继续检查每步位移。正常时钟和 20× 均用[翼缘回归](../../tests/GullWingClearanceTest.cs)检查有顶墙角。
- **距离与视锥分档**：视锥外暂停采样姿态；35 米外按约 18 Hz 更新；30 米外关闭海鸥阴影投射；18 米外停用骨骼微调。收翼权重变化时才写入网格，动画混合仍按原曲线推进。
- **远景网格**。巡视默认视角下，海鸥超过 50 米时切换到 802 面的[远景网格](../../world/weather/gulls/art/silver_gull_distant.glb)，回到 44 米内恢复原网格。望远放大时按实际投影调整切换距离。两级网格共用骨骼、羽色材质和收翼权重，由同一份[生成脚本](../../world/weather/gulls/authoring/build_silver_gull.py)烘焙。
- **编辑器热重载**。重编译 C# 后，海鸥预览先替换原有骨骼实例，再重新生成鸟群并恢复物理更新。打开包含海鸥的场景，连续重编译两次，确认每次都恢复飞行且只保留 32 只。[预览生命周期](../../world/weather/Gulls.cs)
- **参考资料**：[落栖轨迹](https://pmc.ncbi.nlm.nih.gov/articles/PMC9259480/) · [海鸥翼型](https://pmc.ncbi.nlm.nih.gov/articles/PMC9477410/) · [椋鸟群观测](https://pmc.ncbi.nlm.nih.gov/articles/PMC2234121/)

## 接地、碰撞与风雨响应

| 画面层 | 当前实现与入口 |
| --- | --- |
| 地被与远处风剪树 | 草皮、草丛、枝叶和松树采用专门材质、风摆与湿润处理。成批植被和地表细节按位置铺设，叶片和法线扰动保留侧光层次。[林地场景](../../world/island/woodland/woodland.tscn) · [林地实现](../tasks/coastal-woodland.md) |
| 吊桥、链条和带状物 | 桥板随风和玩家接触载荷下沉、扭转，损伤配置决定脱开的木板、断开扶索与磨损网格。绳索、流苏和绑布批量实例化，近远细节按距离变化。栏杆链条用批次绘制并跟随绑定点。门、窗、转子、风标等交互与动画也改变局部遮挡和取景。[吊桥](../../world/island/rope_bridge/CoastalRopeBridge.cs) · [桥体视觉批次](../../world/island/rope_bridge/BridgeRigVisuals.cs) · [损伤](../tasks/bridge-condition-profile.md) · [链条](../../world/island/routes/ChainVisualBatch.cs) |
| 足印、近岸小物和浮体 | 玩家实际着地触发草地或沙地变形场，材质贴入颜色与凹陷，随时间和水淹逐步恢复。足印存于地形局部坐标，冲刷取样使用迁移后的世界位置。搁浅物和风暴漂浮物由各自生成规则决定出现范围，随后随波与潮水移动，浮标采样同一水面。[足印场](../../world/island/tracks/GroundTracks.cs) · [浮标](../../world/harbour/Buoy.cs) · [岸边小物与漂浮物](../decisions/2026-11-24-shore-flotsam.md) |
| 海鸥、仪表、风暴设施与室内道具 | 针塔、浮标灯、玻璃与各设施活动件提供近景运动。异常静海开启港口盐层、听音碗盐霜和针塔间歇电晕，改变针塔传动并将机房排汽速度降至常态的 0.25 倍。近雷预报触发电晕和暖灯压降，压力波驱动 GPU 索具摆动。门廊、工作间与住舱明暗受人工灯、开口与日照影响。[海况设备配置](../../world/weather/equipment/sea_equipment.tres) · [针塔](../../world/instruments/NeedleMotion.cs) · [港口](../../world/harbour/Harbour.cs) · [风暴设施](../../world/storm_fixtures/StormFixtures.cs) · [仪表](../tasks/instruments.md) · [值班设施](../tasks/quarters.md) |

岸滩碎石、贝壳和漂木的凸包随场景烘焙。刚体用形状所有者直接登记凸包，骨骼继续更新蒙皮网格。从旧资源读取的刚体仍支持碰撞子节点。更新这批资源时，先以 `--strandline-only` 运行基础烘焙，再运行 WATCH 的地表落位烘焙。[基础烘焙](../../world/island/littoral/BakeLittoral.cs) · [WATCH 落位](../../world/island/window_station/bake_strandline.gd) · [Jolt 轨迹回放](../../tests/ShoreBodyTrajectoryOracle.cs)

WATCH 岩体使用屏幕空间 LOD。大型岩体的可见网格按空间分块，并沿用同一岩体的天光图、材质和雨水采样。相邻区块的边界在各档 LOD 共用同一组边。测绘节点继续提供碰撞和海面反射遮蔽，局部光源按阴影区块剔除。更新侵蚀模型后重烘天光和阴影区块。岩体源网格或天光展开变化后，再重烘可见区块。[岩体源资源](../../prototypes/twin_review/erosion/window.glb) · [可见区块烘焙](../../world/island/window_station/bake_rock_sections.gd) · [阴影区块烘焙](../../world/island/window_station/bake_rock_shadows.gd)

可见岩体和旧双岛海床的区块减面按位置焊接顶点，再逐档比较有方向的共边。跨材质或 UV 分割的顶点只要位置相同，仍视为同一条几何边。烘焙会跳过改变区块边界或引入异常共边的候选，海床还要求水平投影保持测绘表面的朝向。使用 `& .\tools\godot.ps1 --headless --script res://tests/IslandTerrainLodTest.gd` 检查已发布资源。[分块边界回归](../../tests/IslandTerrainLodTest.gd)

WATCH 大陆架的 16 个自适应渲染区块各带最多两档屏幕空间 LOD。近处沿用已有的自适应网格、法线与沉积遮罩，远档沿用同一批顶点和边界。水深、潮池与碰撞继续使用 1 米测绘网格。[大陆架烘焙](../../world/weather/window_coast/BakeWindowShelf.cs) · [区块与 LOD](../../world/weather/window_coast/WindowShelfRenderMesh.cs) · [网格与碰撞回归](../../tests/WindowShelfLodTest.cs)

共用松树的远景网格复用近景树干和枝条，将每簇松针替换为保留风摆权重的四个三角形。修改树形后，通过 `--pine-lods` 重新烘焙远景网格。[树种烘焙](../../world/island/woodland/BakeSpecies.cs)

WATCH 的三棵松树在约 26 米外使用远景松针网格。重烘树形后用图形渲染器打包岸坡植被，保留灌木和草丛的实例变换。[WATCH 植被打包](../../world/island/window_habitat/pack_habitat.gd)

设备室和值班室各用一个烘焙网格绘制固定道具的阴影，按材质的正反面剔除规则分组。烘焙器列出参与合批的固定、不透明网格。调整这些模型的位置后，运行 `bake_room_shadows.gd` 更新阴影资源。[室内阴影烘焙](../../world/quarters/bake_room_shadows.gd)

旧双岛的桥板和绑绳按相邻桥跨分组，用刚性蒙皮提交。每块板保留原网格、木纹坐标和受载姿态，跨原点迁移时重置插值。其他使用逐板雨滴接收的场景沿用逐板节点。[桥板批次](../../world/island/rope_bridge/BridgeDeckVisuals.cs) · [几何与载荷回归](../../tests/BridgeDeckBatchTest.cs)

## 回归

地形、桥梁、室内位置和碰撞变动后按以下用例复测；共享纹理的烘焙与导入次序见[资源与版本控制](../project.md#资源与版本控制)，命令行格式见[构建与验证](../validation.md)。

| 改动 | 用例 |
| --- | --- |
| 地形、踏步、桥梁与建筑接缝通行 | [TerrainJoints](../../tests/TerrainJoints.cs) · [TowerEnvelope](../../tests/TowerEnvelope.cs) · [QuartersCollision](../../tests/QuartersCollision.cs) · [HarbourGeometry](../../tests/HarbourGeometry.cs) · [InstrumentGeometry](../../tests/InstrumentGeometry.cs) · [接缝总览](../tasks/scene-joints.md) |
| 吊桥损伤、足印场与海岸接地细节 | [BridgeConditionSceneTest](../../tests/BridgeConditionSceneTest.cs) · [GroundTracksTest](../../tests/GroundTracksTest.cs) · [CoastalDetailTest](../../tests/CoastalDetailTest.cs) |
| 植被分布、潮间带和礁岛材质 | [CoastalHabitatTest](../../tests/CoastalHabitatTest.cs) 在旧 WATCH 与 Kittiwake 检查动态植被和礁面材质。现行 WATCH 的烘焙植被由 [WindowHabitatTest](../../world/island/window_habitat/WindowHabitatTest.cs) 验证。两项均需要 Forward+。 |
| 海鸥蒙皮接地、飞行与撤离 | [GullRigTest](../../tests/GullRigTest.cs) · [GullFlightTest](../../tests/GullFlightTest.cs) · [GullWingClearanceTest](../../tests/GullWingClearanceTest.cs) |
| 海况设备响应与近雷风暴设施 | [SeaEquipmentTest](../../tests/SeaEquipmentTest.cs) · [StormFixtureTest](../../tests/StormFixtureTest.cs) |

其余历史记录见[资产索引](../tasks/index/assets.md)。
