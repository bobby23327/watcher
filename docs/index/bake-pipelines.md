# 离线烘焙与素材生成链速查

返回[总索引](../index.md) · [项目文档库](../README.md)。本页汇总全仓经源码核对的离线烘焙与资产构建入口，按改动对象 1 跳定位命令与依赖顺序。

> **通用前置（均在 worktree 根目录执行）**：
> - 修改或新增 C# 烘焙脚本后，先跑 `& .\tools\godot.ps1 --headless --editor --build-solutions --quit`。
> - 更新源贴图 / GLB / WAV 后，先跑 `& .\tools\godot.ps1 --headless --import`。
> - 下表 Godot 脚本默认前缀为 `& .\tools\godot.ps1 --headless --script res://<路径>`；标 **图形** 者改用 `& .\tools\godot.ps1 --rendering-driver d3d12 --script res://<路径>`；脚本参数统一跟在 `'--'` 后。

## 一、WATCH 主岛、大陆架与生态烘焙链

| 资产 / 产物 | 入口脚本与参数 | 依赖顺序与重烘触发 |
| --- | --- | --- |
| WATCH 侵蚀岩体 `window.glb` | `python -B prototypes/twin_review/erosion/bake.py --layout world/island/window_station/window_layout.json --output world/island/window_station/window.glb`（加 `--check` 逐字节校验） | 改生产布局 `world/island/window_station/window_layout.json` 或侵蚀算法时运行；**勿使用无参默认命令**（默认写原型副本） |
| WATCH 岩体碰撞、阴影、天光与可见区块 | 顺序运行：`world/island/window_station/bake_rock_collision.gd` → `world/island/window_station/bake_rock_shadows.gd` → `world/lighting/skylight/authoring/BakeTerrainSkylight.cs '--' res://world/island/window_station/window_island.tscn` → `world/island/window_station/bake_rock_sections.gd` | `window.glb` 更新后必须全链重烘（产出 41 岩体 / 292,794 面 `rock_collision.scn`、`rock_shadows.scn`、`terrain_skylight.res`、`rock_sections.scn`）；只改天光展开需重跑最后两步 |
| WATCH 大陆架测绘、225k 碰撞与滩砾 | 顺序运行：`world/weather/window_coast/BakeWindowShelf.cs` → `world/voyage/authoring/bake_window_shelf_collision.gd` → `world/island/window_station/bake_strandline.gd` | 改大陆架拓扑或沉积形态时重烘（依次写 `continental_shelf.res` / `continental_shelf_sections.scn`、`continental_shelf_collision.res` [225,792 面]、`strandline.scn`），并复核岸线测绘 |
| WATCH 生态气候/表面场 | **图形** `world/ecology/BakeHabitat.cs '--' res://world/ecology/station.tres --surfaces`（省略 `--surfaces` 会覆写共用的 `world/ecology/station/dressing.scn`） | 改宿主、路线、测绘或风障时重烘，产出 PNG 后需 `--import`；Kittiwake 传 `res://world/ecology/kittiwake.tres` |
| WATCH 植被生长包 `growth.scn` | `python -B world/island/window_habitat/bake_habitat.py --layout world/island/window_station/window_layout.json --geometry world/island/window_station/window.glb` → **图形** `world/island/window_habitat/pack_habitat.gd` | 显式传 `--layout`/`--geometry` 指向生产源；只改物种网格可直接重跑打包器 |
| WATCH 海图 `watch_chart.tres` | `python -B world/voyage/authoring/bake_watch_chart.py [--project <根目录>] [--output <文件>]` | **注意**：当前脚本仍硬编码原型布局输入，若生产 `window_layout.json` 独立改动须先对齐输入源 |
| 接地实体细节 `world/coastal_detail/baked/` | **图形编辑器**：打开 `WatchStation/CoastalDetails` 检查器点击 `Bake coastal details` | 修改 `GeneratorRevision`、用途组摆放算法或宿主网格时重烘 |
| 室内与港务固定阴影 | `world/quarters/bake_room_shadows.gd` · `world/harbour/bake_harbour_shadows.gd` | 调整三层室内或港务固定模型/剔除规则时重烘 |

## 二、群岛六岸、浅滩、HLOD、航标与障碍烘焙链

| 资产 / 产物 | 入口脚本与参数 | 依赖顺序与重烘触发 |
| --- | --- | --- |
| 六岸 Mid/Far HLOD | `world/voyage/island_hlod/authoring/BakeIslandHlod.cs '--' <岛ID> [--check\|--inspect]` | 接受六岸 ID（`watch_station` / `legacy_watch` / `kittiwake` / 三浅滩）；岛体轮廓或可见建筑变更时重烘 |
| 航标模型与北海航标网 | `node world/voyage/marks/models/authoring/build_buoys.mjs` → `world/voyage/marks/models/authoring/pack_buoys.gd` → `world/voyage/authoring/BakeNorthReachBuoys.cs '--' --check` | 修改三种航标模型或 `world/voyage/authoring/north_reach_buoy_routes.json` 线路时顺序执行 |
| 北海巨构/礁险布局与水线 | `world/voyage/obstacles/layout/authoring/BakeNorthReachObstacles.cs '--' --check` · `world/voyage/obstacles/structures/authoring/BakeVoyageStructures.cs` → `world/voyage/obstacles/structures/authoring/BakeVoyageStructureWaterlines.cs '--' --check` | 改障碍坐标、巨构模型或水线碰撞时重烘 |
| 浅滩共用套件贴图/模型 | `world/voyage/shoal_kit/authoring/bake_shoal_textures.gd` · `world/voyage/shoal_kit/authoring/bake_driftwood_and_nets.gd` · `world/voyage/shoal_kit/authoring/bake_buoy_wrecks.gd` · `world/voyage/shoal_kit/authoring/bake_shoal_flora.gd` | 改浅滩四套 1024² 贴图源、漂木/破网、残骸浮标或浅滩物种母件时运行对应脚本 |
| 三浅滩岛体与水线 | **图形** `world/voyage/shoals/spit_shoal/authoring/bake_spit_shoal.gd` / `world/voyage/shoals/wrack_cove/authoring/bake_wrack_cove.gd` / `world/voyage/shoals/shoal_atoll/authoring/bake_shoal_atoll.gd`（可加 `--survey-only`）→ `world/voyage/authoring/bake_island_waterlines.gd '--' --shoals-only --check` | 改浅滩地形、泊位、残骸承托或植被后运行，再校验水线切片 |
| Kittiwake 岛体与水线 | `node world/voyage/authoring/bake_kittiwake.mjs` · `world/voyage/authoring/bake_island_waterlines.gd '--' --check` | **警示**：`bake_kittiwake.mjs` 当前会覆写 `kittiwake_chart.tres` 丢弃 `WaterlineHeightPath`/`WaterlineGrid`，勿放入日常导出流，须补回两字段后再跑水线与 HLOD |
| LEGACY 航区旧双岛与木桥 | `world/island/rope_bridge/BakeLegacyBridgeDeck.cs` · `world/voyage/legacy_watch/terrain/bake_render_sections.gd [--cliff-shadows-only]` · **图形** `world/voyage/legacy_watch/terrain/bake_detail_rendering.gd` | 更新航区实际挂载的 LEGACY 木桥、岩柱分块/阴影与植被渲染包 |
| 旧站源网格（非航区 LEGACY） | `world/island/authoring/BakeIsland.cs [--mainland-vegetation]` · `world/island/littoral/BakeLittoral.cs [--strandline-only]` · `world/island/woodland/BakeMeadowTextures.cs` · `world/island/woodland/BakeSpecies.cs [--west-hollow\|--pine-lods]` | 写入 `world/island/meshes/`、旧海床与共用草甸/松树物种；不更新 `world/voyage/legacy_watch/terrain/` |

## 三、天气、体积云、海面、飞沫与风障烘焙链

| 资产 / 产物 | 入口脚本与参数 | 依赖顺序与重烘触发 |
| --- | --- | --- |
| 云与极光 Compute 程序（8 版本） | **图形** `world/weather/cloud_rendering/authoring/BakeCloudShaders.cs`（`--cache-d3d12` 生成本机缓存；校验用 `& .\tools\validate.ps1 -Step CloudShaders`） | 改 `cloud_trace`/`cloud_depth`/`cloud_resolve`/`aurora_trace` 或相关 `.gdshaderinc` 时重烘 |
| 体积云 3D 噪声 `cloud_billows.res` | `world/weather/authoring/BakeCloudBillows.cs` | 改大尺度/侵蚀噪波参数时重烘 |
| 统一雨场同源公式核对 | `& .\tools\generate_rain_field.ps1 -Check` | 改 CPU/GPU 共享雨场公式时同步生成与校验 |
| 海床测深、潮池门槛与岩壁水线 | `world/weather/authoring/BakeCoastalBed.cs [res://<定义>.tres]` · `world/weather/authoring/BakeRockWaterlines.cs [res://<定义>.tres]` | 默认读 `world/weather/authoring/island_bake.tres`（WATCH）；岸形、海床或潮池栅格变动后重烘 |
| 风场障碍高度图 `island_clearance.res` | `world/weather/authoring/BakeWindObstacles.cs [res://<站点>.tscn [res://<输出>.res]]` | 默认测绘 WATCH 的 `BasaltIsland`+`Harbour`（448²/0.625 m，不含占位塔体/仪器）；改塔体/仪器需显式装配后测绘 |
| 短风浪细节、墨波与翻卷浪剖面 | `world/weather/authoring/BakeWindSea.cs` · `world/weather/authoring/BakeWaveletInk.cs` · `world/weather/authoring/bake_beach_roller.gd` · `prototypes/wave_profile/bake_profile.gd` | 改毛细波谱、墨波纹、翻卷水唇或生产 `breaker_section*.res` 时重烘；异常静海冰墙则在 `world/weather/horizon.tscn` 根节点点击 `Bake crystal wall` |
| 屋檐径流雨幕贴图 | `world/weather/rain_surfaces/authoring/BakeRunoffMaps.cs` | 改檐口水股、落珠斜率或喷雾场时重烘 |
| 拍岸浪花序列帧、闭合水体与液丝 | `python world/weather/shore_impact/authoring/bake_shore_spray.py`（强浪加 `--surge`）· `bake_flip_strikes.py`/`render_flip_strikes.py` · `bake_surge_body.py` · `pack_tall_spray.py` · `bake_cliff_spume.py` · `bake_spray_filaments.py` | 改三维浪花粒子/FLIP/水体或高频液丝时按对应子链路重烘；详见[风雨与飞沫](../guides/storm-effects.md#拍岸飞沫与浪尖飞沫) |

## 四、材质、着色器清单、建筑/道具模型与光照烘焙

| 资产 / 产物 | 入口脚本与参数 | 依赖顺序与重烘触发 |
| --- | --- | --- |
| 表面厚涂纹理 `impasto.png` | `world/materials/BakeImpasto.cs` | 改笔触种子（42163）或 3.2 mm 起伏尺度时重烘 |
| 海岸颜料图与沙脊法线 | `world/ecology/authoring/prepare_coastal_paint.gd '--' [--moss\|--sand\|--weathering] <方形PNG>` · `world/ecology/authoring/bake_north_sea_sand_normal.gd` | 替换色稿或沙脊算法时重烘并 `--import` |
| 运行时与航行着色器清单 | `world/materials/authoring/BakeRuntimeShaderPrograms.cs`（205 项 / 150 着色器）· `world/voyage/pipeline_preparation/authoring/BakeVoyageShaderPrograms.cs`（22 项） | 改动任何 `.gdshader`/`.gdshaderinc`/`.glsl` 或 `ModelPaint` 组合后重建，并按[D3D12 自检](../guides/d3d12-shader-baking.md)走发行导出与空缓存验包 |
| 灯塔峰肩体素反弹光 `VoxelGI` | **图形** `world/lighting/bounce/BakeBeaconBounce.cs '--' SummitShoulder` | 调整峰顶或灯室静态几何与颜料反射率后重烘 |
| 程序化模型（灯塔/仪器/港务/工作艇/海鸥） | `node world/lighthouse/source/bake.mjs` · `node world/instruments/authoring/build.mjs` · `node world/harbour/model_source/build.mjs` · `node world/harbour/model_source/window_works.mjs` · `node world/harbour/model_source/bake_voyage.mjs` · `python -B world/weather/gulls/authoring/build_silver_gull.py` | 修改对应模型脚本后重烘并 `--import`；工作艇单件可单跑同目录 `bake_bearing_receiver.mjs` / `bake_helm_lever.mjs` |

## 五、音频母带、合成与发行校验工具链

| 资产 / 产物 | 入口脚本与参数 | 用途与注意点 |
| --- | --- | --- |
| 机械/水声/雷声原始处理 | `python tools/process_raw_sounds.py`（依赖 `SOX_BIN`）· `python tools/process_sound2_leviathan.py` | 处理 `assets_raw/sounds` 原始素材与深海巨兽 8 槽位及环境升级 |
| 风水底床、工作艇水声与岸浪雨声 | `python tools/build_wind_water_beds.py` · `python tools/build_boat_water_audio.py` · `python tools/build_shore_rain_audio.py --source-dir <缓存>` → `python tools/blend_procedural_wind_water.py` | 前三者产出纯实录母带；现役 7 路 75/25 混音 48 kHz WAV 由 `blend_procedural_wind_water.py` 从固定输入重建 |
| 撤离配乐、索桥与脚步离线合成 | `python tools/process_evac_music.py --raw-dir <源> --out-dir <目标>` · `node world/soundscape/rope_strain/source/render_strain.mjs` · `node game/footsteps/source/render.mjs` | 生成 5 段循环 + 2 短乐句、木板/麻绳受力 WAV 与程序脚步 |
| 音频台账与 PCM 门禁校验 | `& .\tools\check_audio_assets.ps1 -RepoRoot . [-Release] [-WriteNotice]` · `python tools/measure_audio_pcm.py <WAV> --max-true-peak -1` | 当前 `-Release` 存在 `radio.station_seven.speech` 台账绑定阻塞（见[音效需求](../sfx-requirements-guide.md)） |
