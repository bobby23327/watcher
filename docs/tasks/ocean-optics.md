# 海面双程吸收与折射

| 派工项 | 约定 |
| --- | --- |
| 负责人 | 主任务负责海面 Shader 与集成，子任务分别负责日夜配对渲染、海面平面镜像清理 |
| 分支与起始提交 | `codex/ocean-optics` 基于 `33ec127` 开工，接入 `74d3cde` 的工作艇水线后验证 |
| 可写范围 | 主海面 Shader、折射与散射 include、海面镜像运行路径、相关用例及海岸文档 |
| 依赖 | 位移后的波面、烘焙测深、透明阶段之前的场景颜色与深度、天气天光与太阳 |
| 状态 | 已落地 |

## 光学与遮挡

出水光程来自位移后波面和不透明命中点，入水光程由水柱深度和入射方向估计。晴时太阳方向参与入水角，云影和夜间将其过渡到散射天光的平均入射角。RGB 吸收系数为 `(0.42, 0.07, 0.03) m⁻¹`，视线消光还包含散射，暴风和夹气增加消光。解析单次散射从现有天光、方向光和云影取照度，以单次散射反照率和前向相函数加权。潮池和岸带的 Alpha 表达几何覆盖。[散射公式](../../world/weather/sea_scattering.gdshaderinc) · [海面合成](../../world/weather/ocean.gdshader)

屏幕颜色在 8–18 m 视距、3–5 m 垂直水深与 6.5–9 m 水中视线范围平滑退出。偏移后的双线性颜色足迹使用一次深度聚集检查最近遮挡、局部波面和深度突变，确认岸池连通后才使用偏移坐标。偏移失败读取原像素。通过校验后才检查 LOD 1 的四组深度足迹，屏幕颜色仍只读取一次。远处由烘焙海床提供稳定水柱。有效粗糙度包含未解析风浪坡度方差，同时驱动掠射菲涅耳和镜面高光。异常静海的海面平面捕获已退役，海面与天空倒影按同一路径合成。[折射入口](../../world/weather/ocean_refraction.gdshaderinc) · [海面与海岸](../guides/coast.md)

## 验证

固定天气、波相、机位和 MSAA，比较夜间工作艇和码头、白天南湾浅滩与礁岸，检查出水物体的边缘、海床可见度、水下切换和地平线高光。

在仓库根目录从旧提交展开主海面及其 include，确保基准也使用同一提交的折射与散射代码。[对照用例](../../tests/SouthBayRefractionAB.gd)

```powershell
function Read-OceanBaseline([string] $ShaderPath) {
    $source = git show "74d3cde:$ShaderPath"
    if ($LASTEXITCODE -ne 0) { throw "读取基准着色器失败 $ShaderPath" }
    foreach ($line in $source) {
        if ($line -match '^\s*#include "res://([^"]+)"\s*$') {
            Read-OceanBaseline $Matches[1]
        } else {
            $line
        }
    }
}
New-Item -ItemType Directory -Force .godot/ocean-optics-ab | Out-Null
$baseline = Join-Path (Get-Location) '.godot/ocean-optics-ab/baseline.gdshader'
[IO.File]::WriteAllLines($baseline, [string[]] (Read-OceanBaseline 'world/weather/ocean.gdshader'))
& .\tools\godot.ps1 --rendering-driver d3d12 --disable-vsync --fixed-fps 60 --resolution 640x360 --audio-driver Dummy --script res://tests/SouthBayRefractionAB.gd '--' --comparison=ocean-optics --size=1920x1080 --frames=48 --mode=paired
```

RTX 4060 Laptop，Godot 4.7.2 Forward+ D3D12，1920 × 1080，2× MSAA。微风预设，白天 10:00，夜间 22:00。逐机位按 A/B/B/A 计时，每版共 96 帧。画面以 A/B/A 对照，四处机位基准重复帧的漂移均低于 8/255 判定阈值。报告和截图位于 `.godot/ocean-optics-ab/1920x1080-2x/`。

| 机位 | 原版 GPU P50 / P95，ms | 新版 GPU P50 / P95，ms | 达到 8/255 的可重复变化 |
| --- | ---: | ---: | ---: |
| 浅滩 | 11.71 / 13.08 | 11.39 / 13.06 | 64.33% |
| 礁岸 | 18.11 / 19.87 | 17.57 / 19.56 | 61.92% |
| 地平线 | 12.72 / 13.73 | 12.92 / 14.13 | 33.53% |
| 夜间码头 | 9.43 / 10.84 | 9.18 / 10.66 | 6.90% |

近景可见船舷和桩身的连续水线，浅滩与礁岸可分辨水柱色差和海床焦散。地平线机位的 P95 增加 0.40 ms，同机位两段 A 的 P50 相差约 1.00 ms。

Forward+ 通过工作艇船壳裁切与动态贴船泡沫、真实潮池、出入水湿镜头、积水画外反射和浅水焦散回归。无界面导入、C# 构建、特殊海况及文档检查通过。[构建与用例入口](../validation.md)
