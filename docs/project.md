# 工程概况

| 项目 | 当前配置 |
| --- | --- |
| 工程名 | `watcher` |
| Godot 特性标记 | `4.7`、`Forward Plus` |
| Windows 渲染驱动 | `d3d12` |
| 3D 物理引擎 | `Jolt Physics` |
| 窗口拉伸 | 模式 `canvas_items`，宽高比策略 `expand` |
| .NET 程序集名 | `watcher` |
| 应用图标 | `res://icon.svg` |

默认启动 [island_survey.tscn](../survey/island_survey.tscn)。该场景装配世界、相机和导览界面。玩法场景可以直接实例化 [watch_station.tscn](../world/watch_station.tscn)，再安装自己的玩家与相机。运行与按键见[项目首页](../README.md)。

## 组件与编辑入口

| 组件 | 可以调整的内容 |
| --- | --- |
| [玄武岩和巡检线](tasks/basalt.md) | 改线路资源中的测点、栏杆侧别和电缆数，重新烘焙关联的踏步、地形开槽及碰撞。 |
| [塔身与光学装置](tasks/tower.md) | 单独摆放门廊、风廊、玻璃、棱镜等组件，或设置主灯供电、滤色、转速。 |
| [三层塔内设施](tasks/quarters.md) | 按层调整家具、工作台及其子设备。在楼层内移动 `GuideEye` 和 `GuideTarget` 可直接修改对应导览机位。 |
| [声学镜和针塔](tasks/instruments.md) | 调整镜碗俯角、针塔陀螺转速和风杯，独立摆放掩体、拉索等组件。 |
| [机房、栈桥与浮标](tasks/harbour.md) | 替换绞盘、作业灯、柴油棚、补给品或浮标。浮体和空间钟声跟随同一处水面。 |
| [海洋、天空与远景](tasks/weather.md) | 编辑六个波段、水平位移、白浪与近岸泡沫，分别调整暴雨和静海浪高倍率。 |

## 玩法接入

在整岛实例就绪后通过 `WatchStation` 调用接口。天气是该实例的状态，设备之间通过信号响应，多个世界实例分别维护各自的设备索引。

```gdscript
@onready var station: WatchStation = $WatchStation

func start_squall() -> void:
    station.set_weather(WatchStation.SeaState.SQUALL)

func inspect_beacon() -> void:
    var beacon := station.require_fixture(&"lighthouse_beacon") as LighthouseBeacon
    beacon.optical_filter = LighthouseBeacon.OpticalFilter.ULTRAVIOLET

func surface_elevation(position_xz: Vector2) -> float:
    return station.sea_height_at(position_xz)
```

- `weather_changed(state)` 用于订阅海况，`shelter_changed(sheltered)` 跟随当前相机进出塔内，供雨幕和风声使用。
- 需要脚本绑定的节点添加唯一的 `fixture_id` 元数据即可。现有标识包括 `emergency_cutoff`、`telegraph`、`hydrophone_winch`、`acoustic_probe`、`gyroscope` 和 `diesel_engine`。替换模型时保留该标识，玩法即可继续按相同键查找。运行中成组增删设备后调用 `index_fixtures()`，重复标识会返回 `ERR_INVALID_DATA`。
- [导览机位](../survey/viewpoints.tscn)按设施局部坐标保存。成组移动灯塔时调整 `LighthouseSite`；岛体各基坪、岸线和海面以约定的世界坐标生成，涉及岸形与基坪的改动需同步更新关联路线和岸涌。

## 资源与版本控制

- 源资源与对应的导入配置一同纳入 Git，例如 [icon.svg](../icon.svg) 和 [icon.svg.import](../icon.svg.import)。添加脚本或着色器时，将 Godot 生成的配套 `.uid` 文件一起提交，以便其他工作区解析相同的资源引用。
- 每个工作区在本地生成 `.godot/` 导入缓存。仓库的 [.gitignore](../.gitignore) 已排除该目录。
- [docs/.gdignore](.gdignore) 让 Godot 跳过文档目录，文档内的示例素材也不会进入资源扫描。
