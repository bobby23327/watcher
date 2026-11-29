# 群岛航行

本页说明从主岛工作艇启航、海图分区流送、原点迁移、随镜头移动的近岸细浪，以及 `Windows Voyage` 导出与性能回放。

| 导览项 | 入口 |
| --- | --- |
| 核心所有者 | [VoyageRuntime](../../game/voyage/VoyageRuntime.cs) · [VoyageStreaming](../../world/voyage/VoyageStreaming.cs) · [Ocean.Voyage](../../world/weather/Ocean.Voyage.cs) · [north_reach.tres](../../world/voyage/north_reach.tres) |
| 主要代码目录 | `game/voyage/` · `world/voyage/` · `world/weather/Ocean.Voyage.cs` · `world/weather/Weather.Voyage.cs` |
| 关联专题 | [巡视与站点](runtime.md) · [海面、海岸与潮池](coast.md) · [性能复测](performance.md) |
| 任务与决策索引 | [群岛航行任务](../tasks/index/runtime.md#群岛航行) · [北海区首条航线实录](../tasks/voyage-north-reach.md) |

## 玩法与航线概况

| 操作 / 流程 | 说明 |
| --- | --- |
| 登船与操船 | 首次巡视从 WATCH 内港木泊道开始。靠近船时按 `E` 登上甲板，再按 `E` 驾驶。`W/S` 推进和倒车，`A/D` 转向，`T` 解缆或系缆，`R` 下锚或起锚。按 `E` 离开驾驶位后，沿右舷绕过挡风玻璃，经坡道步行上前甲板。落水后游到任一侧的船尾舷梯附近，按 `E` 重新登船。 |
| 手柄操作 | 左摇杆驾驶，`X` 交互，`Y` 操作锚，右肩键操作缆绳。 |
| 旧双岛航线 | 旧双岛位于主站西南约 1.4 公里。驾驶时按 `B` 或手柄左肩键切换测向目标，选 `LEGACY` 后沿指针前往原双岛的泊位。靠泊后可步行登塔、过桥和登上副岛瞭望坪。 |
| 首条航线 | 由主岛向南约 1.5 公里到 Kittiwake 岛北岸码头。码头西侧沙岸可游上去，岸上路径通往信号瞭望站。驾驶台无线电测向仪默认指向此航段的目标岛。 |
| 边界、存档与续玩 | 玩家进入海图外缘前 100 米时可见能量屏障。暂停菜单提供保存与返回最近系缆的安全泊位，关窗会尝试保存。续玩时先准备玩家所在区域，再恢复驾驶、步行或游泳状态。 |
| 环境与剧情时间 | 航程存档保存模拟岛时、环境秒和浪钟。剧情完成造成的时差以可选的剧情时刻及月相保存。旧档缺少该字段时，剧情时间跟随岛时。进行中的剧情锁由事件进度在读档后重建。[剧情时钟](weather-runtime.md#剧情时钟与天光) |

## WATCH 航标网

WATCH 至 Kittiwake、WATCH 至 LEGACY 各有一条往返航线，出海口共用一座琥珀灯标。Kittiwake 的暗海绿灯单闪，LEGACY 的褪红灯双闪。颜色表示目的地，WATCH 泊道的呼号牌可以查灯质。桥下航道和各岸口门使用已校准的控制点。外海走廊按 **32 米**格距生成，低潮和障碍检查使用各岸区的测深和岸线。常规标沿航线每 **250–400 米**选点，向两侧偏置 **40–100 米**，险区标和停船筒另验吃水与活动范围。

| 浮标 | 驾驶和作业 |
| --- | --- |
| 雾钟灯浮 | 远处凭灯质辨支线。雾中用随浪鸣响的钟声确认浮标方位，再用驾驶台测向和测深修正航迹。船灯扫过白色条带时反光增强。 |
| 气笛立柱标 | 琥珀灯每 4.5 秒短闪三下，配合黑黄柱和低沉气笛提示浅礁、浅滩边缘或转向处。尾板显示局地水流去向，浪涌使水线在刻度环上起伏。异常静海会让气笛停鸣。 |
| 轮胎系泊筒 | 暖白灯每 5 秒亮 0.6 秒。低速靠近，离座后到前甲板取挠钩，瞄准红色顶环并按住使用键伸长钩杆。接合后缆绳约束船首，船仍随浪和回转。按 `T` 或右肩键解缆。在铁盒一侧靠稳后可开盒读值守便签。 |

[航线配置](../../world/voyage/authoring/north_reach_buoy_routes.json)记录岸区局部口门、标志险点、配色与种子。[烘焙结果](../../world/voyage/north_reach_buoys.tres)存海图锚点和中心线。扩展海图时调整边界和岸区位置，登记新 WATCH 支线，重新烘焙并检查 `.godot/north-reach-buoys/` 内的俯视图和报告。

三类基础场景位于 [浮标模型](../../world/voyage/marks/models/)。航标网内的模型、碰撞体、灯位和系泊环以设计水线为基准等比放大到 **2.5 倍**，烘焙按放大后的吃水和横向尺寸检查锚位。气笛立柱标的低潮净水深至少为 **11.5 米**。各实例的塔架、灯相、锈蚀、编号、旗帜、藤壶、轮胎磨损和断缆按烘焙种子变动。钢件保留船坞图集的纹理和粗糙度，在水线以上叠加港区盐纹，并用局部噪声生成剥漆和竖向锈迹。

工作艇或玩家进入浮标 **65 米**内时启用碰撞，离开 **80 米**后释放。排水壳、钟塔支腿与灯壳、气笛标桅杆、系泊筒护舷和顶环随同一四点采样姿态移动，系泊期间保持碰撞。浮标与船一起跨原点迁移。[运行时](../../game/voyage/buoys/VoyageBuoys.cs) · [挠钩和系泊](../../game/voyage/VoyageRuntime.BuoyMooring.cs)

远景简化剪影仍显示周期闪灯。镜头距离和投影决定光晕尺寸，远处保留可辨认的光点。光点随雾量衰减，岛体与浪峰仍可遮挡。近处的镜片发光同时照亮周围少量部件。闪灯和声源分别按环境时钟和各自的有效距离更新。[灯质](../../game/voyage/buoys/VoyageBuoyLight.cs) · [远距光晕](../../game/voyage/buoys/buoy_signal.gdshader)

```powershell
& .\tools\godot.ps1 --headless --script res://world/voyage/authoring/BakeNorthReachBuoys.cs
& .\tools\godot.ps1 --headless --script res://world/voyage/authoring/BakeNorthReachBuoys.cs '--' --check
```

## 外海来物、打捞与船况

当前通过 `offshore-encounters` 启用海面玩法。从项目根目录运行 `& .\tools\godot.ps1 '--' offshore-encounters` 即可试航。原生 1440p 的发行对照达到增量门槛后再打开正式启动的默认开关。

`north_reach_hydrography.tres` 标定锋面、背流、深槽、寒流和露礁。WATCH 至 Kittiwake 东侧有少量可绕行的来物和夜光，其他遭遇主要在两条航线之外。选点避开口门、航线中心线两侧 80 米、各航标和泊位附近。来物检查整段漂移范围，雾团和冰排在用完选址预留的漂移距离时淡出。深槽的测深随地理位置变化。鲸影、海豹和荧光都是现场观察线索，净空依测深和航标判断。

| 遭遇 | 现场操作 |
| --- | --- |
| 藻毯 | 看见深绿褐叶带时可绕行或收空挡。带油门进入厚藻会缠桨并减速，低速倒车可解缠。 |
| 漂木与半沉箱角 | 放慢到可停船的速度。箱角硬撞会减船况，低速靠船头可用挠钩收回漂木和箱边木衬。 |
| 无主挂筒 | 近扫浮子的浅色环，离舵到甲板用实体挠钩对准提环，提起后在船上打开。海图夹会出现去 Kittiwake 海上系泊筒的补丁，系泊后从浮筒储物箱读前任记录。 |
| 雾团与荧光带 | 预判雾缘，决定绕行或对着实体罗盘穿行。夜里观察尾迹和确实破碎的浪缘发光，必要时用远光复查。 |
| 碎冰、鲸影与海豹 | 怠速推开薄冰，绕开厚冰。可慢靠钩一块冰样至甲板。空挡且相对水速不超过 0.7 m/s 时可用第四键下放水听器，给油或离座会收起。海豹随潮浪、推进和距离改变行为。 |

修补料最多 3 份。船况低于 60 开始限制推进，最低保留正常巡航上限的 45%。正式岛屿泊位系缆后，离舵在甲板入口检查船况。基础检修可将船况恢复到 60，每份修补料另恢复 25 点。冰样保留实体回收动作，处理和耗水留在后续淡水维护设计中。

`StormFlotsamManager` 更新艇周 3×3 个 512 米格，60 米升格、75 米退格，近景最多 10 个对象。`SeaPhenomenonDirector` 在航行时每 15 个环境秒检查前向扇区，最多同场一个大型奇观和一个生态／光学奇观。两者通过 `VoyageFrame` 共享海图坐标与原点迁移。

## 航程存档

含外海状态的航档使用格式 13，记录当期风暴、领取、船况、材料、缠藻、已发现线索和正式天气阶段，同一份航档也可保存值班簿与甲板落脚点。独立试航版的格式 11 可继续读取。缺少外海状态的旧档初始船况为满值，首次合格风暴开始计数。

正式航程按烘焙布局的修订号使用 `user://voyage-<布局修订号>.json` 和同名 `.bak`。各布局有独立的新航程，原 `voyage.json` 与旧布局档案保存在原路径。尺寸、岛位、中心线或浮标锚位变更会生成新修订号，外观变种共用该布局的档案。海上系泊记录浮筒 ID 和绳长，续玩时在同一布局上接回船首缆绳。安全回泊仍使用最近系缆的岛屿泊位。[文件读写](../../game/voyage/persistence/VoyageStorage.cs)

调查记录随当前航程保存，保存来源、事实 ID 与剧情时间。回安全泊位保留已确认记录，旧航程缺少记录时以空簿载入，恢复已有记录时不重放发现批注。带调查记录的航程沿用天气、船体、涌浪和海上系泊的校验。[航程快照读写](../../game/voyage/persistence/VoyageStorage.cs) · [值班簿](../../game/ui/story/WatchLogbook.cs)

装配和碰撞注册完成后才尝试落位。站在小艇甲板上保存时，版本 12 保存船体局部脚点和相对朝向，可同时保存艇姿、浮标系缆和调查记录。续玩用恢复后的艇姿转换脚点，再检查支撑和站立净空。旧档继续使用原海图脚点。原落点受阻时，在同一存档指定的安全泊位恢复天气预设、岛时、环境秒、浪钟和已提交的剧情时间。若安全泊位也受阻，继续等待落位，移开障碍后即可续玩。恢复完成后才可保存。[落位流程](../../game/voyage/VoyageRuntime.Persistence.cs) · [甲板回归](../../tests/WatchVoyageDeckTest.cs)

保存时在同目录写入并刷盘，再原子替换主档。写入锁内重新校验当前主档，只有可恢复的主档才可轮换成备份。读档和备份选择共用浪钟的 FFT 索引上限及环境动画秒数范围。若从备份读回且主档仍失效，下一次保存保留备份。版本过新或版本号超出读取范围的文件会原样保留，主档受保护时提示后仍可关窗。[文件读写](../../game/voyage/persistence/VoyageStorage.cs)

## 制作与装配

| 内容 | 编辑入口 |
| --- | --- |
| 海图范围、岛岸坐标和泊位 | [north_reach.tres](../../world/voyage/north_reach.tres)。同一坐标用于渲染、寻址、测深、碰撞和存档。海图 X 朝东，Z 朝南。旧双岛从归档测深图读取靠岸水深。Kittiwake 烘焙器更新独立的岛区资源，航线登记由海图清单维护。 |
| 岛体、岸线和信号站 | 近场地形与碰撞、设施、远景代理分开发布。使用 [Kittiwake 烘焙脚本](../../world/voyage/authoring/bake_kittiwake.mjs) 生成划分后的岛体网格。 |
| 船体与驾驶 | [小艇场景](../../game/voyage/boat/survey_boat.tscn) 保存驾驶席、甲板、船梯和仪表安装位置。[SurveyBoat](../../game/voyage/boat/SurveyBoat.cs) 将操船力与浮力交给 Jolt 刚体，[BoatDrive](../../game/voyage/boat/BoatDrive.cs) 保存操船参数。 |
| 工作艇与两岸栈桥模型 | 在仓库根目录运行 `node world/harbour/model_source/bake_voyage.mjs` 重新烘焙。[船体线型](../../world/harbour/model_source/survey_launch.mjs)、[驾驶棚与舷外机](../../world/harbour/model_source/survey_wheelhouse.mjs)、[栈桥木作与系泊件](../../world/harbour/model_source/timber_landing.mjs) 可分别调整。木板顺纹、节疤和磨损由[栈桥木材质](../../world/voyage/island/jetty_timber.gdshader)控制。 |
| 正式场景装配 | [VoyageRuntime](../../game/voyage/VoyageRuntime.cs) 管理小艇、玩家、场景原点和交互。`VoyageStreaming` 每帧最多推进一个分区装配阶段，后台最多两份读取。 |
| 水面 | [Ocean.Voyage](../../world/weather/Ocean.Voyage.cs) 启用共享海面。主岛继续用完整海岸测绘和潮池求解；Kittiwake 使用局部测深、潮位与近岸泡沫。 |

[改型前的工作艇靠泊主岛南岸栈桥](../media/survey-launch-at-berth.webp)

巡检艇船壳长 **7.60 米**，护舷处最宽 **3.15 米**。船舷从水线以上向外展开，硬顶最高处高出设计水线 **3.09 米**。左舷的 **1.48 × 0.64 米**平顶置物台位于船梯前方，左右舷梯的内侧都留有登船空间。水平停在设计水线时，驾驶视点高 **1.80 米**。宽 **1.62 米**的玻璃前窗居中对着驾驶位，上沿贴近棚顶，雨刷停在左侧。右侧窗框向内收，舷侧通道沿护栏接到前甲板坡道。两端泊位各向离岸一侧移 **0.25 米**。主岛泊位另沿栈桥向深水移 **1.85 米**，为舷外机与海床留出净空。旧双岛的系缆点向外移了 **0.24 米**，为加宽的护舷留出靠泊间隙。

驾驶时按住 **空格** 显示鼠标指针，上下移动选择测向仪右侧的竖排图标键（从上到下为远光、测深、测向），按 **鼠标左键** 让右手按下。换键时，食指先离开键面，沿短弧快速移到目标行，再减速悬停。字幕显示当前操作，松开空格恢复驾驶视角，右手握回座椅旁的立式油门。向船首推杆前进，向座椅拉杆倒车，中位直立。选钮期间切断正向和倒车推进，船继续滑行和随浪起伏。**远光**默认关闭，昼夜均可手动切换，离座保留灯态。**测深**报告船位当前的潮位修正水深，**测向**切换测向仪的目标岛，与 B 键共用同一台接收机。

驾驶员双脚落在舱内地板上。右手先开指松开油门，再抬腕、伸食指并略微前倾。指垫随按钮实际行程压到行程末端后触发，短暂停留再松开。退出面板时手腕沿原弧线退回，最后合指握住油门。期间左手保持在轮缘的同一个握点。[按键姿势](../../game/keeper/KeeperPanelMotion.cs) · [实际驾驶台回归](../../tests/KeeperDeviceControlsTest.Panel.cs)

面板接管时锁住新的油门握杆，先前开始的握持仍会收到释放。关面板后需要重新握杆才能推进。

驾驶时平视船首，低头可见小型测向仪。指针以船首为零度，显示目标岛在左舷或右舷的方向。主岛出港时呼号为 `KITTIWAKE`，在 Kittiwake 或旧双岛系缆后自动切到主岛 `WATCH`。按住 A/D 时，方向盘起转加速，接近满舵时放缓。手柄可控制中间舵角，反打时轮盘先减速，松开后平顺回中。入座后玩家挂在甲板的 `Seat` 节点下，镜头以座椅为基准随船移动，并保留部分横摇和纵倾。离座后恢复步行镜头。[改型前的驾驶位实机画面](../media/survey-launch-helm.webp)

船壳和凹入的后甲板由贴合船形的凸多面体组成，共用一个 Jolt 刚体。烘焙从同一套船壳截面生成水线裁切数据和左右各四个浮力采样点。近处逐物理步查询各点浪高，按浸水量和垂向阻力计算浮力，合并为一次施力和一次施加力矩。浸水超过设计吃水时启用附加浮力和阻尼，让船更快抬上浪峰并抑制回弹。远处船体每半秒更新一次共用海况，各物理步继续积分。刚体的三轴转动惯量按改型前的实测值折算，使加宽后的甲板碰撞保持原有随浪响应。系缆锁定水平平移和偏航，保留随浪升沉、横摇和纵倾。[碰撞烘焙](../../world/harbour/model_source/survey_collision.mjs) · [浮力](../../game/voyage/boat/BoatBuoyancy.cs)

船首前方 **2.5 米**、船尾和两舷外各 **2 米**处设有采样柱，距离从对应的浮力点算起，每秒最多更新 **30 次**。船内外水位在同一物理步比较，用高度差和变化方向识别来浪。普通波动沿用平滑的水位预判。当前方陡坡逼近时，船首预判最多计入 **0.70 米**水头，八个浮力点的阻尼逐步转为按该点相对浪面的垂向速度计算。这样船首驶上浪坡时，上升的水面能及时托起船首。预判修正随浸水深度淡入，浮力点离水即停止施力。横摇阻尼强于纵倾，升沉和倾斜由 Jolt 积分。重新放置或转入远距采样时清除历史，原点迁移保留浪相与采样历史。[浮力计算](../../game/voyage/boat/BoatBuoyancy.cs) · [船外浪高预判](../../game/voyage/boat/BoatWavePreview.cs)

迎浪回归以 **6.25 米/秒**巡航速度驶过高 **3.2 米**、上坡长 **8 米**、以 **5 米/秒**传播的单个浪峰，测量船尖和前舷两侧的最小离水高度。覆盖正迎浪、偏转 **30°** 迎浪、水面以 **30 Hz** 更新和越峰后回稳。[迎浪用例](../../tests/SurveyBoatTest.WaterContact.cs)

离开驾驶位的角色在船体原点 **6 米**内时，小艇使用逐物理步的离散碰撞。这样浪面托起船体时，甲板和舱顶能载着角色一起上升。角色进入驾驶位或离开该范围后，船体恢复连续碰撞检测。载人和空船共用浮力参数。[船体碰撞](../../game/voyage/boat/SurveyBoat.cs) · [载人随浪回归](../../tests/SurveyBoatTest.WaterContact.cs)

抛锚按当前潮位测量整个回旋盘。盘半径包含锚链长度和船体最远测深点到原点的距离，采样的径向与弧长步幅至多 **0.5 米**。所有样点达到 **0.6 米**净深才接受锚位。[锚泊规则](../../game/voyage/boat/SurveyBoat.cs) · [低潮浅礁回归](../../tests/SurveyBoatTest.cs)

船首、船侧和舷外机分别测深。船旁的游泳者可沿外壳游到同侧的船尾舷梯，交互选取距离最近的舷梯并将角色落到后甲板。渲染使用刚体的插值位姿计算水线，水面在船壳接触处保留少量重叠，并沿随浪移动的外缘生成断续泡沫。[船壳水线](../../world/weather/launch_waterline.gdshaderinc)

螺旋桨按油门、桨盘浸没量和运动方向发出白水。短段局部白水留在桨后，航迹泡沫和水下气泡存入 **128 米见方、256²** 的随动水面纹理，以不超过 **30 Hz** 输运。旧白水在转弯后留在海图位置，过远或消散时停止更新。船首分水读取相对水速并贡献波纹法线。它沿用共享海面的原有高程和 CPU 水线查询。[尾迹调度](../../game/voyage/boat/BoatWake.cs) · [尾迹实现与回归](../tasks/boat-wake.md)

推进力线低于质心，转弯与横风可产生轻微倾侧。桨盘露出水面时减弱推进并升高发动机音调。船首先离浪再快速落水会产生有限冲量，同时发出闷响、突发水花和驾驶反馈。船板与木甲板保留退浪和降雨后的湿润记忆，风会缩短排干时间。夜航时启用舷灯、尾灯和暖色仪表灯，驾驶员在仪表台手动开关棚顶前缘的 **65 米**远光灯，照亮前方水面与岸物。晴夜外海也能看见灯束的暖白光芯与冷灰雾缘，光束在远端逐渐消散。平静水面通过水体散射显出灯斑，浪尖和白沫仍保留各自的反光。右舷船尾的小绿灯每 **2 秒**亮 **0.35 秒**。前挡风玻璃使用 `Launch Windscreen` 渲染层，仪表灯遮罩排除这一层，避免在驾驶视线内形成亮点。[操纵与拍浪](../tasks/boat-handling.md) · [船板与夜航装配](../tasks/boat-interaction-upgrade.md) · [灯束与岸雾](lighting.md#四类空气与散射效果)

正常航行时，贴水泡沫、细水束和水珠由两舷独立发出，随浪高、相对水速和风变化。水束大轮廓用带光流和六向受光的序列帧，细水珠继续按弹道运动。越浪飞沫在实际船首、双舷、船尾的舷缘采样，用越缘水高、上升速度与来浪坡度控制卷沫和水雾。喷溅受船壳遮挡，迁移原点时随整片海面平移。[船周破浪](../../game/voyage/boat/BoatBreakingSpray.cs) · [定向受光与图集](../tasks/boat-spray-relight.md)

船首拍浪时，两束水冠各自朝舷外翻卷。根部沿拍浪弹道运动，水片中段向船首鼓出，迎向镜头的水平偏转从根部到浪尖逐渐增加，上限约 14°。环绕对照冻结同一次拍浪，每转 5° 用同一对实例绘制新旧形状。[360° 环绕对照](../media/bow-impact-orbit.webp) · [三个典型角度](../media/bow-impact-angles.png)

船壳和甲板下的空间沿烘焙截面裁水。外浪即使高于凹下的后甲板，也要先越过可进水的舷缘。船附近以 **30 Hz** 在 **15×33** 的局部格网推进进水前缘，各入口可先后进水。主海面在前缘到达的甲板上方连续盖过船身。退浪后，甲板材质按保留的浅水量显示薄层反光和下坡流水，薄水排干后留下湿痕。格网跟随船壳，原点迁移保留进水与薄水历史。[甲板进水与退水](../../game/voyage/boat/BoatDeckFlood.cs) · [主海面裁切](../../world/weather/launch_waterline.gdshaderinc)

船上和海里的镜头共用水线、折射、水下散射、镜片湿膜和浸没音频。共享海面在小艇附近返回含进水前缘的真实水深，近裁面被水面切过时显示半浸没，眼位没入水下后按潜深处理画面和声音。座椅继续负责驾驶，脚下有甲板支撑时继续步行，离船下水则按游泳规则移动。[水深查询](../../world/weather/Ocean.Voyage.cs) · [风雨镜头](storm-effects.md#水线湿膜与玩家风暴镜头)

## 流送、缓存与原点迁移

| 机制 | 运行规则与数值边界 |
| --- | --- |
| 近岸分区流送 | 海图以 512 米格登记靠岸内容。流送器结合当前与预测位置，按海岸边界距离在 **512 m 内预读、256 m 内装配、640 m 外释放**；近岸碰撞需完成一个物理步才算就绪。 |
| 远景代理流送 | 远景每移动 256 米重选一次，最多选 12 个代理。每个渲染帧最多执行一次实例化、挂载批次或卸载，物理追帧共用该额度，近岸装配优先。 |
| 旧双岛分批挂载 | 独立的岩壁、巡检线、局部海床、桥体和设施子树按渲染帧挂入。全部近景批次完成并经过一个物理步后，才开放存档落位并切换远景代理。取消装配时释放已挂入的节点及剩余的离树分支。仍在后台读取的请求由场景树随后领回，碰撞在航区重新入树后也需等待一个物理步。 |
| 近景资源 LRU 缓存 | 离开岸区后卸载碰撞和场景节点；LRU 最多保留 **6 个**最近卸载的近景 `PackedScene`（同一岛地形与设施分别计项），折返时按当时原点重实例化。Godot 管理底层共享贴图、网格依赖与实际显存释放。 |
| 原点迁移与主岛暂停 | 玩家离局部原点超过 **1,024 米**时迁移物理坐标。主岛远离后暂停部分岸上活动，保留主站点场景与远处灯塔地标；离岸驾驶时暂停岸物物理，背对主岛出航时减少画面外的岸沫和飞沫更新。 |
| 共享海面网格 | 配置宏观水丘的正式航行使用 **336 × 336 顶点**的共享海面。镜头距当地水面的高度、投影与分辨率共同决定近区格距，最低 **0.22 米**。中远区以约 **22 米**格距表现千米内的水脊和遮挡。浮力、镜头水线和渲染共用水丘与四带 FFT。[宏观水丘](coast.md#驾驶位下的宏观水丘) |

## 随玩家移动的海浪细节

- **密网格与材质渐变**：航行海面的密网格每帧对齐当前镜头。镜头 **36 米以内**共用完整的风纹、反光和白沫；远处深水在 **36–88 米**间渐变到简化材质；浅水按连续水深平滑保留岸边光学。
- **动态卷浪与飞沫**。镜头周围约 **55 米**持续追踪 FFT 卷浪，最多绘制 **32 个**浪尖。卷浪、白沫遮罩和共享海面使用同一组源坐标与波时，跨区块和原点迁移保持浪相。外海飞沫使用主岛粒子池的 **12.5%–30%** 发射比例（依海况变化），迁移原点时重新发射。拍岩、沙滩卷浪和岸区残泡随主岛岸效启停。航行镜头周围在 **48 米和 240 米**两域保存浪峰短尾，四个频带各自留下不同寿命的细泡。海图滚动与原点迁移保留水中原来的泡痕位置。[外海短浪与残泡](coast.md#航行外海的短浪与残泡)
- **分区测深与 LRU 纹理**：岛屿测深共用 **512 米**区块坐标。CPU 按采样点查实际浅滩；GPU 在 **192 米**范围内选最近的一片浅滩，LRU 保留最多 **4 张 96² 测深纹理**供回看或折返重用。开阔海域使用共享 FFT 和实时卷浪，新岛可产生附近风浪卷尖与飞沫，岸线沿用轻量近岸泡沫。

## 导出预设

导出预设 `Windows Voyage` 包含完整资源目录，因此海图中用字符串引用的流送素材也进入包体。使用选择性导出时，需显式纳入所有海图中的地形、设施、代理和小艇场景。导出模板版本与 `watcher.csproj` 的 Godot .NET SDK 匹配。

```powershell
node world/voyage/authoring/bake_kittiwake.mjs
New-Item -ItemType Directory -Force .godot/voyage-export | Out-Null
& .\tools\godot.ps1 --headless --export-release 'Windows Voyage' .godot/voyage-export/watcher.exe
```

## 回归

### 引擎脚本与构建验证

```powershell
& .\tools\godot.ps1 --headless --import --build-solutions
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyageBuoysTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1280x720 --audio-driver Dummy --fixed-fps 60 --script res://tests/VoyageBuoysTest.cs '--' --render-signals
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/BuoyMooringTest.cs
& .\tools\godot.ps1 --headless --script res://tests/VoyageStorageRecoveryTest.cs
& .\tools\godot.ps1 --headless --script res://tests/WatchCoastMigrationTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchSavedPatrolTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchVoyageBackupTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchVoyageDeckTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchVoyageBackupTest.cs '--' --close-pending
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchVoyageBackupTest.cs '--' --close-future
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyagePatrol.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WatchPlayerInteractionTest.cs '--' --boarding-only
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --fixed-fps 24 --script res://tests/VoyagePatrol.cs
& .\tools\godot.ps1 --headless --script res://tests/SurveyBoatTest.cs
& .\tools\godot.ps1 --headless --script res://tests/BoatHullWetnessTest.cs
& .\tools\godot.ps1 --headless --script res://tests/VoyageSeaContinuity.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/VoyageEnvironmentClockTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --script res://tests/VoyageSeaContinuity.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --audio-driver Dummy --script res://tests/BoatWakeTransportTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --audio-driver Dummy --script res://tests/BoatWakeOceanTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --script res://tests/VoyageWaterSurfaceTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --script res://tests/VoyageHullWaterlineTest.cs
& .\tools\godot.ps1 --headless --script res://tests/BoatDeckFloodTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 800x450 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatDeckFloodRender.cs -- --capture
& .\tools\godot.ps1 --rendering-driver d3d12 --fixed-fps 30 --script res://tests/LaunchSearchlightRender.cs -- --capture
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatSprayRender.cs '--' '--capture'
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatSprayRender.cs '--' '--bow-orbit'
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1280x720 --audio-driver Dummy --fixed-fps 60 --script res://tests/BoatSprayHalfRender.cs
& .\tools\godot.ps1 --headless --script res://world/voyage/authoring/VoyageContentTest.cs
```

### Release 性能复测与回放参数

外海开关对照使用 `--fullscreen --resolution 2560x1440 -- voyage-replay offshore-probe offshore-pair`。可附加 `offshore-case=empty/glow/flotsam/fog/ice/dual/whale` 中的一项和 `offshore-capture`。用 `WATCHER_OFFSHORE_REPLAY_OUTPUT` 指定工作区内的绝对输出目录。连续航行基线可加 `without-offshore-encounters`，关闭外海遭遇和新增船载仪表。打捞、读图、修船和状态落盘用 [OffshoreEncountersTest](../../tests/OffshoreEncountersTest.cs) 回归，脚本参数为 `offshore-fixture`。

航标往返回放从 WATCH 港内航迹的第一个转向点驶向共用南侧外港口，随后沿烘焙中心线往返并在靠岸时系缆。`buoy-dock-probe` 从外港口前的中心线起航，单独复查转向和靠泊。加 `without-buoys` 关闭新增标的显示、浮态、碰撞与声源，可在同样海况和画质下比较整段。近景配对可在同一进程以关、开、开、关的顺序测每种标。传入 `buoy-capture` 在 `.godot/buoy-verification/` 保存画面。

```powershell
& .\tools\godot.ps1 --headless --fixed-fps 24 res://tests/voyage_route_replay.tscn '--' buoys-kittiwake round-trip
& .\tools\godot.ps1 --headless --fixed-fps 24 res://tests/voyage_route_replay.tscn '--' buoys-legacy round-trip
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 res://tests/voyage_route_replay.tscn '--' buoy-probe buoys-kittiwake buoy-pair buoy-capture
```

用 Windows Release 和 Forward+ D3D12 原生 1080p 测整段航程，关闭限帧和垂直同步，区分冷、热缓存；分别记录主岛出港、外海、Kittiwake 进港和折返的帧时分位数、流送耗时与驻留数量，并注明显卡、画质、天气、缓存与窗口设置。预计门槛为 **P95 ≤ 16.7 ms、P99 ≤ 22.2 ms，启用与首次绘制阻塞峰值 ≤ 33.3 ms**。

基础命令：`watcher.exe --rendering-driver d3d12 --resolution 1920x1080 -- voyage-replay`，可追加以下开关：

| 参数 | 作用 |
| --- | --- |
| `round-trip` / `squall` / `night` | 切换往返航线、暴雨或夜间工况 |
| `probe` / `look-ashore` | 采样出港、深水与新岛岸外固定机位；追加 `look-ashore` 增测港外回望主岛 |
| `walk` | 从正式巡视出生点横向往返步行 |
| `audit` | 逐帧记录模拟耗时、各回调的主线程分配、进程托管分配、CLR 暂停时间、物理步数和反射遮挡图重建次数 |
| `audio-probe` | 在同一泊位记录 1×、20× 与 0× 运行时混音。可与 `audit` 和 `squall` 组合，输出 32 位浮点 WAV 与声部数据。见[音频回归](audio.md#回归) |
| `limit-60` | 以实际墙钟限制在 60 FPS，复查同一帧率预算下的分配量和 GC 暂停 |
| `without-paint` | 关闭屏幕油画以分离厚涂开销 |

整段指标写入 `user://voyage-replay-metrics.log`，逐帧数据写入同目录 `voyage-audit-*.csv`。[实施记录与最新实测](../tasks/voyage-north-reach.md)
