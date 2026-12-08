# 降雨用途共用雨场

| 记录项 | 内容 |
| --- | --- |
| 日期 | 2026-11-30 |
| 状态 | `部分落地` |
| 关联记录 | [降雨升级验证](../tasks/rain-field-upgrade.md) |

## 决定与理由

天气实例负责推进背景雨、对流单体、云墙和局地覆盖。各接收方读取同一代参数，按自己的采样位置求值。区分以 mm/h 计的雨率和以每米计的消光，可独立校准能见度。用受限标量公式生成 C#，着色器直接使用该公式。CPU 查询应支持任意世界位置与无界面运行，GPU 的视线积分复用现有半分辨率云通道。 [天气快照](../../world/weather/Weather.RainField.cs) · [公式生成](../../tools/generate_rain_field.ps1)

## 影响与复查条件

启动参数 `--` 后的 `rain-upgrade` 省略时取 `Off`，`rain-upgrade=all` 可试用整组效果。成组默认启用待验收。雨丝受光、共享雨场与门廊湿度须分别通过海陆画面和零 GPU 净增验证，再通过联合对照。局部旗标用于复现和定位开销。待局地雨密度或多次采样成为主要耗时，再复查共享 GPU 缓存的成本。 [参数解析](../../world/weather/rain_field/RainUpgradeFeatures.cs) · [海陆回放](../../tests/RainUpgradeReplay.cs) · [配对计时](../../tools/measure_rain_upgrade.ps1)
