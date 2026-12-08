# 岛体、设施与编辑资源

本页汇总双岛地形、建筑、巡检线、悬索桥、接地装饰、风暴设施、海鸥模拟及对应编辑/烘焙入口。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [Island](../../world/island/Island.cs) · [CoastalDetails](../../world/coastal_detail/CoastalDetails.cs) · [CoastalRopeBridge](../../world/island/rope_bridge/CoastalRopeBridge.cs) · [Gulls](../../world/weather/Gulls.cs) |
| 主要代码目录 | `world/island/` · `world/coastal_detail/` · `world/lighthouse/` · `world/quarters/` · `world/harbour/` · `world/instruments/` · `world/storm_fixtures/` · `world/weather/gulls/` |
| 关联专题 | [贴图、材质与海岸着色规范](texture-material-rules.md) · [Tripo 资产制作与性能验收](asset-pipeline.md) · [巡视与站点](runtime.md) · [海面、海岸与潮池](coast.md) · [风雨、飞沫与镜头](storm-effects.md) · [音频搜集](../audio-sourcing.md) |
| 任务与决策索引 | [岛体与资产任务](../tasks/index/assets.md) · [岸边小物与漂浮物决策](../decisions/2026-11-24-shore-flotsam.md) |

## 组件与编辑入口

正式 WATCH 使用穿空巨壁的钢桥、岩径与潮洞。玄武岩巡检线、悬索木桥和沙湾随旧双岛航区 LEGACY 保留。[正式地形场景](../../world/island/window_station/window_island.tscn) · [岩体与大陆架重烘](#watch-岩体与大陆架重烘) · [选型测绘与实走记录](../tasks/twin-graybox-review.md)

| 组件 | 可以调整的内容 |
| --- | --- |
| WATCH 钢桥、岩径与潮洞 | 从生产布局调整巡检线、桥位、登塔和潮洞测点。站点按布局生成步道和结构，并从港口与仪器场景装配工位。[生产布局](../../world/island/window_station/window_layout.json) · [地形装配](../../world/island/window_station/WindowStationIsland.cs) · [工位入口](../gdd/station.md#港口与观测工位) |
| [旧玄武岩和巡检线](../tasks/basalt.md) | 改线路资源中的测点、栏杆侧别和电缆数，重新烘焙旧站源的踏步、地形开槽及碰撞。 |
| 旧站[双岛地形](../tasks/coastal-relief.md)与[海滩、海床](../tasks/coastal-shelf.md) | 主岛山脊、鞍部、桥头和副岛登高路线由旧站地形烘焙工具生成。沙湾形状、贝砂坡度和海床深度在独立的海岸剖面资源中调整。 |
| [海岸实体细节与接地过渡](../tasks/coastal-details.md) | 木桩附着、钢构漆片和焊道、岩缝碎砾及墙脚湿痕可随换模和场景调整局部重建。 |
| [草甸与风剪树](../tasks/coastal-woodland.md) | 草皮与主要树木按主岛岩面落地，随海况改变摆幅。 |
| LEGACY [悬索木桥](../tasks/coastal-bridge.md)与[桥体音效](../tasks/coastal-bridge-audio.md) | 可独立调整锚点、净宽、节数和垂度。角色脚底与承重桥板实际接触时登记载荷，桥面与绳索声音据此响应。 |
| [水下视野](../tasks/coastal-optics.md) | 镜头越过实际波面触发 `CoastalSubmersion.ImmersionChanged`，可订阅该信号切换潜水音效或交互提示。 |
| [塔身与光学装置](../tasks/tower.md) | 单独摆放门廊、风廊、玻璃、棱镜等组件，或设置主灯供电、滤色、转速。 |
| [三层塔内设施](../tasks/quarters.md) | 按层调整家具、工作台及其子设备。在楼层内移动 `GuideEye` 和 `GuideTarget` 可直接修改对应调试机位。 |
| 声学镜和针塔 | 调整镜碗俯角、针塔陀螺转速和风杯，独立摆放掩体、拉索等组件。[WATCH 仪器场景](../../world/island/window_facilities/instruments.tscn) · [旧站仪器记录](../tasks/instruments.md) |
| 机房、栈桥与浮标 | 替换绞盘、作业灯、柴油棚、补给品或浮标。浮体和空间钟声跟随同一处水面。[WATCH 港口场景](../../world/island/window_facilities/harbour.tscn) · [旧港记录](../tasks/harbour.md) |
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

穿空巨壁之前的 WATCH 版本用港湾检修坪、东坡石台、北岬风口、灯塔和西鞍草凹串起主岛巡检路。下表对应旧站源网格。现行工位见[站点设计](../gdd/station.md#港口与观测工位)。

| 编辑内容 | 入口 |
| --- | --- |
| 安装点位置、朝向、净空与表面 | [主岛 DeviceSites](../../world/island/regions/main_device_sites.tscn) · [副岛 DeviceSites](../../world/island/regions/satellite_device_sites.tscn) |
| 小区之间的测点与接路 | [IslandRegions](../../world/island/authoring/IslandRegions.cs) |
| 人工地坪、挡墙与桥头岩檐 | [RegionWorks](../../world/island/authoring/RegionWorks.cs) |
| 岩壁和石坪的笔触错位与尺度变化 | [Coastal brush](../../world/island/materials/coastal_brush.gdshaderinc) |
| 整站点位、实走和环境读数校验 | [IslandRegionsTest](../../tests/IslandRegionsTest.cs) · [Forward+ 固定机位](../../tests/TwinIslandRegionRender.cs) |

安装锚点的原点在底面中心，局部 −Z 朝向操作侧。每处按标注净空加 1.2 米操作带成形，地形植被沿地坪和步道边缘布置。旧站点位或路径变更后，`BakeIsland` 仅重烘 `world/island/meshes/` 下的源网格与碰撞，`BakeLittoral` 负责旧站海滩和海床源资源。航区 LEGACY 读取 `world/voyage/legacy_watch/terrain/` 下的独立地形包。要更新航区，需另外更新该包里的地形资产和对应渲染区块。[旧地形烘焙](../../world/island/authoring/BakeIsland.cs) · [旧海滩烘焙](../../world/island/littoral/BakeLittoral.cs) · [LEGACY 地形包](../../world/voyage/legacy_watch/terrain/)

地坪烘焙合成装置场景根和锚点的水平平移与偏航。砌石装置使用与 `Finish` 对应的地坪配方。旧岛护栏按实际线段与门区的相交范围裁剪，修改门区后一起重烘护栏碰撞、链条与线缆。[锚点烘焙](../../world/island/authoring/RegionSiteSurvey.cs) · [开口裁剪](../../architecture/Watcher.Domain/Routes/RailingClearance.cs)

### WATCH 测绘与生态烘焙

`BakeCoastalBed` 的默认定义读取生产 `window.glb` 和大陆架测绘网格 `continental_shelf.res`，生成测深、岸距、潮池及岩壁水线。重烘后核对航道、潮洞及岸线对位。`bake_watch_chart.py` 当前固定读取 `prototypes/twin_review/layouts/window.json` 以及该布局的 `erosion_mesh`。单独更新生产布局后，重烘海图前须同步核对脚本的布局和几何输入。路线变更时一并核对调试机位。[海床烘焙](../../world/weather/authoring/BakeCoastalBed.cs) · [默认测绘定义](../../world/weather/authoring/island_bake.tres) · [WATCH 海图烘焙](../../world/voyage/authoring/bake_watch_chart.py) · [调试机位](../../game/debug/camera/viewpoints.tscn)

`BakeWindObstacles.cs` 默认打开正式 WATCH 的 `world/watch_station.tscn`，只测绘 `SurveyRoots` 声明的 `BasaltIsland` 和 `Harbour`，输出 448 × 448、格距 0.625 m 的风障图。`LighthouseSite` 与 `Instruments` 是同级的流送占位节点。变更塔体或仪器后，需显式装配对应分区并纳入测绘根，再用烘焙器的可选站点场景和输出路径参数生成风障图，核对塔轴及仪器附近的高度。[风障烘焙](../../world/weather/authoring/BakeWindObstacles.cs) · [风障配置](../../world/station_coast.tres) · [正式站点](../../world/watch_station.tscn)

`world/ecology/station.tres` 的测绘宿主已切换至正式 WATCH。用 Forward+ 运行 `BakeHabitat` 并在计划路径后加 `--surfaces` 时，仅更新气候、地表、苔藓等表面场及对应材质。完整模式还会覆盖 `world/ecology/station/dressing.scn`，旧站测试读取该场景，WATCH 植被打包器也从中复用石南与灌木网格。[生态计划](../../world/ecology/station.tres) · [生态烘焙](../../world/ecology/BakeHabitat.cs) · [共享植被档案](../../world/ecology/station/dressing.scn)

正式 WATCH 的植被产物是 `world/island/window_habitat/growth.scn`。`bake_habitat.py` 默认读取原型布局和岩体，烘焙正式植被时使用安装了 NumPy 的 Python，并显式传入生产 `--layout` 和 `--geometry`。脚本写入 `.godot/window-habitat/survey.json`，供图形渲染器中的 `pack_habitat.gd` 打包。

```powershell
python -B world/island/window_habitat/bake_habitat.py --layout world/island/window_station/window_layout.json --geometry world/island/window_station/window.glb
& .\tools\godot.ps1 --rendering-driver d3d12 --script res://world/island/window_habitat/pack_habitat.gd
```

流送时，`CoastalHabitatStaging` 保持植被隐藏且禁用碰撞。分批装配完毕后在同一步显示植被并启用碰撞，经过一个物理帧后分区才就绪。[分区装配](../../world/island/window_station/WindowStationRegions.cs) · [流送回归](../../tests/Wave2DIslandStreamingTest.cs)

## 海鸥飞行与表现

- **运动与动作**：位置由空速加局部风推进，拍翼负荷和侧倾以空速计算。正常天气借坡面升力盘旋，暴雨迎风边拉升边拍翼，异常静海受惊后低空急飞。栏杆和岩台优先检查低进拉起曲线，净空不足时改走高位进近。落脚以姿态和脚底为准，起飞由 `takeoff` 的 `toe_off` 标记控制离地；在[银鸥场景](../../world/weather/gulls/silver_gull.tscn)的 `AnimationPlayer` 时间轴可调七段动作。
- **工作艇与浮标**。WATCH 的浮标灯顶和工作艇左舷船首护栏可落脚。每个空闲栖点最多引导一只准备休息的海鸥从近岸进近，其余继续盘旋。鸟跟随落脚处升沉和倾侧，迁移原点时保留飞行或栖停状态。小艇航速不超过 **0.65 米/秒**时开放进近，加速到 **0.90 米/秒**时已栖停的鸟沿原动作蹬离。雾笛触发 **24 米**内的近栖惊飞，进入着陆轨迹的鸟会重新拉起。[移动栖点](../../world/weather/gulls/Gulls.DeckPerches.cs) · [落栖和惊飞回归](../../tests/GullDeckPerchTest.cs)
- **0× 环境时钟**。栖鸟继续随有效栖点平移，并跟随可倾转栖点的姿态。空中鸟的位置、飞行决策和动作进度冻结。[海鸥时钟与支撑跟随](../../world/weather/Gulls.cs)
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
| 足印、近岸小物和浮体 | 玩家实际着地触发草地或沙地的颜色与凹陷。仅潮汐沙印随水淹冲刷恢复，非潮汐足印由 128 槽环形回收。搁浅物和风暴漂浮物由各自生成规则决定出现范围，随后随波与潮水移动。[足印场](../../world/island/tracks/GroundTracks.cs) · [岸边小物与漂浮物](../decisions/2026-11-24-shore-flotsam.md) |
| 海鸥、仪表、风暴设施与室内道具 | 针塔、浮标灯、玻璃与各设施活动件提供近景运动。异常静海开启港口盐层、听音碗盐霜和针塔间歇电晕，改变针塔传动并将机房排汽速度降至常态的 0.25 倍。门廊、工作间与住舱明暗受人工灯、开口与日照影响。[海况设备配置](../../world/weather/equipment/sea_equipment.tres) · [针塔](../../world/instruments/NeedleMotion.cs) · [港口](../../world/harbour/Harbour.cs) · [值班设施](../tasks/quarters.md) |

足印索引使用地形局部 X/Z 的 128 × 128 R8 格网，格距 0.5 m。写入新足印（含覆盖旧槽位）或潮汐印冲刷至零时，先清空格网，再按从旧到新的顺序索引仍有效的足印。格值 0 表示空，其他值为最新足印的槽位加 1。各槽位记录同格前一条足印的索引。冲刷用足印变换后的世界坐标取水面高度。[足印空间索引](../../world/island/tracks/FootprintField.cs)

风暴预报驱动针塔电晕。近距离落海放电触发暖灯压降，压力波到达时驱动设施声响与 GPU 索具。索具使用 180 Hz 固定步，每次更新最多追赶 0.1 s。环境时钟为 0× 时停止推进，快进时索具按最高 1× 推进。[风暴设施](../../world/storm_fixtures/StormFixtures.cs) · [索具步进](../../world/storm_fixtures/StormRigging.cs)

LEGACY 港口浮标随航区设施挂载时通过 `BindOcean` 采样共用海面。站点解除航区流送器绑定时调用 `UnbindOcean` 清除采样回调。[流送海面绑定](../../world/WatchStation.cs) · [浮标](../../world/harbour/Buoy.cs)

浅缓坡的礁面着色在坡度和高度分支之前计算沉积 UV 的 `dFdx` / `dFdy`，分支内用 `textureGrad` 采样沉积纹理。用 Forward+ 回归测绘宿主，并在礁面实景核对浅坡过渡。[礁面着色](../../world/ecology/reef.gdshader) · [沉积采样](../../world/ecology/shore_sediment.gdshaderinc) · [Wave2DIslandLightingTest](../../tests/Wave2DIslandLightingTest.cs)

岸滩碎石、贝壳和漂木的凸包随场景烘焙。刚体用形状所有者直接登记凸包，骨骼继续更新蒙皮网格。从旧资源读取的刚体仍支持碰撞子节点。更新小物基础网格时，先以 `--strandline-only` 运行基础烘焙，再运行 WATCH 的地表落位烘焙。[基础烘焙](../../world/island/littoral/BakeLittoral.cs) · [WATCH 落位](../../world/island/window_station/bake_strandline.gd) · [Jolt 轨迹回放](../../tests/ShoreBodyTrajectoryOracle.cs)

### WATCH 岩体与大陆架重烘

WATCH 的现行编辑源是 `world/island/window_station/window_layout.json` 与 `world/island/window_station/window.glb`。Wave 3-B 将 `ErodedRockMeshes.cs`、`ReviewLayout.cs`、`WindowGeology.cs` 和 `limestone_surface.gdshaderinc` 放在同一生产目录。原型目录保留离线侵蚀器和独立评审场景。`Wave3BPackagingTest` 从生产岛场景、布局、岩体和碰撞资源递归校验依赖闭包，拒绝原型引用。[生产布局](../../world/island/window_station/window_layout.json) · [生产岩体](../../world/island/window_station/window.glb) · [打包回归](../../tests/Wave3BPackagingTest.cs)

大型岩体的可见网格按空间分块，沿用同一岩体的天光图、材质和雨水采样。相邻区块在各档屏幕空间 LOD 共用边界，测绘网格继续提供海面反射遮蔽，局部光源按阴影区块剔除。改动岩体后，从 worktree 根目录用安装了 NumPy 和 Pillow 的 Python 重烘生产 GLB，再导入并依次重烘碰撞、阴影、天光和可见区块。当前 `rock_collision.scn` 覆盖 41 个岩体、292,794 个三角形。

```powershell
python -B prototypes/twin_review/erosion/bake.py --layout world/island/window_station/window_layout.json --output world/island/window_station/window.glb
& .\tools\godot.ps1 --headless --import
& .\tools\godot.ps1 --headless --script res://world/island/window_station/bake_rock_collision.gd
& .\tools\godot.ps1 --headless --script res://world/island/window_station/bake_rock_shadows.gd
& .\tools\godot.ps1 --headless --script res://world/lighting/skylight/authoring/BakeTerrainSkylight.cs '--' res://world/island/window_station/window_island.tscn
& .\tools\godot.ps1 --headless --script res://world/island/window_station/bake_rock_sections.gd
```

WATCH 大陆架的 16 个自适应渲染区块各带最多两档屏幕空间 LOD。近处沿用已有的自适应网格、法线与沉积遮罩，远档沿用同一批顶点和边界。水深、潮池与碰撞使用 1 米测绘网格。改动大陆架后先重烘测绘网格及渲染块，再从测绘网格写出 `world/island/window_station/continental_shelf_collision.res`（225,792 个三角形），然后重做滩线落位。岩体或陆架变更后重烘岸线数据，并用 `verify_survey.gd` 复核航道与岸线测绘。[大陆架烘焙](../../world/weather/window_coast/BakeWindowShelf.cs) · [区块与 LOD](../../world/weather/window_coast/WindowShelfRenderMesh.cs) · [网格与碰撞回归](../../tests/WindowShelfLodTest.cs)

```powershell
& .\tools\godot.ps1 --headless --script res://world/weather/window_coast/BakeWindowShelf.cs
& .\tools\godot.ps1 --headless --script res://world/voyage/authoring/bake_window_shelf_collision.gd
& .\tools\godot.ps1 --headless --script res://world/island/window_station/bake_strandline.gd
& .\tools\godot.ps1 --headless --script res://world/weather/authoring/BakeCoastalBed.cs
& .\tools\godot.ps1 --headless --script res://world/weather/window_coast/verify_survey.gd
```

可见岩体和旧双岛海床的区块减面按位置焊接顶点，再逐档比较有方向的共边。跨材质或 UV 分割的顶点只要位置相同，仍视为同一条几何边。烘焙会跳过改变区块边界或引入异常共边的候选，海床还要求水平投影保持测绘表面的朝向。使用 `& .\tools\godot.ps1 --headless --script res://tests/IslandTerrainLodTest.gd` 检查已发布资源。[分块边界回归](../../tests/IslandTerrainLodTest.gd)

共用松树的远景网格复用近景树干和枝条，将每簇松针替换为保留风摆权重的四个三角形。修改树形后，通过 `--pine-lods` 重新烘焙远景网格。[树种烘焙](../../world/island/woodland/BakeSpecies.cs)

WATCH 的三棵松树在约 26 米外使用远景松针网格。重烘树形后用图形渲染器打包岸坡植被，保留灌木和草丛的实例变换。[WATCH 植被打包](../../world/island/window_habitat/pack_habitat.gd)

设备室和值班室各用一个烘焙网格绘制固定道具的阴影，按材质的正反面剔除规则分组。烘焙器列出参与合批的固定、不透明网格。调整这些模型的位置后，运行 `bake_room_shadows.gd` 更新阴影资源。[室内阴影烘焙](../../world/quarters/bake_room_shadows.gd)

旧双岛的桥板和绑绳按相邻桥跨分组，用刚性蒙皮提交。每块板保留原网格、木纹坐标和受载姿态，跨原点迁移时重置插值。其他使用逐板雨滴接收的场景沿用逐板节点。[桥板批次](../../world/island/rope_bridge/BridgeDeckVisuals.cs) · [几何与载荷回归](../../tests/BridgeDeckBatchTest.cs)

## 回归

地形、桥梁、室内位置和碰撞变动后按以下用例复测；共享纹理的烘焙与导入次序见[资源与版本控制](../project.md#资源与版本控制)，命令行格式见[构建与验证](../validation.md)。

| 改动 | 用例 |
| --- | --- |
| WATCH 钢桥、岩径、工位、潮洞和塔道 | 用 `'--' stations`、`'--' cave`、`'--' tower` 分别跑 [WatchWindowPatrol](../../tests/WatchWindowPatrol.cs)，实艇出港过桥并返泊跑 [WatchHarbourPassage](../../tests/WatchHarbourPassage.cs)。 |
| WATCH 岩体与大陆架 | [Wave3BPackagingTest](../../tests/Wave3BPackagingTest.cs) 验证岩体碰撞与生产依赖闭包。[WindowShelfLodTest](../../tests/WindowShelfLodTest.cs) 验证大陆架分块与碰撞。 |
| 旧站玄武岩源网格、木索桥、旧港与旧仪器 | [TerrainJoints](../../tests/TerrainJoints.cs) · [CrossingGeometry](../../tests/CrossingGeometry.cs) · [HarbourGeometry](../../tests/HarbourGeometry.cs) · [InstrumentGeometry](../../tests/InstrumentGeometry.cs) · [旧站接缝总览](../tasks/scene-joints.md) |
| 塔身和塔内建筑接缝 | [TowerEnvelope](../../tests/TowerEnvelope.cs) · [QuartersCollision](../../tests/QuartersCollision.cs) |
| 吊桥损伤、足印场与海岸接地细节 | [BridgeConditionSceneTest](../../tests/BridgeConditionSceneTest.cs) · [GroundTracksTest](../../tests/GroundTracksTest.cs) · [CoastalDetailTest](../../tests/CoastalDetailTest.cs) |
| WATCH 植被、流送与 LEGACY 浮标 | Forward+ 运行 [WindowHabitatTest](../../world/island/window_habitat/WindowHabitatTest.cs)，传入 `'--' res://world/island/window_station/window.glb` 检查生产岩面的植被与栖点。[Wave2DIslandStreamingTest](../../tests/Wave2DIslandStreamingTest.cs) 核对植被显隐与碰撞同步，以及 LEGACY 浮标海面绑定。 |
| 旧 WATCH、Kittiwake 生态与表面着色 | Forward+ 运行 [CoastalHabitatTest](../../tests/CoastalHabitatTest.cs) 检查动态植被和礁面材质，运行 [Wave2DIslandLightingTest](../../tests/Wave2DIslandLightingTest.cs) 检查烘焙宿主、足印索引和索具步进。 |
| 海鸥蒙皮接地、飞行与撤离 | [GullRigTest](../../tests/GullRigTest.cs) · [GullFlightTest](../../tests/GullFlightTest.cs) · [GullWingClearanceTest](../../tests/GullWingClearanceTest.cs) · [GullDeckPerchTest](../../tests/GullDeckPerchTest.cs) |
| 海况设备响应与近雷风暴设施 | [SeaEquipmentTest](../../tests/SeaEquipmentTest.cs) · [StormFixtureTest](../../tests/StormFixtureTest.cs) |

其余历史记录见[资产索引](../tasks/index/assets.md)。
