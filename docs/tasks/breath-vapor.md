# 巡视呼气白雾

| 派工项 | 约定 |
| --- | --- |
| 负责人 | scope |
| 分支与起点 | `codex/breath-pass`，`c4e773a` |
| 范围 | `game/breath_vapor/`、`tests/BreathVaporRender.cs` 及本记录 |
| 依赖 | 正式巡视逐帧提供相机、寒冷程度和世界坐标风速。下潜、切出巡视时调用 `Reset()`。 |

## 场景接入

实例化 [breath_vapor.tscn](../../game/breath_vapor/breath_vapor.tscn)，调用 `Advance(delta, eye, cold, windMps)`。风速单位为米/秒，方向指向下风方。寒冷度为零时立即清空。切换相机或在同一相机上长距离跳转会重新开始呼吸周期。

每次呼气从眼睛下方偏右的嘴部连续释放七团湿气。每团继承喷出瞬间的步行速度与头部朝向，随后由浮升、卷动和风力接管。约 2.4–2.9 秒开始下一口呼气。渲染在每团的三维密度场内积分，使用视锥近裁面和场景深度限制视线长度。凝结水滴的亮度取自场景光照和环境散射。

近口的水汽沿喷流中心凝结，随气团老化，边缘逐渐断成细缕。侧风先带动雾团，再沿横风方向拉长它。伸展后的消光系数按体积增长比例降低，让同一口白气铺开后自然变淡。

## 实机验证

Godot .NET 4.7.2 在 D3D12 Forward+ 下以 640×360、固定 60 FPS 完成实测。Debug 构建零警告、零错误。

```shell
dotnet build watcher.csproj
godot --rendering-method forward_plus --rendering-driver d3d12 --fixed-fps 60 --path . --script res://tests/BreathVaporRender.cs -- --capture --sequence
```

[像素回归](../../tests/BreathVaporRender.cs)核对正面、侧面、转头背向、相机进入烟团、明暗变化和近墙遮挡。测试比较两次方向相反的 12 m/s 侧风下雾团的画面重心，检查角色以 2.35 m/s 前行、气团完全消散、进入干燥环境与切换观察相机。

`--capture` 保存 SDR 对照图，`--sequence` 另存 36 帧吊桥远端实际暴雨海况下的呼气画面，位于 `.godot/breath-patrol/`。两项开关都可省略。
