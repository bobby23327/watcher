# 站点环境重构

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 环境模块 |
| 分支与起始提交 | `codex/watcher-refactor-environment`，`1932c73` |
| 可写范围 | 雨面、积水、雨声、热区、海鸥、相关场景与测试 |
| 依赖 | 站点组合根提供海岸高度图与采样间距。碰撞材质通过 GroundSurface 提供声学分类。 |

## 场景配置

- 雨面配置通过着色器或导入材质的反照率纹理标识湿润表面。RainFinish 配置颜料吸水率。运行时替换材质时记录原槽位，接收者离树时恢复仍由雨面系统持有的材质。
- 站点管理 IRainBasin 和 RainAudioEmitter。可在地物场景内放置雨声播放器和水洼。林地树冠使用独立的音效场景，隐藏树和移除的水洼停止发声。
- ExposureField 供降雨、声音与巡逻共用。遮蔽圆柱支持热区优先级，默认室外冷感系数为 1。每个站点最多向雨幕材质提交 16 个直立圆柱。
- GullPerchSource 通过导出的碰撞网格声明岩面或栏杆。海鸥使用站点提供的海岸网格尺度。飞行时序、起飞、返航及栖位评分规则在 Watcher.Domain 中，动画适配器将模拟时序同步到模型。
- SurfaceSaturation 在纯 C# 层积分地表、各朝向墙面和积水的水量。适配层将站点气象观测换成降雨方向。

## 验证

- `dotnet build watcher.csproj` 编译通过，无警告。环境领域规则的 4 个 MSTest 用例通过。
- Godot 4.7.2 Mono 无界面导入通过。`RainSurfacePatrol` 验证原有港区的屋面、帆布、桥面雨声及动态增加第三处水洼、重命名材质、后续覆盖材质和独立热区。
- `GullFlightTest` 通过，观察到岩面起飞 34 次、栏杆起飞 8 次。`PatrolStormTest` 验证门厅冷感和室内遮蔽通过。

## 卸载与重入

同一视口的水下效果由一个 CoastalSubmersion 持有。当前控制器退树时归还渲染状态，仍在树中的控制器随后可接手。FogHistoryCamera 的来源枚举和树事件订阅随控制器重入重新建立。

云影控制器显式释放材质槽与场景局部着色器参数，延迟注册只对仍在树内且属于当前站点的几何体生效。栖息面用局部坐标保存落脚点和离场方向。

- 重新运行 RainSurfacePatrol，验证了视口切换、控制器重入、原有着色器值恢复及后续写入保留。
- GullFlightTest 通过新增的支撑面平移、旋转断言。飞行回归观察到岩面起飞 33 次、栏杆起飞 10 次。
- CoastalTraversal 完成并报告 0 项行为失败。其命令行退出诊断与重构前基线一致，均报告 4 个 ObjectDB 实例、2 个资源仍在使用。

## 图像验证

RTX 4060 上的 Godot 4.7.2 Vulkan Forward+ 回归全部通过。LayeredRainTest 的观察点横移 0.15 m 后，近雨和中雨分别移动 11 和 2 像素，遮挡物后的雨幕对比度为 0。RainSurfacePatrol 的立面干湿亮度差为 0.1140。LandCloudShadowTest 的晴空地表 BRDF 平均误差为 0.00158。WetLensRender 验证入水、残水排尽、重入水面和相机切换。

## 雷声重入与测试退出

StormThunder 与天气源的订阅随入树和退树切换，保留现有声部池，并在退树时丢弃未抵达的声波。ThunderPropagationTest 通过真实气象放电验证重入后相同声部池可以继续播放。

CoastalTraversal 的固定物理帧可能在音频线程回收 Ogg 解码器之前结束。旧基线与集成版的详细日志都包含雷声 roll_long.ogg 及其播放实例。测试现在先停止声源、等待场景完全离树，再给混音线程和 Godot CLR 包装器收尾。该处理仅用于独立测试进程退出。

在卸载前人为触发雷声的诊断中，普通 .NET 8 及 GCConserveMemory=9 两次遍历均报告 0 项行为失败，退出时没有 ObjectDB、Resource 或 Finalize 错误。集成树修复前还分别观察过 NodePath 与 Array 终结器访问冲突；日志不能将其归因到某个具体节点。
