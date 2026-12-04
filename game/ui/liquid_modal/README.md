# 液态海墨弹窗

正式巡视在会话中复用一个弹窗。通过 `Present` 提交提示类型、文案和最多三个抉择。调用方继续拥有存档、显示试用、回泊与检查点状态。弹窗统一处理输入、初始焦点、回吸动画及界面偏好。鼠标触发时使用按钮内的落点，离开设置和系统触发的提示从中央展开。[正式弹窗控制器](LiquidPrompt.cs)

## 正式路线与合成预算

在正式巡视测试设置试用、设置返回、回泊、退出受阻和倒下后重试。在暴雨夜复查冻结背景与退出弹窗后的巡视恢复。最多同时绘制一个弹窗及三个抉择。常驻界面资源共用一份原始 1 MiB 墨图集和三份材质，收起后停止回调和绘制。设置预览继续沿用原尺寸和绘制次数上限。[运行时回归](../../../docs/guides/runtime.md#回归) · [暴雨夜用例](../../../tests/SeaInkPatrolTest.cs)

在 RTX 4060 上以 D3D12、1920×1080、HDR 2D 和 2× MSAA 配对测量操作设置页。页内 GPU P95 为 0.1970 ms，叠加三个抉择后为 0.2820 ms。四对 P95 增量为 0.0849、0.0865、0.0855 和 0.0846 ms，低于 0.25 ms 增量预算。每帧增加三个 Canvas 绘制调用。原始日志保存在 `.godot/liquid-prompt-integration/final-sea-ink-budget.log`。[界面预算用例](../../../tests/SeaInkBudget.cs)

同机以 Windows Voyage Release 和空应用缓存跑港湾开场，暂停后打开回泊确认、取消、再次打开并恢复巡视。对照包首次弹窗整帧为 22.929 ms。以 `d7d79935` 和本次改动构建的隔离包首次为 5.107 ms，153 帧首次展开窗口最慢 17.590 ms，低于 33.3 ms。两次开合未触发新的弹窗 ShaderRD 缓存写入或 Canvas 管线编译。原始证据保存在 `.godot/liquid-prompt-integration/recovery-A-1080-native` 和 `.godot/liquid-prompt-integration/recovery-V4-clean-cold`。

同一构建补齐港湾路线采到的 121 组 ShaderRD 缓存后，用新的空应用缓存跑完同一路线。两次打开的 Canvas 管线编译计数均为零，应用缓存全程为空。包身份、逐帧记录与完整展开截图保存在 `.godot/liquid-prompt-integration/recovery-V4-clean-bundled-cold-retry`。

## 独立演示

从仓库根目录运行演示。使用 Space 或 Esc 切换弹窗，Tab 在两个抉择之间切换，Enter 确认。Time Scale 可设为 0.15×，风速、网压、信号与减弱动态均可实时调整。

~~~powershell
& .\tools\godot.ps1 --rendering-driver d3d12 res://game/ui/liquid_modal/LiquidModalShowcase.tscn
~~~

给控制器绑定一个有尺寸的 Panel，Panel 子树中的 Label 或 RichTextLabel 填入 TextLayers，抉择按钮填入 Choices。为这些节点使用启用原生 MSDF 的字体，按钮样式用 StyleBoxEmpty。Panel 的实际大小决定墨面与外扩羽化区。用 Open() 读取 OriginUv，或在回调中把视口坐标交给 OpenAtViewportPoint()。当前展开与回吸共用同一落点。通过 WindDir、WindSpeed、VoltageSag、SignalIntegrity 和 ReduceMotion 传入环境与玩家偏好。

演示在展开指令达到 100 ms 且波前进度至少为 0.65 时启用抉择。正式弹窗在 400 ms 的墨面展开完成后启用抉择并移入焦点。关闭指令立即归还焦点。物理时钟在首触与最终回吸使用短暂的连续接合区，余段使用指定展开和收起公式。收起的最后 75 ms 用于蒸发残湿。状态进入 Dormant 后控制器隐藏并停更。

图集由 Node.js 离线生成。四个线性通道分别为周期梯度云雾、双尺度 Worley 纤维、低幅经纬与周期蓝噪声。纹理以 RGBA8 无损导入，原始像素占 1 MiB。三层材质读取相同的面板空间波前及全局 u_ui_paper_white。

~~~powershell
node game/ui/liquid_modal/build_ui_ink_atlas.mjs
& .\tools\godot.ps1 --headless --fixed-fps 120 --script res://tests/LiquidModalTest.cs
~~~

图形回归使用下列命令，并将 0.15× 的分阶段截图保存到 .godot/liquid-modal-qa/。

~~~powershell
New-Item -ItemType Directory -Force .godot/liquid-modal-qa | Out-Null
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 --audio-driver Dummy --script res://tests/LiquidModalTest.cs
~~~
