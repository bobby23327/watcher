# 海墨 UI 素材

在仓库根目录运行 `node game/ui/skin/build_sea_ink_atlas.mjs` 可重建 512 × 512 图集。R 为周期雾团，G 为墨纤维，B 为 `BakeImpasto.cs` 四像素经纬纹的归一化值，A 为周期 void-and-cluster 蓝噪声。四个通道均为线性数据。图集使用无损导入，材质按照帧缓冲像素坐标读取抖动值。

## 字体

- 思源宋体简体中文 Regular 2.003，Adobe 原版 OTF。[发布包](https://github.com/adobe-fonts/source-han-serif/releases/tag/2.003R) · [SIL OFL 1.1](fonts/OFL-SourceHanSerif.txt)
- JetBrains Mono Regular 2.304，JetBrains 原版 TTF。[发布包](https://github.com/JetBrains/JetBrainsMono/releases/tag/v2.304) · [SIL OFL 1.1](fonts/OFL-JetBrainsMono.txt)
