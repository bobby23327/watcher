# Tripo Studio 资产制作与性能验收

本流程用于有独特轮廓和磨损分布的道具。地形、植被和可拼装构件优先沿用项目的建模与材质资源。先按玩家最近能看到的距离、屏幕占比、同时可见数量和独立材质数量定制作档位。实尺、安装锚点、色卡和天气验收见[双岛建模共用尺寸、材料和验收](../art-direction/watch/接口与验收.md)；所有贴图色彩空间、暗部反照率下限、AO/天光防死黑及镂空通道约定须遵循[贴图、材质与海岸着色规范](texture-material-rules.md)。

## 接通 Studio MCP

使用 Tripo Studio 会员账户授权。以下是工具箱实跑所用的 Codex 用户 `config.toml` 配置。添加或修改 `scopes` 后，在桌面端 MCP 设置重新加载连接并认证，在浏览器核对请求权限，再在本地会话确认 `tripo_text_to_model`、`tripo_uv_unwrap`、`tripo_texture_model`、`tripo_generate_pbr` 和 `tripo_export_model` 可用。若遇到“应用未请求资源访问权限”或只看到生成工具，检查 `scopes` 和本次授权是否生效。`asset:edit` 用于 UV、贴图和 PBR。改用本地参考素材时另按上传流程确认 `asset:upload`。[Codex MCP 配置](https://developers.openai.com/codex/mcp) · [Tripo Studio MCP](https://github.com/Tripo-Developer/Tripo-Studio-MCP)

```toml
[mcp_servers.tripo]
url = "https://msapi.tripo3d.ai/mcp"
scopes = ["asset:read", "asset:create", "asset:edit", "task:read", "asset:download", "offline_access"]

[mcp_servers.tripo.oauth]
client_id = "studio-codex"
```

## 从灰模到 PBR

每次写入用一个独立的 `idempotency_key`，记录工具名、参数、`task_id` 和产物 ID。在 `tripo_get_model_task` 中等到成功并查验产物，再把新 `model_id` 传入下一步的 `source_model_id`。若提交结果不明，先用原工具名和原键调用 `tripo_get_model_task_by_idempotency_key`。确认失败原因后再决定是否开启新任务。[生成参数](https://github.com/Tripo-Developer/Tripo-Studio-MCP/blob/main/skills/tripo-studio-mcp/references/generation.md) · [模型处理](https://github.com/Tripo-Developer/Tripo-Studio-MCP/blob/main/skills/tripo-studio-mcp/references/model-processing.md)

| 步骤 | 工具与样件参数 | 检查 |
| --- | --- | --- |
| Smart Mesh P2 | `tripo_text_to_model`，`family: smart_mesh`、`model_version: Nexus-v2.0-20260801`、`quad: true`、`face_limit: 1500`、`texture: false`。连接后以工具实际公布的版本和字段为准 | 在提示词写明用途、尺寸、部件和轮廓。旧码头工具箱是宽 48 cm 的闭盖压制钢箱，保留两枚搭扣、箱盖缝和提手下的手指空隙。面数参数是目标值，提交下一步前检查实际网格、孔洞和轮廓 |
| 智能 UV | `tripo_uv_unwrap`，输入已通过形体验收的网格 | 用棋盘格检查正反面、窄边和提手的拉伸、接缝与密度。需要重拓扑时先做，再展开 UV。官方 Smart UV 上限为 80,000 三角面或 40,000 四边面。[Smart UV](https://www.tripo3d.ai/features/smart-uv) |
| 贴图 | `tripo_texture_model`，`texture_quality: standard`（2K）、`texture_alignment: geometry`、`delight: true`，用 `prompt_text` 描述部件材料 | 工具箱用暗铁绿 `#464D48` 和局部氧化铁 `#695B4E`。磨损沿卷边、扣件和握持面分布。检查底色、材料分界和去光照效果 |
| PBR | `tripo_generate_pbr`，输入已有底色的模型 | 核对底色、切线法线、粗糙度和金属度。用移动光源检查高光与明暗随光线变化 |
| 导出 | 用 `tripo_get_model_asset` 查实际文件格式。需要转换时调用 `tripo_export_model`，再用 `tripo_get_model_export` 读取 `export_id` 对应下载。工具箱将 FBX 转成 GLB，样件参数为 `format: glb`、`pack_uv: false`。按本次样件对照尺寸另行导出时，可用 `texture_size: 1024` 或 `512` | 使用前按会话中实际公布的 MCP 工具 schema 核对字段和可用值，导出后校核贴图尺寸、通道和 UV。签名链接到期时重新读取同一产物。[导出和下载](https://github.com/Tripo-Developer/Tripo-Studio-MCP/blob/main/skills/tripo-studio-mcp/references/delivery.md) |

## 整理 Godot 交付件

1. 保留原始导出作为制作参考，下载和中间文件可放入被 Git 忽略的 `.godot/`。记下参数、任务 ID、源模型 ID 和成品路径，便于复做。OAuth 凭据和签名链接只用于本地认证和下载。工具箱的签名下载在 Windows 使用支持 HTTP/2 的客户端成功，下载后校验文件头与格式。
2. 如果 GLB 声明了目标导入器不支持的扩展，先做兼容转换。工具箱用 glTF Transform 4.5.1 解码 `EXT_meshopt_compression`、解除 `KHR_mesh_quantization`。有 CLI 时可用 `gltf-transform dequantize source.glb godot.glb`，转换后重查所需扩展与导入结果。归一为米制和根缩放 1，按资产约定放置原点和朝向。工具箱底面中心为原点，操作面朝局部 −Z。[GLB 兼容转换](https://github.com/Tripo-Developer/Tripo-Studio-MCP/blob/main/skills/tripo-studio-mcp/references/delivery.md#glb-compatibility-for-blender-and-other-local-tools)
3. 测试量产用的较小贴图。使用外部贴图时，在 Godot 的纹理 Import 面板选择 **VRAM Compressed**、开启 **Mipmaps**，用 **Process > Size Limit** 试 1024 或 512。底色用 sRGB，切线法线和遮罩用线性数据。核对 glTF 粗糙度 G 通道、金属度 B 通道以及可选的遮蔽绑定，并按[贴图、材质与海岸着色规范](texture-material-rules.md)校验暗色下限、镂空外扩与着色器天光兼容。法线优先试 BC5。若暗漆或粗糙度出现明显块纹，尝试 BC7 并重验。单 GLB 交付可试 **Embed as Basis Universal**，在目标驱动确认画质、mip 层和实际 GPU 格式。[Godot 图像导入](https://docs.godotengine.org/en/4.7/tutorials/assets_pipeline/importing_images.html) · [GLB 内嵌纹理模式](https://docs.godotengine.org/en/4.7/classes/class_gltfstate.html)
4. 从仓库根目录用 `& .\tools\godot.ps1 --headless --import` 验证导入。随后做有画面的 Forward+ 验收，并一起提交游戏用资源及 `.import`。材质共享、导入次序和版本控制见[工程概况](../project.md#资源与版本控制)。

## 工具箱贴图对照

入库的 `old_dock_toolbox.glb` 是宽 0.48 m、2,851 三角面、单材质的闭盖样件。底色、法线、打包的金属度/粗糙度贴图共三张，均为 2048²。GLB 磁盘大小为 2.642 MiB，Godot 以无损方式导入内嵌纹理。[样件](../../world/harbour/models/old_dock_toolbox.glb) · [导入设置](../../world/harbour/models/old_dock_toolbox.glb.import)

Godot 4.7.2 .NET、Forward+ / D3D12、RTX 4060 Laptop GPU、1920×1080、2× MSAA。用相同模型和灯光分别运行三个导入版本，取各进程加载模型前后 `RenderingDevice.MEMORY_TEXTURES` 的差值。相机距模型中心 0.5 m 和 2 m，各拍一帧。

| 导入版本 | GPU 格式与 mipmap | GPU 纹理分配增量 | 静态画面对照 |
| --- | --- | ---: | --- |
| 2K 样件 | 3 张 RGBA8，仅基础层 | 48.00 MiB | 半米处扣件、卷边和握柄纹理最细 |
| 1K 外部贴图 | 底色和金属度/粗糙度 BC1，法线 BC5，完整 mipmap | 2.75 MiB | 半米处扣件、箱盖和握柄细节仍可辨，暗漆有轻微压缩纹理 |
| 512 外部贴图 | 同上，完整 mipmap | 0.75 MiB | 半米处漆面块纹更明显，2 m 固定机位观感接近 |

工具箱类近景道具可从 1K 块压缩试起。重复背景小件从 512 或共享图集试起。2K 留给贴脸检视且确实看得到增益的部位。上表同时改变了分辨率、GPU 格式和 mipmap，只记录独立样件的纹理分配与静态对照。正式场景帧时、运动闪烁、油画和雨后效果仍需用实际摆放复测。

## 按使用场景做资产

| 资产 | 纹理与网格 | 成片时重点检查 |
| --- | --- | --- |
| 小型道具与碎件 | 重复件共用贴图、网格和材质。少量近景独特形体适合走 Tripo，用形体留住提手、缺口等可见轮廓 | 统计同屏实例数和独立材质数。小件能在远处裁掉时给它可见范围，按用途关闭远处投影 |
| 栅栏、栈板等中型模块 | 用实尺直段、转角和端柱拼接，共用木材、漆层与饰条贴图。固定重复件按区块实例化，开合件单独保留 | 近处保留栏杆间隙与拼缝，用简化碰撞保住可通行尺寸。远处先减螺栓、扣件和阴影，再看稀疏剪影是否完整 |
| 植被 | 同种叶簇共用图集和风摆材质，优先试 alpha 裁切。`MultiMesh` 按物种和空间分块，沿用[林地实例入口](../../world/island/woodland/Woodland.cs) | 检查密叶的像素重绘、投影、风中闪烁和较远树冠。分块后才容易让视锥剔除和 LOD 随镜头生效 |
| 大型地形与岩壁 | 沿用分块地形和共享平铺材质，叠加低频色差、湿痕或局部装饰。独特岩块可做单件样本 | 近处看纹理尺度、接地和碰撞，海上看岩窗、崖线和开口。按区域安排可见范围与远景代理 |
| 建筑与大型设施 | 墙、屋面和梁柱共用平铺或饰条贴图，标牌等有独特细节的区域再分配贴图。按外壳、内部和远景所需划分区块 | 在转角与门窗检查遮挡和通行。在港内、港外都检查轮廓、材质面数和区块接入开销 |

贴图内存随同时加载的独立贴图增加。共用同一纹理资源的实例共用这份开销，几何、像素和阴影仍按实际绘制累计。网格 LOD 降低几何开销，可见范围和远景代理用于减少绘制及材质复杂度。区块退出后检查资源是否仍被引用，确认内存回收。[Godot Mesh LOD](https://docs.godotengine.org/en/4.7/tutorials/3d/mesh_lod.html) · [可见范围和 HLOD](https://docs.godotengine.org/en/4.7/tutorials/3d/visibility_ranges.html) · [MultiMesh](https://docs.godotengine.org/en/4.7/tutorials/performance/using_multimesh.html)

## 回归

1. **单件**在 0.5 m 掠射光、阴天和雨后看正反面，再到实际行走和海上可见距离复看。查接地、背面、棋盘格、PBR 高光以及项目厚涂和全屏油画。工具箱的通用铁件厚涂试验出现连续锈带，提交的样件使用标准 PBR。
2. **成片**按预计密度布置，在港湾最密泊位、海上回望和植被重叠处等代表机位复测。用相同路线、天气、窗口分辨率、内部比例和画质做配对。检查近远切换、阴影、碰撞和区块接入。记录渲染三角数、绘制调用、`render_texture_bytes`、加载峰值、GPU 帧时和整帧墙钟 P95/P99，按[性能复测](performance.md#按工况选夹具)选巡视或航行夹具。
