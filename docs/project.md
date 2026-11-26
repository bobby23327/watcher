# 工程概况

| 项目 | 当前配置 |
| --- | --- |
| 工程名 | `watcher` |
| Godot 特性标记 | `4.7`、`C#`、`Forward Plus` |
| Windows 渲染驱动 | `d3d12` |
| 3D 物理引擎 | `Jolt Physics` |
| 窗口拉伸 | 模式 `canvas_items`，宽高比策略 `expand` |
| C# 构建 | Godot.NET.Sdk 4.7.2，目标框架 `net8.0`，程序集 `watcher` |
| 应用图标 | `res://icon.svg` |

C# 工程的构建配置、资源 UID 和对照验证见[C# 脚本迁移记录](tasks/csharp-migration.md)。

### Windows 下从 Codex 运行 Godot

在目标 worktree 根目录运行以下命令。首次运行会从已解压的 Godot .NET 安装复制引擎和 `GodotSharp`，随后复用该副本。引擎、编辑器配置和 `user://` 数据都放在该 worktree 的 `.godot/windows-godot/` 下。

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/StationSmoke.cs
```

入口默认查找系统盘 `Godot` 目录下与工程 SDK 版本对应的官方 Windows x64 .NET 包。其他安装位置可通过当前终端的 `WATCHER_GODOT_DIRECTORY` 指定，值为两个 `.exe` 与 `GodotSharp` 所在的目录。需有 x64 .NET 8 SDK 和运行时。若旧 worktree 尚无入口文件，在该 worktree 根目录用 `&` 加上已有入口的绝对路径即可。

Codex 的 Windows 工作区沙箱可能让 Godot 无法从外部安装目录查询程序集，弹出 `.NET assemblies not found`。工作区副本解决程序集访问，进程内的可写目录用于编辑器配置和日志，Godot 使用与 SDK 匹配的 .NET 8 运行时。C# 构建通过安装包自带的 NuGet 源还原 Godot 依赖。

## 场景入口

F5 先显示[加载画面](../game/startup.tscn)。后台线程读取岛屿资源，进度条显示 Godot 报告的资源加载进度。随后主线程装配站点、玩家和碰撞，渲染器绘制第一帧，自动进入巡视。按所选场景导出时，将加载画面和[游戏主场景](../game/main.tscn)一起纳入资源。

在游戏主场景内移动、旋转 `PlayerStart` 并保存，即可调整脚底位置和初始视线。玩家在门廊出生，可直接自由巡视。步速、快走速度、视角灵敏度和基础视野角均可在[玩家场景](../game/player.tscn)调整。主场景的 `Storm` 节点控制逆风阻力与漂移。镜头、声场、风压门和望远镜的试玩入口见[第一人称风暴巡视](tasks/patrol-storm.md)。

[开屏计时](../tests/StartupTiming.gd)使用工程窗口和正式玩家镜头，记录引擎启动至加载画面首次绘制、装配提示首次绘制、巡视场景就绪和巡视首次绘制的累计毫秒。使用相同着色器缓存、分辨率和 GPU 负载分别运行以下命令，即可比较两条路径。首次导入和 C# 构建在计时窗口之外。

```powershell
& .\tools\godot.ps1 --audio-driver Dummy --script res://tests/StartupTiming.gd
& .\tools\godot.ps1 --audio-driver Dummy --script res://tests/StartupTiming.gd '--' --direct
```

2026-11-25，RTX 4060 Laptop、D3D12、已有缓存和默认游戏窗口下，相邻两次启动的累计用时如下。两条路径使用同一程序集和同一份场景资源。

| 路径 | 加载画面首帧 | 资源读完并显示装配提示 | 巡视场景就绪 | 玩家镜头首帧 |
| --- | ---: | ---: | ---: | ---: |
| F5 后台加载 | 1.26 秒 | 3.07 秒 | 5.41 秒 | 15.51 秒 |
| 直接加载巡视场景 | — | — | 7.14 秒 | 20.80 秒 |

启动前采到的 GPU 利用率分别为 34% 和 42%。另一轮开始时 GPU 已达 100%，加载画面在 1.43 秒显示，玩家镜头首帧为 39.87 秒。比较首帧时需一并记录同时运行的图形测试和游戏实例。

天际线上的静海冰墙使用[已烘焙网格](../world/weather/crystal_wall.res)。调整 [Horizon 的截面或卷浪形状](../world/weather/Horizon.cs)后，打开[天际线场景](../world/weather/horizon.tscn)，在根节点点击 `Bake crystal wall` 并保存生成的资源。显隐和浮现幅度继续由当前海况控制。

开发导览与玩家共用同一个 [WatchStation](../world/watch_station.tscn)。切换导览时玩家留在原处，返回时恢复玩家镜头。原有[独立导览](../survey/island_survey.tscn)仍可通过 F6 运行。操作与回归命令见[项目首页](../README.md)，实测路线见[正式玩家入口回归](tasks/player-patrol-tests.md)。

F5 延迟加载开发导览模块，F6 直接装配同一模块。两条入口复用 [IslandVisit 场景](../game/island_visit.tscn)。场景如何装配、各层拥有哪些状态，以及新增设备、海况响应和观测点时应修改的位置，见[运行时架构与扩展入口](decisions/2026-11-23-runtime-architecture.md)。

## 组件与编辑入口

| 组件 | 可以调整的内容 |
| --- | --- |
| [玄武岩和巡检线](tasks/basalt.md) | 改线路资源中的测点、栏杆侧别和电缆数，重新烘焙关联的踏步、地形开槽及碰撞。 |
| [双岛地形](tasks/coastal-relief.md)与[海滩、海床](tasks/coastal-shelf.md) | 主岛山脊、鞍部、桥头和副岛登高路线由地形烘焙工具生成。沙湾形状、贝砂坡度和海床深度在独立的海岸剖面资源中调整。 |
| [海岸实体细节与接地过渡](tasks/coastal-details.md) | 木桩附着、钢构漆片和焊道、岩缝碎砾及墙脚湿痕可随换模和场景调整局部重建。 |
| [草甸与风剪树](tasks/coastal-woodland.md) | 草皮与主要树木按主岛岩面落地，随海况改变摆幅。 |
| [悬索木桥](tasks/coastal-bridge.md)与[桥体音效](tasks/coastal-bridge-audio.md) | 可独立调整锚点、净宽、节数和垂度。角色脚底与承重桥板实际接触时登记载荷，桥面与绳索声音据此响应。 |
| [水下视野](tasks/coastal-optics.md) | 镜头越过实际波面触发 `CoastalSubmersion.ImmersionChanged`，可订阅该信号切换潜水音效或交互提示。 |
| [塔身与光学装置](tasks/tower.md) | 单独摆放门廊、风廊、玻璃、棱镜等组件，或设置主灯供电、滤色、转速。 |
| [三层塔内设施](tasks/quarters.md) | 按层调整家具、工作台及其子设备。在楼层内移动 `GuideEye` 和 `GuideTarget` 可直接修改对应导览机位。 |
| [声学镜和针塔](tasks/instruments.md) | 调整镜碗俯角、针塔陀螺转速和风杯，独立摆放掩体、拉索等组件。 |
| [机房、栈桥与浮标](tasks/harbour.md) | 替换绞盘、作业灯、柴油棚、补给品或浮标。浮体和空间钟声跟随同一处水面。 |
| [海洋、天空与远景](tasks/weather.md) | 调节双级 FFT 海谱、近岸小波、破浪与接触白沫。暴雨和静海的能量参数见[动态海洋](tasks/dynamic-ocean.md)。 |
| [拍岸浪花与湿面](tasks/coastal-impact.md) | 海滩平推白沫，陡礁产生受光水柱，细桩产生低矮绕流。事件同时控制海面泡沫和岸面干湿，导览和正式巡视共用。 |
| [模型挡浪](tasks/swell-runtime.md) | 岛岸、码头和防波墩会削弱背侧涌浪。给网格或其父节点添加 `wave_barrier` 组即可接入。模型移动、开缺口或被水淹没后，涌浪按距离逐步传入背侧。[防波墩实机对照](media/breakwater-swell.mp4) |
| [海鸥](../world/weather/Gulls.cs) | 银鸥按局部风、坡面升力与六个可见近邻飞行，沿崖或塔身滑翔，靠近栏杆和岩台时检查实际净空。近场巡岛玩家能引起注视与连锁惊飞。[动画与模拟说明](#海鸥飞行与表现) · [蒙皮与接地回归](../tests/GullRigTest.cs) · [飞行与撤离回归](../tests/GullFlightTest.cs) |

日照、游戏时钟、笔触材质、灰阶标准和图形性能的复测方式见[昼夜与油画材质](tasks/nordic-light.md)。

旋转主灯的局部体积雾、灯室雾流、动态反弹光、静海与南阶水洼倒影、HDR 输出和线性辉光共同使用正式玩家场景。[实现、观察位置与实机验收](tasks/beacon-lighting.md)

### 海鸥飞行与表现

位置由空速加局部风推进，拍翼负荷和侧倾以空速计算。正常天气下可借坡面升力盘旋。暴雨中鸟群边拉升边迎风拍翼，异常静海中受惊后低空急飞。栏杆和岩台优先检查低进拉起曲线，在净空不足时改走高位进近。落脚以姿态和脚底为准，起飞仍由 `takeoff` 的 `toe_off` 标记控制离地。可在[银鸥场景](../world/weather/gulls/silver_gull.tscn)的 `AnimationPlayer` 时间轴调整七段动作。

每个物理帧更新四只鸟的巡航决策。整个巡航位移在地形高度图及灯塔包络均留有净空时可跳过精确扫掠。进近、落脚和离地仍检查碰撞。时钟倍率超过 4× 时，最大子步从 1/24 秒改为 1/12 秒，受阻时探测两个避障方向。视锥外暂停采样姿态，35 米外按约 18 Hz 更新，18 米外停用骨骼微调，30 米外关闭海鸥阴影投射。收翼权重变化时才写入网格，动画混合仍按原曲线推进。

相关依据见[落栖轨迹](https://www.nature.com/articles/s41586-022-04861-4)、[海鸥翼型与俯仰稳定性](https://pmc.ncbi.nlm.nih.gov/articles/PMC9477410/)与[椋鸟群的拓扑近邻观测](https://pmc.ncbi.nlm.nih.gov/articles/PMC2234121/)。

## 玩法接入

巡视默认自动推进天气。剧情可指定可复现的过程，也可在当前过程中施加局部风、雨或乳状云。接入与验证见[天气过程与空间事件](decisions/2026-11-24-weather-programs.md)。

[场景接缝与碰撞记录](tasks/scene-joints.md)列出各模块的可通行开口、碰撞形状和实测入口，调整楼梯、桥面、门窗或地形后可据此复测。

在整岛实例就绪后通过 `WatchStation` 调用接口。天气是该实例的状态，设备之间通过信号响应，多个世界实例分别维护各自的设备索引。

```csharp
var station = GetNode<WatchStation>("WatchStation");
Error result = station.SetWeather(WatchStation.SeaState.Squall);
if (result != Error.Ok)
    throw new InvalidOperationException($"无法切换海况：{result}");

var beacon = station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
beacon.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Ultraviolet;
float height = station.SeaHeightAt(new Vector2(12, 30));
```

- `WeatherChanged` 用于订阅海况，`ShelterChanged` 跟随当前相机进出塔内，供雨幕和风声使用。
- 需要脚本绑定的节点添加唯一的 `fixture_id` 元数据即可。现有标识包括 `emergency_cutoff`、`telegraph`、`hydrophone_winch`、`acoustic_probe`、`gyroscope` 和 `diesel_engine`。替换模型时保留该标识，玩法即可继续按相同键查找。运行中成组增删设备后调用 `IndexFixtures()`，重复标识会返回 `Error.InvalidData`。
- [导览机位](../survey/viewpoints.tscn)按设施局部坐标保存。成组移动灯塔时调整 `LighthouseSite`；岛体各基坪、岸线和海面以约定的世界坐标生成，涉及岸形与基坪的改动需同步更新关联路线和岸涌。

## 资源与版本控制

- 源资源与对应的导入配置一同纳入 Git，例如 [icon.svg](../icon.svg) 和 [icon.svg.import](../icon.svg.import)。添加脚本或着色器时，将 Godot 生成的配套 `.uid` 文件一起提交，以便其他工作区解析相同的资源引用。
- 每个工作区在本地生成 `.godot/` 导入缓存。仓库的 [.gitignore](../.gitignore) 已排除该目录。
- 编辑器顺序导入共享模型纹理，避免成批烘焙后贴图 UID 和 mipmap 设置发生变化。详见[导入决策与复查条件](decisions/2026-11-23-shared-texture-import.md)。
- [docs/.gdignore](.gdignore) 让 Godot 跳过文档目录，文档内的示例素材也不会进入资源扫描。
