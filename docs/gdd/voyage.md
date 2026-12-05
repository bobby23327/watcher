# 群岛航行

[返回游戏设计文档](README.md) · [群岛航行专题](../guides/voyage.md)

## 北海区海图

北海区使用 16 × 16 公里海图。首次巡视在 WATCH，默认测向目的地是南方约 1.5 公里的 Kittiwake。玩家也可以切换 `LEGACY`，前往西南约 1.4 公里的旧双岛。驶近海图外缘的最后 40 米时，能量屏障逐渐显现，接触会激起局部涟漪。海图 X 向东、Z 向南，每处岛岸登记呼号、登岸点、航道进近点、测深和场景资源。[海图资源](../../world/voyage/north_reach.tres) · [海岸定义](../../world/voyage/VoyageCoastDefinition.cs) · [边界](../guides/voyage.md#海图边界)

| 岸区 | 海上识别 | 上岸后 |
| --- | --- | --- |
| WATCH | 穿空巨壁、峰顶 04 号灯塔与内港。 | 可登塔、过桥、巡检工位和经过潮洞。 |
| Kittiwake | 北岸码头、沙岸与信号瞭望站。 | 可停靠，从码头或西侧沙岸登陆，沿步道抵达信号站。 |
| LEGACY | 旧双岛轮廓和原有塔桥组合。 | 可沿玄武岩巡检路登塔、走悬索木桥或至副岛瞭望坪。 |

浮标沿两条以 WATCH 为起点的支线布设。出海口共用琥珀灯，Kittiwake 用绿灯单闪，LEGACY 用红灯双闪。雾钟提供方位参考，气笛立柱提示险边并用尾板示流。每条支线中段有一座轮胎浮筒。[航标和灯质](../guides/voyage.md#watch-航标网)

**验收场景**。从 WATCH 按测向仪指针出港，分别航抵两个目的地。进入岸外水域后再切回 WATCH，检查呼号、相对方位、近岸测深及上岸通路。[航线回归](../../tests/VoyagePatrol.cs) · [海图资源回归](../../world/voyage/authoring/VoyageContentTest.cs)

航线侧面可看见钻井平台和混凝土堡垒。平台提供可从艇上穿过的高处甲板，堡垒背浪侧可低速稳舵。外海还有断桥轴线、静态坝口及倾覆巨轮。礁区提供拱门、潮起潮落的浅脊、仪表干扰和周期喷发。灯质、雾钟和水面预警帮助玩家自主选择驶近、等待、退出或沿原航线继续。[北海区巨构与礁险](../guides/voyage.md#北海区巨构与礁险)

## 工作艇与驾驶台

`VoyageRuntime` 管理实体锚机和舵位。WATCH 开局时工作艇已在水中下锚。守望员沿码头梯下水，从工作艇尾部任一侧舷梯爬上甲板。右舷前甲板的锚机用红灯表示锚已下放，用绿灯表示锚已收回。既可在前甲板点按 `F` 收放锚，也可在驾驶位按住 `Tab` 点按驾驶台实体锚图标键遥控锚机，锚机会自行完成动作。下锚后船在当前位置停留，保留风浪造成的起伏和回旋。驾驶席用交互键入座，仪表台中央装有复古黄铜双轴万向节针式罗经，实时指向磁北并随海下黑礁、极光磁暴及后续剧情磁异常产生偏转、磁倾与高频微抖。驾驶时可按住 `Tab` 调出指针，点按驾驶台顶部的实体离舵键起身。[锚机](../../game/voyage/boat/anchor_windlass.tscn) · [船载罗盘](../../game/voyage/instruments/cabin/CabinCompass.cs) · [操作指南](../guides/voyage.md#玩法与航线概况)

**验收场景**。从 WATCH 码头下梯到水里，沿舷梯上船，核对点按后离开锚机范围时的动作、灯态和链条。起锚后回中转舵、倒车，低速到任意位置下锚并检查船体仍随浪运动。[正式交互回归](../../tests/WatchPlayerInteractionTest.cs) · [船艇回归](../../tests/SurveyBoatTest.cs)

轮胎浮筒作为近海定位参照。挠钩用于外海打捞。正式航行暂时停用磨损、检修和缠藻。浅水测深、锚泊和硬物碰撞继续约束航行。

## 船体、水线与航行反馈

艇体由 Jolt 刚体积分，浮力点读同一海面的高度和运动信息。海流改变对水速度，横风施加侧向力。加速抬首、船尾下沉，进滑行后逐步压平，深水平水无风满杆约达 12 m/s。船首拍浪将冲量传给船体、转速、视听和玻璃。海水越过舷缘后沿实际入口爬上甲板，退去时保留流水和湿痕。附加迎浪阻力、桨盘通气、舱底积水和临时熄火暂时停用。手动探照灯帮助在雨雾中辨读前方。[船体刚体](../../game/voyage/boat/SurveyBoat.cs) · [浮力](../../game/voyage/boat/BoatBuoyancy.cs) · [甲板进退水](../../game/voyage/boat/BoatDeckFlood.cs) · [尾迹](../../game/voyage/boat/BoatWake.cs)

**验收场景**。正向和斜向迎浪，分别在驾驶位、甲板和水中观察，检查操纵、壳线、进水和相机浸没是否与实际水面一致。[过浪与甲板承托](../../tests/SurveyBoatTest.WaterContact.cs) · [船壳水线](../../tests/VoyageHullWaterlineTest.cs) · [甲板进水图像](../../tests/BoatDeckFloodRender.cs)

## 海图流送与坐标

海图持有稳定坐标，`VoyageFrame` 在本地物理空间与海图地址之间转换。玩家离局部原点超过 1,024 米触发迁移。分区按当前及预测位置预读、分帧装配，近岸碰撞经过物理步后开放进入，远处由低成本代理维持岛形。离开后卸载场景节点并缓存部分近景资源。共享海面、波相、泡沫历史与船位在跨区和迁移后保持连续。[坐标框架](../../game/voyage/VoyageFrame.cs) · [分区流送](../../world/voyage/VoyageStreaming.cs) · [流送和缓存规则](../guides/voyage.md#流送缓存与原点迁移)

**验收场景**。折返航线、穿越原点迁移阈值并重新进港，检查地标代理、碰撞、局部测深、视觉水线和已留下的尾迹。[海面连续性回归](../../tests/VoyageSeaContinuity.cs) · [航线回放](../../tests/VoyageRouteReplay.cs)

## 存档续玩与回泊

WATCH 值班台可用打卡机手动保存并继续巡航，成功时扣除一张卡。暂停菜单或关窗免费保存当前位置并退出。暂停菜单可返回 WATCH 开局位置。锚泊航程使用新存档槽，记录人船位置和运动、工作艇锚状态和船况、设备、天气、调查和补给进度。续玩保留船体运动，油门从空挡开始。主档保存采用同目录原子替换，受保护版本保留原文件。[快照字段](../../game/voyage/persistence/VoyageSnapshot.cs) · [读写和备份](../../game/voyage/persistence/VoyageStorage.cs) · [航程存档规则](../guides/voyage.md#航程存档)

恢复须等落点区域碰撞就绪。原落点受阻时尝试返回 WATCH 开局位置，同步存档中的环境。该处也受阻时保留待恢复状态。主动返回 WATCH 可取消，受阻或超时可从原位置继续或重试。符合条件的外海驾驶档可先恢复操船，远景分批呈现。[落位与回泊](../../game/voyage/VoyageRuntime.Persistence.cs) · [外海续航](../../game/voyage/OffshoreVoyageOpening.cs)

**验收场景**。分别在岸上、驾驶中和锚泊时存读，覆盖损坏主档、旧岸迁移、阻挡落点、取消回泊和外海续航。[存档回归](../../tests/VoyageStorageRecoveryTest.cs) · [旧岸迁移回归](../../tests/WatchCoastMigrationTest.cs) · [外海续航回归](../../tests/WatchOffshoreResumeTest.cs)
