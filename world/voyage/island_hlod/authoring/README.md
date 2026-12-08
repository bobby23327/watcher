# 岛屿 HLOD 烘焙

从目标 worktree 根目录运行。源模型和材质由 Godot 导入，烘焙器使用仓库对应版本的 .NET 编辑器。

```powershell
& .\tools\godot.ps1 --headless --import
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --headless --script res://world/voyage/island_hlod/authoring/BakeIslandHlod.cs
& .\tools\godot.ps1 --headless --script res://world/voyage/island_hlod/authoring/BakeIslandHlod.cs '--' --check
```

在参数分隔符 `'--'` 后传入 `watch_station`、`legacy_watch` 或 `kittiwake`，可只烘焙指定岛屿。`--inspect` 输出所选节点与表面的材质来源。源节点清单位于 [IslandHlodSources.cs](IslandHlodSources.cs)，程序化材质的低频色素转换位于 [IslandHlodPigment.cs](IslandHlodPigment.cs)。

烘焙器先生成同一岛屿的两份场景，在临时目录中回读验证，然后发布到本目录的上一级。资源记录岛屿局部坐标，按空间块合并建筑与设施，地形独立合批。每个顶点保留烘焙色素、粗糙度和金属度。三岛共用一份稳态材质和每档一份过渡材质，过渡覆盖率由网格实例提供。昼夜与云影沿用场景的地表光照。每阶段的稳态与过渡节点共用网格，Far 的反射遮挡和固定标记独立于过渡覆盖率。LEGACY 与 Kittiwake 的反射遮挡沿用既有远景的几何。WATCH 的海面遮挡从可见外部形状取最高表面，以 2 米分区生成。

WATCH 从完整岩体源网格减面，再按空间分块。全部位于 −5 米以下的三角使用较疏的网格误差预算，并和浅水面锁在同一组共边上。合并时成对剔除位置与绕向相反的重面，逐边确认只有两个方向相反的相邻面。代理选档使用浅水面和水上轮廓的误差。Kittiwake 的陆地轮廓和大陆架在最深一圈接到底盖。两岛的成品回读拒绝开边与多重边。LEGACY 两级代理保留草甸顶面，岩柱按整圈误差统一合并岩壁带，保留冠顶和底面。烘焙器以各级网格误差上限验证合并结果。

烘焙日志记录可见表面数、输出与输入三角数、各阶段 AABB、网格偏差及省略特征的尺度。网格偏差是逐表面、双向采样原始与简化几何得到的最大距离，采样点为顶点与三角形中心。Kittiwake 的 Far 省略泊位护舷，使用其静水线以上的可见高度补充偏差。两阶段共用的 AABB 包含固定标记。`--check` 验证 25/80 表面的预算、共享网格、阴影关闭和反射分支。
