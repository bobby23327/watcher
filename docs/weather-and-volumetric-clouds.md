# 天气与体积云

每个站点持有自己的天气状态。天气过程推进阶段，海况决定海天过渡，世界位置采样为玩家、设备和海岸提供风雨。天空、云影和海面天空倒影复用同一组天气输入。成熟云墙对锋前夕阳的遮挡沿光线估算，漫射天光随进入锋面的深度衰减。风雨强度在入墙 500 米时达到上限，墙内仍有阵风和雨带。[终局云墙](guides/weather-runtime.md#终局云墙)

独立站点默认从自动海风开场。正式 F5 / Windows Voyage Release 的新档进入撤离天气，导演从西南方距站 15 km 启动以 15 m/s 推进的成熟云墙，返航停电和发报接入尾声。调试云墙默认从上风方 8 km 处以 8 m/s 接近，随环境时钟逐步形成。[场景入口](guides/weather-runtime.md#场景入口与状态所有者) · [撤离导演](../game/narrative/EvacuationDirector.cs)

| 要查的内容 | 阅读入口 |
| --- | --- |
| 自动天气、导演接管、六种预览与岛时 | [天气如何推进](guides/weather-runtime.md#天气如何推进) |
| 小时级风场、气压预报与邻岛阵雨 | [小时级区域气候](guides/weather-runtime.md#小时级区域气候) |
| 手动覆写与玩法影响的采样顺序、对流单体成形、乳状云覆盖 | [局地风雨、事件与测点](guides/weather-runtime.md#局地风雨事件与测点) |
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
| 昼夜外观、月相、方向天光与云缘 | [昼夜光照与大气配置](guides/weather-runtime.md#昼夜光照与大气配置) · [日月、雾与雷电](guides/cloud-rendering.md#日月雾与雷电) |
| 局部玩法风雨或云区 | [AddInfluence](../world/weather/Weather.Programs.cs) · [SpawnStormCell](../world/weather/Weather.ConvectiveCells.cs) · [阶段区域降雨资源](../world/weather/processes/WeatherRainAreaEffect.cs) |
| 云影范围、采样节奏、倒影刷新 | [云影缓存](../world/weather/SeaCloudShadows.cs) · [倒影缓存](../world/weather/SeaSkyReflection.cs) |

设计背景见[天气过程与空间事件决策](decisions/2026-11-24-weather-programs.md)，专题记录见[天气任务索引](tasks/index/weather.md)。
