# 贴图、材质与海岸着色规范

本规范约束仓库中所有新增或修改的贴图资源、PBR / 风格化着色器、运行时材质绑定以及岛屿近岸海床着色。凡涉及贴图制作、重导、材质参数调整、镂空结构或海岸水下表现的任务，均须遵守本页条款并在提交前完成对应验证。

| 导览项 | 入口 |
| --- | --- |
| 典型实现参考 | [shoal_sand.gdshader](../../world/voyage/shoal_kit/materials/shoal_sand.gdshader) · [shoal_rope_timber.gdshader](../../world/voyage/shoal_kit/materials/shoal_rope_timber.gdshader) · [shoal_torn_net.gdshader](../../world/voyage/shoal_kit/materials/shoal_torn_net.gdshader) · [shoal_buoy_wreck.gdshader](../../world/voyage/shoal_kit/materials/shoal_buoy_wreck.gdshader) · [jetty_pile.gdshader](../../world/voyage/island/jetty_pile.gdshader) |
| 烘焙与运行时绑定 | [bake_shoal_textures.gd](../../world/voyage/shoal_kit/authoring/bake_shoal_textures.gd) · [shoal_island_builder.gd](../../world/voyage/shoals/authoring/shoal_island_builder.gd) · [TerrainSkylight](../../world/lighting/skylight/TerrainSkylight.cs) · [SeaCloudShadows](../../world/weather/SeaCloudShadows.cs) |
| 关联专题 | [Tripo 资产制作与性能验收](asset-pipeline.md) · [岛体与资产](assets.md) · [海面、海岸与潮池](coast.md) · [厚涂、油画与显示](oil-paint.md) · [D3D12 着色器烘焙自检](d3d12-shader-baking.md) |
| 关联决策 | [共享模型纹理的编辑器导入顺序](../decisions/2026-11-23-shared-texture-import.md) |

## 色彩空间、暗色下限与多重压暗禁令

1. **色彩空间声明必须准确**。反照率（Albedo）贴图按 sRGB 制作，并在着色器采样器声明 `: source_color`；切线法线（`: hint_normal`）、ORM、高度与遮罩图一律以线性数据存储和采样，严禁给数据贴图附加 `source_color`。
2. **暗色贴图必须保留线性反照率下限**。`source_color` 经 sRGB→Linear 转换后，sRGB `0.11` 约为线性 `0.01165`，sRGB `0.25` 约为线性 `0.05088`。焦油木、旧橡胶、湿岩、暗铁等暗色表面遵循以下约定。
   - 干态底色贴图主区域的线性反照率原则上不低于 **`0.05–0.09`**（约合 sRGB `65–85`），避免暗槽与纹理缝隙直接跌落到 `0.01` 以下。
   - 若历史或外采暗贴图均值偏低，必须在着色器建立中性防压死底色或温和伽马抬升（参考 [jetty_pile.gdshader](../../world/voyage/island/jetty_pile.gdshader) 的底色偏移与 [shoal_rope_timber.gdshader](../../world/voyage/shoal_kit/materials/shoal_rope_timber.gdshader)），保证纹理与附着细节在背光面仍可辨认。
3. **禁止“低贴图 × 低顶点色 × 强 AO × 强湿润”连乘压死**。
   - Forward+ 的普通 AO 分支用 `AO` 以 **100%** 权重衰减环境漫射，包含混入环境光的 `IRRADIANCE`。`AO_LIGHT_AFFECT` 控制直接光的 AO 权重。启用多反弹 AO 分支的 Forward+ 版本会用 `AO` 和反照率计算环境漫射衰减。[Godot 4.7.2 普通 AO](https://github.com/godotengine/godot/blob/4.7.2-stable/servers/rendering/renderer_rd/shaders/forward_clustered/scene_forward_clustered.glsl#L1958-L1963) · [Forward+ 多反弹 AO 实现](https://github.com/godotengine/godot/blob/master/servers/rendering/renderer_rd/shaders/forward_clustered/scene_forward_clustered.glsl#L2016-L2031)
   - 对暗色或粗砺道具材质，写入 `AO` 前须对 `orm.r` 做下限重映射（推荐 `mix(0.60, 1.0, orm.r)` 及以上），并将 `AO_LIGHT_AFFECT` 控制在 `0.25–0.40`。
   - 顶点色 `COLOR.rgb` 用于微调色偏或柔和接地遮蔽时，不得将暗区直接压至 `0.10–0.20` 后再与暗贴图相乘；着色器端须做柔和重映射或最低亮度托底（例如橡胶/暗铁底色不低于 `0.075` 线性），潮湿压暗（`tide_wet`）与 `rain_finish` 叠乘后仍须保留可辨层次。

## 天光 `IRRADIANCE`、金属度与冷调阴影约束

1. **严禁 `ambient_light_disabled` 与 `IRRADIANCE` 混用**。
   - Godot 4 Forward+ 声明 `ambient_light_disabled` 会跳过整个环境光及自定义 `IRRADIANCE` 结算。
   - 凡通过 `IRRADIANCE = land_sky_fill(...)` 或 `IRRADIANCE = terrain_skylight(...)` 注入实时大气半球天光的着色器，**禁止**在 `render_mode` 中声明 `ambient_light_disabled`；否则在阴天、云影或背光面会直接变黑。
   - 仅当着色器不依赖 `IRRADIANCE`、而是自行在 `EMISSION` 中完整结算天光补光时，才允许保留 `ambient_light_disabled`。
2. **室外风化金属限制 `METALLIC` 上限**。
   - 缺少近距反射探针的室外旧钢构、锈蚀浮标和海事残骸，高 `METALLIC` 会按 `1 - METALLIC` 削减漫反射天光 `IRRADIANCE`，导致背光面发黑。
   - 氧化、盐渍与残漆金属的 `METALLIC` 应按风化程度压低并设置合理上限（室外残骸建议 `≤ 0.28–0.38`），仅在明确有高光环境反射覆盖的洁净金属上使用高金属度。
3. **协调厚涂冷色阴影与地面反弹光**。
   - 开启 `PAINTED_FORM_LIGHT` 时，[painted_sky_pigment](../../world/materials/painted_form.gdshaderinc) 会压低晴朗蓝天阴影中的红通道（最低至 `0.27×`）。暗暖色材质（焦油木、红褐锈铁、麻绳）须适当控制 `painted_form_strength`（约 `0.28–0.48`），避免红棕底色与蓝天阴影正交相乘后跌进色调映射黑趾。
   - 立于浅色沙滩或开阔岩坪上的竖直构件（木桩、残骸、栅栏）在计算 `land_sky_fill` 时，可将采样法线柔和向天顶偏置（约 `0.18–0.25`），弥补缺少近场地面反弹光导致的纯黑暗面。
4. **运行时替换材质必须同步环境接收器**。
   - 任何像 [TerrainSkylight](../../world/lighting/skylight/TerrainSkylight.cs) 一样在运行时复制并替换 `GeometryInstance3D.MaterialOverride` 的系统，复制非本地共享材质后必须将新材质标记为 `ResourceLocalToScene = true`，并立即调用 [SeaCloudShadows.RefreshActiveReceivers](../../world/weather/SeaCloudShadows.cs) 重新绑定，防止材质脱钩导致云影与 `sky_diffuse_l0..l1` 参数停留在零值。

## Alpha 镂空贴图与双面薄透材质规范

适用于渔网、枝叶、稀疏铁丝网、破布等带透明通道的材质：

1. **透明区域必须执行实色外扩（Color Padding / Dilation）**。
   - RGBA 贴图的透明像素 RGB 禁止留纯黑，烘焙或导出前必须把不透明边缘的真实颜色向外扩张填充透明区域（参考 [bake_shoal_textures.gd](../../world/voyage/shoal_kit/authoring/bake_shoal_textures.gd) 的 `_dilate_rgb_into_transparent`）。
   - 对应 `.import` 须开启 `process/fix_alpha_border=true` 且明确 `process/premult_alpha=false`（直通 Alpha）。
2. **严禁对直通 Alpha 贴图执行反预乘除法**。
   - 已做实色外扩的直通 Alpha 贴图，其 `tex.rgb` 在抗锯齿边缘与高 mip 层均未被 `tex.a` 预乘。着色器**禁止**执行 `tex.rgb / max(tex.a, ...)`，否则会把边缘与中远距离颜色异常放大数倍（例如把旧麻绳网拉成刺眼荧光黄）。
   - 仅当源贴图和 `.import` 明确采用预乘 Alpha（`process/premult_alpha=true`）时，才按预乘规则还原。
3. **防止高 Mip 将镂空糊成实心黑片**。
   - 禁止使用激进的 mip 放大系数或过低 `ALPHA_SCISSOR_THRESHOLD`（如 `< 0.15`）把稀疏网孔/叶隙在中远距离全部判为不透明。
   - 应控制适度的 mip 覆盖补偿与剪裁阈值（参考 [shoal_torn_net.gdshader](../../world/voyage/shoal_kit/materials/shoal_torn_net.gdshader)：`ALPHA = clamp(tex.a * (1.08 + 0.18 * min(mip, 2.5)), 0.0, 1.0)`、`ALPHA_SCISSOR_THRESHOLD = mix(0.38, 0.28, clamp(mip / 4.0, 0.0, 1.0))`），确保远近皆保持通透轮廓。
4. **双面薄透片须提供双面天光偏置**。
   - 声明 `cull_disabled` 的悬垂网幕、破布和薄叶在背向太阳时直接光 `nl = 0`，须在 `land_sky_fill` 中以更高权重向天顶偏置法线（如 `mix(NORMAL, VIEW_MATRIX[1].xyz, 0.45)`），避免背光面退化为实心黑剪影。

## 贴图导入、通道打包与图集分区规范

1. **顺序导入与版本控制**：保持工程顺序导入配置（`editor/import/use_multiple_threads=false`，见[共享模型纹理导入决策](../decisions/2026-11-23-shared-texture-import.md)），源贴图与 `.import` 一并提交，不在提交前手工改动未重导的 `.import` 哈希。
2. **压缩格式与分辨率档位**：外部运行时贴图默认启用 **VRAM Compressed** 与 **Mipmaps**。近景主道具与核心材质从 `1024` 起步，重复小件与中远景图集优先 `512`（参考[工具箱贴图对照](asset-pipeline.md#工具箱贴图对照)）；法线优先 BC5；含精细 Alpha 镂空或暗部渐变易现块纹的贴图开启 `compress/high_quality=true`（BC7）。
3. **ORM 通道约定**：打包贴图统一遵循 `R = Ambient Occlusion`、`G = Roughness`、`B = Metallic`。烘焙程序化 ORM 时（如 [bake_shoal_textures.gd](../../world/voyage/shoal_kit/authoring/bake_shoal_textures.gd)），不得用暗色底图亮度把 `R` 通道整体压成低值 AO。
4. **分带图集（Split Atlas）防渗色**。在同一张贴图内按 `U` 或 `V` 分区存放不同材质时，烘焙期各子带须独立做接缝处理，法线和 ORM 在各自带内采样，网格 UV 须避开分区边界。`rope_timber` 上半木桩占 `V ∈ [0, 0.5)`，下半缆绳占 `V ∈ [0.5, 1.0]`，网格实用范围分别为约 `0.04–0.45` 和 `0.588–0.746`。[缆绳网格烘焙](../../world/voyage/shoal_kit/authoring/bake_driftwood_and_nets.gd)

## 岛屿海床延伸与水面折射边界规范

新增或重烘群岛海岸地形与测深图时，同时校验水面折射连续性与性能预算。下列分块数量、阴影阈值和深海裙边参数适用于浅滩岛屿生成器。[浅滩岛屿生成器](../../world/voyage/shoals/authoring/shoal_island_builder.gd)

1. **完整生成海床分块，水下块关闭阴影与反射遮挡**。
   - 浅滩生成器完整输出 4 × 4 共 16 个地形网格区块，海面折射需要水下角块保持连续。
   - 浅滩区块最高点低于 `-2.0 m` 时，关闭 `cast_shadow` 并将该块排除出 `sea_reflection_occluder`。
2. **有机收敛测深，禁止局部地貌以浅水常量托底**。
   - 浅滩测深在距周边包络的 18–68 m 混合带内向外收敛至 `-48 m`。海面 `SHELF_EDGE_BLEND_M` 的 16 m 用于网格边缘处的波面采样覆盖渐变。[波面采样覆盖](../../world/weather/wave_particles.gdshaderinc)
   - 岬角、沙洲、潮窝在基础海床 `base_y` 上做局部融合，避免固定浅水常量覆盖整张海床。海洋以水深 `10–24 m`（`OFFSHORE_OPTICS_DEPTH_M`）平滑混合近岸和远洋光学，过渡带随真实岸形分布。[近远洋光学](../../world/weather/offshore_fft_optics.gdshaderinc)
3. **外围焊接轻量深海裙边并做深水衰减**。
   - 浅滩生成器在测深网格外圈焊接顶点对齐、2:1 逐环减面的 `DeepShelfSkirt`（约 2–3k 三角面、单次绘制，关闭 `cast_shadow` 与 `gi_mode`，排除出 `TerrainSkylight`、`sea_reflection_occluder` 与 HLOD），向四周无重叠延伸并下探至 `-185..-190 m` 深水区。
   - 海岸地形着色器随水深（如 `6–34 m`）平滑向深海暗床底色与哑光粗糙度衰减，避免深水折射透出明亮浅沙边界。

## 回归

新增或修改贴图、材质、着色器或海岸海床后，按以下清单完成实机验证：

1. **多工况 D3D12 实机目检**：在 Forward+ D3D12 下覆盖**晴天正午（含直射与背光阴影面）+ 阴云/暴雨（无直射光）+ 近景与低/高潮航拍**。浅滩群岛运行 [ShoalIslandsRender](../../tests/ShoalIslandsRender.cs)，逐张核对：
   - 暗色木材、残骸、浮标背光面与潮湿带无纯黑死块；
   - 镂空渔网/植被近远景孔洞清晰且无异常高亮泛色；
   - 低潮与高潮航拍下海床延伸与水面折射平滑过渡，无网格缺角、硬切线或规则圆环。
2. **结构与天光绑定回归**：改动浅滩岛屿或天光同步逻辑后，运行无头测试：
   ```powershell
   & .\tools\godot.ps1 --headless --script res://tests/ShoalIslandsTest.cs
   & .\tools\godot.ps1 --headless --script res://tests/VoyageCloudReceiverTest.cs
   & .\tools\godot.ps1 --headless --script res://world/voyage/authoring/VoyageContentTest.cs
   & .\tools\godot.ps1 --headless --script res://world/voyage/authoring/bake_island_waterlines.gd '--' --check
   ```

   `VoyageCloudReceiverTest` 中，换材质后的云影亮度读数由图形渲染设备分支采样。用以下 Forward+ D3D12 命令覆盖该分支。

   ```powershell
   & .\tools\godot.ps1 --rendering-driver d3d12 --resolution 640x360 --audio-driver Dummy --fixed-fps 60 --script res://tests/VoyageCloudReceiverTest.cs
   ```

3. **着色器目录与 D3D12 烘焙门禁**：凡新增或修改 `.gdshader` / `.gdshaderinc`，编译 Debug 后重建 [voyage_shader_programs.scn](../../world/voyage/pipeline_preparation/authoring/BakeVoyageShaderPrograms.cs) 与 [runtime_shader_programs.scn](../../world/materials/authoring/BakeRuntimeShaderPrograms.cs)，再通过 [export_voyage_release.ps1](../../tools/export_voyage_release.ps1) 按[D3D12 着色器烘焙自检](d3d12-shader-baking.md)执行增量图形导出与 Release 空缓存首用验收（禁止手工清空 `.godot/exported` 或 `.godot/shared-shader-baker-cache`）。
4. **文档校验**：修改或新增文档后执行 `& .\tools\check_docs.ps1`。
