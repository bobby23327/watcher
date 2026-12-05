# 深海动态墨迹模态弹窗

正式巡视全会话复用同一个 [LiquidPrompt](LiquidPrompt.cs)（CanvasLayer 30），由解耦的纯程序化深海动态墨迹引擎 [`game/ui/ink/`](../ink/) 驱动。通过 `Present` 提交提示类型、文案和最多三个抉择；调用方继续拥有存档、显示试用、回泊与检查点状态，弹窗统一负责输入捕获、焦点管理、错峰显现、确认扩散波与无障碍偏好。

## 引擎架构与锁定参数

- **核心着色器**：[frost_ink_modal.gdshader](../ink/frost_ink_modal.gdshader)（纯程序化各向同性 2D Simplex 梯度噪声、`fbm3` 双层域扭曲 + `fbm5` 轮廓 + 宏观波形防矩形边界 + 基于扭曲距离的有机飞溅墨滴 + 安全区 `-18 px` 防侵蚀钳制 + 外界/深核双 Early-Out）与 [frost_ink_aperture.gdshader](../ink/frost_ink_aperture.gdshader)（设置页 3D 灯塔预览的动态撕裂墨孔遮罩）。
- **核心组件**：[InkModalConfig.cs](../ink/InkModalConfig.cs)（预设与主题调色板 `Abyssal` / `Charcoal` / `Frost` / `Crimson`）、[InkModalRenderer.cs](../ink/InkModalRenderer.cs)（紧凑动态包围盒渲染、信号驱动矩形缓存、高 DPI 自动 `SubViewport` 分辨率封顶、休眠零绘制）、[InkModalController.cs](../ink/InkModalController.cs)（公开 API `OpenModal` / `TriggerBurst` / `CloseModal` / `ResetImmediate` / `SetTheme` / `SetQuality` / `SetAppearance` / `SetWind`）、[InkUiTheme.cs](../ink/InkUiTheme.cs)（统一现代高清晰深海控件主题）。
- **锁定动效规格**：
  - 展开：`1.35s easeOutQuart`，关闭：`0.65s easeInQuart`（非阻塞异步消散，按下取消立即隐藏交互并交还控制权）。
  - 参数：`turbulence = 2.20`、`flowSpeed = 1.20`、`bleedRadius = 120.0`（按 1080p 短边自适应缩放）、`splatter = 1.50`、`maxDpr = 1.5`。
  - 错峰内容显现：`progress >= 0.45` 或 `t >= 0.14` 触发 `380 ms ease-out` 淡入与上移归位；确认/备选抉择触发 `0.55s` 向外撕裂墨水冲击波（`TriggerBurst`）。
  - 语义主题：常规确认使用 `Abyssal` 深海墨；危机弹窗（`KeeperRestore` / `VoyageExit` / `SettingsReset`）自动切换 `Crimson`。

## 正式路线与合成预算

在正式巡视验证显示试用、设置返回、重置全部、回泊、保存退出受阻与倒下重试，并在暴雨夜复查冻结带雨背景与弹窗取消恢复。全套玩家 UI 不向玩家暴露着色器调参面板，质量档位自动跟随画质预设；休眠态保持 0 次 Canvas 绘制、0 个 `_Process` 回调、0 托管每帧分配。[运行时回归](../../../docs/guides/runtime.md#回归) · [暴雨夜用例](../../../tests/SeaInkPatrolTest.cs)

在 RTX 4060 Laptop 上以 D3D12、1920×1080、HDR 2D、2× MSAA 配对测量（见 `.godot/frost-ink-budget.log`）：空闲 Canvas 恒为 `0–0` 绘制；微交互与字幕 `+0.4477 ms`、发现暗记 `+0.2925 ms`、暂停浮卡 `+0.6307 ms`、设置双岛 `+0.7338–0.9318 ms`、最重操作页叠加三抉择模态弹窗 `+0.7692 ms`（总 P95 `1.5620 ms`）、值班簿详情 `+0.6626 ms`，10 项工况全部通过预算门禁。[界面预算用例](../../../tests/SeaInkBudget.cs)

## 回归测试与独立预览

独立无调参预览场景 [LiquidModalShowcase.tscn](LiquidModalShowcase.tscn)（`Space`/`Esc` 开关、`B` 触发冲击波）及全流程自动化测试：

~~~powershell
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/LiquidModalTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 --audio-driver Dummy --script res://tests/LiquidModalTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1920x1080 --audio-driver Dummy --script res://tests/SeaInkBudget.cs
~~~
