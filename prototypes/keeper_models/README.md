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

两件静态检查通过后再提交其余分件，先看灰模形体，再做 PBR。首个候选形体有缺陷时修一次输入参考图，再试同一件。第二个候选仍有关键形体缺陷时记录问题并停在试单阶段。

### 试单记录

| 部件 | Studio 任务与模型 | Godot 静态检查 |
| --- | --- | --- |
| [右手套首版](models/right_glove.glb) | 任务 `01a22407-0061-776b-acbc-82be7c9bc3dc`，模型 `01a22407-6018-7072-83da-40173af1b308` | 通过。6,060 三角面，单一闭合网格。五指和指缝清楚，腕口约 58 × 43 mm，可对齐参考袖口。 |
| 提梁首版 | 任务 `01a22408-526f-7ad9-a77d-a8db6a5eb0bf`，模型 `01a22408-99ad-7ee8-96b9-70ab11afc2e6` | 未通过。1,686 三角面，开口左上存在跨接面。GLB 和原始 FBX 都有 197 条边界边及 42 条非流形边。 |
| 提梁重试 | 任务 `01a22412-1734-7ce1-8e22-c807a1ee2963`，模型 `01a22412-5ee3-77a5-867e-efae0ca2b734` | 开口和 128 mm 轴端跨距符合参考。网格未通过。2,263 三角面分为 4 个连通分量，仍有 145 条边界边和 18 条非流形边。主体本身有 61 条边界边和 18 条非流形边。 |

提梁重试用同一轴端位置，把参考杆径从 5.3 mm 增至 6.8 mm 并平滑转角，便于四个方向读出杆身。开放形状和握柄尺寸沿用首版参考。P2 保持四边面灰模，`face_limit` 提到 1,200，并开启 `symmetry`。[正](reference/lantern_bail_retry/front.png) · [左](reference/lantern_bail_retry/left.png) · [背](reference/lantern_bail_retry/back.png) · [右](reference/lantern_bail_retry/right.png)

右手套采用 Studio 的 GLB 导出，解除网格压缩和量化后校准到实尺。提梁重试从原始 FBX 用 Godot 转换为 GLB 后校准轴端。移除分离面并尝试按亚毫米距离焊接的检查仍留下主体缺陷，本轮停在试单阶段。工作区缓存留有两版提梁、阴天和暖侧光对照。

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

## 运行静态预览

试单模型沿用米制和上表原点，缩放已烘焙到网格。依次传右手套和提梁路径。下面的命令用本轮入库的手套和工作区缓存的提梁重试件，可加第三个目录参数，让场景保存阴天和暖侧光的截图后退出。

```powershell
& .\tools\godot.ps1 res://prototypes/keeper_models/pilot_review.tscn '--' res://prototypes/keeper_models/models/right_glove.glb res://.godot/tripo/candidates/lantern_bail_v2_rejected.glb
```

`1` 看正面，`2` 看斜侧，`3` 看侧面，`L` 切换阴天和暖侧光。控制台打印每件的包围盒和三角面数。场景内的袖口和黄铜轴座用于对齐。正式角色和其余装备在后续交付中校核 1.58 m 眼高、握点、钩门与环的净空。骨架、蒙皮、动作和玩法接入另行验收。
