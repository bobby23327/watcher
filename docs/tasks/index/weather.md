# 天气、风雨与雷电任务记录

当前入口见[天气与云](../../weather-and-volumetric-clouds.md)、[天气过程与采样](../../guides/weather-runtime.md)、[体积云、云影与天空倒影](../../guides/cloud-rendering.md)和[风雨、飞沫与镜头](../../guides/storm-effects.md)。光照、月相和倒影配置见[昼夜光照与大气配置](../../guides/weather-runtime.md#昼夜光照与大气配置)。返回[任务索引](../README.md)。

## 过程、风雨和云

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [统一雨场、雨丝受光与门廊湿度](../rain-field-upgrade.md) | 实施 | 实验 | 三项候选已集成并完成首轮海陆回放与 GPU 验证，正式默认关闭。选项见[统一雨场实验](../../guides/weather-runtime.md#统一雨场实验) |
| [海岸天光与云缘](../coastal-daylight.md) | 实施 | 已落地 | 高日轨、天空方向补光与云缘采样，含七个时段、六种天气的概念与实机对照 |
| [云内闪电的前云遮挡与局部漏光](../cloud-lightning-depth.md) | 实施 | 已落地 | 厚薄云层透光与并发光源，含原速近海放电验证 |
| [云墙从远海形成，低雾横扫水面](../cloud-wall-refinement.md) | 实施 | 已落地 | 成形过程、侧光云边、墙内近水阵雾与固定机位实测 |
| [终局云墙的实景与帧时回放](../cloud-wall-replay.md) | 实施 | 已落地 | 永久覆盖前锋、多单体共存、局地遮光，含正式航行实景验证和原生 1080p 云通道计时。开场与续播见[终局云墙](../../guides/weather-runtime.md#终局云墙) |
| [体积云 GPU 与剪影回放](../cloud-render-replay.md) | 验证 | 已落地 | 原生 1080p 的追踪、合成和 MSAA 解析分项计时，固定天气和移动细栏杆画面对照 |
| [物理大气与分层空中透视](../daylight-atmosphere.md) | 实施 | 已落地 | 地平线太阳、大气查表及前景雾合成 |
| [体积云蓝噪声与云隙光](../daylight-cloud-compositor.md) | 实施 | 已落地 | 按环境时间推进采样及有界云隙光 |
| [低角度云影与直射光载体](../daylight-cloud-shadows.md) | 实施 | 已落地 | 双缓冲投影与岛心透射采样 |
| [天空方向补光与海天倒影](../daylight-reflection.md) | 实施 | 已落地 | 粗糙度预滤波及方向天空辐照度 |
| [程序化海洋与海天环境](../weather.md) | 实施 | 已落地 | 汇总海天程序化气象系统演进、风暴预览、雷电引导与各海况观测入口 |
| [天气过程与自动调度](../weather-process.md) | 实施 | 已落地 | `WeatherDirector` 与 `WeatherTimeline` 实现可复现过程编排、六种预览与剧情接管 |
| [玩法天气影响与局部采样](../weather-influence.md) | 实施 | 已落地 | `AddInfluence`、`SampleAt` 优先级叠加、通道覆盖与多站点隔离验证。现行优先级见[雷暴与局地影响](../../guides/weather-runtime.md#雷暴与局地影响) |
| [乳状云覆盖与光照](../weather-coverage.md) | 实施 | 已落地 | 全域云锋与 4 个局部圆形覆盖槽同步调控天空云囊、环境光、月光与雾 |
| [云影经过海面与岛岸](../sea-cloud-shadows.md) | 实施 | 已落地 | 历史记录中的双级云影均为 96²，并使用岛心 2×2 异步读回。现行近级 1,024 m / 96²、远级 16,384 m / 256²，见[云影规格](../../guides/cloud-rendering.md#天空云影和倒影的关系) |
| [海面上的云光](../sea-sky-reflection.md) | 实施 | 已落地 | 96² 方向图天空倒影及 `sea_reflection_occluder` 静态高度图遮挡优化 |

## 风线与测绘

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [风线完整回归](../wind-ribbon-full-validation.md) | 集成 | 已验收 | 在 D3D12 与 Vulkan 完成白模、真实西崖、暂停、镜头跳转与局地风全套回归 |
| [风线构图、轨迹与笔触](../wind-ribbon-upgrade.md) | 实施 | 已落地 | 44 槽双层风线（`ribbon_length_scale` 2.5）、三次 B 样条平滑与局地风速接线 |
| [风线笔触与抗锯齿](../wind-ribbon-look.md) | 实施 | 已落地 | 校验 `dry_brush.gdshader` 线头与尾迹随弧长老化亮度及抗锯齿 |
| [风线障碍导流](../wind-ribbon-flow.md) | 实施 | 已落地 | 实现风线在短墙前左右分流、高墙抬升与 40 m/s 逆转绕障 |
| [白模障碍场景 2 建筑群](../wind-obstacle-architecture.md) | 实施 | 已落地 | 构建 80 网格建筑群测试地台，校验拱门、连廊与薄墙几何净空 |
| [白模障碍高度图](../wind-obstacle-atlas.md) | 实施 | 已落地 | `WindObstacleSurvey.Bake` 采样三角面最高屋顶生成 0.5 m 格距风障高度图 |
| [白模障碍场景 2](../wind-obstacle-scene-2.md) | 验证 | 已验收 | 320×320 m 白模 24 组机位画面与 6 项轨迹/高度图探针全部通过 |

## 暴雨、近雷和声场

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [风暴反馈与港口通行](../storm-feedback-integration.md) | 集成 | 已验收 | 串联暴雨镜片、近雷声压、浪击震动、设施声场与港口越顶（新增 GPU 预算待独占确认） |
| [贴崖雨、降雨遮挡与扫光雨墙](../storm-rain-integration.md) | 实施 | 已落地 | 近中景雨随地形/塔身风场偏转速度，雨幕减密至 70% 并接入灯束共享密度 |
| [暴雨中的风向、材质雨声与近雷听觉](../storm-acoustics.md) | 实施 | 已落地 | 接入 `AmbienceBus` 方向风底、材质雨声与 `NearPealArrived` 听觉转头响应 |
| [近雷渲染与听者切换回归](../storm-flash-rendering.md) | 验证 | 已验收 | 验证接触阴影、暗适应恢复、声波折射，并修复切镜同帧抵达近雷的残余状态 |
| [海岛的空间雷声](../lightning-thunder.md) | 实施 | 已落地 | 雷声以 343 m/环境秒传播，支持暂停冻结、复闪去重与 1×/快进音高保持 |
| [海岛雷电回归](../lightning-regression.md) | 验证 | 已验收 | 检验近海落雷、小雷雨、超级单体云内亮区与切回海风渐灭时序 |
| [降雨深度的正式站点对照](../precipitation-cover-parity.md) | 验证 | 已验收 | 核验 256² R16F 遮雨深度图精度及业务渲染图层 24/25 位释放无污染 |
| [木桥板面雨溅](../bridge-rain-spray.md) | 实施 | 已落地 | 二十面体水滴与四颗飞溅水珠随桥板面法线与侧风运动 |
