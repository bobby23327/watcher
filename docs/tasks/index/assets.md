# 岛体与资产任务记录

当前操作见[岛体与资产](../../guides/assets.md)。返回[任务索引](../README.md)。

## 双岛、巡检线和近岸资产

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [WATCH 与 Kittiwake 地形天光遮蔽](../terrain-skylight.md) | 实施 | 已落地 | 共用离线遮蔽烘焙，确认潮洞渐暗、开阔坡面和航行原点迁移连续 |
| [WATCH 新双岛建模委托](../watch-model-commission.md) | 计划 | 参考计划 | 美术制作委托，按 20 个专业分发网页建模任务，附实尺总图、接口与穿模验收、Excel 收模登记 |
| [裂峰双岛与穿空巨壁](../twin-graybox-review.md) | 实施 | 已验收 | B 案入选，完成峰顶灯塔、海蚀岩窗和贴岩登顶路的实机对照、测绘与通行验收。现行 [WATCH 生产布局](../../../world/island/window_station/window_layout.json) 用 [WatchWindowPatrol](../../../tests/WatchWindowPatrol.cs) 验证路线，用 [Wave3BPackagingTest](../../../tests/Wave3BPackagingTest.cs) 验证碰撞和打包依赖 |
| [04 号灯塔整岛集成](../island-survey.md) | 集成 | 已验收 | 旧站整岛集成统一世界坐标与 `WatchStation` 装配，完成当时的 `StationSmoke` 14 机位与登塔冒烟 |
| [双岛小区扩展与旧双岛航区](../twin-island-expansion.md) | 实施 | 已落地 | 穿空巨壁之前的 WATCH 扩展八处小区，原双岛作为可靠泊航区保留 |
| [双岛与近岸探索](../coastal-survey.md) | 集成 | 已验收 | 旧站线路串联主岛石阶、木索桥、副岛瞭望台与南岸潜水登岸，`CoastalTraversal` 通过 |
| [玄武岩岛体与巡检石阶](../basalt.md) | 实施 | 已落地 | 旧站源网格 `island.tscn` 的玄武岩地形、5 条巡检石阶及 `island_walkable` 碰撞分组 |
| [双岛玄武岩地形与登岸路线](../coastal-relief.md) | 实施 | 已落地 | 旧站源网格由 `CoastalLayout.cs` 生成主岛山脊鞍部、副岛岩齿与约 163 m 登岸路线 |
| [南岸贝砂滩与双岛海床](../coastal-shelf.md) | 实施 | 已落地 | 旧站 `littoral.tscn` 的 360×360 m 海床、崩积岩、滩砾与海带碰撞网格及水深校验 |
| [海岸实体细节与接地过渡](../coastal-details.md) | 实施 | 已落地 | `CoastalDetails` 按用途组生成木桩附着、钢构焊道、碎砾与墙脚湿痕并支持烘焙 |
| [海岸草甸与风剪松](../coastal-woodland.md) | 实施 | 已落地 | 旧站 `woodland.tscn` 按岩面落地布置草甸与风剪松，接收站点实风摆动 |

## 建筑、设备与桥梁

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [04 号灯塔建筑与光学装置](../tower.md) | 实施 | 已落地 | `lighthouse.tscn` 塔壳、三道铁箍、灯室、旋转主灯与聚光扫射 |
| [灯塔三层室内](../quarters.md) | 实施 | 已落地 | `quarters.tscn` 三层室内（0/5/12 m）、178 点螺旋梯碰撞与导览机位锚点 |
| [北崖听音站与东岩标定针塔](../instruments.md) | 实施 | 已落地 | 旧站 `world/instruments/instruments.tscn` 的听音碗、气象掩体与标定针塔，响应黄昏、暴雨及异象 |
| [西悬臂与南岸供给设施](../harbour.md) | 实施 | 已落地 | 旧港口 `world/harbour/harbour.tscn` 的悬臂绞盘、警戒浮标、柴油站、残破码头与系泊交互锚点 |
| [西南裂隙木索桥](../coastal-bridge.md) | 实施 | 已落地 | 旧站木桥跨度 23.35 m，随风横摆与角色踩踏下沉，三种天气下共走 1,096 步，脚底全程有支撑 |
| [悬索桥木板与麻绳受力声](../coastal-bridge-audio.md) | 实施 | 已落地 | 离线合成旧木桥的木板与麻绳受力 WAV，在桥上实际触发位置验证左右声道声像 |
| [吊桥损伤配置](../bridge-condition-profile.md) | 实施 | 已落地 | 旧木桥使用 `coastal_bridge_condition.tres` 配置断绳与旧化木板，统一驱动碰撞与视觉 |

## 接缝与通行

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [双岛模型接缝与碰撞](../scene-joints.md) | 集成 | 已验收 | 旧站整合 0.24 m 胶囊通行检查，清理门框横链、灯室檐衬、草坡重复立面等接缝问题 |
| [灯塔围护、门廊与灯室接缝](../joint-tower.md) | 验证 | 已验收 | `TowerEnvelope` 核验塔墙、门梃、玻璃、栏杆与外廊闭合及空隙 |
| [灯塔室内接缝与通行](../joint-quarters.md) | 验证 | 已验收 | `QuartersCollision` 连续验证进门、二楼工作台、窄梯、灯室与外廊上下通行 |
| [北崖与东岩设施接点复核](../joint-instruments.md) | 验证 | 已验收 | 旧站设施补全短钢坡板，验证 `InstrumentGeometry` 232 项与 `TerrainPatrol` 310.6 m 路线 |
| [南码头承托、西桥锚座与海中设施碰撞](../joint-harbour.md) | 验证 | 已验收 | `HarbourGeometry` 核查旧港口仓货、桥头锚座与栈桥梁桩碰撞，并定位共享纹理并行导入问题 |
| [悬索桥与近岸海床接触](../joint-crossing.md) | 验证 | 已验收 | `CrossingGeometry` 对照旧木桥在不同风况下的桥板缝、扶索、断绳桩脚与岩块埋深 |
| [双岛岩隙、踏步与门廊通行接缝](../joint-terrain.md) | 验证 | 已验收 | 更新旧站源网格的南线绕行与开槽保留逻辑，用 `TerrainJoints` 检查通行与门廊衔接 |
