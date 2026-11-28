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

## 运行静态预览

沿用米制。整理 GLB 时按上表摆正朝向和根原点，烘焙缩放，使模型根节点缩放为 1。把试单模型放入 `.godot/tripo/candidates/` 后依次传右手套和提梁路径。可加第三个目录参数，让场景保存阴天和暖侧光的截图后退出。

```powershell
& .\tools\godot.ps1 res://prototypes/keeper_models/pilot_review.tscn '--' res://.godot/tripo/candidates/right_glove.glb res://.godot/tripo/candidates/lantern_bail.glb
```

`1` 看正面，`2` 看斜侧，`3` 看侧面，`L` 切换阴天和暖侧光。控制台打印每件的包围盒和三角面数。场景内的袖口和黄铜轴座用于对齐。正式角色和其余装备在后续交付中校核 1.58 m 眼高、握点、钩门与环的净空。骨架、蒙皮、动作和玩法接入另行验收。
