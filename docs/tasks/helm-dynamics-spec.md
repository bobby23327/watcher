# 工作艇船舵力学设计规格书

| 项目 | 约定 |
| --- | --- |
| 状态 | 设计定稿，待实现与实船验收 |
| 适用入口 | 正式群岛航行的 `VoyageRuntime → SurveyBoat.StepHelm → BoatHelm` |
| 交付范围 | 架构、接口、数学模型、默认参数和验收门槛 |
| 后续实现边界 | 领域内核及测试、现有船控和表现适配、相关正式回归与专题指南 |

## 目标与首版行为

玩家通过力矩转动单侧 **108°** 的舵轮。舵轮有惯性、阻尼和轻微发力脉冲，传动虚位与舵叶滞后使转船需要预判。水压随对水纵向速度的平方增强，向中位反打时提供省力辅助。波浪可短暂推舵，轮盘的双频微抖只进入表现层。

键盘和手柄提供施力轴。鼠标保持抓舵拖动目标角的交互，抓取瞬间以当前逻辑轮位为目标。近乎静止时松手，轮盘停在松手时的逻辑角。航行中松手，轮盘自行回正。满速松手时，轮盘反向过冲最多 **0.06（6.48°）**，实际舵叶反向过冲最多 **0.04（满舵行程的 4%）**。两者须在 **2.60 s** 内进入中位容差并保持至少 **0.50 s**，测量条件见[满速松手与转向响应](#满速松手与转向响应)。

## 所有权与接口

`Watcher.Domain` 提供可变值类型 `HelmDynamics` 以及只读值类型 `HelmInput`、`HelmSettings`。每艘工作艇的 `BoatHelm` 持有一个内核实例，沿用现有固定步更新顺序。一个物理步至多求解一次，直接更新所有者持有的实例。内核的配置、状态和输出由 `float` 与 `bool` 组成。传动咬合侧用标量 `−1`、`0`、`+1` 表示，`0` 表示尚未接合。成功路径保持 O(1) 时间、O(1) 空间和每步 0 B 托管分配。

| 接口 | 契约 |
| --- | --- |
| `CreateDefault()` | 创建使用本规格默认参数且处于中位的实例。 |
| `Create(in HelmSettings settings)` | 校验参数组合并创建实例。Godot 导出字段由适配层在绑定或显式应用调参时复制为值类型配置。 |
| `Step(in HelmInput input) → bool` | 返回 `true` 表示推进一步，当前输出可消费。有限 `Dt ≤ 1e−5 s` 返回 `false`，全部状态保持原样，适配层跳过本步输出与事件派发。 |
| `Reset(float initialAngle = 0)` | 在保留配置的前提下重置到给定轮角与舵角。轮速、相位、脉冲输出和咬合侧归零，传动初值为 `(1 − SlackHalfWidth) × initialAngle`，低速留位状态和横摇历史解除。轮盘表现立即对齐初始角。 |
| `ResetRollSample()` | 仅清除横摇差分基准。下一有效步以当前读数为基准，抢舵输出为零。 |

非法配置、未初始化实例和非有限输入立即抛出具体异常。`Reset` 初始角及输入字段越界时立即报错。每步先验证输入，再决定是否推进。`Dt` 使用秒，有限的非正值按上述空步契约处理。内核依赖常量和 `System.MathF` 等标准标量运算。同一运行环境、相同配置、初态和输入序列应得到相同输出。

| 输入 | 范围与来源 |
| --- | --- |
| `Dt` | 物理步长，也是相邻横摇读数的采样时间间隔。积分步长单独限幅。 |
| `SteerInput` | `[-1, 1]`，正值沿用现有 `BoatDrive.YawRate` 的右舵约定。有效阈值为 `abs(SteerInput) > 0.01`。 |
| `HasWheelTarget`、`WheelTarget` | `bool` 与 `[-1, 1]`。手柄或键盘轴超过阈值时临时取得优先权。抓舵未释放时保留鼠标目标，轴回到死区后继续追随该目标。无目标时，适配层将 `WheelTarget` 置零。 |
| `SpeedNorm` | `[0, 1]`。使用最近一次有效的带符号纵向对水速度 `AheadThroughWaterSpeed`，取绝对值再除以 `BoatDrive.CruiseMetersPerSecond`（当前 `12 m/s`）并钳位。倒车仍有相应的水压，偏航方向继续由船体使用带符号速度决定。锚泊、系泊或强制驻位按零速处理。 |
| `SeaState` | `[0, 1]`。复用已计算的 `Ocean.WaveRmsMeters`，按 `Clamp01((rms − 0.30 m) / (1.40 m − 0.30 m))` 映射。读数为现有海况包络，局部浪击由实际船体横摇体现。 |
| `Tension` | `[0, 1]`。仅在驾驶、允许操作且 `VitalityEnabled` 时读取 `Vitals.Tension.Current.Level`，其余工况为 `0`。 |
| `HullRollVel` | `rad/s`。刚体角速度在船体正交化的局部 `+Z` 上的有符号投影。适配层沿用既有朝向，其抢舵符号在方程中取反。 |

| 输出 | 范围与消费者 |
| --- | --- |
| `WheelAngle`、`WheelVelocity` | 逻辑轮角 `[-1, 1]` 与归一化行程每秒。抓舵取逻辑角，轮速供验收。 |
| `RudderAngle` | `[-1, 1]`，从本步传动目标滞后得到，作为正式船控向船体偏航传递的舵量。 |
| `WheelVisualDeg`、`VisualJitterDeg` | 轮盘显示角与纯视觉角差，单位为度。默认最大绝对显示角为 `112°`。 |
| `SteerDemand`、`Effort01` | 有符号施力需求 `[-1, 1]` 与发力强度 `[0, 1]`，供镜头及音频适配。全幅轴输入从中位启动的首个有效步，`Effort01 ≥ 0.25`。 |
| `KickImpulse01`、`SlackClunk01` | `[0, 1]`。前者是当前步的抢舵力矩强度，后者仅在换向咬合的当步产生。冷却和派发由适配层管理。 |

## 固定步力学模型

以下按固定顺序求值。`Clamp01` 表示钳位至 `[0, 1]`。`SmoothStep(a, b, x)` 表示按阈值 `a` 至 `b` 归一化、钳位后使用 `t²(3 − 2t)`。

1. **采样与留位判断。** 取 `h = min(Dt, 0.05 s)`。首个有效横摇样本将角加速度置零。此后用相邻角速度差除以原始 `Dt`，随后更新样本。若适配层明确跳过了一个采样区间，恢复前调用 `ResetRollSample()`。对水速度 `≤ 0.28 m/s` 进入留位区，`≥ 0.36 m/s` 退出，中间保留前态。归一化阈值按同一航速基准折算。
2. **指令与发力。** 当前轮角为 `W`，`s = SpeedNorm`，恢复刚度 `K = BaseReturnStiffness + s² × WaterResistance`。轴施力模式直接用死区后的轴值作为 `SteerDemand`，也用其判断施力方向。鼠标目标模式取误差 `e = WheelTarget − W`，请求力矩 `Trequest = K × W + MouseTargetStiffness × e`，并设 `SteerDemand = Clamp(Trequest / PlayerStrength, −1, 1)`。第一项抵消目标角处的稳态水压，防止鼠标停止时轮盘继续跑向止挡。有效方向幅度超过 `0.01` 时推进发力相位，轴模式用轴值，鼠标模式用误差。相位以 `2π` 回绕，角频率 `4.5 + 2.5 × Tension rad/s`，脉冲 `0.90 + 0.10 × sin(phase)`。力矩容量 `C = PlayerStrength × pulse`，向中位施力时乘 `RescueAssistMultiplier`，轴模式按 `SteerInput × W < 0` 判断，鼠标模式按 `e × W < 0` 判断。有效轴的驱动力矩为 `SteerInput × C`，鼠标力矩为 `Clamp(Trequest, −C, C)`，松手时为零。
3. **恢复力矩。** `Twater = −K × W`。轮侧恢复刚度始终指向轮盘中位。滞后的 `RudderAngle` 独立送给船体，换向过程中即使轮盘与舵叶异号，恢复力矩方向也按轮盘确定。
4. **抢舵。** 对横摇角加速度 `a`，取 `x = max(0, abs(a) − RollAccelDeadzone)`，软死区结果 `filtered = sign(a) × x × SmoothStep(0, RollAccelDeadzone, x)`。`Tkick = Clamp(−filtered × KickGain × (0.25 + SeaState) × (0.35 + 0.65 × s²) × (1 + 0.15 × Tension), −MaxKick, MaxKick)`。留位区或 `KickGain = 0` 时直接将 `Tkick` 置零，仍更新横摇样本。差分和力矩饱和前的临时计算须覆盖有限输入间的全量程，状态和输出仍为 `float`。`KickImpulse01 = abs(Tkick) / MaxKick`。
5. **阻尼、积分与止挡。** 轴施力时 `D = BaseDamping × (1 − Tension × TensionDampingDrop)`，鼠标模式额外加 `MouseTargetDamping`。松手航行时 `D = 2 × (ReturnDampingRatio − Tension × ReturnDampingDrop) × sqrt(Inertia × K)`。半隐式欧拉先更新 `V ← V + (Tplayer + Twater + Tkick − D × V) × h / Inertia`，再更新 `W ← W + V × h`。轮角钳位至 `[-1, 1]`。到达或越过止挡时，只清除向外的轮速。松手且处于留位区时，保持 `W` 并将 `V` 清零，传动、舵叶与视觉继续更新。
6. **虚位、换向咬合与舵叶。** 传动角 `L` 仅在 `abs(W − L) > SlackHalfWidth` 时更新至 `W − sign(W − L) × SlackHalfWidth`，并记住这次接合侧。由已知侧转入另一侧时，输出 `SlackClunk01 = Clamp01(abs(V) / ClunkFullSpeed)`，覆盖同一步直接跨过两侧接合面的情况。其余步输出 `0`，首次接合静音。虚位为零时直接令 `L = W` 并关闭咬合事件。传动目标 `Rtarget = Clamp(L / (1 − SlackHalfWidth), −1, 1)`，使稳态轮盘到止挡时舵叶目标也是满舵。实际舵叶 `R ← R + (Rtarget − R) × (1 − exp(−RudderLagRate × h))`。
7. **视觉与即时发力。** 两条弧度相位分别按 `37 rad/s` 和 `83 rad/s` 推进并各自按 `2π` 回绕。视觉振幅 `A = min(MaxVisualJitterDeg, MaxWheelDegrees × (0.0015 + 0.016 × SeaState + 0.009 × Tension + 0.015 × abs(R) × s²))`。`VisualJitterDeg = A × (0.60 × sin(phase1) + 0.40 × sin(phase2))`，`WheelVisualDeg = W × MaxWheelDegrees + VisualJitterDeg`。`Effort01 = Clamp01(abs(SteerDemand) × (BaseEffortFloor + abs(Twater) × EffortTorqueScale))`。视觉状态只对网格和可选镜头联动开放。

## 默认参数与配置校验

| 配置 | 首版默认值 | 单位或用途 |
| --- | ---: | --- |
| `MaxWheelDegrees` | 108 | 轮盘单侧行程，度 |
| `Inertia` / `PlayerStrength` | 1.20 / 4.80 | 归一化轮侧惯量和基础施力容量 |
| `BaseDamping` / `TensionDampingDrop` | 2.45 / 0.22 | 主动转舵阻尼和满紧张度衰减 |
| `BaseReturnStiffness` / `WaterResistance` | 0.90 / 2.35 | 基础和满速增量恢复刚度 |
| `ReturnDampingRatio` / `ReturnDampingDrop` | 0.81 / 0.09 | 松手回正阻尼比和满紧张度减量 |
| `RescueAssistMultiplier` | 1.25 | 回正方向力矩容量倍率 |
| `MouseTargetStiffness` / `MouseTargetDamping` | 6.50 / 2.35 | 鼠标目标的比例增益和附加阻尼 |
| `RudderLagRate` | 4.60 | `s⁻¹`，定住传动目标后约 0.50 s 完成 90% 的舵角变化 |
| `SlackHalfWidth` / `ClunkFullSpeed` | 0.015 / 0.60 | 单侧虚位半宽为 1.62°，反向全间隙为 3.24°。咬合满强轮速为归一化行程每秒。 |
| `RollAccelDeadzone` / `KickGain` / `MaxKick` | 0.15 / 1.20 / 3.50 | `rad/s²` 死区、抢舵力矩增益及其绝对上限 |
| `MaxVisualJitterDeg` | 4.00 | 轮盘纯视觉抖动单侧上限，度 |
| `BaseEffortFloor` / `EffortTorqueScale` | 0.25 / 0.18 | 满幅发力基值及轮侧受力增益 |

全部参数必须有限。惯量、主动阻尼、基础刚度、舵叶追随速率、鼠标比例增益、咬合满强速度、横摇死区和最大抢舵力矩严格大于零。水压增量、鼠标附加阻尼、抢舵增益和发力增益不得小于零。`0 ≤ SlackHalfWidth ≤ 0.015`，`0 ≤ MaxVisualJitterDeg ≤ 4°`，`0 ≤ TensionDampingDrop < 0.5`，`0 ≤ ReturnDampingDrop < ReturnDampingRatio ≤ 1`，`RescueAssistMultiplier ≥ 1`，`0.25 ≤ BaseEffortFloor ≤ 1`。正式艇的 `MaxWheelDegrees = 108`。松手留位阈值必须低于退出阈值，海况映射两端须严格递增。

满速、全幅施力、无持续反向抢舵时，必须满足 `0.80 × PlayerStrength > BaseReturnStiffness + WaterResistance + 0.40`。默认两侧分别为 `3.84` 与 `3.65`。所有调参后的正式配置仍须通过下面的组合验收。

配置还须通过最大积分步的稳定性筛查。令 `hmax = 0.05 s`，`Kfull = BaseReturnStiffness + WaterResistance`，`Kmax = max(Kfull, MouseTargetStiffness)`，`Dmax = max(BaseDamping + MouseTargetDamping, 2 × ReturnDampingRatio × sqrt(Inertia × Kfull))`。要求 `2 × hmax × Dmax / Inertia + hmax² × Kmax / Inertia < 4` 且计算结果有限。这是轮侧线性步进的保守条件，限位、饱和、换向和风暴下的表现按组合验收判定。

## 船控、镜头与声音接入

- **航向与安全约束。** 正式 `StepHelm` 先整理输入，再求解并把 `RudderAngle` 放进现有船体偏航输入。推进、倒车方向、桨流、偏航角速度跟踪、触浅与扫掠预测沿原链路处理。原舵轮弹簧及旧抢舵力由新模型接管。`SurveyBoat.Step(Vector2)` 的调用方继续传入直接驱动量。遥测中分别标明逻辑轮角与实际舵角。[现有船控](../../game/voyage/boat/SurveyBoat.Helm.cs) · [偏航与桨流](../../game/voyage/boat/BoatDrive.cs)
- **上下座与放置。** 松手、离座或输入移交给驾驶面板时清除对应抓取状态。还有有效轴时由轴接管，无有效指令时按松手处理。离座航行继续零输入步进。实际放置、续档还原与场景重载走 `PlaceHull` 重置，同时令轮盘插值前后样本相同并清除反馈冷却。暂停恢复和其他采样中断只重建横摇差分基准。原点迁移保留轮角、舵角、相位与差分历史。[抓舵交互](../../game/PatrolPlayer.HandContacts.cs) · [放置与原点迁移](../../game/voyage/boat/SurveyBoat.cs)
- **轮盘和手部。** 复用现有 `BoatFeedback` 在物理步更新轮盘局部角，继续使用项目物理插值和手部接触点的插值位姿。手部和网格共享同一呈现位姿，抓舵目标初始化读取逻辑角。双手交替的节奏由发力脉冲表达，首版沿用既有手部握持动作。[轮盘表现](../../game/voyage/boat/BoatFeedback.cs)
- **镜头。** 在现有驾驶镜头姿态上叠加一阶平滑的 `1.2° × SteerDemand × Effort01`，追随速率 `10 s⁻¹`，默认启用。可选震感叠加 `0.03 × VisualJitterDeg`，默认关闭。减弱运动模式下两项归零。启用发力联动时，首个有效物理步即收到新发力值并开始响应。[驾驶镜头](../../game/PatrolPlayer.Voyage.cs)
- **声音与振动。** 预留连续受力参数 `Effort01`，音高可映射至 `[0.85, 1.15]`。抢舵在强度首次跨过 `0.65` 时尝试派发，回落至 `0.40` 或更低后重新就绪，冷却 `0.40 s`。复用现有 `WheelKicked` 通知手柄。咬合强度大于 `0.25` 时尝试派发，冷却 `0.20 s`。冷却期间的事件当场忽略，声音与手柄只向当前可驾驶的玩家派发。首版音频交付为参数与瞬态回调契约，素材接入另行定范围。[反馈连接](../../game/voyage/VoyageRuntime.BoatEffects.cs) · [音频与声场](../guides/audio.md)

## 功能验收

### 满速松手与转向响应

固定 `SpeedNorm = 1`、`HullRollVel = 0`、`SeaState = 0`，从中位重置后保持全幅输入 `4 s` 再松手，分别覆盖左右舵、`Tension = 0 / 0.5 / 1` 和 30、60、120 Hz。以首个零输入步开始前的时刻为 `t = 0`，全程记录逻辑输出，观测至少 `6 s`。

| 指标 | 门槛 |
| --- | --- |
| 轮盘反向过冲 | 松手后，反方向峰值 `≤ 0.06`，即单侧轮盘行程的 6.48°。 |
| 舵叶反向过冲 | 松手后，反方向峰值 `≤ 0.04`，即满舵行程的 4%。 |
| 回稳时间 | `abs(WheelAngle) ≤ 0.05`、`abs(RudderAngle) ≤ 0.05` 且 `abs(WheelVelocity) ≤ 0.10` 同时成立，首次进入满足该条件且连续维持至少 `0.50 s` 的区间，区间起点 `≤ 2.60 s`。 |
| 转向响应 | 60 Hz、同紧张度、同满幅输入下，`SpeedNorm = 1` 从中位到轮盘止挡应比 `0.1` 至少慢 `0.10 s`，满速松手回稳至少快 `1.0 s`。满速从中位到 `abs(RudderAngle) = 0.90` 最迟 `1.40 s`。 |
| 救舵与止挡 | 对同一个中高舵角、有零初轮速的状态做左右镜像试验，开启 `1.25` 辅助后的首步回正角加速度绝对值大于倍率 `1.0`。从满舵反打的首个有效步，轮盘必须离开止挡。 |

默认参数的标量复算在 30、60、120 Hz 样本中，满速松手最大轮盘反向过冲约 `0.0371`（4.01°），最大舵叶反向过冲约 `0.0225`，最慢回稳约 `2.50 s`。这些数值用于核对规格余量，交付判定以实现后的测试和正式回放为准。

### 领域单元测试

| 项目 | 验收条件 |
| --- | --- |
| 分配 | Release 预热并稳定 JIT 后，用 `GC.GetAllocatedBytesForCurrentThread()` 测量同线程连续 `10,000` 次有效步，差值为 `0 B`。覆盖静止留位、主动施力、目标角、止挡、虚位换向和抢舵饱和。测量区间仅包含输入读取和步进。 |
| 初态与时间 | 从 `hullRollVel = 5.0 rad/s` 起步，`KickImpulse01 = 0`。`Dt = 0`、`−0.1` 返回 `false` 且无事件派发。`Dt = 0.5` 按 `0.05 s` 积分，差分使用 `0.5 s`。角度始终有界，全部输出有限。`NaN`、无穷及越界输入须抛出。 |
| 留位和目标角 | 从行程内转到任意非零角，在 `≤ 0.28 m/s` 松手后保持逻辑角、轮速归零，维持 `5 s`，包括低速风暴横摇样本。越过 `0.36 m/s` 后开始自然回中。鼠标抓取当步目标等于当前逻辑角。在满速中位抓取后，固定目标 `+0.60`，`2.50 s` 内轮角进入目标 `±0.04` 并保持至少 `0.50 s`。轴接管、鼠标恢复和释放顺序分别覆盖。 |
| 虚位与滞后 | 60 Hz、满速、零紧张度时，从稳定满舵立即反打。前 `3` 步轮盘已变化，传动目标保持原值，实际舵叶变化不超过 `0.001`。随后须于 `0.15 s` 内咬合一次。对单步跨窗、零虚位、复位后首次接合及同侧微振分别检查事件次数。固定阶跃传动目标时，以指数闭式解校验舵叶响应。 |
| 海况与首步反馈 | 从中位施加全幅轴，首个有效步 `Effort01 ≥ 0.25`，轴值 `0.5` 时为 `0.125`。横摇固定时，风暴满紧张的视觉抖动 RMS 大于平静态，所有样本的绝对视觉角差 `≤ 4°`。仅修改视觉参数时轮角、舵角轨迹一致。满速从零横摇给一个 `0.08 rad/s` 的阶跃并保持，60 Hz、零紧张度时，平静态抢舵强度约 `0.40`，风暴态抢舵强度饱和为 `1`。左右镜像应给出相反力矩。 |
| 长航次 | 连跑 `432,000` 个 60 Hz 步，覆盖持续键盘施力、松手及间歇输入。各相位始终在 `[0, 2π)`，包含回绕点的相邻步圆周相差符合预期增量。比较开头和结尾各 `120 s` 的相位圈数，两条抖动频率的误差均 `≤ 0.5%`，发力频率在固定输入和紧张度下误差 `≤ 2%`。 |

### 正式路线与性能门槛

- 领域测试使用 `Watcher.Domain.Tests`。引擎回归覆盖 `BoatHelmActuationTest`、`KeeperDeviceControlsTest --helm-only`、`KeeperHelmBalanceTest`、`SurveyBoatTest` 和 `VoyagePatrol`。旧轮盘断言按本规格的目标角、力矩和留位语义调整，航路、推进、触浅及安全约束继续通过原有验收。[构建与验证](../validation.md#按改动选用例) · [航行回归](../guides/voyage.md#回归)
- 在同一画质下比较既有版本 A 与候选版 B。记录基线提交、工作区资源状态、硬件、引擎、驱动、画质、实际输入和墙钟时序。覆盖正式首次入座、低速离泊和倒车、满速反打、风暴出港、近岸回泊，以及离座、暂停和续档。最坏工况为近场工作艇遇风暴且启用常用船载设备，另复查追步。隔离核心的 Release 测量按批次报告每步耗时，批次 P99 折算 `≤ 0.020 ms/步`。正式窗口继续执行原生 1440p 工作艇 `enforce-launch-budget`，整段 P99 `≤ 16.67 ms`，前十秒和首次设备启用窗口的峰值 `≤ 33.33 ms`，同时满足适用的相对 A/B 门槛。[工作艇发行预算](../guides/voyage.md#release-性能复测与回放参数) · [性能规约](../guides/performance-rules.md)
- 首版预算为单艘正式工作艇每物理步至多一次求解、一个值类型实例和既有轮盘呈现。新增关节、物理约束、海面采样、FFT 纹理访问、噪声调用、节点、声部、GPU 通道和存档字段的预算均为零。核对无托管分配、首用或卸载长帧及图形呈现，并附仓库要求的验收记录。[验收记录要求](../guides/performance-rules.md#agent-交付记录)
