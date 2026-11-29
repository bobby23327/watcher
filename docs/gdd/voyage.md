# 群岛航行

[返回游戏设计文档](README.md) · [群岛航行专题](../guides/voyage.md)

## 北海区海图

北海区使用 16 × 16 公里海图。首次巡视在 WATCH，默认测向目的地是南方约 1.5 公里的 Kittiwake。玩家也可以切换 `LEGACY`，前往西南约 1.4 公里的旧双岛。驶近海图外缘时能看到边界屏障。海图 X 向东、Z 向南，每处岛岸登记呼号、登陆点、泊位、测深和场景资源。[海图资源](../../world/voyage/north_reach.tres) · [海岸定义](../../world/voyage/VoyageCoastDefinition.cs) · [边界](../../game/voyage/VoyageBoundary.cs)

| 岸区 | 海上识别 | 上岸后 |
| --- | --- | --- |
| WATCH | 穿空巨壁、峰顶 04 号灯塔与内港。 | 可登塔、过桥、巡检工位和经过潮洞。 |
| Kittiwake | 北岸码头、沙岸与信号瞭望站。 | 可停靠，从码头或西侧沙岸登陆，沿步道抵达信号站。 |
| LEGACY | 旧双岛轮廓和原有塔桥组合。 | 可沿玄武岩巡检路登塔、走悬索木桥或至副岛瞭望坪。 |

浮标沿两条以 WATCH 为起点的支线布设。出海口共用琥珀灯，Kittiwake 用绿灯单闪，LEGACY 用红灯双闪。雾钟提供方位参考，气笛立柱提示险边并用尾板示流。每条支线中段有一座轮胎系泊筒。[航标和灯质](../guides/voyage.md#watch-航标网)

**验收场景**。从 WATCH 按测向仪指针出港，分别航抵两个目的地。靠泊后再切回 WATCH，检查呼号、相对方位、近岸测深及上岸通路。[航线回归](../../tests/VoyagePatrol.cs) · [海图资源回归](../../world/voyage/authoring/VoyageContentTest.cs)

航线侧面可看见钻井平台和混凝土堡垒。平台提供可从艇上穿过的高处甲板，堡垒背浪侧可低速稳舵。外海还有断桥轴线、静态坝口及倾覆巨轮。礁区提供拱门、潮起潮落的浅脊、仪表干扰和周期喷发。灯质、雾钟和水面预警帮助玩家自主选择驶近、等待、退出或沿原航线继续。[北海区巨构与礁险](../guides/voyage.md#北海区巨构与礁险)

## 工作艇与驾驶台

`VoyageRuntime` 管理登船、入座、离座、解缆、系缆和锚。玩家可以在甲板走动或入水后从船尾两侧任一舷梯返回。驾驶位接受推进、倒车、转舵及手部拖动操作。驾驶台有实体方向盘与油门，测向指针读取目标岛相对船首的方向。按住空格进入仪表模式，通过三枚实体键切换远光、读取潮位修正水深、切换测向目标。选择仪表时不施加推进，船仍保留惯性和随浪起伏。[交互](../../game/voyage/VoyageRuntime.Interaction.cs) · [驾驶台](../../game/voyage/instruments/HelmPanel.cs) · [测向仪](../../game/voyage/instruments/IslandBearingReceiver.cs)

**验收场景**。从岸上分两次操作登船和入座，解缆推进、回中转舵、倒车、下锚、起锚和再系缆。核对仪表期间推进、离座后灯态及落水再登船。[驾驶台回归](../../tests/KeeperDeviceControlsTest.cs) · [船艇回归](../../tests/SurveyBoatTest.cs)

遇到轮胎筒时，玩家低速靠近，在前甲板实际用挠钩勾住顶环。接合后船首受缆绳约束，仍随浪起伏和有限回转。临时系泊可以存读，回泊仍以最近的岛屿泊位为准。[挠钩系泊回归](../../tests/BuoyMooringTest.cs)

## 船体、水线与航行反馈

艇体由 Jolt 刚体积分，浮力点读同一海面的高度和运动信息。船会随浪升沉、横摇和纵倾，系缆主要约束水平移动和偏航。桨盘出水会减小推进并抬高发动机音调，船首拍浪同时作用到船身、声音和水花。不同速度下的船尾残泡会留在水面。海水越过舷缘后沿实际入口爬上甲板，退去时保留流水和湿痕，甲板仍可承托脚下。船灯提供夜航标识，手动远光帮助在雨雾里辨读前方。[船体刚体](../../game/voyage/boat/SurveyBoat.cs) · [浮力](../../game/voyage/boat/BoatBuoyancy.cs) · [甲板进退水](../../game/voyage/boat/BoatDeckFlood.cs) · [尾迹](../../game/voyage/boat/BoatWake.cs)

**验收场景**。正向和斜向迎浪，分别在驾驶位、甲板和水中观察，检查操纵、壳线、进水和相机浸没是否与实际水面一致。[过浪与甲板承托](../../tests/SurveyBoatTest.WaterContact.cs) · [船壳水线](../../tests/VoyageHullWaterlineTest.cs) · [甲板进水图像](../../tests/BoatDeckFloodRender.cs)

## 海图流送与坐标

海图持有稳定坐标，`VoyageFrame` 在本地物理空间与海图地址之间转换。玩家离局部原点超过 1,024 米触发迁移。分区按当前及预测位置预读、分帧装配，近岸碰撞经过物理步后开放进入，远处由低成本代理维持岛形。离开后卸载场景节点并缓存部分近景资源。共享海面、波相、泡沫历史与船位在跨区和迁移后保持连续。[坐标框架](../../game/voyage/VoyageFrame.cs) · [分区流送](../../world/voyage/VoyageStreaming.cs) · [流送和缓存规则](../guides/voyage.md#流送缓存与原点迁移)

**验收场景**。折返航线、穿越原点迁移阈值并重新进港，检查地标代理、碰撞、局部测深、视觉水线和已留下的尾迹。[海面连续性回归](../../tests/VoyageSeaContinuity.cs) · [航线回放](../../tests/VoyageRouteReplay.cs)

## 存档续玩与回泊

暂停可以保存或确认返回最近系缆的安全泊位，关闭窗口时按会话状态处理保存。航程快照记录人船海图位置和运动、驾驶状态、系泊或锚状态、安全泊位、天气预设、模拟岛时、环境秒、浪钟、可选的已提交剧情时间与活动云墙。存档读取依次校验主档与备份，适用时迁移旧版 WATCH 海岸落点。主档保存采用同目录原子替换，受保护版本保留原文件。[快照字段](../../game/voyage/persistence/VoyageSnapshot.cs) · [读写和备份](../../game/voyage/persistence/VoyageStorage.cs) · [航程存档规则](../guides/voyage.md#航程存档)

恢复须等落点区域碰撞就绪。原落点受阻时尝试安全泊位，同步存档中的环境。安全泊位也受阻时保留待恢复状态。主动回泊可取消，受阻或超时会提示原因并允许从原位置继续或重试。符合条件的外海驾驶档可先恢复操船，远景分批呈现。[落位与回泊](../../game/voyage/VoyageRuntime.Persistence.cs) · [外海续航](../../game/voyage/OffshoreVoyageOpening.cs)

**验收场景**。分别在岸上、驾驶中和靠泊时存读，覆盖损坏主档、旧岸迁移、阻挡落点、取消回泊和外海续航。[存档回归](../../tests/VoyageStorageRecoveryTest.cs) · [旧岸迁移回归](../../tests/WatchCoastMigrationTest.cs) · [外海续航回归](../../tests/WatchOffshoreResumeTest.cs)
