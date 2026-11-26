# 体积云与天气系统现状

《灯塔守望》的天气按站点运行。天气过程决定何时切换阶段，海况决定大范围海天表现，风雨场决定玩家、海岸和设备所在位置的实际条件。天空在世界空间生成云体，海面倒影与陆海云影使用同一套云形输入，从同一片云得到各自所需的光照结果。

## 1. 场景入口与状态所有者

```mermaid
flowchart TD
    A["正式巡视／开发导览"] --> B["WatchStation"]
    B --> C["Weather · 站点天气"]
    D["IslandClock · 环境倍率"] --> C
    C --> E["WeatherDirector · 过程与阶段"]
    C --> F["区域风雨、对流单体与空间影响"]
    E --> F
    F --> G["SampleAt · 按世界位置采样"]
    G --> H["玩家、雨幕、湿面、风效与音频"]
    F --> I["天空材质 · 云形、平流、天气权重"]
    I --> J["相机可见天空"]
    I --> K["陆海直射云影"]
    I --> L["海面天空倒影"]
```

F5 主场景经 `IslandVisit` 装配 `WatchStation`。正式玩家按反引号打开的开发导览共用当前站点，天气、岛时和灯塔设置会带回巡视。F6 可启动单独的导览场景，其站点使用同一套装配。脚本从 `station.Ocean` 取得 `Weather`，从 `Weather` 内部的 `Sea` 节点取得真正的海面模拟。每个站点持有自己的调度、局地事件、光照缓存和设备订阅。 [主场景](../game/main.tscn) · [公共场景](../game/island_visit.tscn) · [独立导览](../survey/island_survey.tscn) · [站点绑定](../world/WatchStation.cs) · [天气场景](../world/weather/weather.tscn)

| 术语 | 当前含义 |
| --- | --- |
| 海况 `SeaState` | 三个离散状态。阶段切换时立即发布目标海况，海面和天空的混合权重仍在随后过渡。 |
| 预览 `WeatherPreset` | 导览的六种演示入口。每项都有自己的阶段资源，最后一个阶段可一直播放。 |
| 过程 `WeatherProcess` | 一条按环境秒播放的阶段序列。阶段可独立配置海况、风雨、对流单体、乳状云、开场放电和限时影响。 |
| 区域背景风雨 | 来自阶段配置及手动风雨通道。全域玩法影响进一步参与区域风计算。 |
| 实际风雨 `SampleAt(worldPosition)` | 对给定世界位置叠加单体降雨和玩法影响所得的读数。`Conditions` 是天气节点位置的实测值，`TargetConditions` 是大气通道的目标值，两者可以不同。 |
| 渲染天气权重 | `Vector2(X, Y)` 分别表示暴雨和异常静海的强度。用于海面、天空、地平线、海鸥和悬停雨滴。 |

风向表示来向，北为 0°、东为 90°，世界 X/Z 分别朝东、朝南。风速使用 m/s，雨率使用 mm/h，支持的范围分别为 0–40 和 0–100。玩法事件、站点和受体使用米，云场及单体位置在进入天空计算时换算成公里。 [天气状态与采样](../world/weather/Weather.cs) · [风雨数据](../world/weather/WeatherProfile.cs) · [风向约定](../world/weather/wind/HorizontalWind.cs)

| 海况 | 默认来风 | 默认雨率 | 空间表现 |
| --- | --- | --- | --- |
| 常态海况 `BlueHour` | 234°，4 m/s | 0 | 普通云带与薄碎云。实际日照仍由岛时决定。 |
| 暴雨 `Squall` | 234°，18 m/s | 40 | 云底降低，云带更密，出现背景雨幕，海面与光照进入暴雨权重。 |
| 异常静海 `DeadCalm` | 234°，0 m/s | 0 | 海面和大气进入异常静海权重，云体翻卷减慢，悬停雨滴开启，对流单体的渲染可见度被压低。 |

这些是天气场景的默认背景值。阶段可以提供自己的 `Air` 资源，手动风雨和局部事件也可以改变采样。同一个 `Squall` 海况可在风雨面板把降雨设为零，此时暴雨权重驱动的远景幕和云色仍由海况控制。 [默认资源](../world/weather/weather.tscn) · [大气权重](../world/weather/SeaStateAtmosphere.cs) · [远景幕](../world/weather/maritime_sky.gdshaderinc)

## 2. 天气如何推进

### 环境时钟与更新顺序

- 岛时默认 12:00、1× 播放。1× 下真实 20 分钟走完一昼夜，20× 下为 60 秒。过程时间、影响寿命和云场运动以环境秒计。0× 时这些时间停止，导览仍可移动相机、跳岛时、切换天气或手动调风雨。 [岛时](../world/weather/IslandClock.cs) · [开发导览](../survey/SurveyControls.cs)
- 每帧先用帧时长乘环境倍率，按阶段边界分段推进。每段更新海况过渡、风雨演化、事件寿命、对流单体、云漂移、乳状云及闪电。跨过一个玩法单体的到期时刻时，先把当前单体推进到到期点，再用剩余时间推进当前背景阶段。随后刷新岛心与镜头采样、光照和倒影。 [天气帧循环](../world/weather/Weather.cs) · [时间线](../architecture/Watcher.Domain/Weather/WeatherTimeline.cs)
- 普通阶段的海况、风和雨通常在 5.5 环境秒内从进入阶段时的值过渡，风向沿最短角度变化。乳状云覆盖有单独的过渡时长。阶段支持稳定配置、入场风速逐渐归零、阵风锋三种风雨演化。 `SetWindOverride` 与 `SetRainOverride` 分别接管各自通道，雨通道被手动接管时 CPU 单体降雨暂停参与混合。进入新过程、重新选预览或自动过程进入下一阶段时会清理手动覆盖。预览内的后续阶段保留覆盖，以便乳状云演示整个过程中继续调节。 [阶段定义](../world/weather/processes/WeatherStage.cs) · [大气演化](../architecture/Watcher.Domain/Weather/AtmosphericPlayback.cs)

### 自动过程与剧情接管

`WeatherDirector` 把 Godot 资源编译为供 `WeatherTimeline` 使用的阶段定义。正式站点默认从自动列表首项开始，后续按 `WeatherSeed` 抽取，列表有多个条目时避免连续重复同一过程。内置默认种子为 47149。 `InitialProcess` 优先于显式配置的 `InitialPreset`。 `PlayProcess(process, seed)` 从首段接管，默认配置的过程播放完会回到自动；`ResumeAutomatic()` 也可提前交还调度。相同过程和种子可重走单体配置与阶段时序，既有的岛时、背景云漂移、海面状态和仍生效的独立玩法事件继续沿自己的时间推进。 [调度入口](../world/weather/processes/WeatherDirector.cs) · [播放规则](../architecture/Watcher.Domain/Weather/WeatherTimeline.cs) · [站点初始化](../world/WatchStation.cs)

| 自动过程 | 阶段与时长，单位为环境秒 | 风暴路径和实际条件 |
| --- | --- | --- |
| 海风 | 稳定 180 | 默认开场，使用常态背景。 [资源](../world/weather/processes/sea_breeze.tres) |
| 风暴登陆 | 生成 260 → 接近 240 → 雨核过岛 380 → 远离 360 → 恢复 90，共 1330 | 从约 18 km 上风方启动超级单体，轨迹目标穿过岛附近，只有雨核阶段把海况设为暴雨。中间三段配置跟随单体的局部乳状云。 [资源](../world/weather/processes/storm_landfall.tres) |
| 风暴擦过 | 生成 240 → 掠过 650 → 远离 260 → 恢复 90，共 1240 | 上风距离 18 km，横向偏移 27 km，保留常态海况。掠过、远离两段有局部乳状云。 [资源](../world/weather/processes/storm_offshore.tres) |
| 乳状云压境 | 铺展 75 → 阵风暴雨 120 → 消散 60 → 恢复 60，共 315 | 首段背景风目标 0.7 m/s，全域覆盖铺至 0.85。随后切到暴雨和全盖，再逐步退去。 [资源](../world/weather/processes/global_mammatus.tres) |
| 沿岸雷阵雨 | 生成 120 → 过岸 300 → 移出 140 → 恢复 55，共 615 | 小雷雨从上风 4.5 km、横向偏移 0.35 km 出现，前三段采用 9 m/s 背景风，局部雨率取决于雨幡位置。 [资源](../world/weather/processes/coastal_shower.tres) |
| 异常静海 | 平息 90 → 持续 110 → 恢复 75，共 275 | 前两段为异常静海，末段恢复常态。 [资源](../world/weather/processes/dead_calm.tres) |

同一过程相邻阶段使用同类单体时保留单体的位置。新过程的首段、单体类型切换会重新设置路线。阶段效果先创建候选描述并校验容量，再替换现有句柄；切换、重播或接管时释放旧阶段效果。由 `SeaChanged` 或 `ProgramChanged` 回调触发的后续切换会排队，避免一次阶段安装中嵌套修改。 [阶段安装与事务](../world/weather/Weather.Programs.cs) · [编译后的阶段](../world/weather/processes/CompiledWeatherProcess.cs)

### 六种导览预览

导览数字键按 `PreviewCatalog` 的顺序选取，按钮和重演走同一个 `ReplayPreview` 入口。六项都保持末段，仍接受环境时钟。处于 `PresetPreview` 时，兼容属性 `CurrentProcess` 和 `CurrentStage` 对外为空。监听 `ProgramChanged` 可更新过程和阶段界面。 [导览按键](../survey/SurveyControls.cs#L245) · [预览目录](../world/weather/processes/previews/standard.tres) · [运行属性](../world/weather/Weather.Programs.cs)

| 键 | 预览 | 实际编排 |
| --- | --- | --- |
| 1 | 海风 | 常态海况与常态风雨配置。 |
| 2 | 暴雨 | 暴雨海况。首道放电约在 4.5 环境秒后，预设的海面落点距岛心 280–430 m，并受海面检查约束。 |
| 3 | 异常静海 | 静海配置、悬停雨滴和慢翻卷。 |
| 4 | 超级单体 | 常态海况，外海生成一团 HP 超级单体。生成配置为上风 40 km、横向偏移 −12 km，初始水平距离约 42 km。 |
| 5 | 乳状云 | 默认 75 秒从上风铺至全盖。地面风在前 60 秒从入场速度平滑减至零，随后保持 15 秒无雨静风。第二段进入暴雨与阵风，背景雨量约 5.5 秒达到 40 mm/h。 |
| 6 | 小雷雨云团 | 常态海况，背景雨归零。单体生成配置为上风 9 km、横向偏移 0.45 km，云下有随风倾斜的局部雨幡。 |

调试时按 `V` 可独立调来风、风速和雨率。验证同一日照下的云形时先用 0× 固定，观察移动和阶段时可用 1× 或更高倍率。自动「乳状云压境」和键 5 的静风闭合演示各有独立资源。 [导览操作](../README.md#开发导览) · [乳状云预览](../world/weather/processes/previews/mammatus.tres) · [开场放电示例](../world/weather/processes/previews/squall.tres)

## 3. 局地风雨、事件与测点

实际采样从阶段背景风雨开始。若雨率通道没有被手动接管，将当前单体在该三维位置上的雨率与背景雨率取较大值，再按优先级叠加玩法影响。风雨影响以优先级从低到高应用，相同优先级按添加顺序；区域软边乘以事件的时间强度。 `RainInfluence.AtLeast(r)` 把雨率至少抬到 `r × 权重`，`Override(r)` 则把当前雨率插值到 `r`。风按最短角度和速度插值。 [采样入口](../world/weather/Weather.cs#L222) · [合成规则](../world/weather/influences/WeatherInfluenceSet.cs) · [风雨影响类型](../world/weather/influences/WeatherInfluence.cs)

- `AddInfluence(...)` 可以同时影响风、雨或乳状云，区域支持全域或以世界 X/Z 为圆心的圆形软边。普通局部风雨影响的覆盖与高度无关，单体降雨另有高度和斜率。持续时间包含淡入淡出，默认各 0.5 环境秒。通过句柄 `Cancel()` 或 `Dispose()` 提前释放时可触发剩余的淡出。 [区域描述](../world/weather/influences/WeatherArea.cs) · [影响句柄](../world/weather/influences/WeatherInfluenceSet.cs)
- `SpawnStormCell(kind, centerXZ, durationSeconds, seed)` 可为剧情添加一个小雷雨或超级单体。每站点只有一个同时参与渲染与单体雨率采样的对流通道。玩法单体占用通道时，背景过程继续走时，背景单体也继续移动；事件结束后当前阶段重新接管。第二个并发玩法单体会抛出异常。 [单体事件](../world/weather/Weather.Programs.cs#L242)
- 乳状云可以和对流单体共存。覆盖包括一个全域云锋和四个局部圆形覆盖槽，其中一个保留给过程附着的云区，其余三个由影响系统共享。重叠处取最大覆盖值。过程附着的云区以背景单体为中心，有玩法单体接管时会淡出。 [覆盖发布](../world/weather/Weather.Programs.cs#L199) · [云区上传](../world/weather/MammatusCoverage.cs)
- 分清测点。玩家和近身雨取镜头或玩家眼部位置，表面湿度和局部声源可取各接收点，导览的实测值取天气节点位置。云层整体的平流与海面风输入采用区域量，局地静风区主要影响内部对象和近场表现。 [玩家暴露](../game/storm/PatrolExposure.cs) · [表面降雨](../world/weather/rain_surfaces/SurfaceRain.cs) · [雨声](../world/soundscape/rain/RainSoundscape.cs)

## 4. 天空中的体积云

### 普通云带、碎云与卷云

天空由 `MaritimeAir` 提供。Forward+ 在 `PostSky` 用半宽、半高的计算网格积分云和远雨，以 2×2 相位分帧更新，完整工作块里的每个工作组处理同一相位。历史按相机变换、主云带平流或对流中心位移重投影。落回同一历史纹素时复用已读取的深度数据。遮挡变化和天气跳变触发重采样。整帧重追切到专用计算管线，以连续像素排布写入新的历史，省去重投影与历史采样。全分辨率深度区分岸崖、塔身和它们背后的云。天空着色器绘制晴空、日月盘与星点，并为天空立方图保留共享的云积分。 [天空入口](../world/weather/sky.gdshader) · [时域合成器](../world/weather/cloud_rendering/CloudRenderEffect.cs)

支持紧凑格式的设备将历史缓冲中的云深度、遮挡深度与三位云体类型和龄期放进同一张 `R32_UINT` 纹理，保留两种深度各自的 FP16 位模式。云隙光单独使用 `R16_SFLOAT`。平面倒影的相机关闭低空云隙光，因此只绑定 1 × 1 占位纹理。HDR 颜色与不透明度继续使用 `RGBA16F`。缺少所需存储纹理格式时使用 `RGBA16F` 几何纹理。 [历史编码](../world/weather/cloud_rendering/cloud_history.gdshaderinc) · [资源分配](../world/weather/cloud_rendering/CloudRenderGpu.cs)

| 历史纹理有效载荷 | 1920 × 1080 主视口 | 3840 × 2160 主视口 |
| --- | ---: | ---: |
| 主视口 | 15.82 → 13.84 MiB | 63.28 → 55.37 MiB |
| 主视口加半宽半高海面倒影 | 19.78 → 16.81 MiB | 79.10 → 67.24 MiB |

数值包含两组时域历史纹理。GPU 分配对齐、主场景颜色和深度缓冲、MSAA 与共享天气纹理有各自的开销。

在 RTX 4060 Laptop、D3D12、1080p 与 2× MSAA 下，同一进程交替测量固定视口，各配置采样 72 帧。计时包括云追踪、全屏合成与合成后的 MSAA 颜色解析。全量重追通过每帧交替改变云时钟来触发。

| 场景 | GPU P50 | GPU P95 |
| --- | ---: | ---: |
| 超级单体，连续全量重追 | 4.42 → 3.89 ms | 6.53 → 5.51 ms |
| 超级单体，历史可复用 | 1.96 → 1.98 ms | 3.52 → 3.50 ms |
| 晴云，历史可复用 | 0.92 → 0.93 ms | 1.25 → 1.74 ms |

| 云层 | 云底和云顶 | 视线范围与计算 |
| --- | --- | --- |
| 主积云带 | 常态 1.15–4.25 km，暴雨云底降至 0.65 km | 上限 40 km。目标步长约 180 m，每段 16–44 个区间。 |
| 低碎云 | 常态 0.55–1.06 km，暴雨 0.28–0.61 km | 上限 12 km。目标步长约 100 m，每段 6–24 个区间，依赖上方云带的湿度分布。 |
| 高卷云 | 约 8 km | 上限 40 km。射线落到高空球壳后采样纤维状遮罩，在晴空合成阶段绘制。 |

主积云和碎云使用同一个视觉曲率半径 300 km，卷云也按这个球壳求交。这个取值让岸上平视也能在可见距离内看到低处云岸。上方约 150 m 的贴海薄雾按视线在雾内的路径衰减。海面遮挡与这层雾的球壳使用 6371 km 半径。云层接近各自的距离上限时淡去。 [云层边界](../world/weather/maritime_cloud_density.gdshaderinc) · [球壳与范围衰减](../world/weather/cloud_volume.gdshaderinc) · [卷云与薄雾](../world/weather/maritime_sky.gdshaderinc)

384 × 384 可平铺的 `marine_noise.tres` 给出大尺度湿度和云带空洞。144³ 的可平铺 `cloud_billows.res` 在 R 通道存云团形状，G 通道存细节和云缘侵蚀。高度包络与风切形变控制云底、塔状上升和顶部消散。暴雨权重提升云带覆盖，对流单体入流侧会在背景云带上留出空隙。两路三维噪声由烘焙脚本写入一份 RG8 体纹理。 [湿度资源](../world/weather/marine_noise.tres) · [云密度](../world/weather/cloud_volume.gdshaderinc) · [烘焙入口](../world/weather/authoring/BakeCloudBillows.cs)

每条可见云带射线先裁出有效区间，再按路径长分配采样，掠射时把更多样本留给前景。每个样本用 `1 − exp(−密度 × 消光系数 × 步长)` 求不透明度，沿相机射线前向累积颜色和遮挡，累计不透明度超过约 0.992 可提前退出。视线积分复用日月方向的既有光学厚度计算三阶散射近似。Draine–HG 拟合水滴的定向散射，Beer–Powder 厚度项加强受光褶皱。超级单体沿原有云体步进积分蓝白闪光，背景云与乳状云按各自密度吸收和散射同一世界位置的闪光。 [视线积分与云光](../world/weather/maritime_sky.gdshaderinc) · [相函数](../world/weather/cloud_scattering.gdshaderinc)

### 云如何移动和翻卷

背景云的两个运动独立积累。位移由 `CloudWind` 随风积分，主云带约以低层风的 1.55 倍平流，碎云位置相对主云带滞后，卷云跟高层风。低层风响应时间常数为 18 秒，高层为 100 秒；高层目标在地面下风方向上再顺转约 25°，随地面风速附加最多约 22 m/s 的高空风切。背景云带的翻卷单独使用 `cloud_clock`，基础周期为 48 云时钟秒，暴雨、异常静海分别用 2.2×、0.12× 的翻卷速率。切换海况时累计位移连续。 [云移动](../world/weather/CloudWind.cs) · [翻卷时钟](../world/weather/Weather.cs#L323) · [形变与碎云滞后](../world/weather/cloud_volume.gdshaderinc)

自动和剧情过程用阶段配置设定背景云的导向风，并应用手动覆盖和全域影响。导览预览改用实时区域风，因此可以观察到手动转风后云团逐渐改变航向。过程资源的 `InitialCourseWind` 还决定生成时是按阶段风建立初始流向，还是沿用已有气流。 [云导向输入](../world/weather/Weather.cs#L323) · [生成风源](../world/weather/processes/WeatherProcess.cs)

### 乳状云

乳状云使用独立的 512 × 512 HDR 子视口生成平铺云囊场，按云时钟最多每 0.05 秒请求一次绘制。场中保存云底高度、下垂程度及凝结形态，主云体再用三维噪声塑造细云瓣。云底基准下压约 550 m，相邻云囊各自下沉、横移和回缩。地面风为零时，云囊仍可在自身时钟下变形。 [云囊材质](../world/weather/mammatus_flow.gdshader) · [绘制节流](../world/weather/MaritimeLight.cs) · [密度形状](../world/weather/mammatus.gdshaderinc)

全域覆盖从上风方向越过天顶，局部圆形覆盖固定在世界坐标或跟随过程单体。射线遇到覆盖区时，把低碎云与下垂云囊放进同一采样区间，云囊表层在近处可缩短到约 42 m 步长，远处趋近 85 m。它有专门的侧光、邻囊遮挡及地平线填充。岛心覆盖也会调暗当地的环境光、月光和雾。 [覆盖与射线](../world/weather/mammatus.gdshaderinc) · [云囊着色](../world/weather/maritime_sky.gdshaderinc) · [环境调光](../world/weather/MaritimeLight.cs)

### HP 超级单体与小雷雨云团

对流单体使用局部坐标下的程序距离场和自适应光线步进。高降水型（HP）超级单体由两道翻卷的低中层云带、上升云柱和厚云砧组成，迎光、仰天与侧向的遮蔽分别影响亮度。高空风与单体平移的差值使云砧相对底部有偏移。前部雨核、后侧雨区和回钩雨带随单体转动，GPU 沿视线积分远雨，CPU 使用同一组雨瓣位置参数按世界点计算雨率。远雨使用独立的 112 km 距离参数。天空射线遇到近侧云体时会以云体位置裁剪雨带，再按深度与背景云合成。 [对流距离场](../world/weather/supercell.gdshaderinc) · [云砧光照](../world/weather/maritime_sky.gdshaderinc) · [CPU 雨区](../world/weather/CloudWind.cs)

| 项目 | HP 超级单体 | 小雷雨云团 |
| --- | --- | --- |
| 移动 | 低层／高层风混合，额外向垂直切变的右侧偏移 | 低层／高层风混合，高层权重 0.36 |
| 局地峰值 | 72 mm/h，按宽阔雨瓣和高度衰减，4.6 km 以上为零 | 24 mm/h，云底约 1.2 km，雨核半径 0.5 km，软边截止于 1.65 km，雨柱按风速倾斜 |
| 生成与远离 | 正常退场上限 72 km，通常在 60–72 km 渐隐，随后在新上风侧再生 | 正常退场上限 18 km，其后同样再生 |

过程或玩法首次放置时直接进入可见阶段，再生的云团用 90 环境秒渐显。若初始上风距离与横向偏移组合得很远，退场半径至少为初始水平距离的 1.5 倍。绘制到远处的云和雨是程序外观，实际降雨由 CPU 按位置单独返回。 [单体生命周期](../world/weather/CloudWind.cs)

## 5. 天空、云影和倒影的关系

| 输出 | 输入与更新 | 影响范围 |
| --- | --- | --- |
| 主天空 | 实际观察方向，读取云密度、漂移、单体、乳状云范围、日月与闪电。 | 可见云、远景雨幕、天空、日月与星点。 |
| 直射云影 | 近级 1,024 × 1,024 m 和远级 8,192 × 8,192 m 各有两张 96 × 96 HDR 纹理。常规刷新间隔至少 0.30 环境秒和 50 ms 未缩放时间，两级轮流更新并分别插值。显式天气或时间跳变会重建两级。 | 海面、浪冠、接入的陆地材质、岛心方向光与低空云隙光。 |
| 海面天空倒影 | 两张 96 × 96 的线性 HDR 上半球方向图，正常运动时最短刷新间隔 0.20 真实秒，帧间插值。 | 海水和浪尖按反射方向读图，粗糙波面取相邻方向。局部平面倒影有独立通道。 |

直射图的红通道保存普通云层、对流单体和远雨共同衰减后的太阳透射率，绿通道单独存单体与雨核的透射，用于夜间超级单体对岛心月光的影响。白天普通方向光取近级岛心附近四个纹素的异步读回均值。渲染线程先复制 2 × 2 区域，有效读回数据从每次 73,728 字节缩到 32 字节，白天与月光仍分别使用红、绿通道。海面及已接入的玄武岩、沙滩、铺石、五金与塔身材质按受光点自身的世界位置取样，并按高度将受光点反投影到海平面。岛心增益保留至少 1/1024，让云隙仍有可恢复的直射分量。部分被遮日光按 14% 的经验权重补入漫射。普通夜晚停算海面太阳投影。 [云影缓存](../world/weather/SeaCloudShadows.cs) · [投影 shader](../world/weather/sea_cloud_projection.gdshader) · [高度修正](../world/weather/solar_cloud_projection.gdshaderinc) · [陆地直射](../world/weather/solar_land_light.gdshaderinc)

合成器沿视线在海面以上 0–240 m 的低空介质内做 8 次采样。云隙光积分最长 2.5 km，由不透明深度截断，直接使用近远级混合后的太阳透射率。 [云隙光积分](../world/weather/cloud_rendering/cloud_trace.gdshaderinc)

倒影缓存复用可见天空的云层和晴空函数，使用当前观察位置。太阳与月亮的紧凑亮斑交给水面的直接光 BRDF，方向图保留大尺度天光、云和雨。移动超过 60 m、预览变化、暂停时改岛时、太阳显著转动或闪电亮度或亮核位置变化会触发直接刷新。云影和倒影在阶段切换或暂停下的覆盖编辑时也可共同失效。云影更新期间可保留上一次实测岛心光，减少重绑造成的亮度闪跳。 [倒影缓存](../world/weather/SeaSkyReflection.cs) · [方向图 shader](../world/weather/sea_sky_cache.gdshader) · [水面读取](../world/weather/sea_sky_reflection.gdshaderinc)

三个容易混淆的雾层分别服务于远处天空、场景纵深和近处体积照明。天空内的贴海薄雾让远云融入地平线；`WorldEnvironment` 的距离雾随海况与日照变化；Forward+ 的场景体积雾全局基础密度为零，启用长度 112 m，雨带和灯塔附近的 `FogVolume` 等局部体积注入实际散射介质。 [天气光照](../world/weather/MaritimeLight.cs) · [体积配置](../world/weather/sky.tscn) · [灯塔局地海雾](../world/weather/fog/marine_fog.tscn)

## 6. 天气如何传到场景

| 接收方 | 使用方式 |
| --- | --- |
| 相机周围的降雨 | `LayeredRain` 移动近滴与中景 GPU 发射器。近滴 0.6–8 m，中景雨丝 3.2–47 m，远处雨带约 22–111 m，交叠区渐变。小雷雨的体积雨带按碎元世界位置查倾斜雨柱，干燥边缘仍可看见前方的雨。更远的雨幡由天空绘制。 [雨幕](../world/weather/LayeredRain.cs) · [雨带 shader](../world/weather/rain_curtain.gdshader) |
| 湿面与声音 | `SurfaceRain` 以 0.125 环境秒为更新间隔，维护地面及分朝向墙面饱和度、洼地蓄水和雨滴落点。开启空间风雨时接收点可按位置取样。雨声依据场景接触材质、设备、水洼和树木等布置声源。停雨后湿度和积水逐渐消退。 [地表降雨](../world/weather/rain_surfaces/SurfaceRain.cs) · [蓄水模型](../world/weather/rain_surfaces/RainWater.cs) · [声场](../world/soundscape/rain/RainSoundscape.cs) |
| 风线、植被和设备 | 区域风驱动海洋风场，镜头附近风效及场景风接收器取相应位置。存在局部风影响时，风线用镜头周围的 5 × 5 样本网格插值，并和站点风障、海面采样组合。旧设备还可订阅站点 `WeatherChanged(SeaState)` 匹配海况参数。 [风效果](../world/weather/wind/WindEffects.cs) · [接收器分发](../world/weather/wind/SceneWind.cs) · [站点信号](../world/watch_station.tscn#L248) |
| 海面、岸浪与海鸥 | 海况权重影响海谱、岸部浪花和海鸥撤离，区域风调整短浪、细纹和近岸运动，近镜头降雨输入浪峰表现。潮汐另有随岛时运行的输入。 [海面](../world/weather/Ocean.cs) · [潮汐](../world/weather/Ocean.Tides.cs) · [天气分发](../world/weather/Weather.cs#L382) |
| 玩家与遮蔽 | 玩家按眼部位置读风雨，经暴露区与地形射线修正后驱动逆风、镜头雨滴与冷雾等。塔内遮蔽影响近身雨和外部声场，窗外保留降雨表现。潜水镜头切换自己的环境。 [玩家暴露](../game/storm/PatrolExposure.cs) · [遮蔽](../world/ExposureField.cs) · [水下切换](../world/weather/submersion/CoastalSubmersion.cs) |
| 闪电与雷声 | 暴雨、超级单体、小雷雨以及乳状云进入的暴雨阶段可放电。闪电可照亮云、雨与波面，落海时连到实时波高。环境时间调度放电及雷声波前，雷声以 343 m/环境秒抵达监听者，闪光自身的视觉包络受真实帧步长上限约束以保留快进时可见的回击。 [放电](../world/weather/StormDischarges.cs) · [场景光](../world/weather/MaritimeLight.cs) · [雷声传播](../world/soundscape/thunder/StormThunder.cs) |

### 实现边界

- 天气的物理量由已编排阶段、风场近似和空间轮廓驱动。高低层风切是由区域风估算的，云形由噪声与距离场构建，雨幡和表面水量使用各自的近似。这样可以稳定重演登陆、擦过和压境，也明确了增加新现象时应修改的控制资源与渲染路径。
- 镜头可以在干燥处看见外海闪光和雨带。把导览雨率设为零后，近身雨可以停下，远幕仍可能随暴雨权重和对流单体绘制。局部风区可以让码头静下来，背景云层按区域风继续移动。
- 普通云和碎云距离有限，方向与光照缓存有更新间隔。实例各自持有资源和缓存。各站点以自身世界位置为投影中心，近级边缘过渡到远级，远级边缘过渡到默认直射。陆地逐位置云影依赖材质接入，其他接收者使用方向光的岛心增益。 [投影坐标](../world/weather/sea_cloud_projection.gdshader) · [接收材质](../world/weather/CloudShadowReceivers.cs)

## 7. 调整入口与复验

| 想调整的内容 | 使用的位置 |
| --- | --- |
| 自动列表、开场、阶段时长和路线 | [天气场景](../world/weather/weather.tscn)、[过程资源](../world/weather/processes/)、站点 `InitialProcess` |
| 导览预设、乳状云入场、开场雷击 | [预览目录及资源](../world/weather/processes/previews/)、Weather 的 `MammatusBuildSeconds`、[放电配置](../world/weather/processes/LightningOpeningCue.cs) |
| 云层高度、云带疏密、卷云、平流和翻卷 | [云密度与边界](../world/weather/maritime_cloud_density.gdshaderinc)、[云体噪声与翻卷](../world/weather/cloud_volume.gdshaderinc)、[天空光照](../world/weather/maritime_sky.gdshaderinc)、[云风](../world/weather/CloudWind.cs) |
| 局部玩法风雨或云区 | [AddInfluence 与 SpawnStormCell](../world/weather/Weather.Programs.cs)、[阶段区域降雨资源](../world/weather/processes/WeatherRainAreaEffect.cs) |
| 云影范围、采样节奏、倒影刷新 | [云影缓存](../world/weather/SeaCloudShadows.cs)、[倒影缓存](../world/weather/SeaSkyReflection.cs) |

从仓库根目录运行 Windows 的 Godot 包装入口。调度、影响和正式场景的数值检查可在无界面模式运行。画面读回使用 Forward+ 图形设备。

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WeatherDirectorTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WeatherInfluenceTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/WeatherProcessIntegration.cs
& .\tools\godot.ps1 --rendering-driver d3d12 --fixed-fps 60 --script res://tests/CloudVolume.cs
```

| 回归领域 | 对应用例 |
| --- | --- |
| 自动序列、阶段边界、重播、接管、局地影响 | [WeatherDirectorTest](../tests/WeatherDirectorTest.cs) · [WeatherInfluenceTest](../tests/WeatherInfluenceTest.cs) · [WeatherProcessIntegration](../tests/WeatherProcessIntegration.cs) |
| 云相机视差、高空俯视、云囊、对流移动 | [CloudVolume](../tests/CloudVolume.cs) · [CloudWeatherTest](../tests/CloudWeatherTest.cs) · [MammatusCoverageTest](../tests/MammatusCoverageTest.cs) · [SupercellTest](../tests/SupercellTest.cs) |
| 云影材质、岛心光照连续性、海面倒影方向 | [SeaCloudShadowTest](../tests/SeaCloudShadowTest.cs) · [LandCloudShadowTest](../tests/LandCloudShadowTest.cs) · [WeatherLightContinuity](../tests/WeatherLightContinuity.cs) · [SeaSkyReflectionTest](../tests/SeaSkyReflectionTest.cs) |
| 近中远雨、湿面与声音、落雷和传播 | [LayeredRainTest](../tests/LayeredRainTest.cs) · [RainSurfacePatrol](../tests/RainSurfacePatrol.cs) · [StormLightningTest](../tests/StormLightningTest.cs) · [ThunderPropagationTest](../tests/ThunderPropagationTest.cs) |

2026-11-25 在当前工作区通过 Godot .NET 构建、三个无界面天气回归，以及 D3D12 Forward+ 下的 `CloudVolume`、`MammatusCoverageTest`、`SeaCloudShadowTest` 和 `SeaSkyReflectionTest`。集成测试的岛上峰值降雨为登陆 72.0 mm/h、擦过 0.0 mm/h。云影与双层高采样参考图的平均透射率绝对误差为 0.0121。两个太阳高度下的海面方向图，同向天空采样的平均线性 RGB 绝对误差为 0.0373、0.0190。 [登陆与擦过用例](../tests/WeatherProcessIntegration.cs) · [云影对照](../tests/SeaCloudShadowTest.cs) · [倒影方向对照](../tests/SeaSkyReflectionTest.cs)

实景素材和既有 GPU 测量按各自机位、显卡和分辨率解读。 [晴云与暴雨对照](media/volumetric-clouds.webp) · [云带翻卷实录](media/cloud-bank-motion.webp) · [超级单体逼近](media/supercell-approach.webp) · [云影日照对照](media/solar-cloud-passage.jpg) · [云影历史回归](tasks/sea-cloud-shadows.md) · [海面倒影历史回归](tasks/sea-sky-reflection.md)
