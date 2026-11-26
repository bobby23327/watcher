# 海岸实体细节与接地过渡

游戏与开发导览共用 `WatchStation/CoastalDetails`。打开整岛场景可预览，F5 后可走近补给码头、灯塔环坪、听音碗和西侧悬臂桥检查。Inspector 中的 `DetailSeed` 控制分布，`MeanTideHeight` 是相对整岛的平均潮位，单位为米。

## 替换与新增资产

在资产根节点或单个 MeshInstance3D 上保留一个用途组。根节点负责其子树中的网格，单个网格节点只负责自身。可选的字符串元数据 `detail_finish` 指定导入网格上的材质名。留空表示该节点的所有三角表面。标签放在实例外层，便于重导入 GLB 或 glTF 后继续使用。

| 用途组 | 当前接入与采样规则 |
| --- | --- |
| `detail_piles` | 补给码头选取 `pile` 材质。藤壶簇中的壳逐个投回真实木面，海带有固定根部、中脊和柔性叶片。双股钢丝沿截面绕桩。开放轮廓和过细碎片跳过缠绕。 |
| `detail_steel` | 悬臂桥与绞盘以 `ochre` 指定可起漆的表面。油漆沿折边翘起，露出铁锈底色。用 `detail_joint_finishes` 指定可焊的金属材质列表。近水平安装板与穿过板面的金属构件相接处生成焊道与铆钉。导入模型已有的紧固件继续使用。 |
| `detail_basalt` | 主、副岛都使用可见岩面作为支撑面。在有相邻高岩唇的低侧放置碎砾，部分高于浪线的深缝生苔。 |
| `detail_apron` | 灯塔铺石自身与玄武岩形成一圈接缝，同时为塔脚提供支撑。 |
| `detail_foundation` | 灯塔基座使用 `Dressed granite`，听音碗固定支座使用 `ShutterConcrete`。活动碗体有独立的节点和运动空间。 |
| `detail_steps` | 五条巡检线、主岛桥头和副岛步道，按外露石侧和邻近岩帽面的实际高度生成装饰。 |

裙边的顶点颜色分别存储湿度、苔和盐的混合权重。贴面网格绘制墙脚湿痕，细小盐晶使用有凹心的晶面。毫米级起伏的平缓接缝可生成薄层淤泥与水平水洼。生成物只参与显示。雨天改变色泽和粗糙度，海况改变海带弯曲幅度。

## 更新和烘焙

编辑器与运行时每 0.65 秒检查可见性、模型引用、变换和用途。脚本批量修改后可调用 `Refresh()` 立即同步。移走宿主会清除旧装饰，地面变化会重新核对附近接缝。种子来自整岛下的节点路径，给设施改名可能改变其分布。导入模型改材质名后，要同步修改 `detail_finish`。

**Rebuild coastal details** 可强制按当前规则生成。**Bake coastal details** 在图形模式下将结果保存到 `world/coastal_detail/baked/`。加载时核对源网格、种子、规则版本及附近支撑面的几何指纹，匹配时读取压缩场景，有变化的部分现场生成。改动造型或摆放算法后应递增 `GeneratorRevision` 并重烘。装饰按约 12 米分区，细件与接缝的显示距离分别为 27 米和 48 米，并带裁剪迟滞。

## 复测

```shell
dotnet build watcher.csproj
godot --headless --path . --import
godot --headless --fixed-fps 60 --path . --script res://tests/CoastalDetailTest.cs -- --require-bake
godot --path . --fixed-fps 60 --script res://tests/CoastalDetailTest.cs -- --bake --capture
godot --path . --resolution 1920x1080 --disable-vsync --script res://tests/CoastalDetailTest.cs -- --require-bake --profile
```

回归会把实景木桩替换为半径 0.42 米的圆柱，检查干燥高度、悬空支座、地形替换、标签移除和无关区域的稳定性。图形模式还会读回壳体实例位置，与替换后的桩半径核对。`--capture` 把固定机位的启用和关闭对照图输出到系统临时目录。`--profile` 在塔脚和木桩机位各采样 120 帧，报告主视口 GPU 帧时中位数和 P95。

## 本次验证

整岛共有 19 份可回读的细节烘焙，合计约 3.33 MiB。分区实例共 15,981 个，包括 1,579 个藤壶、79 片海带、1,815 片翘漆和 68 个新增铆钉。焊缝、钢丝、裙边和贴面使用独立网格。已在 RTX 4060 上核对换桩后的实例半径，并通过地形替换、支座移位和旧位置清理回归。

Godot 4.7.2，D3D12 Forward+，1920 × 1080，关闭垂直同步。下表是同一整岛机位切换细节可见性的主视口 GPU 帧时，每组 120 帧。机器上还有其他渲染进程，这些数值仅记录本次运行。

| 机位 | 关闭细节中位数 | 开启细节中位数 | 关闭 / 开启 P95 |
| --- | ---: | ---: | ---: |
| 灯塔基座 | 25.92 ms | 30.19 ms | 28.27 / 32.65 ms |
| 补给码头木桩 | 26.69 ms | 29.77 ms | 29.24 / 32.45 ms |

[整岛近景实拍](../media/coastal-details.jpg)

## 潮间带生态与长期风化

[双岛配置](../../world/ecology/station.tres)和 [Kittiwake 配置](../../world/ecology/kittiwake.tres)分别烘焙。气候图记录三个代表性浪向与潮位下的平均涌浪透射、上风地形遮蔽、带符号的离岸距离和当地海面的离岸抬升权重。地表图记录陡岩脚、可蓄潮水的池底、从实际踏面边缘量出的通行磨损和地形凹凸。双岛使用现有的岸线、0.25 米潮池和风障测绘。独立礁岛可以用本岛网格重测岸线、地形与潮池连通门槛。

岩材按平均低潮基准划分藻膜与中潮壳簇，按累计浪曝、模拟潮周内的出水比例和接缝形状产生黑地衣、盐霜与高处橙地衣。沙面把粒径、滞水细泥和漂物线放在同一片地形上。参考高潮线采用项目的平均潮面、潮幅峰值及局部上冲量。塔身窗框和廊柱使用建筑模型的角度与标高限定流挂。浮标按船体局部吃水线着色，栈桥和石阶保留行走通道。

玄武岩、盐霜、壳床、地衣各有一张 512 × 512 的[油画色稿](../../world/ecology/pigment/)。内置 ImageGen 先做平光材质参考，再用相同的绘画约束重绘四张：北欧海岸油画、五至七档邻近明度、宽而断续的笔触、炭灰主色。玄武岩留低对比青灰断面，盐霜用暖灰干擦，壳缘用零星灰褐短笔，地衣用暗赭和橄榄绿。导入前用 [Godot 拼接工具](../../world/ecology/authoring/prepare_coastal_paint.gd) 缩图并交叠四边。三平面投影按米取样，mipmap 会在巡视距离收起壳缘细节。

主站双岛和 Kittiwake 各有一张 512 × 512 的苔藓分布图。红通道记录背风、遮阴处的绒苔生长条件，绿通道记录六米范围内八个方向的来水地形与岩面凹度，蓝通道记录长期浪曝形成的盐雾带。岩壁在这些位置混合墨绿垂苔、冷杉绿绒苔和橄榄褐耐盐苔。潮湿缝下叠铁褐色渗水痕，藓缘有失水的暗赭过渡，部分石柱保留炭灰断面。沙岸按陡岩脚、潮池和高潮上冲高度混合压实细砂、碎砾、淤泥和退潮藻屑。

这八张补充色稿由 ImageGen 分张生成。岩苔用平光、低饱和的大块断笔，只在流痕上保留向下的湿笔边缘。岸砂用贴地俯视、宽水刷痕和成团的局部碎屑，保留大片净沙。拼接工具的 `--moss` 依次接绒苔、垂苔、耐盐苔，`--sand` 依次接细砂、碎砾、淤泥，`--weathering` 依次接岩壁流痕与退潮藻屑。所有色稿缩至 512 × 512，交叠四边并启用 mipmap。[游戏实景对照，左为改前、右为改后](../media/coastal-moss-and-sand.jpg)。

散布在烘焙时沿可见面生成，按物种与 24 米分区合批。每个实例保存根部高程、暴露度、尺寸和离岸抬升权重，摆动相位由根部位置确定。草甸和灌木的固定弯折与枯色取自长期迎风程度。主站的运行时摆动读取局部风图，近处海带还读取镜头附近的水面高度和流速。独立礁岛随近场场景装卸，从当前天气和共享潮位更新动作。小件显示至 32 米，大块崩石至 60 米。

新增外礁时，为烘焙配置指定本岛局部原点、岩面、沙床、接触面和步道。具有阻浪作用的设施沿用 `wave_barrier` 组。保留物种选择种子，按对应配置重烘地形或设施调整后的结果。近场场景挂载产出的 `dressing.scn`，模型导入的岩面材质绑定本岛自动产出的 `reef.tres`。该材质已经包含本岛的气候、地表、苔藓三张测绘图，以及潮差和浪向。在新岛上复用主站定制岩材时，引用本岛的 `datum.gdshaderinc`，并在包含 `coastal_rock.gdshaderinc` 前定义 `LOCAL_ROCK_GROWTH`。材质的 `habitat_moss` 指向本岛的 `moss.png`。海岸场覆盖以本岛原点为中心的 512 米正方形。只需更新表面时，在烘焙配置路径后加 `--surfaces`，可单独重建测绘图与岩材。

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --rendering-driver d3d12 --script res://world/ecology/BakeHabitat.cs '--' res://world/ecology/station.tres
& .\tools\godot.ps1 --rendering-driver d3d12 --script res://world/ecology/BakeHabitat.cs '--' res://world/ecology/kittiwake.tres
& .\tools\godot.ps1 --headless --import
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 960x540 --audio-driver Dummy --fixed-fps 60 --disable-vsync --script res://tests/CoastalHabitatTest.cs '--' --profile
```

回归从 GPU 批次读回放置数据，检查壳簇高程、十六类近景物、植被的迎背风差别和独立外礁的材质绑定。相机沿用游戏的油画合成与 SDR 输出。防波墩、迎浪礁低潮与高潮、朝阳岩面、午后巡视距离、外海、退潮沙岸、水下碎砾、内港、池底和风暴机位保存在 `.godot/coastal-habitat/`。性能开关仅切换新增实例的可见性。[低潮岩面实景](../media/coastal-habitat-basalt.png)。
