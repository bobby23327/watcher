# 沙滩潮池与外海交接

## 对接清单与数据契约

起点为 `4641376` 及当前站点装配改动。原有波浪测绘资源 `island_survey_grid.tres` 为 320 × 320，格距 1 m，左上边界 (−160, −160)。初版实景回放显示东坑仅占一格，西坑边缘呈直线。正式潮池测绘使用同一批碰撞三角形，在包围两座岛的 `tidal_grid.tres` 上以 0.25 m 间距重采样，得到 512 × 448 的地形、门槛与状态图。

三张潮池图共用 `u_CoastBounds = (−80, −48, 128, 112)`。像素中心偏移半格，行号沿 +Z 增长。场景允许站点绕 Y 旋转以及沿 XYZ 平移。先通过 `coast_from_world` 转到同一站点，再按 `(xz - minXZ) / sizeXZ` 取样。CPU 与 GPU 对离散状态采用相同的整数格寻址。高度均相对站点零点，单位为米。

| 数据 | 生产者与消费者 |
| --- | --- |
| 地形高度 | `BakeCoastalBed` 采样沙床、滚石和两座岛的岩壁，最高三角形决定地面。原有 `coastal_bed.res` 的 RGBAh.A 存放标高，R 存放限幅水深。精细网格的 `u_TidalTerrain` 用 R16F 保存标高。沙面软边按原始沙床三角形与水平面的高差求得。 |
| `u_BarrierMap` | 在同一次离线烘焙中做八邻域 Priority-Flood。RG16F 分别保存最低外海通路门槛与容量。以四边外海为种子，小于 2 cm 的容量置零。运行时只读，禁用 mip，钳制边缘。 |
| `u_PitWaveSupport` | 加载时从门槛图生成的 RG32F 波幅阻尼图。调查网格的角点存储门槛乘以影响权重、影响权重两个值。图像四周补齐 3 m 的过渡带。海面顶点与 CPU 水位查询读取同一组角点。 |
| `u_PoolStateMap` | 每站点私有 CPU 状态，上传 RG16F 水面标高与湿度。每 0.1 模拟秒或跨越积水门槛时更新，有变化才上传。每帧先将真实时间步钳至 0.25 s，再应用站点倍率。 |
| `u_TideLevel`、`u_WaveEnvelope` | 前者为近岸平均潮位，后者为加上慢变涌浪振幅的绝对可达标高，双端共用。既有 `offshore_rise_m` 随离岸距离增加，单独保留。 |
| 材质和时钟 | `Ocean` 驱动 FFT 水平、垂直位移和局部粒子波。`StationCoastBindings.BindSea → Ocean.BindShelf` 接入站点独立的沙面材质。沙面已有 ALBEDO、NORMAL、ROUGHNESS、SPECULAR 和自定义天空 EMISSION，以及风向，风速由 `Ocean.SetAirVelocity` 提供。潮池时间使用站点的 `IslandClock` 倍率。 |

到达门槛时坑内波幅趋零，平均面与刚蓄满的潮池等高。越槛后的 35 cm 内逐渐恢复波幅。坑外预留 3 m 逐步恢复岸侧位移，给风暴时的水平位移和横跨沙脊的网格三角形留出空间。

海面、浪唇和飞沫按同一规则判断能否越过沙脊。可达标高低于门槛时，坑内的动态浪与泡沫完全裁掉，岸侧半个调查格内的片元逐渐淡出。可达标高和实际波峰均高出门槛 2 cm 时，波峰与泡沫恢复完整覆盖。波谷露出水平潮池，静水的吸收、湿边与脚印仍使用原沙床的真实深度。

## 复现与验收

在运行中的站点选择 `Weather/Sea`，修改检查器里的 `Tide Pool Debug Mode`。BarrierHeight 显示门槛，PitDepth 高亮蓄水单元，OceanCutout 用品红显示断开的海面，PoolWaterAndWetness 用红、绿分别显示水深（米）与湿度。选 Off 返回正常画面。

默认宏观潮位振幅 0.9 m，周期为岛上 12 小时。可达标高叠加长涌浪频带 RMS 的 22%。预览可调用 `Ocean.SetTideLevel(meters)`，调用 `ResumeClockTide()` 恢复时钟驱动。默认渗透速率为 0.01 m/s，沙床露出后约 15 模拟秒干燥。

| 观测点（站点 X, Z） | 门槛 m | 该格容量 m | 坑内有效格数 |
| --- | ---: | ---: | ---: |
| 西坑 (−15.5, 30.5) | −0.3428 | 0.2637 | 44 |
| 东坑 (−5.5, 31.5) | −0.0638 | 0.0823 | 21 |

从工作区根目录运行以下命令。

```powershell
dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj
dotnet build watcher.csproj
& .\tools\godot.ps1 --headless --script res://world/weather/authoring/BakeCoastalBed.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --fixed-fps 60 --script res://tests/TidePoolRendering.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --fixed-fps 60 --script res://tests/TidePoolRimRendering.gd
& .\tools\godot.ps1 --rendering-driver d3d12 --script res://tests/OceanWaterline.cs
& .\tools\godot.ps1 --headless --script res://tests/StationConfigurationTest.cs
```

领域测试先验证四种合成地形及 2 cm 死区，再验证初始潮位、越槛、排水、湿度与倍率。实景回归从正式站点读取两处沙坑，对照开关海面时的像素，使用水面上下各 12 mm 的标记检查深度，覆盖 16 m/s 风、湿沙干燥及完整时钟潮周期。截图保存在 `.godot/tide-pool-rendering/`。

东坑斜视回归固定相机、波相和 16 m/s 的风。在可达标高高出门槛 3.85 cm 时，将正常画面与仅对海面片元放开坑区的对照帧比较，分别统计水面色差和白沫亮度缺口。低潮检查另用一个强制跨过沙脊的波峰验证片元裁切，并从坑内到岸上逐像素检查覆盖率。

## 验证记录

RTX 4060、D3D12 Forward+ 下，实景回归用 452 个时间步经过两坑各自的涨潮与退潮门槛。相同的 0.3 秒真实时间内，暂停、1 倍和 20 倍下西坑水位分别下降 0、2.93、60.06 毫米。固定波相在西坑门槛上下各 5 mm 处切换，可见亮度变化为 0.0236。东坑斜视画面中，14,037 个可见水面采样点和其中 11,660 个亮白沫采样点均通过对照。CPU/GPU 水位回归最大误差为 8.79 毫米，风向转过 90° 时最大误差为 6.88 毫米。此前重复离线烘焙后，四张测绘图逐字节相同。

运行时按门槛排序，更新越槛单元与尚在排水、干燥的单元。512 × 448 网格中，86 个单元变化时，Debug 版 CPU 状态更新与半精度打包约为 0.004 ms；3,810 个单元变化时约为 0.14 ms。这两项计时截止于 CPU 打包完成。
