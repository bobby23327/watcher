# 守望员模型生成与试单

首批交付全身守望员、海事对讲机、防风灯、钥匙组和胸钩。固定一套制服，沿用带长后檐雨帽、高领肩披和蓝灰裤的守望员三视图。以成年人体比例和低饱和手绘色块塑形，光照、高光和透明度在 Godot 预览中验收。

| 资产 | Tripo 独立网格 | 造型和表面 |
| --- | --- | --- |
| 守望员 | 制服主体、头、雨帽、手套 | 衣身与袖子连续，裤和靴归入制服主体。橄榄油布、蓝灰裤、黑胶靴和哑光深棕皮手套。一只手套镜像两侧。 |
| 海事对讲机 | 机身、左右发射键、指示灯、挂绳 | 暗蓝绿外壳、哑黑橡胶。天线和格栅归机身，指示灯独立发光。 |
| 防风灯 | 灯身和护架、提梁、玻璃罩、灯芯 | 暗黄铜与氧化钢。提梁绕轴，玻璃透明，灯芯独立发光。 |
| 钥匙组 | 钥匙环、主钥匙、备用钥匙 | 暗黄铜，环和钥匙头用真实几何开孔。 |
| 胸钩 | 钩体、弹簧门、皮革固定带 | 暗黄铜和棕皮，磨损集中在钩底。三处挂点复用一款胸钩。 |

## 两件试单

先用 [Studio MCP](../../docs/guides/asset-pipeline.md#接通-studio-mcp) 上传两套四视图。每张图是以现有装备尺寸和手型为参照的独立正交图。用 `smart_mesh`、`Nexus-v2.0-20260801`、`quad: true`、`texture: false` 分别提交。手套的 `face_limit` 取 3,000，提梁取 800。保留每件的参考图、参数、任务 ID、模型 ID 和验收时的实际三角面数。

| 部件 | 四视图 | 米制原点和检查项 |
| --- | --- | --- |
| 右手套 | [正](reference/glove/front.png) · [左](reference/glove/left.png) · [背](reference/glove/back.png) · [右](reference/glove/right.png) | 手腕为原点，指尖朝 +Y，手背朝 +Z。参考外框约 114 × 218 × 61 mm。检查掌面到五指的连通、手指净空和腕口与袖口重叠。 |
| 灯提梁 | [正](reference/lantern_bail/front.png) · [左](reference/lantern_bail/left.png) · [背](reference/lantern_bail/back.png) · [右](reference/lantern_bail/right.png) | 两铰点中点为原点，转轴沿 X，握柄在 Y = 0.167 m。铰点跨距 128 mm，整体宽约 159 mm。检查杆截面、真实开口和轴端对齐。 |

试单原定两件静态检查通过后再提交其余分件。手套通过，第二版提梁及其 Remesh 结果形体通过、拓扑未通过。提梁转为手动修复待办，其他分件继续按灰模、贴图和 PBR 的顺序制作。

### 试单记录

| 部件 | Studio 任务与模型 | Godot 静态检查 |
| --- | --- | --- |
| [右手套首版](models/right_glove.glb) | 任务 `01a22407-0061-776b-acbc-82be7c9bc3dc`，模型 `01a22407-6018-7072-83da-40173af1b308` | 通过。6,060 三角面，单一闭合网格。五指和指缝清楚，腕口约 58 × 43 mm，可对齐参考袖口。 |
| 提梁首版 | 任务 `01a22408-526f-7ad9-a77d-a8db6a5eb0bf`，模型 `01a22408-99ad-7ee8-96b9-70ab11afc2e6` | 未通过。1,686 三角面，开口左上存在跨接面。GLB 和原始 FBX 都有 197 条边界边及 42 条非流形边。 |
| 提梁重试 | 任务 `01a22412-1734-7ce1-8e22-c807a1ee2963`，模型 `01a22412-5ee3-77a5-867e-efae0ca2b734` | 开口和 128 mm 轴端跨距符合参考。网格未通过。2,263 三角面分为 4 个连通分量，仍有 145 条边界边和 18 条非流形边。主体本身有 61 条边界边和 18 条非流形边。 |

提梁重试用同一轴端位置，把参考杆径从 5.3 mm 增至 6.8 mm 并平滑转角，便于四个方向读出杆身。开放形状和握柄尺寸沿用首版参考。P2 保持四边面灰模，`face_limit` 提到 1,200，并开启 `symmetry`。[正](reference/lantern_bail_retry/front.png) · [左](reference/lantern_bail_retry/left.png) · [背](reference/lantern_bail_retry/back.png) · [右](reference/lantern_bail_retry/right.png)

右手套采用 Studio 的 GLB 导出，解除网格压缩和量化后校准到实尺。提梁重试从原始 FBX 用 Godot 转换为 GLB 后校准轴端。移除分离面并尝试按亚毫米距离焊接的检查仍留下主体缺陷。工作区缓存留有两版提梁、阴天和暖侧光对照。

### 提梁 Remesh 复查

针对第二版提梁执行一次 Studio MCP `tripo_remesh_model`，输出选三角面，`face_limit` 为 3,000。任务 `01a2242b-4a57-701c-9dd0-8cfc18a85105`，结果模型 `01a2242b-5ffb-7d46-8a72-8ceb46dd4831`。对输出 GLB 解除网格压缩和量化，按第二版的 175.027 mm 总高统一缩放，再在 Godot 预览场景内测量轴距。

| Godot 检查 | 第二版 | Remesh 结果 |
| --- | ---: | ---: |
| 中央开口净宽，距轴线高 80 mm | 140.582 mm | 140.580 mm |
| 两端轴距 | 128.000 mm | 128.001 mm |
| 三角面 | 2,263 | 2,263 |
| 开边 | 145 | 145 |
| 非流形边 | 18 | 18 |

阴天正视和暖侧光斜视下，中央开口完整，两端与轴座的偏差均小于 0.002 mm。开边与非流形边数没有减少，拓扑验收未通过。候选 GLB 和两张截图分别保留在 `.godot/tripo/candidates/lantern_bail_remesh.glb` 和 `.godot/tripo/review_remesh/`。

### 提梁手修待办

手修从第二版 Studio 模型 `01a22412-5ee3-77a5-867e-efae0ca2b734` 或其实尺候选 `.godot/tripo/candidates/lantern_bail_v2_rejected.glb` 开始。清掉脱离杆身的面片，修复主体接缝和重复或交叠面。保留中间净空、握柄轮廓与两端轴座位置。修完用下方 Godot 场景复查，在 1 μm 坐标网格下重新统计开边与非流形边，两项都为 0 才通过。提梁独立交付，灯身和护架按同一对 128 mm 轴座继续生成。

## 人物和道具首版

用现有角色的肩披、袖口和靴型，以及装备实尺接口制作 17 套独立四视图。每件各提交一次 Studio MCP `tripo_multiview_to_model`，参数为 `smart_mesh`、`Nexus-v2.0-20260801`、`quad: true`、`texture: false`。原始 FBX 用 Godot 转成 GLB，正面转到 +Z，按参考的最大尺寸统一缩放，各分件保留装配坐标。人物采用 A 姿势，双靴底为地面。

表中记录 Studio 首版。原始制服 GLB 可从提交 `7f4dd15` 取回，当前路径使用下方记录的修复版。

| 分件 | 四边面目标 / 实际三角面 | 开边 / 非流形边 | Studio 任务 / 模型 |
| --- | ---: | ---: | --- |
| [制服主体](models/batch/keeper_uniform.glb) · [四视图](reference/batch/keeper_uniform/) | 8,000 / 14,745 | 1,116 / 48 | `01a22440-0abf-7b93-badc-0e07d5fb8be6` / `01a22440-8485-7ef3-a3ba-8ba718e77c6a` |
| [头](../../game/keeper/keeper_head.glb) · [四视图](reference/batch/keeper_head/) | 4,500 / 9,041 | 437 / 6 | `01a22441-2bd4-7565-9fb4-9dd62a2066fd` / `01a22442-13ff-7e2c-be85-8bfb55c6c5d2` |
| [雨帽](../../game/keeper/keeper_hat.glb) · [四视图](reference/batch/keeper_hat/) | 2,200 / 3,828 | 466 / 2 | `01a22441-339a-79b7-8d54-aed4fe7a013d` / `01a22442-1d65-749c-a031-3f8e074910d6` |
| [对讲机机身](models/batch/radio_body.glb) · [四视图](reference/batch/radio_body/) | 3,400 / 6,419 | 813 / 221 | `01a22440-124f-7766-b6c5-4e313bfda3e5` / `01a22440-64c2-7dd8-aaa6-9cb833c2d79e` |
| [左发射键](models/batch/radio_ptt_left.glb) · [四视图](reference/batch/radio_ptt_left/) | 650 / 1,388 | 0 / 0 | `01a22445-6e51-7123-bd57-d3934f594be6` / `01a22445-b467-7a6e-8a66-ac32ac615d71` |
| [右发射键](models/batch/radio_ptt_right.glb) · [四视图](reference/batch/radio_ptt_right/) | 650 / 1,244 | 120 / 0 | `01a22445-a3c4-7b69-883b-30b8ca79d48b` / `01a22445-eedc-7754-bc7c-a6393a4d2d08` |
| [指示灯](models/batch/radio_indicator.glb) · [四视图](reference/batch/radio_indicator/) | 500 / 1,076 | 0 / 0 | `01a22445-d8fe-72d7-a321-d2a1d8e0e35e` / `01a22446-17da-7ee5-ade5-2ca437b43282` |
| [对讲机挂绳](models/batch/radio_lanyard.glb) · [四视图](reference/batch/radio_lanyard/) | 1,500 / 3,069 | 150 / 114 | `01a22446-0ee8-7cf8-92b5-5c81b78df50a` / `01a22446-59a5-7d76-9e46-a198203c1a0f` |
| [灯身和护架](models/batch/lantern_body_guard.glb) · [四视图](reference/batch/lantern_body_guard/) | 3,800 / 7,014 | 818 / 0 | `01a22444-8c17-73c4-905a-81519379eb22` / `01a22444-eaaa-7796-baca-fbd0a19d9417` |
| [玻璃罩](models/batch/lantern_glass.glb) · [四视图](reference/batch/lantern_glass/) | 1,200 / 2,387 | 52 / 21 | `01a22444-946b-7081-807f-13c0f419be56` / `01a22444-df30-74a9-bd36-3a67539a806e` |
| [灯芯](models/batch/lantern_wick.glb) · [四视图](reference/batch/lantern_wick/) | 600 / 1,146 | 64 / 0 | `01a22446-444d-7c36-abca-f9803d873264` / `01a22446-7224-747e-8e6c-caaf962976b0` |
| [钥匙环](models/batch/keys_ring.glb) · [四视图](reference/batch/keys_ring/) | 1,000 / 1,980 | 0 / 0 | `01a22445-03a1-728c-b826-b279bddf536c` / `01a22445-49c1-744e-9b9c-27478b4460e2` |
| [主钥匙](models/batch/key_primary.glb) · [四视图](reference/batch/key_primary/) | 950 / 1,790 | 8 / 0 | `01a22446-7972-7303-8d49-809f5602f590` / `01a22446-b828-7706-9a67-c68e61a11973` |
| [备用钥匙](models/batch/key_spare.glb) · [四视图](reference/batch/key_spare/) | 950 / 2,072 | 0 / 0 | `01a22446-b525-7396-884b-6c745e1bf871` / `01a22446-fa19-76d3-8af5-00cf91a65115` |
| [胸钩钩体](models/batch/chest_hook_body.glb) · [四视图](reference/batch/chest_hook_body/) | 1,500 / 2,920 | 26 / 0 | `01a22445-0c0c-7d70-85b8-9b8a3c8740f2` / `01a22445-77bc-7523-abe8-d4e2be282fee` |
| [弹簧门](models/batch/chest_hook_gate.glb) · [四视图](reference/batch/chest_hook_gate/) | 650 / 1,191 | 29 / 0 | `01a22447-0be8-7978-ba7d-0f4ecf84cc53` / `01a22447-4bae-7580-ae5c-8198f944f6f8` |
| [皮革固定带](models/batch/chest_hook_tab.glb) · [四视图](reference/batch/chest_hook_tab/) | 1,000 / 1,982 | 0 / 0 | `01a22447-1342-75a3-a122-7d3408437a1c` / `01a22447-56ef-7147-8506-29a8216fdbaa` |

在 Godot 对米制 GLB 按 1 μm 坐标网格统计边。左发射键、指示灯、钥匙环、备用钥匙和皮革固定带均为 0 / 0，其余 12 件进入拓扑待修。闭合的备用钥匙仍有两个连通分量，皮革固定带的主带、背片和铆钉分离。装配预览可查看袖口、头帽和道具配合，胸钩门与钩尖保留可见间隙。

钥匙环、主钥匙和备用钥匙的实际开孔正视净宽分别约为 24.11、11.25 和 9.30 mm。防风灯按 128 mm 基准布置两个提梁轴座标记。玻璃和灯芯使用预览材质，PBR 和动态装配单独验收。

[完整人物场景](keeper_static.tscn)可以作为一个节点实例化。制服主体、头、雨帽、双手套各自为子节点，左手套复用右手套镜像，人物保留 1.58 m 眼高标记。[批次装配预览](batch_review.tscn)包含人物、对讲机、防风灯、钥匙和胸钩。

```powershell
& .\tools\godot.ps1 res://prototypes/keeper_models/batch_review.tscn
```

`1` 到 `5` 切换五套装配，`F` 正视，`R` 斜视，`B` 背视。在命令尾加 `'--' res://.godot/tripo/review_batch` 可以保存每套装配的正视和斜视图。

### 制服袖口与领口局部修复

保留两侧袖口内圈，去掉重叠小面，将袖口接回袖筒并补上里衬。重新连接衣身和外领，补齐内领、肩披和附近扣件的内侧。修复后的制服有 18,288 个三角面。头、雨帽和两只镜像手套在 [人物场景](keeper_static.tscn) 中各自独立，左右手套的腕轴和位置按袖筒重新对齐。

Godot 读取装配场景中导入网格的顶点和索引，再以 1 μm 坐标网格合并计数。袖口检查范围为 `|X| > 0.255 m`、`0.87 m < Y < 1.07 m`，领口范围为 `|X| ≤ 0.15 m`、`Y > 1.410 m`。

| 检查区域 | 修前开边 / 非流形边 | 修后开边 / 非流形边 |
| --- | ---: | ---: |
| 右袖口 | 185 / 16 | 0 / 0 |
| 左袖口 | 188 / 14 | 0 / 0 |
| 领口 | 328 / 8 | 0 / 0 |
| 制服整体 | 1,116 / 48 | 357 / 10 |

两侧袖口各 55 个原始边圈点全部保留，沿袖筒轴看开口约为 90.7 × 89.4 mm。九点射线采样中最浅的袖筒净深约为 298 mm，校准后的两只手套在袖口内的最小采样净空均约为 12 mm。

制服外包围盒仍为约 923.9 × 1,488.0 × 399.1 mm。800 × 800 的正视、斜视和侧视对照中，各视角至少 95% 的外缘采样坐标相同，补缝后的袖口和领口附近存在局部像素变化。装配预览保留 1.58 m 眼高标记。此时制服其余部位还有开边和非流形边。

### 制服整体拓扑复查

以提交 `f94b60a` 为基准，修补衣襟内侧、衣摆、肩袖上缘、靴底和扣件背面的接缝，并缝合裤管与靴口。分离五处只在一个顶点接触的面组，顶点移动 0.012 mm，位置避开袖口边圈和领口。修复后的[制服 GLB](models/batch/keeper_uniform.glb)有 18,932 个三角面。

| Godot 装配网格 | 修前 | 修后 |
| --- | ---: | ---: |
| 整件制服开边 | 357 | 0 |
| 整件制服非流形边 | 10 | 0 |

从装配场景导入后的网格，以 1 μm 坐标网格复查。每条边连接两个绕向相反的面，每个顶点周围都有一圈连续的三角面。制服外包围盒与基准一致。800 × 800 的外轮廓对照中，正面最大偏差为 2 像素，斜侧约 1.4 像素，侧面轮廓重合。

两侧袖口各保留 55 个原边圈点，开口约 90.7 × 89.4 mm，抽样袖筒净深约 298 mm，装上手套后的最小采样净空约 12 mm。领口三角面全部保留，九点抽样的最小净深仍约 41.2 mm。头、雨帽和手套各自实例化，整套仍供静态灰模验收。

## 人物灰模蒙皮预览

[蒙皮场景](keeper_rigged.tscn)沿用[现有角色](../../game/keeper/keeper.glb)的 57 根骨骼、层级、局部静止变换和逆绑定矩阵。[制作脚本](authoring/skin_keeper.py)将 A 姿势灰模拟合到游戏的 −Z 朝向和绑定姿势，给肩披、袖筒、裤管和靴筒设置过渡权重。两只手套各用一张蒙皮网格，每指随掌指关节和两节指骨弯曲。头和雨帽保持独立资源，通过 `Head` 的骨骼附件刚性跟随。[静态 A 姿势](keeper_static.tscn)保留作制作基准。

[姿势预览](rig_review.tscn)调用项目的手臂、手指和腿部求解器。按 `1` 到 `4` 看绑定、伸手指向、模拟握柄和屈膝迈步。按 `F`、`R`、`B` 切换正面、斜侧和背面。

```powershell
& .\tools\godot.ps1 res://prototypes/keeper_models/rig_review.tscn
```

Godot 导入后逐项对比了骨名、父级和静止变换。四个姿势中，制服的 18,932 个三角面和每只手套的 6,060 个三角面均保持 0 开边、0 非流形边，无折叠到同一点的三角面。两侧袖口原边圈的投影尺寸均约为 90.7 × 89.4 mm，四姿势下手套截面距袖口内圈最小 7.1 mm。绑定姿势的眼高标记仍为 1.58 m，转头时头和雨帽一同跟随。肩披和袖顶交界仍可见灰模折线。行走和换手过程中的穿插以及头帽拓扑留待后续验收。

[正式角色场景](../../game/keeper/keeper.tscn)复用同一套制服、头、雨帽和手套网格。制服和手套由下列命令重烘焙到 [keeper_skin.glb](../../game/keeper/keeper_skin.glb)，并写入底色与随蒙皮移动的纹理坐标。姿势预览以灰模显示。

```powershell
python prototypes/keeper_models/authoring/skin_keeper.py
& .\tools\godot.ps1 --headless --import
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
```

### 实际持物与双手插槽

人物场景的 `LeftHand/Grip` 和 `RightHand/Grip` 分别通过骨骼附件跟随 `HandL` 和 `HandR`。持物作为插槽的子节点，将物品自身 `LeftGrip` 或 `RightGrip` 的逆变换设为物品局部变换即可对齐。预览直接装配项目的[海事对讲机](../../game/keeper/items/marine_radio.tscn)和[防风灯](../../game/keeper/items/hurricane_lantern.tscn)。

在[姿势预览](rig_review.tscn)里按 `5` 持物，按 `6` 看对讲机近景，按 `7` 看提梁近景。按住 `Space` 发射，松开复位。按 `Enter` 切换灯光。`F`、`R`、`B` 回到全身机位。

调整了手套近节与手掌、末节指腹与中节之间的权重。持物预览给求解半径分别加了 4.0 mm 和 3.6 mm 的指腹余量。发射键走满 3.4 mm 时指示灯亮红，松开时拇指随按键回位。防风灯可熄灭并重新点亮。

| Godot 持物表面采样 | 初次试握 | 调整后 |
| --- | ---: | ---: |
| 对讲机壳体最深穿入 | 7.90 mm | 0.05 mm |
| 左发射键最深穿入 | 3.46 mm | 0.68 mm |
| 防风灯提梁最深穿入 | 3.68 mm | 0.28 mm |

首次静态持物验收覆盖待机、按键行程中、按到底、释放中、复位和灯熄灭。对讲机四指距壳体最近处均在 1.5 mm 内，握提梁的五指均在 0.8 mm 内。实际握点与插槽的位置误差小于 0.02 mm。两侧袖口及内侧有手套的截面最小采样净空 7.2 mm，制服和双手套仍各为 0 开边、0 非流形边。检查覆盖左手对讲机和右手防风灯的持物姿势。

### 持物动画

[姿势预览](rig_review.tscn)中的三段循环共用灰模骨骼、握点和真实道具。按 `P` 暂停或继续，`6` 和 `7` 可在播放中跟看两手近景。按 `F`、`R`、`B` 回到全身机位，按 `Enter` 切换灯光。

| 键 | 动作 | 表现 |
| --- | --- | --- |
| `8` | [持物待机](../../game/keeper/KeeperIdleAnimation.cs) | 8.4 秒。双脚站稳，呼吸有深浅变化，视线先转向右侧，肩、骨盆和提灯随后跟上，再错开回落。 |
| `9` | [提灯巡走](../../game/keeper/KeeperWalkAnimation.cs) | 1.22 秒两步，约 0.92 米/秒。脚跟接地，脚掌承重，脚尖离地。胸和骨盆反向转动，左手稳住对讲机，右手提灯随步滞后。 |
| `0` | [抬机发话](../../game/keeper/KeeperRadioAnimation.cs) | 5.2 秒。先收身看向对讲机，再抬至嘴侧。到位后按住实际发射键，松键再放低，侧耳听回音后归位。 |

巡走从实际靴底点计算滚动支点和离地高度。提灯使用道具的摆动积分，手腕随整根提梁转动。袖口末段增加腕骨权重，让开口随腕部弯曲，并沿袖筒逐渐过渡。绑定网格的轮廓、开口和骨骼均沿用上一版。[共用骨骼驱动](../../game/keeper/KeeperMotionRig.cs) · [蒙皮脚本](authoring/skin_keeper.py)

Godot 以 120 帧/秒复查了三段循环。脚跟、全掌和脚尖承重时各自保持落脚点，摆步最高净空约 86 mm。两件道具的握点位置误差均小于 0.02 mm。发射键实际行程为 3.4 mm，放低对讲机前复位。28 个关键姿势中，袖口最小采样净空为 3.96 mm，袖内有手套的截面也保持净空。制服和两只手套在这些姿势下各为 0 开边、0 非流形边，原有静态姿势及持物操作复查通过。

正式角色也读取这三段姿势，步频和落脚随实际位移调整。具体操作和回归见[巡视与站点](../../docs/guides/runtime.md#手持物品)。

第一人称隐藏头帽时，制服领口由随胸骨蒙皮的织物内衬封闭。烘焙脚本按现有领口的截面拟合内衬边缘，并将它并入制服表面。[头帽与领口回归](../../tests/KeeperHeadShadow.gd)检查第一人称可见层和领口覆盖。正式码头上下梯可用 [交互回放](../../tests/WatchPlayerInteractionTest.cs) 的 `--quay-ladder-only --capture-ladder-view` 复查。

## 运行试单预览

试单模型沿用米制和上表原点，缩放已烘焙到网格。依次传右手套和提梁路径。下面的命令用本轮入库的手套和工作区缓存的提梁重试件，可加第三个目录参数，让场景保存阴天和暖侧光的截图后退出。

```powershell
& .\tools\godot.ps1 res://prototypes/keeper_models/pilot_review.tscn '--' res://prototypes/keeper_models/models/right_glove.glb res://.godot/tripo/candidates/lantern_bail_v2_rejected.glb
```

`1` 看正面，`2` 看斜侧，`3` 看侧面，`L` 切换阴天和暖侧光。控制台打印每件的包围盒和三角面数。场景内的袖口和黄铜轴座用于对齐。正式角色和其余装备在后续交付中校核 1.58 m 眼高、握点、钩门与环的净空。骨架、蒙皮、动作和玩法接入另行验收。
