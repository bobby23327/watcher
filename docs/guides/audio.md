# 音频与声场

站点的 `Soundscape/Immersion` 拥有运行时声音总线。风浪、材质雨声和雷声经过室外总线。玩家脚步、门、胸挂卡扣、工位和工作艇声源进入近身总线，保留室内干声。两路空气声在到达水下听者时一起经过浸没低通。水下底声和入出水直接进入水声总线。[场景混音](../../world/soundscape/ImmersionAudio.cs) · [站点装配](../../world/WatchStation.cs)

## 回归

用 [Godot 入口](../validation.md#基础命令) 执行固定 60 Hz、Dummy 音频的 [AudioRoutingTest](../../tests/AudioRoutingTest.cs)、[StormAcousticsTest](../../tests/StormAcousticsTest.cs)、[ThunderPropagationTest](../../tests/ThunderPropagationTest.cs) 和 [CoastalTraversal](../../tests/CoastalTraversal.cs)。路由探针比较同一信号在室外、近身和水声路径上的 PCM 电平。
