# 深海动态墨迹 UI 字体与皮肤

全套玩家 UI 皮肤使用纯程序化深海动态墨迹引擎（[`game/ui/ink/`](../ink/)）。全局深海海事控件主题由 [InkUiTheme.cs](../ink/InkUiTheme.cs) 在运行时构造，深海程序化墨迹由 [frost_ink_modal.gdshader](../ink/frost_ink_modal.gdshader) 与 [frost_ink_aperture.gdshader](../ink/frost_ink_aperture.gdshader) 渲染。

## 开源字体体系（SIL OFL 1.1）

采用「拉丁前置 + 中文回退」的分层混排方案，分别服务展示大标题、叙事正文/字幕、1960s 航空与海事仪表遥测及 3D 场景标牌：

- **霞鹜文楷 GB Lite v1.530**（Regular / Medium）：中文叙事正文、字幕、控件常规与强调。[发布包](https://github.com/lxgw/LxgwWenkaiGB-Lite/releases/tag/v1.530) · [SIL OFL 1.1](fonts/OFL-LXGWWenKaiGBLite.txt)
- **朱雀仿宋 v0.212**（Regular）：中文大标题、值班簿条目名、终章标题与 3D 灯塔铭牌。[发布包](https://github.com/TrionesType/zhuque/releases/tag/v0.212) · [SIL OFL 1.1](fonts/OFL-ZhuqueFangsong.txt)
- **Vollkorn**（Regular / SemiBold）：英文正文、字幕与标题前置衬线。[仓库](https://github.com/FAlthausen/Vollkorn-Typeface) · [SIL OFL 1.1](fonts/OFL-Vollkorn.txt)
- **B612 Mono 1.008**（Regular / Bold）：航空驾驶舱仪表等宽字体，用于 UTC 时刻、呼号、设置数值、测向机与打捞海图。[仓库](https://github.com/polarsys/b612) · [SIL OFL 1.1](fonts/OFL-B612.txt)
- **DINish v4.007**（Bold / Condensed Bold）：工业标准标牌字体，用于 3D 柴油机房铭牌、打卡钟表盘、罗经方位与浮标编号。[发布包](https://github.com/playbeing/dinish/releases/tag/v4.007) · [SIL OFL 1.1](fonts/OFL-DINish.txt)
