# 航行海面的宏观水丘

正式航行以种子 62417 在 2,048 米域内生成 48 座水丘。高原、水脊、紧凑丘和深谷按成组的速度穿过航区，呼吸改变它们的高度。局地风继续驱动四带 FFT 的风浪和细纹。水丘的能量跟随远海长涌，风停时两者各自演化。运行时入口见[海面、海岸与潮池](../guides/coast.md#驾驶位下的宏观水丘)。

## 场、航区和位移

- 每个丘用三个 `Vector4` 表示，承担船体升降的实体短轴直径最低 76 m。基础场双轴周期为 2,048 m，分成 32 × 32 个空间区块，每块最多用两个 32 位掩码选出相交的丘。512 × 512 × 2 的 RGBA16F 纹理占 4 MiB。绿、蓝通道记录两轴坡度，透明通道记录峰权，红通道保存扣除峰权 × 8 m 后的剩余高程，以提高十米级峰顶的精度。两层对应 12 Hz 的前后浪时，一次三线性采样即可重建完整高度、坡度和峰权。CPU 在同一四米格上按同一舍入规则取值。[水丘模型](../../world/weather/hills/OceanHillSystem.cs) · [计算纹理](../../world/weather/hills/OceanHillGpu.cs)
- 正式配置的域扭曲强度为 10 m，丘顶短浪耦合为 0.32，法线投影为 0.28，近岸衰减宽 160 m。每座岛的保护区包住水深不超过 20 m 的浅滩、岸缘与泊位，并留 24 m 的岸带。在保护区与外海之间，高度和坡度使用同一衰减函数。基础丘群按海图坐标回绕。最多四座临时丘保留实际出生海图坐标，旧事件在距出生点两个海图公里的位置不会重复。[正式参数](../../world/weather/hills/offshore_hills.tres) · [海岸遮罩](../../world/weather/hills/OceanHillCoast.cs)
- 宏观高程改变局部短浪振幅与水平挤压。部分垂直位移沿宏观法线移动，因此波面切向导数包含该法线的空间变化。船的八柱浮力、渲染三角形水线和短浪白沫沿用合成水面。海图迁移保持丘体和泡膜相位。旧航程使用场景默认配置，新航程在有临时丘或改过参数时保存种子、设置、运动相位与活动事件。[表面耦合](../../world/weather/hills/ocean_hill_coupling.gdshaderinc) · [事件恢复](../../world/weather/Ocean.HillEvents.cs)
- 航行网格有 112,896 个顶点。驾驶位近区最低格距仍为 0.22 m，距镜头 250、500、1,000、1,500 m 的实际轴向格长依次为 21.91、22、22、22 m。外缘仍为 8,234 m。网格密度、飞沫与水线按当地水面取高度。灯芯与远处雾束读取水面的前景深度。[航行网格](../../world/weather/OceanSurfaceGrid.cs) · [灯束](../../world/lighthouse/offshore_trace.gdshaderinc)

### 四种丘形的初始尺度

下表是半径倍率、高度倍率与异构度均为 1 时的生成值。四类原型都有名额，默认 48 座分配为 7、14、15、12。每组水丘沿共同航向以约 1.8–3.8 m/s 漂移，各实体的速度和相位有少量差异。表中的峰值还要经过呼吸、相邻丘重叠、天气及近岸坡度约束。[生成与分布](../../world/weather/hills/OceanHillSystem.Layout.cs) · [坡度预算](../../world/weather/hills/OceanHillSystem.Bounds.cs)

| 原型 | 实体半径 | 基础高度 | 呼吸周期 |
| --- | --- | --- | --- |
| 宽高原 | 长轴 100–160 m，长短轴比 1.03–1.40 | +8 至 +13 m | 26–42 s |
| 水脊 | 长轴 90–150 m，短轴 39–55 m | +4 至 +8.5 m | 18–32 s |
| 紧凑丘 | 短轴 38–46 m，长短轴比 1.02–1.26 | +2.5 至 +5.5 m | 14–24 s |
| 深谷 | 短轴 55–91 m，长短轴比 1.10–1.42 | −4 至 −7.5 m | 20–36 s |

## 从谷底到丘顶

正式 `game/main.tscn` 保留驾驶舱、八点浮力、油画和真实灯口。定点画面锁定机位和已就位的艇身，再切换几何层。驾驶位对照将岛时固定在 16:30、浪钟固定在 32.375 s，以调试入射强度 1 在可见度良好的海风场景复现强涌，未注入临时事件。自然海况另在同一点读取水丘，普通零风为 +1.322 m，18 m/s 暴雨为 +5.948 m，异常静海为 0 m。[海面与驾驶位对照](../media/ocean-hill-voyage.webp) · [上午侧光下的水脊](../media/ocean-hill-ridges.webp)

谷底水丘为 −6.675 m，船眼为 −5.052 m。距灯口 3,035 m 时，其投影被船前 31.41 m 的真实水面遮住，开关灯的像素亮度差为零。登上 +5.948 m 水脊后眼高为 +6.967 m，2,906 m 外灯口重现，开关灯的最大通道差为 29/255。另在距镜头 642 m 的水脊方向，完整海面的前景深度为 609.78 m，隔离宏观层为 615.75 m，仅四带 FFT 为 705.51 m。[六个视图与等高线](../media/ocean-hill-views.webp) · [机位、深度与波时](../media/ocean-hill-measurements.json.gz)

实际驾驶段恢复 1 倍浪钟，以真实油门推进。34 秒内航行 208.38 m，船身高程覆盖 −6.888 至 +6.918 m，横摇与纵摇绝对峰值为 10.88° 和 9.86°。每 0.2 秒记录一帧，共 171 帧，灯口视线 78 次受阻、93 次打开。F5 另在 3.07° 坡面上保存正在升沉的驾驶艇，冷启动首帧恢复了船体、座位、镜头姿态及线角速度，安全返港恢复系缆。[实航动图](../media/ocean-hill-sail.webp) · [驾驶位续航回归](../../tests/WatchHillHullResumeTest.cs)

## 数值验证

数组精度、浮点误差、六种 D3D12 顶点程序的指令、岸坡压力样本、泡源回读和图形回归结果已归档。[数值与渲染回归数据](../media/ocean-hill-regression.json.gz)

| 工况 | 实测结果 |
| --- | --- |
| 完整 512² 格点，32 波秒，默认种子，满强度 | 峰顶 +10.337 m，谷底 −7.118 m。全域平均高程在六位小数内为零，最大宏观坡度 15.725°。 |
| 4 m 格点重建对连续核 | 10,000 个点的最大高程差为 4.47 cm。这个量衡量生成的形状还原度。[解析基准](../../tests/OceanHillMathTest.cs) |
| CPU 与 D3D12 宏观场 | 航区、峰区和坡面共 1,179,648 个高度样本。显式半精度舍入、高程残差和亚格位置校正将最大差从 12.922 mm 降至 6.158 mm，P95 从 7.131 mm 降至 1.997 mm，超过 1 cm 的样本从 8,240 个降为零。[着色器回读](../../tests/OceanHillTextureTest.cs) |
| 三岛岸区 | 57,976 个浅水测点的宏观权重和坡度均为零。D3D12 读取 27,648 个像素，CPU/GPU 最大权重差 0.0004889，遮罩梯度差 0.0000084/m。[岸区验证](../../tests/OceanHillCoastTest.cs) |
| 单个临时水丘 | 目标位置增加 10.161 m，沿周期平移 2,048 m 的位置增量为零。运行中修改速度和恢复相位后，同一实际海图位置可重建。[数值与事件](../../tests/OceanHillMathTest.cs) |
| 最终宏观坡度 | 在 60 m 岸带和大尺度深谷的组合中，直接相乘会形成 42.20° 水坡。修正后按距离积分分配可用坡度，弱浪沿用原衰减，强丘的过渡按实际高度延长。三岛、6 组配置、10 个种子、16 个波时，共 35,819,520 个点，最高查询坡度 23.9787°。对实际高度作 0.0625 m 偏移差分，最高 23.9826°。另在 8 个波时注入负谷，最高 23.7779°。[岸坡实测](../../tests/OceanHillWaterlineTest.Coast.cs) |
| 船体水位与投影 | 强涌、仅宏观、非默认波频和岸区极限配置下，CPU/GPU 合成水位最大差 5.011 mm，宏观高程差 2.829 mm，两轴坡度合成误差 0.000270。材质的六种主海面顶点变体都只发出一条宏观场采样指令。屏幕上的相邻三角形提供投影所需的坡度变化，解析点查询另取局部曲率。[水位回读](../../tests/OceanHillWaterlineTest.cs) · [切向与水平压缩](../../tests/OceanHillTangents.gd) |
| 丘顶碎沫与贴水接触 | 对 +9.817 m 丘顶和 −6.720 m 谷底的 512 个探点，泡沫接触面和浮力水位的最大差分别为 5.475、4.344 mm。向两处施加相同短峰压缩时，新生权重为 0.604 和 0.500。裸丘、裸谷均为零。真实湿体在近、远泡膜内的峰值为 0.702 和 0.700，悬空对照均为零。[泡源回放](../../tests/OffshoreFoamReplay.Hills.cs) |
| 谷底夜航灯光 | 镜头低于均水位 4 m、眼下仍有 6 m 空气时，受控雾束的红通道增量从 0.0000 恢复到 0.2471。真实水面进入视线后，灯芯与光晕的增量从 0.3333、0.0392 均降到零。单采样与 2× MSAA 都通过。[灯束验收](../../tests/OffshoreBeamSurfaceTest.cs) |
| 强逆光下的坡面染色 | 调试载波从 1 扫到 1/1024、局地透射率固定为 0.63。修复后坡面与浪峰透光的 RGB 增益在 0.4727–2.0215 内，同照度更换载波色差为零。固定谷底机位的 232,724 个水面像素中，异常亮青占比从 13.916% 降为零，红黑从 13.341% 降为零。[材质回归](../../tests/OceanHillLightCarrierTest.gd) |

### 读档时的涌能过渡

在起涌、稳定暴雨、退涌、稳定海风及连续切换来涌的航程中用 F5 保存，再从正式入口冷启动。每个工况在五个波时各测 625 个海图点。15,625 组配对中，读档前后宏观水位和二维坡度之差显示到小数点后六位均为零。起涌第 7 s 保存时，入射均方根从 0.90263 m 继续升至 1.87883 m，退涌保存时从 1.49002 m 继续降至 0.65000 m。保存的标量只用于宏观水丘接续这段涌能过渡。现行风雨响应沿用同样的正式 F5 回放流程。[现行回归](../../tests/WatchHillWeatherResumeTest.cs)

## 本轮已取得的 GPU 计时

原基线 `4f79ab8` 与水丘版使用同一台 RTX 4060 Laptop、i9-13900H、Godot 4.7.2 Forward+ D3D12、原生 1920 × 1080 和 2× MSAA。在外海固定机位以真实墙钟按 A、B、B、A 顺序采样，回放按同一固定浪时步进，每轮记录 180 个主视口 GPU 时间戳。两种海况、两版各有 360 帧，合计 1,440 帧。[各轮工况、逐帧数据和外部 GPU 占用](../media/ocean-hill-viewport-timing.json.gz)

| 固定机位 | 原版 GPU P50 / P95 | 水丘版 GPU P50 / P95 | 场景显存增量 |
| --- | --- | --- | --- |
| 零风 | 3.621 / 3.943 ms | 4.825 / 6.541 ms | 7.4 MiB |
| 暴雨 | 4.590 / 4.994 ms | 2.121 / 5.821 ms | 7.4 MiB |

零风 B1 和暴雨 A2 分别有其他 Godot 进程占同一 GPU 引擎约 12.6% 和 6.4%。暴雨机位的中位数下降、尾部上升，两版在该处的海面占屏比例仍待测量。

正式驾驶位的四个独立进程使用同一网格、眼位和观察方向，浪钟按真实时间推进，共记录 720 帧。水丘关闭、开启时主视口 GPU P50 为 10.808、12.300 ms，P95 为 12.068、14.198 ms。八点水位查询的 CPU P50 为 0.1667、0.2429 ms。开启时记录到 85 次烘焙，单次 GPU P50 为 **0.024064 ms**，P95 为 **0.027904 ms**，在这两轮的 360 个显示帧上平均为 0.005719 ms。四轮主视口中位数依次为 11.215、13.390、11.399、10.080 ms。进一步锁定每显示帧浪相的补测留待后续。[驾驶位逐帧和烘焙时间戳](../media/ocean-hill-measurements.json.gz)

## 复现

在安装 Godot .NET 的 Windows 机器上，从[工程入口](../project.md)完成导入与构建。解析基准在无图形环境运行，材质、水线与实际深度使用 D3D12。运行时在调试控制台的「环境／海况」中冻结浪钟，可拖动参数并切换六个视图。

```powershell
& .\tools\godot.ps1 --headless --audio-driver Dummy --script res://tests/OceanHillMathTest.cs
& .\tools\godot.ps1 --headless --audio-driver Dummy --script res://tests/OceanHillVoyageRestoreTest.cs
& .\tools\godot.ps1 --headless --audio-driver Dummy --script res://tests/OceanHillPanelTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 320x180 --audio-driver Dummy --fixed-fps 60 --script res://tests/OceanHillWaterlineTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 160x96 --audio-driver Dummy --fixed-fps 60 --script res://tests/OceanHillCoastTest.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 960x540 --audio-driver Dummy --fixed-fps 60 --script res://tests/OceanHillReplay.cs '--' capture res://.godot/hill-evidence/helm
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 960x540 --audio-driver Dummy --fixed-fps 60 --script res://tests/OceanHillReplay.cs '--' sail res://.godot/hill-evidence/sail
```
