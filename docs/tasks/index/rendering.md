# 画面、灯塔与镜头任务记录

当前操作见[渲染链路](../../rendering.md)、[厚涂、油画与显示](../../guides/oil-paint.md)与[灯塔与体积光](../../guides/lighting.md)。返回[任务索引](../README.md)。

## 油画与显示

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [04 号灯塔的昼夜与油画材质](../nordic-light.md) | 实施 | 已落地 | 建立昼夜、天气、厚涂材质与 Rec.709 灰阶明度参考基准 |
| [Kuwahara 软权重与 1080p 笔触尺度](../oil-paint-soft-scale.md) | 实验 | 已落地 | 引入象限方差倒数四次方软权重并按 1080p 参考高度连续缩放半径 |
| [4K 日常薄涂的 10 px 融合统计核](../oil-paint-tile-10.md) | 性能 | 已落地 | 将融合共享内存核从 8 px 扩至 10 px，覆盖 4K 日常薄涂半径为单次派发 |
| [油画合成器退场](../oil-paint-render-lifetime.md) | 实施 | 已落地 | 修复 `OilPaintEffect` 与计时探针退树时 GPU 资源释放导致的 `free_rid` 崩溃 |
| [灯塔屋檐的黑心白闪](../msaa-edge-radiance.md) | 实施 | 已落地 | 修复 MSAA 边缘质心外插导致屋檐水幕与羽毛粗糙度为负并产生非有限亮斑的问题 |
| [2026-11-25 云与渲染回归](../visual-regression-2026-11-25.md) | 验证 | 历史样本 | 归档 `4641376` 基线下的油画、体积光、湿膜、飞沫与 HDR 像素及 GPU 历史数据 |

## 日照、灯塔与雾

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [海雾中的低角度太阳](../solar-disc-haze.md) | 实施 | 已落地 | 统一太阳圆盘与无云天空穿过贴海海雾时的消光耦合 |
| [灯塔雾光、反弹光、倒影与 HDR](../beacon-lighting.md) | 集成 | 已验收 | 汇总主灯体积雾、雾流、反弹光、积水倒影、HDR 与 6.5 km 远光锥集成验收 |
| [灯塔扫过夜间海面](../beacon-sea-visual.md) | 实施 | 已落地 | 接入 `LowerSpill` 向下扫光并在夜间海上机位验证琥珀与紫色滤光海面增量 |
| [灯塔扫光中的异质海雾](../beacon-fog.md) | 实施 | 已落地 | 接入随风平流的 `MarineFog` 密度场，窗框遮挡阴影切出体积光暗楔 |
| [风廊门口的三维雾流](../beacon-flow.md) | 实施 | 已落地 | 灯室 24×16×24 格点 20 Hz 流体输运，门洞交换海雾并受墙体障碍投影约束 |
| [灯室雾团向实体表面的单次散射](../beacon-mistlight.md) | 实施 | 已落地 | `LanternMistScatter` 沿灯口采样雾密度并用局部 `OmniLight3D` 补墙顶散射 |
| [旋转主灯的局部反弹光](../beacon-bounce.md) | 实施 | 已落地 | 挂载 `ColumnarCliffs` 与 `LanternChamber` 两个 `VoxelGI` 提供运行时局部间接光 |
| [石阶积水、湿岩与静海镜像](../beacon-reflections.md) | 实施 | 已落地 | 实现门廊与桥头 256² HDR 积水反射、湿岩 18.5 m 地形遮挡与静海平面反射 |
| [灯芯、闪电与 HDR 镜头辉光](../beacon-hdr.md) | 实施 | 已落地 | 接入 D3D12 HDR 请求、SDR ACES+LUT / HDR AgX 曲线切换与线性辉光上限 |
| [浪冠透光](../sea-scattering.md) | 实施 | 已落地 | 按波高与水平压缩估算光程，实现背光薄浪冠的方向性次表面散射近似 |

## 镜头与呼吸

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [巡视玩家的风暴镜头](../storm-optics.md) | 实施 | 已落地 | `PatrolStormOptics` Canvas 层实现上限 1,536 水珠/4,096 水痕段折射与干燥 |
| [巡视呼气白雾](../breath-vapor.md) | 实施 | 已落地 | `PatrolBreathVapor` 寒冷呼吸三维雾团，受风速平流、角色移动与近墙深度遮挡 |
