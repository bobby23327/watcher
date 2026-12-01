# 巡视与交互

[返回游戏设计文档](README.md) · [巡视与站点专题](../guides/runtime.md)

## 第一人称移动与视点

普通巡视包含步行、快走、蹲伏、小跳和攀梯。楼梯、门槛、扶手和梯档的尺度决定能否自然通过。入水从脚底浸深和承托状况判断，跨过浪谷仍可保持游泳状态。回到浅滩后，有地面承托且浸深降到恢复阈值才切回步行。游泳支持快游、下潜和上浮。驾艇时由座椅跟随船姿，离座恢复步行视点。镜头遮去第一人称里会挡住视线的头部和帽檐，观察镜头可以看到完整角色。[移动与玩家场景](../../game/player.tscn) · [控制器](../../game/locomotion/SurveyWalker.cs) · [陆水切换规则](../../architecture/Watcher.Domain/Locomotion/WaterMovement.cs)

**验收场景**。走木泊道、上楼和下梯，游过深水浪谷后从浅滩上岸，再从船尾梯回甲板。其间检查眼位、输入和碰撞承托连续。[移动回归](../../tests/PatrolLocomotionTest.cs) · [沿岸通行](../../tests/CoastalTraversal.cs)

## 接触和脚步

玩家从实际物理碰撞取得形状、承托面和落脚点。脚步声读取地面材质，软岸可留下足印，涉水产生扰动。可变形跨度接收实际桥板上的角色载荷，船的甲板也可在起伏时持续承托站立角色。对玩家来说，脚下的木、岩、浅水和摇动结构有可辨认的触地反馈。[接触接口](../../game/PlayerContact.cs) · [地表类别](../../world/interaction/GroundSurface.cs) · [足印](../../world/island/tracks/GroundTracks.cs) · [涉水表现](../guides/storm-effects.md#水线湿膜与玩家风暴镜头)

**验收场景**。在泊道、湿砂、浅水和旧桥依次落脚，确认接收对象、声音和脚印或水纹与实际接触面一致。[接触回归](../../tests/PlayerContactTest.cs) · [足印回归](../../tests/GroundTracksTest.cs)

## 目标选择与输入交接

玩家看到交互提示后按 `E`，由物理步复核提示对应的目标。附近有多个目标时，面向和可触达范围参与选择。登船和入座各需要一次新按键。推门、举镜和抓工位旋钮有独立的开始、持续和释放时机。菜单、调试、入水或失去可操作状态会结束相应的动作。手持望远镜由持镜一侧的使用键举起。[交互选择](../../game/PatrolInteraction.cs) · [手部与设备接触](../../game/PatrolPlayer.HandContacts.cs) · [操作指引](../guides/runtime.md#玩家交互)

**验收场景**。在船舷、风门和工位附近反复切换面向，按住交互键打开再退出菜单，核对目标、提示和动作均按当前条件更新。[输入回归](../../tests/WatchPlayerInteractionTest.cs)

## 守望员身体与手持装备

正常巡走时，承重脚跟随地面，松开移动键后收步站稳。站定后按住对讲机使用键，角色举到嘴侧发话，松手后放低并聆听。不同手持组合沿用各自的握点和原有道具实例。[手持操作](../guides/runtime.md#手持物品)

左右手可持不同物品并独立使用。开局左手海事对讲机，右手防风灯，胸前左钩有钥匙环。对讲机按住时有拇指压键和发射指示，防风灯点按切换。常备装备可换手或收回原配挂具，步行还可进入胸前挂钩查看模式，在空手、空钩或两侧有物品时分别取、挂或交换。实际交接在手到挂点后发生，灯的开关状态随原实例保留。入水时收纳常备装备，出水恢复此前持物偏好。[手槽](../../game/keeper/KeeperHands.cs) · [挂钩](../../game/keeper/KeeperHands.Hooks.cs) · [道具和握点](../../game/keeper/items/HeldItemRigProfile.cs) · [挂钩操作](../guides/runtime.md#胸前挂钩)

步行摆臂和蹲伏由身体姿态驱动，攀爬按梯档交替伸手，游泳使用统一的蛙泳动作族。握柄、按键、支撑和取挂由可定位的道具接触点驱动。驾驶、工位、游泳、攀爬和风雨动作依据当前状态分配手部。新装备通过 `HandheldItem`、握姿配置和挂点接入，新动作通过 `IKeeperHandAction` 注册世界空间掌心目标。[手部动作接口](../../game/keeper/KeeperHandActions.cs) · [物品基类](../../game/keeper/items/HandheldItem.cs) · [持物制作说明](../guides/runtime.md#手持物品)

**验收场景**。开灯后换手、收取与交接，提前松键取消挂钩动作，游泳后上岸，再坐回驾驶位。核对物品实例、灯态、掌心落点和按键可达性。[装备回归](../../tests/KeeperEquipmentTest.cs) · [挂钩回归](../../tests/KeeperChestHooksTest.cs) · [设备握持回归](../../tests/KeeperDeviceControlsTest.cs)

## 风暴交互与观察

迎风降低地面行进效率，侧风可使路线偏移。迎风暴雨时可能抬袖遮面，风或倾斜甲板使空手就近寻找墙栏支撑。灯塔南门有风压，玩家需扶住手轮把门推到可通过的位置，半程松手可回拍。岩檐和室内让玩家通过风、雨和声的变化辨认遮蔽。[风暴角色反馈](../../game/storm/PatrolStorm.cs) · [风压推门](../../game/storm_interaction/PatrolStormInteraction.cs) · [环境反馈](presentation.md#风雨湿面与飞沫)

**验收场景**。从风口转入遮蔽再走回外部，对比顶风移动和声场。试推门半程松手、再推至通过，检查举镜操作在姿态或菜单切换后释放。[风暴巡视回归](../../tests/PatrolStormTest.cs) · [风暴交互记录](../tasks/storm-interaction.md)

## 暂停与设置

`Main` 管理巡视、暂停、失焦、设置和值班簿。暂停时冻结角色、艇、环境和设备计时，玩家透过动态海墨的边缘看到自己刚才的视角。设置的窗内是独立的灯塔观测机位，参数改动触发重绘。巡视和驾驶的空闲状态不显示常驻提示，真实聚焦与主动操作时才显示微提示。Debug 控制台可以临时打开继续演化的世界，关闭后回到暂停。[会话](../../game/Main.cs) · [暂停和设置](../guides/runtime.md#正式暂停与安全回泊) · [画质与显示](../rendering.md#画质设置)

04 台值班室的接收机可收听 Station No. 7 的例行通联。信号波动改变静电和黄铜针的表现，播放内容完整。玩家确认记录后短暂看到海墨批注，之后可从暂停值班簿主动打开记录与专题油画。值班簿随当前航程保存。[值班簿](../../game/ui/story/WatchLogbook.cs)

**验收场景**。在驾驶时暂停并调画质，检查环境与推进冻结、预览可响应。关闭设置回到菜单，继续后按原船速和倍率推进。[设置回归](../../tests/PatrolSettingsTest.cs) · [控制台回归](../../tests/RuntimeDebugConsoleTest.cs)
