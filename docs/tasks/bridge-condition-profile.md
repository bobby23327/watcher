# 吊桥损伤配置

图形负责人在 `codex/watcher-refactor-graphics` 的 `0fa1402` 上实施本批次。范围包括纯 C# 损伤模型及测试、rope_bridge 场景装配、绳索渲染和相关实景测试。

`coastal_bridge_condition.tres` 描述海岸桥右侧 0.56 处的断绳与第 8 跨第 1 块旧化木板。跨与木板从零计数。没有配置时桥梁完好。同侧位置经最近跨取整、限制于两端锚跨之间后发生重叠，或木板地址重复、越界时，在重建前报告输入错误。

渲染、护索碰撞与木板几何使用同一份编译结果。每个断口获得独立两根自由端，变形纹理自第 3 行起为每个断口分配两行。近景自由端和断丝实例均以 R 通道选择断口。

.NET 8 构建无警告，BridgeConditionTests 3 项通过。Godot 4.7.2 Mono 工具模式无界面导入成功。D3D12/RTX 4060 上 CrossingGeometry 的海岸场景行走、绳索和风测试通过；BridgeConditionSceneTest 对完整桥梁与多断口桥梁逐跨对照碰撞、渲染绑定、GPU 纹理和多块旧化木板。
