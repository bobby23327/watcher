# 油画合成器退场

图形负责人从 `codex/watcher-refactor-graphics` 的 `dbb5425` 开始修复。范围包括油画合成器、持有场景渲染缓冲区的计时探针，以及湿镜头实机测试的退场与复验。

## 复现与修复

集成日志记录了湿镜头像素断言全部通过后的进程异常退出。在 GPU 资源原始实现中，于场景退场的 `ProcessFrame` 后触发一次托管回收，得到 43 条 `free_rid` 线程错误和退出码 `0xC0000005`。调用栈经过 `GodotObject.Finalize`。这次配置下，场景退场前的续体、下一次 `ProcessFrame` 及 `CallOnRenderThread` 探针均在 Godot 线程 1。

油画合成器与计时探针在渲染回调内归还临时 `RenderSceneBuffersRD` 托管引用。油画着色器、计算管线及采样器由独立的 C# 对象拥有，显式释放与原生 `NotificationPredelete` 都调度到渲染线程。回调独立于原生效果的寿命，并按分配的逆序归还句柄。

保持上述压力探针和原有 `ProcessFrame` 不变时，修复后同一用例退出 0，且无渲染线程错误。正式 `WetLensRender` 在 `finally` 中解绑越过水面的事件并释放场景，等待树退出和下一次 `FramePostDraw`，在渲染器仍存活时通过托管回收检查遗漏的资源引用。

## 验证

Godot 4.7.2 Mono，D3D12 Forward+，RTX 4060，固定步长 60。使用项目 Windows 入口运行 `tests/WetLensRender.cs` 与 `tests/OilPaint.cs`。前者三次连续退出 0，后者报告零个像素或控制器断言失败，四次日志均无错误。构建无警告，无界面导入通过。
