# 工作艇推进与船首拍浪

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 船体水动力 |
| 分支与起始提交 | `codex/boat-handling`，`61a02e6` |
| 可写范围 | 船体物理、发动机与拍浪声音、`SurveyBoatTest`、本记录 |
| 依赖 | 向航行层提供拍浪事件、系泊和传送状态及桨后白水输入 |
| 状态 | `已落地` |

## 目标与验收

保留双层海面采样和 Jolt 积分。船首浮力探针从离水转到入水、且相对接近速度达到门槛时，按有限时长施加有上限的拍浪力。左右同时落水时先合并接触点，避免凭采样顺序产生侧倾。统一拍浪事件携带水线位置、船向与强度，船体在接触点播放短促闷响。[浮力](../../game/voyage/boat/BoatBuoyancy.cs) · [拍浪](../../game/voyage/boat/BoatBowImpact.cs)

推进力经过低于质心的桨轴推力线，浅水限行与减速限制仍通过船体中心。浅水探针绕水平投影的质心计算，避免船只抬头时原点绕质心微移，越过刚刚求出的刹停边界。侧向水阻经低处力臂产生有限横摇，横风按船体相对风速施加独立倾侧力矩。这些力矩只在近处模拟，离船后沿用低频海况与漂移。桨盘露出后推进逐步减弱，发动机提高音调，重新吃水时恢复推进与白水。船尾局部白水的强度随带载油门变化。[推进控制](../../game/voyage/boat/BoatDrive.cs) · [力矩](../../game/voyage/boat/BoatHydrodynamicMoments.cs) · [桨盘状态](../../game/voyage/boat/BoatPropeller.cs)

## 交接记录

- 航行层每物理步读取 `WakeInput`。海图原点变化时桨盘引擎位置随刚体平移，真实重新放置时 `PlacementSerial` 递增并清除待消费输入。
- `BowSlam` 每次真实拍浪发布一次。其位置是船首浮力探针处的海面接触点，与船首包壳尖端略有偏移。
- `& .\tools\godot.ps1 --headless --editor --build-solutions --quit` 通过。使用 `& .\tools\godot.ps1 --headless --fixed-fps 60 --audio-driver Dummy --script res://tests/SurveyBoatTest.cs` 复跑通过。用例覆盖推进纵倾、单次拍浪、桨盘通气和回水、横风倾侧、放置与原点迁移，以及原有浮力、操船、碰撞、浅水和甲板行为。迎浪升沉延迟 0.060 秒，横浪横摇延迟 0.176 秒。
