# 深海动态墨迹 UI 字体与皮肤

全套玩家 UI 皮肤已迁移至纯程序化深海动态墨迹引擎（[`game/ui/ink/`](../ink/)），不再使用离线静态海墨图集（旧 `sea_ink_atlas.png` / `sea_ink.gdshader` / `etched_brass.gdshader` 已移除）。全局高清晰现代深海控件主题由 [InkUiTheme.cs](../ink/InkUiTheme.cs) 在运行时构造，深海程序化墨迹由 [frost_ink_modal.gdshader](../ink/frost_ink_modal.gdshader) 与 [frost_ink_aperture.gdshader](../ink/frost_ink_aperture.gdshader) 渲染。

## 字体

- 思源宋体简体中文 Regular 2.003，Adobe 原版 OTF。[发布包](https://github.com/adobe-fonts/source-han-serif/releases/tag/2.003R) · [SIL OFL 1.1](fonts/OFL-SourceHanSerif.txt)
- JetBrains Mono Regular 2.304，JetBrains 原版 TTF。[发布包](https://github.com/JetBrains/JetBrainsMono/releases/tag/v2.304) · [SIL OFL 1.1](fonts/OFL-JetBrainsMono.txt)
