# 04 号灯塔建筑与光学装置

| 派工项 | 约定 |
| --- | --- |
| 负责人 | tower |
| 分支与起始提交 | `codex/tower`，`86540582ece49503ccc5c08d7228b3ad5e3f65ad` |
| 可写范围 | `world/lighthouse/` 和本记录 |
| 依赖 | 中央基坪世界标高 22 m。室内楼板和楼梯由 quarters 模块实例化，两者使用同一原点。 |

## 模型与编辑

入口为 `res://world/lighthouse/lighthouse.tscn`。以基坪为本地零点，正 Z 为南。石灰抹面筒、砌石与三道铁箍、带水密门和观海椅的门廊、起居室西南窗、铸铁外廊、十二开间灯室、铜屋面、发条座、滤镜架与旋转灯组分别可以选取。南门和窗洞直接开在几何体与碰撞上。灯室南面可以通到环形外廊。

| 定位 | 本地尺寸 |
| --- | --- |
| 南门 | 中心朝 +Z，门槛标高 0 m，拱顶 2.58 m |
| 西南观海窗 | 窗台标高 6.0 m，拱顶 8.02 m |
| 风廊 | 地面标高 12.01 m，外半径 4.59 m |
| 主灯 | 光轴标高 14.27 m |
| 避雷针 | 顶点标高 18.61 m |

`source/architecture.mjs` 提供洞口、窗台、塔壁、玻璃开间和风廊的尺寸。`source/fittings.mjs` 提供门扇、椅、透镜、滤镜架与机械的尺寸。于仓库根目录运行 `node world/lighthouse/source/bake.mjs`，可重建 GLB、OBJ、结构碰撞和方位角刻度。Godot 导入烘焙模型即可运行。更改主灯标高、门铰位置或外廊通行空间时，应同步复核主场景中的灯、定位点与室内楼层。灯室的玻璃和风廊可在编辑器内独立启闭，玻璃刻度是一个单独实例。

材质使用 `plaster.gdshader`、`patina.gdshader`、`lantern_glass.gdshader`。导入脚本按照作者设定的材质名匹配盐蚀、铜绿、石面与木纹。灯光束为 1.25 km 的渐隐体积外形，配合一个 165 m 的实际扫射光源。远景亮度与天气、摄影视点有关。

## 玩法接口

- 主灯节点 `Beacon` 的类型为 `LighthouseBeacon`，加入 `lighthouse_beacon` 组。设置 `powered` 可控制灯芯、光锥、室内散射和扫射光，设置 `rotations_per_minute` 可调转速或停止旋转。
- 设置 `optical_filter` 为 `LighthouseBeacon.OpticalFilter.AMBER`、`ULTRAVIOLET` 或 `INFRARED` 可联动切换玻璃、灯芯、实际光源及雾中颜色。可订阅 `power_changed(enabled)` 与 `filter_changed(optical_filter)`。
- `lighthouse_entrance` 与 `lighthouse_gallery` 组中的 Marker3D 提供门前和外廊边的定位。全部碰撞随各自的建筑部件移动。
- `Entrance`、`SouthAccess` 和 `Beacon` 的 `fixture_id` 元数据分别为 `lighthouse_entrance`、`lighthouse_gallery` 和 `lighthouse_beacon`，支持按设备标识检索。
- `Beacon.set_weather(mode)` 接受 `BLUE_HOUR`、`SQUALL`、`DEAD_CALM`，返回 Godot 的 `Error`。雾中散射、衰减距离与混色随 `weather_transition_seconds` 连续变化，中途切换天气会从当前视觉状态继续过渡。紫外及红外滤镜共享这套散射模型。

## 验收与交接

- Godot 4.7.2 Mono 完成命令行资源导入。主机编辑器另报缺少 .NET SDK 9.0.22，GDScript 场景在同一台机器运行通过。
- 使用 NVIDIA RTX 4060 分别以 D3D12 Forward+ 和 OpenGL Compatibility 实际渲染，检查塔身剥蚀、金属与石面、深窗、投影、灯芯和光束。切换断电、紫外滤镜与复电后，光束及灯源状态正确。
- 物理射线复核南门可入、塔壁可挡、外廊有承托、玻璃阻挡、正南出廊门可通过。室内楼板、楼梯、地坪和各区路线需要整岛集成后联验。
- 在整岛全景和近海低视角分别检查暴雨侧向扫射和朝向观察者的扫射。雨幕中的暖琥珀色、柔和截面以及纵向衰减可见；实测天气往返、滤镜、断电、旋转和三个设备标识。
