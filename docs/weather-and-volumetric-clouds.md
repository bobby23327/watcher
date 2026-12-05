# 天气与体积云

每个站点持有自己的天气状态。天气过程推进阶段，海况决定海天过渡，世界位置采样为玩家、设备和海岸提供风雨。天空、云影和海面天空倒影复用同一组天气输入。成熟云墙对锋前夕阳的遮挡沿光线估算，漫射天光随进入锋面的深度衰减。风雨强度在入墙 500 米时达到上限，墙内仍有阵风和雨带。[终局云墙](guides/weather-runtime.md#终局云墙)

| 要查的内容 | 阅读入口 |
| --- | --- |
| 自动天气、导演接管、六种预览与岛时 | [天气如何推进](guides/weather-runtime.md#天气如何推进) |
| 小时级风场、气压预报与邻岛阵雨 | [小时级区域气候](guides/weather-runtime.md#小时级区域气候) |
| 玩法风雨、对流单体、乳状云覆盖与测点 | [局地风雨、事件与测点](guides/weather-runtime.md#局地风雨事件与测点) |
| 游戏中哪些系统消费天气状态 | [天气如何传到场景](guides/weather-runtime.md#天气如何传到场景) · [风雨与镜头](guides/storm-effects.md) |
| 启动终局云墙，布置多团独立雷暴 | [事件入口和航程续播](guides/weather-runtime.md#终局云墙) · [云架与海陆遮光](guides/cloud-rendering.md#终局云墙) |
| 普通云带、乳状云、超级单体、重投影与缓存 | [体积云、云影与天空倒影](guides/cloud-rendering.md) |
| 验证时序或视觉表现 | [天气回归](guides/weather-runtime.md#回归) · [云渲染回归](guides/cloud-rendering.md#回归) |

## 常见调整入口

| 想调整的内容 | 使用的位置 |
| --- | --- |
| 自动过程列表、开场、阶段时长与风暴路线 | [天气场景](../world/weather/weather.tscn) · [过程资源](../world/weather/processes/) · 站点 `InitialProcess` |
| 区域气候配置、阶段权重与调试步进 | [小时级区域气候](guides/weather-runtime.md#小时级区域气候) · [天气场景](../world/weather/weather.tscn) |
| 导览预设、乳状云入场、开场雷击 | [预览目录](../world/weather/processes/previews/) · `Weather.MammatusBuildSeconds` · [放电配置](../world/weather/processes/LightningOpeningCue.cs) |
| 云层高度、云带疏密、卷云、平流与翻卷 | [云密度与边界](../world/weather/maritime_cloud_density.gdshaderinc) · [云体噪声与翻卷](../world/weather/cloud_volume.gdshaderinc) · [天空光照](../world/weather/maritime_sky.gdshaderinc) · [云风](../world/weather/CloudWind.cs) |
| 日出至日落的直射、朝向天空的环境光与云缘清晰度 | [日月、雾与雷电](guides/cloud-rendering.md#日月雾与雷电) · [天气概念板与同机位实拍](tasks/coastal-daylight.md) |
| 局部玩法风雨或云区 | [AddInfluence 与 SpawnStormCell](../world/weather/Weather.Programs.cs) · [阶段区域降雨资源](../world/weather/processes/WeatherRainAreaEffect.cs) |
| 云影范围、采样节奏、倒影刷新 | [云影缓存](../world/weather/SeaCloudShadows.cs) · [倒影缓存](../world/weather/SeaSkyReflection.cs) |

设计背景见[天气过程与空间事件决策](decisions/2026-11-24-weather-programs.md)，专题记录见[天气任务索引](tasks/index/weather.md)。
