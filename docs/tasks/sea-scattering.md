# 浪冠透光

| 派工项 | 约定 |
| --- | --- |
| 负责人 | optics |
| 分支与起点 | `codex/ocean-scattering`，`17c032d` |
| 可写范围 | `world/weather/sea_scattering.gdshaderinc`、资源标识和本记录 |
| 集成依赖 | FFT 水面的高度、水平位移雅可比、几何法线，以及场景太阳和环境光 |

## 外观和接口

Rare 在 SIGGRAPH 2018 介绍了用观察角度、太阳方向和 FFT 浪尖掩码控制浪面透光。这里用相对海况归一的高度和水平压缩估算一次散射的光程，从浪谷的 9 米渐变到紧凑浪冠的 0.72 米。RGB 消光系数让红光随距离较快衰减，Henyey–Greenstein 前向散射使逆光的浪肩比顺光面更透亮。[The Technical Art of Sea of Thieves](https://history.siggraph.org/wp-content/uploads/2022/09/2018-Talks-Ang_The-Technical-Art-of-Sea-of-Thieves.pdf)

`sea_subsurface_radiance` 接收单位世界空间几何法线、从水面指向观察者的单位向量、归一浪高、水平压缩率 `1 − det(J)`、夹气率和表面白沫覆盖率组成的二元向量，以及异常静海权重。输出为线性 RGB，正面水材质在倒影处理之后将其累加到 `EMISSION`。气泡增加散射，漂在表面的白沫会遮蔽水下透射。折射用的光程为波峰形状近似。

场景按世界坐标传入从水面指向太阳的单位方向 `sea_scatter_to_sun`。`sea_scatter_irradiance` 的 RGB 取太阳的线性颜色乘光强，A 取环境光强。未装配环境的独立水材质使用旧黄昏场景的光照初值。这个近似使用标量和向量运算，每像素不需要额外的纹理读取。

## 验证

Godot 4.7.2 的 RTX 4060 Forward+ 探针分别用 D3D12 和 Vulkan 渲染 HDR 视口。使用相同灯光、法线和观察仰角，晴空逆光浪冠的线性绿色散射分量为 0.1004，顺光浪冠为 0.0341，逆光浪谷为 0.0003。同一浪冠改为暴雨照度后为 0.0371，夜晚环境光下为 0.0096。晴天空气卷入后分量升至 0.1560，满额表面泡沫、完全静海和与水面相切的出射方向均读回零。两个后端的探针均通过，独立工作区无界面导入成功。
