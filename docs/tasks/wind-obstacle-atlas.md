# 白模障碍高度图

| 派工项 | 约定 |
| --- | --- |
| 负责人 | atlas |
| 分支与起始提交 | `codex/wind-obstacle-atlas` · `f078ebe` |
| 可写范围 | `tests/WindObstacleSurvey.cs`、`tests/WindObstacleSurveyTest.cs` 与本文 |
| 依赖 | 白模障碍场景提供网格节点，风线读取现有 Rh 高度图 |

## 高度图

`WindObstacleSurvey.Bake` 读取障碍组下的三角网格，将嵌套节点转换到障碍组坐标。每格裁剪与其相交的三角面，再记录最高处。旋转构件、斜屋顶和垂直薄壁使用同一计算，开放院落保持零高程。风线按每个竖直柱的屋顶高度避让，因此有顶通道下方也被视为障碍。

## 验证

`dotnet build` 以零警告、零错误完成。Godot 4.7.2 无界面运行 `WindObstacleSurveyTest`，嵌套旋转方梁、屋顶通道、开放院落、斜面高度、垂直薄壁和超出地图的网格检查全部通过。场景接入及实际 GPU 轨迹验证由协调者完成。
