# 悬索桥木板与麻绳受力声

| 派工项 | 约定 |
| --- | --- |
| 负责人 | coastal-bridge-audio |
| 分支与起始提交 | `codex/coastal-bridge-audio`，`b647a5d` |
| 可写范围 | `world/soundscape/rope_strain/` 与本记录 |
| 集成依赖 | 将 `rope_strain.tscn` 实例化为桥的直接子节点。桥提供 `sample_deck_position(fraction: float) -> Vector3` 世界坐标，行走时将脚底原点的 `CharacterBody3D` 加入 `rope_bridge_rider` 组，站点通过 `IWindReceiver` 传入当前风。 |

## 声源与行为

四个单声道 WAV 分别模拟木板弯曲、板接头挤压、麻绳拉紧和绑扎处滑动。声源由阻尼共振与不等距摩擦脉冲合成。从仓库根运行 `node world/soundscape/rope_strain/source/render_strain.mjs` 可重建四个文件。运行时直接播放烘焙的短采样。

- 每 0.12 秒采样桥面载荷，复用当前行人的引用。脚底的水平位置投影到跨度后，再采样该处的实时桥面，校验横向净距和高度差。新载荷或沿桥移动一定距离时触发木声，靠近跨中略响。已有旋转和平移的桥可直接实例化此组件。
- 风致绳声依据跨中实际运动速度触发，风速决定两次触发之间的等待区间。无风时停止风致触发，行人的重量仍会让木板受力。
- 根节点上的 `contact_half_width`、`contact_above_deck` 与 `strain_spacing_metres` 分别调整可受力桥面宽度的一半、脚底检测高度和两次释放间的行走距离。选择 `Timber` 或 `Hemp` 可调整音量、衰减距离、近场范围、音高变化和采样素材。
- `set_weather(state: int) -> Error` 采用 `WatchStation.SeaState` 的三种状态，越界返回 `ERR_INVALID_PARAMETER`。单独 F6 打开组件时保持安静。总混音中各声源保留至多一个正在播放的短促发声。

## 验证

- Godot 4.7.2 完成导入和独立无界面启动。Mono 编辑器报告本机缺少 .NET SDK 9.0.22，GDScript 运行通过。
- 在旋转、平移且有垂向弧度和横摆的测试桥上验证了入树前设置天气、踏上桥面、原地停留、沿桥走动、离桥、阵风、静海及非法状态。两类声源的位置均与触发处的实时桥面一致。
- 使用 Godot 的 `AudioEffectCapture` 采集 Master 总线。测试声源在左前方 3.4 米时左声道能量高于右声道，60 米处两声道均为零。四个 PCM 文件总计 142,896 字节，时长 0.44–0.71 秒。再次烘焙的 SHA-256 完全一致。
