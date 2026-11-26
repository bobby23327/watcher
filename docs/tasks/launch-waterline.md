# 工作艇船壳水线

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 海面遮挡 |
| 分支与起始提交 | `codex/launch-waterline`，`9cb1685` |
| 修改范围 | 航行船壳注册、海面与卷浪材质、船壳剖面烘焙和渲染回归 |
| 依赖 | 船体模型公开 `stations` 和 `section`。船壳碰撞和驾驶台共用倾斜的 `Deck` 节点。 |

## 实现与验证

水线从工作艇的 12 个造型站位取样，每舷取龙骨至舷缘的 10 个点。片元用左右舷各自的三角面剖分求出当前高度的船壳半宽。超过舷缘的浪峰沿舷缘剪裁，龙骨下方和舷外仍显示海水。

在正式航行装配时将甲板注册给海面。每次绘制使用甲板的插值位姿更新主海面、外海卷浪和沙滩破浪，卸载小艇或海面时清除绑定。

在实际 D3D12 海面上，以无遮挡与隐藏海面的同像素样本校验船舱、船尾侧面、窄船首外侧、龙骨下方及释放小艇后的海面覆盖。测试包含平放和偏航、俯仰、横摇叠加的船体位姿。

```powershell
& .\tools\godot.ps1 --headless --import --build-solutions
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x400 --script res://tests/VoyageHullWaterlineTest.cs
```
