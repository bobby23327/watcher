# 海面、海岸与潮池任务记录

当前操作见[海面与海岸](../../guides/coast.md)。返回[任务索引](../README.md)。

## 海谱与特殊海况

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [FFT 海洋与破浪](../dynamic-ocean.md) | 集成 | 已验收 | 整合双级 FFT、近岸破浪、泡沫分层与暴风海面实景，完成 1080p 整帧与主视口实测 |
| [两级逆 FFT 海面](../fft-sea.md) | 实施 | 已落地 | 384 m 长涌与 80 m 短风浪双级 64² 逆 FFT 频谱与 12 Hz 预取图集 |
| [近海中短风浪](../wind-ridges.md) | 实施 | 历史/已替代 | 早期解析风浪迭代测量；现行远海实现见[FFT 海洋与破浪](../dynamic-ocean.md) |
| [外海浪群与海况记忆](../swell-groups.md) | 实施 | 已落地 | 双方向频谱与 `FftSea.AdvanceField` 能量积分（起风 8.5/1.2 s、衰减 24/2.8 s） |
| [绕岛行进波粒子](../wave-particles.md) | 实施 | 已落地 | 48–72 槽局部小波波包沿浅水折射绕岛，三频样本与面积平均权重求解 |
| [行进浪组与水线采样](../swell-packets.md) | 实施 | 历史/已替代 | 早期解析波包迭代测量；现行远海实现见[FFT 海洋与破浪](../dynamic-ocean.md) |
| [拍岸浪群、疯狗浪与驻波](../special-sea.md) | 集成 | 已验收 | 导览调风雨面板接入三种特殊海况及 GPU 预算测量 |
| [拍岸浪群](../cleanup-set.md) | 实施 | 已落地 | 2–20 波秒转静后第 29/37/45/53 波秒来峰，20 m 半径平均增水 0.45 m |
| [疯狗浪聚焦与水线回归](../rogue-wave.md) | 实施 | 已落地 | 触发第 12 波秒六股波同相聚焦抬升（先谷后峰），第 24 波秒恢复背景海面 |
| [陡岸驻波与拍击水柱](../clapotis.md) | 实施 | 已落地 | 自动选取迎浪陡岩墙段生成驻波与拍击水柱，沙岸与桥桩维持原水面 |

## 绕岛、挡浪与水深

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [模型变化后的涌浪传播](../swell-runtime.md) | 集成 | 已验收 | 整合 `wave_barrier` 动态挡浪与风向时间常数（1.4 / 2.8 / 8.0 s）调度及同步 |
| [动态挡浪验证](../swell-validation.md) | 验证 | 已验收 | `SwellShelterTest` 与 `SwellShelterPerformance` 固定相位与升降水位回归 |
| [运行时挡浪模型的水线](../swell-geometry-live.md) | 实施 | 已落地 | 运行时监听 `wave_barrier` 增删、位移、显隐及原地网格重建并更新水线 |
| [动态背浪区传播](../swell-transport.md) | 实施 | 已落地 | 后台任务求解背浪区透射历史并按帧发布 RG8 双快照供 CPU/GPU 同源读取 |
| [岛岸和模型背侧的涌浪衰减](../wave-block-field.md) | 实施 | 历史/已替代 | 早期同步重算挡浪版本；现行双快照传播见[模型变化后的涌浪传播](../swell-runtime.md) |
| [静态阻浪模型的水线](../wave-block-geometry.md) | 实施 | 历史/已替代 | 初版静态阻浪水线记录；现行动态模型接入见[模型变化后的涌浪传播](../swell-runtime.md) |
| [水线模型的近岸波包反射](../wave-block-reflection.md) | 实施 | 已落地 | `SetBarrierWaterline` 四米空间网格索引，波包遇水线按法线反射并保留 55% 振幅 |
| [模型挡浪回归](../wave-block-regression.md) | 验证 | 已验收 | `SwellShelterTest` 检验旋转/平移双桥墩与悬空横梁正反两向透射与恢复 |
| [弧形近海的波包传播](../coastal-wave-depth.md) | 实施 | 已落地 | 波包叠加外海抬升水深计算色散、群速、折射偏转与浅水振幅限幅 |
| [实测海床与近岸折射](../sea-bathymetry.md) | 实施 | 已落地 | 1 m 格距 320×320 m 海床测绘与岩石占比烘焙，驱动近岸波包折射 |

## 碎浪、湿面、潮池及水下

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [暴风海面与拍岸回归](../storm-sea-rendering.md) | 验证 | 已验收 | 汇总四阶段暴风海面、岩岸白核反冲、沙面退水细丝同机位实测与 GPU 数据 |
| [碎浪前缘与退水后的沙面](../storm-shore.md) | 实施 | 已落地 | 岸边水膜实时水柱、沙面滞留记忆与孤礁碎浪环联动，改善连续帧浪冠稳定性 |
| [沿浪脊传播的破点](../crest-fronts.md) | 实施 | 已落地 | 每 0.1 s 探测 FFT 质点并沿浪脊追踪破点，输出 144×144 R8 坐标纹理（覆盖 115.2 m） |
| [暴风浪形、逆光浪脊与风纹](../storm-wave-faces.md) | 实施 | 已落地 | 暴风长短浪水平轨道放大 1.18× / 1.09× 并校验风纹滤镜与逆光浪脊散射 |
| [海面泡沫着色与动态对照](../ocean-foam-rendering.md) | 性能 | 已落地 | 跳过泡沫场零贡献采样并用拟合覆盖率替代远处逐孔纹理，通过 `OceanFoamAB` 对照 |
| [岛周泡沫输运](../foam-transport.md) | 实施 | 已落地 | 192×192 双缓冲沿轨道运动平流扩散残泡，异常静海自动清除历史。现行更新频率见[四层岩岸浪击](../rock-shore-breaker.md) |
| [物体水线交互白沫](../contact-foam.md) | 实施 | 已落地 | `sample_water_contact` 按深度与波面法线在细桩/岩岸入水侧生成窄接触沫 |
| [风暴海面的厚白核与残膜](../storm-foam-optics.md) | 实施 | 已落地 | 分离外海稀薄残膜与岸沫侵蚀曲线（旧膜表面积上限 0.29）并加白核遮阳 |
| [岸唇白核的自阴影与退浪残丝](../coast-lip-light.md) | 实施 | 已落地 | 为翻滚前缘/岩壁反涌加入 3 cm 步进软阴影，并过滤沙面退水细丝防闪烁 |
| [湿玄武岩上的近场浪花倒影](../coast-foam-reflections.md) | 实施 | 已落地 | 湿岩水膜沿微法线 9 m 追踪海面与泡沫补给，提供近场白色浪花镜面反光 |
| [风暴岸线昼夜巡查](../coast-foam-circuit.md) | 验证 | 已验收 | `CoastFoamCircuit` 巡查 12 沙岸、108 岩壁、18 孤礁与 8 桩脚昼夜同屏实录 |
| [礁岸湿痕、岩缝水膜与回流](../shore-wet-film.md) | 实施 | 历史/已替代 | 旧版岩壁体素湿度与体积浪花记录；现行方案见[拍岸浪花与湿面](../coastal-impact.md) |
| [拍岸后的水面白沫与材质湿润](../shore-foam-film.md) | 实施 | 已落地 | 泡沫历史 B 通道单独保存拍岸沉积，同步驱动沙岩港材湿润与变暗 |
| [沙滩潮池与外海交接](../tide-pools.md) | 实施 | 已落地 | 0.25 m 格距 512×448 Priority-Flood 门槛图驱动潮池蓄水、阻尼与波浪越槛交接 |
| [南湾海底折射](../south-bay-refraction.md) | 实施 | 历史/已替代 | 南湾限定折射和水深模糊的配对样本 |
| [海面双程吸收与折射](../ocean-optics.md) | 实施 | 已落地 | 港口与浅滩屏幕折射、RGB 双程吸收、解析散射及粗糙度菲涅耳 |
| [沿岸水下光学](../coastal-optics.md) | 实施 | 已落地 | `CoastalSubmersion` 跨水线视图合成、水下散射消光与 `WetLens` 湿膜 |
| [南湾碎浪截面与实景回放](../wave-profile-bay.md) | 实验 | 独立原型 | `codex/wave-profile-bay` 南湾单浪唇/全湾截面独立原型与 GPU 对比样本 |
| [玩家涉水微扰实验](../player-wading-ripples.md) | 实验 | 实验 | `codex/player-water-ripples` 16×16 m 移动探针微扰实验与同进程配对帧时数据 |

## 飞沫

| 记录 | 类型 | 状态 | 摘要 / 关键结论 |
| --- | --- | --- | --- |
| [四层岩岸浪击](../rock-shore-breaker.md) | 集成 | 已落地 | 用离线 FLIP 水柱、GPU 飞沫、延迟岸雾与海面泡膜重放一道完整浪击 |
| [岩岸水帘的观察方向与碎浪素材](../shore-facing-sheets.md) | 验证 | 已验收 | 正面、侧面和过顶连续环绕，同一浪相对照水帘可见面积与六种碎浪选层 |
| [拍岸浪花与湿面](../coastal-impact.md) | 集成 | 已验收 | 整合沙湾平推白沫、陡礁水柱、细桩绕流与湿润联动的总览入口 |
| [岸线撞击、湿面与实际绘制回归](../shore-impact-verification.md) | 验证 | 已验收 | `ShoreImpactTest` 与正式相机检验撞击定位、遮挡过渡、泡输运与灯光响应 |
| [拍岸撞击候选点](../shore-candidates.md) | 实施 | 已落地 | `CoastalImpactCells.Build` 提取 129 个岛礁与 6 根桩脚水侧候选格点并分类法线 |
| [稀疏岸线撞击场](../shore-gpu-field.md) | 实施 | 已落地 | 覆盖 `[-128, 128)` RGBA32F 稀疏 GPU 撞击场计算着色器与冷却计时 |
| [风暴湿岩、水柱、碎滴与贴海水雾](../storm-impact-finish.md) | 实施 | 已落地 | 标定玄武岩润湿高度（达 5.1–6 m）、受光水柱与顺风雾片位移 |
| [破浪飞沫](../spindrift.md) | 实施 | 已落地 | `Spindrift` 浪尖三水珠球面解析深度与风拉细雾粒子池 |
| [码头越顶与风卷浪沫](../storm-overtopping.md) | 实施 | 已落地 | 补给码头越顶冲刷与 384 粒子藻片/泡沫风传附着灯室玻璃与岩面 |
| [岸边浪花序列帧烘焙](../shore-spray-bake.md) | 实施 | 已落地 | `bake_shore_spray.py` 烘焙 4 种撞岸水片 16 帧密度、光流、六向自遮蔽与 BC5 法线 |
| [海岸撞击序列帧绘制](../shore-spray-draw.md) | 实施 | 已落地 | `CoastalSprayDraw` 在 Vulkan（indirect）与 D3D12（固定 MultiMesh）绘制序列帧水柱 |
| [风暴回放的拍岸浪花分辨率对照](../shore-spray-resolution.md) | 集成 | 已验收 | 整合全/半分辨率拍岸飞沫实测，遮挡内缘探点零偏差与混叠偏差报告 |
| [多浪花源的半分辨率合成](../shared-shore-spray.md) | 实施 | 已落地 | 同视口多 `Surf` 源共享半分辨率捕获相机与 HDR 合成，末源退出归还状态 |
| [半分辨率浪花的深度感知合成](../spray-ab-compose.md) | 实施 | 已落地 | 反向深度检测（0.26 m 接触阈值）与 MSAA 逐样本前景原色保留合成 |
| [浪花遮挡边缘复核](../spray-ab-edges.md) | 验证 | 已验收 | 对比礁石与细木桩亚像素前景轮廓，输出 `shore_spray_edges.py` 验证条带 |
| [半分辨率岸边浪花视图](../spray-ab-render.md) | 实施 | 已落地 | `Surf.Resolution` 切换全/半分辨率视口、曝光同步与退出场景树清理 |
| [同源风暴回放与屏幕覆盖](../spray-ab-replay.md) | 验证 | 已验收 | `ShoreStormReplay` 逐源帧冻结场景同步对比远近机位与覆盖率包围盒 |
| [巡视画质中的拍岸浪花分辨率](../spray-ab-settings.md) | 实施 | 已落地 | 在画质设置页新增拍岸浪花分辨率选项并持久化至 `quality/shore_spray_resolution` |
| [风暴回放逐帧喷雾计时](../spray-ab-timing.md) | 验证 | 已验收 | `ShoreStormTiming` 采集配对 GPU 时间戳并与每帧覆盖率关联统计 P95 |
