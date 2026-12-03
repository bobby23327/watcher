# 液态海墨弹窗

从仓库根目录运行演示。使用 Space 或 Esc 切换弹窗，Tab 在两个抉择之间切换，Enter 确认。Time Scale 可设为 0.15×，风速、网压、信号与减弱动态均可实时调整。

~~~powershell
& .\tools\godot.ps1 --rendering-driver d3d12 res://game/ui/liquid_modal/LiquidModalShowcase.tscn
~~~

给控制器绑定一个有尺寸的 Panel，Panel 子树中的 Label 或 RichTextLabel 填入 TextLayers，抉择按钮填入 Choices。为这些节点使用启用原生 MSDF 的字体，按钮样式用 StyleBoxEmpty。Panel 的实际大小决定墨面与外扩羽化区。用 Open() 读取 OriginUv，或在回调中把视口坐标交给 OpenAtViewportPoint()。当前展开与回吸共用同一落点。通过 WindDir、WindSpeed、VoltageSag、SignalIntegrity 和 ReduceMotion 传入环境与玩家偏好。

正常速度下，展开指令达到 100 ms 且波前进度至少为 0.65 时，控制器启用抉择并移入焦点。关闭指令立即归还焦点。物理时钟在首触与最终回吸使用短暂的连续接合区，余段使用指定展开和收起公式。收起的最后 75 ms 用于蒸发残湿。状态进入 Dormant 后控制器隐藏并停更。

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
