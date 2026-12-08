# 站点与关卡

[返回游戏设计文档](README.md) · [岛体与资产专题](../guides/assets.md) · [WATCH 实机走查](../tasks/twin-graybox-review.md)

## WATCH 双岛路线

穿空巨壁用一个岩窗、两岸落差和峰顶灯塔建立方位感。内港木泊道是首次落脚点，也是步巡与航行的交汇点。右线绕到高峰背坡，经裸岩步道和塔内楼梯进入灯室。左线沿西岸和港务设施，经跨峡钢桥连接观测岛，再从外侧岩岸下到潮洞。艇可沿峡道驶出内港，从海上回望同一岩窗、桥身和灯塔。[正式地形场景](../../world/island/window_station/window_island.tscn) · [海上轮廓与路线记录](../tasks/twin-graybox-review.md)

| 地点 | 设计用途 | 玩家读取的线索 |
| --- | --- | --- |
| 内港木泊道和峡道 | 起点、登船、系泊、回到安全区域。 | 近身护舷、栈桥边缘、灯塔和桥形成的方向参照。 |
| 背坡登塔道 | 让塔从海面远标变成可以步行到达的建筑。 | 路面沿岩形折返，陡处用凿阶和短扶手标明。 |
| 跨峡钢桥与观测岛 | 连接工位，提供海峡和天气的观察点。 | 桥头、扶手和支撑结构明确步行线，水道保持可通航。 |
| 潮洞入口与避潮岩台 | 同一低位通道随潮位改变通行方式，洞内高位面可停留。 | 洞口门槛、水面与岩台的高差，洞内外天光差提示空间变化。 |

**验收场景**。从内港出发分别走过钢桥和五处工位、低潮洞口和高潮避潮台、背坡塔道和塔内楼梯。运行 `WatchWindowPatrol` 时分别传入 `'--' stations`、`'--' cave`、`'--' tower`。工作艇出港过桥并返泊用 `WatchHarbourPassage` 验证。[正式巡视走查](../../tests/WatchWindowPatrol.cs) · [港口航道回归](../../tests/WatchHarbourPassage.cs)

## 灯塔与值守室内

04 号灯塔同时承担远海定位和近场值守场所的职责。玩家进入检修室、值班台所在楼层和菲涅耳灯室，可看到楼层、楼梯、灯器与维修空间的关系。塔内钟表读剧情时钟。开场时灯室随塔身装配，实体主灯与远海航标共用供电、滤色、转速和相位状态。[灯塔场景](../../world/lighthouse/lighthouse.tscn) · [三层塔内设施](../tasks/quarters.md) · [航标与实体灯室](presentation.md#灯塔光学与局部照明)

**验收场景**。从海上看清塔尖与扫光，沿塔道进屋上到灯室，确认几何通行与室内外视觉衔接。切换供电或滤色后，近远表现随同一状态变化。[塔身包络](../../tests/TowerEnvelope.cs) · [室内碰撞](../../tests/QuartersCollision.cs)

## 港口与观测工位

木泊道、缆点、船梯、机房和浮标钟提供可辨认的海事作业空间。工位距离、面向和可操作侧决定是否出现操作提示。可以点按检测，或握住手轮、拨杆和旋钮拖过卡点。正式 WATCH 的五处工位由 `world/island/window_facilities/` 下的港口与仪器场景装配。[WATCH 港口](../../world/island/window_facilities/harbour.tscn) · [WATCH 仪器](../../world/island/window_facilities/instruments.tscn) · [工位行为](../../world/island/window_facilities/FacilityBench.cs)

| 工位 | 装配场景与 `fixture_id` | 现有反馈 |
| --- | --- | --- |
| 柴油机 | `harbour.tscn` · `diesel_engine` | 试验灯亮起，显示油压正常。 |
| 测深线 | `harbour.tscn` · `hydrophone_winch` | 探头收浅与放深交替显示，机构形态随之改变。 |
| 声学镜 | `instruments.tscn` · `acoustic_probe` | 在两个俯角之间调整，读数显示当前角度。 |
| 标定针塔 | `instruments.tscn` · `mast_power` | 推进陀螺校准并显示脉冲提示。 |
| 记录仪 | `instruments.tscn` · `oscilloscope` | 短时增强指示灯，报告记录轨迹正常。 |

站点用唯一的 `fixture_id` 查设备。标定针塔场景还单独登记 `gyroscope`。更换模型须保留屏幕提示涉及的可操作侧、接触点和净空。外部玩法可以通过公开的设备或环境接口扩展联动。[标定针塔场景](../../world/instruments/calibration_needle.tscn) · [设备索引和读数](../guides/runtime.md#设备索引与位置约定)

**验收场景**。沿观测路线依次操作五处工位，在背面、超距和菜单打断情况下重复尝试。核对手部接触、卡点和各设备反馈。[工位手控回归](../../tests/KeeperDeviceControlsTest.cs) · [工位与登船交互回归](../../tests/WatchPlayerInteractionTest.cs)

## 地形、桥梁与接地结构

WATCH 从生产布局生成岩窗、潮洞、基坪、跨峡钢桥和折返岩路。可见岩面、物理碰撞和测绘从同一套地形几何派生。经过桥头、踏步、栏杆转角与岸线时应有连续承托。LEGACY 保留旧玄武岩地形与悬索木桥，木桥可根据受风和实际脚底载荷变形及发声。近处的岩缝碎砾、木桩附着、钢构焊道和墙基湿痕表明设施怎样接上地形。[WATCH 生产布局](../../world/island/window_station/window_layout.json) · [旧悬索木桥](../../world/island/rope_bridge/CoastalRopeBridge.cs) · [接地装饰](../../world/coastal_detail/CoastalDetails.cs) · [编辑入口](../guides/assets.md#组件与编辑入口)

**验收场景**。用 `WatchWindowPatrol` 实走 WATCH 桥头和岩径，用 `WatchHarbourPassage` 检查艇过桥与靠泊。岩面变更后复核岸线测深、风障、路线和潮洞遮蔽数据。旧玄武岩源网格的踏步和承托用 `TerrainJoints`，旧悬索木桥的承重和接缝用 `CrossingGeometry`。[WATCH 正式路线回归](../guides/assets.md#回归) · [旧站地形接缝](../../tests/TerrainJoints.cs) · [旧木桥回归](../../tests/CrossingGeometry.cs) · [地形天光](../../tests/TerrainSkylightRender.cs)

## 岸线生态与环境动作

盐渍、植被、海藻与贝壳沿日常潮区、迎浪面、避风带和通行磨损分布。WATCH 的岸线生态烘焙根据测深、地形、风障和路线生成表面场，岸坡植被由生产布局和岩体另行烘焙并随分区装配。草木、绳索和布带在运行时表现当地风。银鸥沿崖或塔滑翔并检查栖位净空，近场玩家可引起注视或惊飞。生态为海岸提供尺度和风向线索。[表面与植被烘焙](../guides/assets.md#watch-测绘与生态烘焙) · [WATCH 岸坡植被](../../world/island/window_habitat/) · [海鸥](../guides/assets.md#海鸥飞行与表现)

**验收场景**。由港口走至风口、潮线和观测岛，查看植被与湿面分带以及银鸥的栖息、离栖和避障。用 `WindowHabitatTest` 传入 `'--' res://world/island/window_station/window.glb` 校验生产岩面上的植被及栖点，用 `Wave2DIslandStreamingTest` 核对装配后可见与碰撞的同步。旧 WATCH 和 Kittiwake 的动态生态继续用 `CoastalHabitatTest`。[WATCH 植被回归](../../world/island/window_habitat/WindowHabitatTest.cs) · [岛体流送回归](../../tests/Wave2DIslandStreamingTest.cs) · [旧站与 Kittiwake 生态回归](../../tests/CoastalHabitatTest.cs) · [银鸥回归](../../tests/GullFlightTest.cs)
