# 新双岛三案实机选型

**当前交付为三套可玩的开发场景。** 三案共用普通步速、工作艇、石灯塔、观测针塔和钢桁悬廊，分别从海岸线和山体剖面起稿。新游戏从崖脚内港仰望主峰。主塔从塔基到顶约 30.8 米，气象塔约 12.5 米。正式守望站换岛进入下一阶段，先由作者从这三案中选定轮廓。

![三种双岛从海上接近时的实际轮廓](../media/twin-graybox/sea-approaches.webp)

[三案实机同类视角与纯地形剪影](../media/twin-graybox/compare.webp) · [原版 LEGACY 与上一版 WATCH 的实机对照](../media/twin-graybox/references.webp)

| 场景 | 主线普通步行 | 选型重点 | 测绘和实走 |
| --- | ---: | --- | --- |
| [A · 错刃海门](../../prototypes/twin_review/blades.tscn) | 119.40 秒 | 倾斜的刀峰和低一截的厚壁从海上分开，内港能看见悬廊横跨明亮的水道。 | [平面与剖面](../media/twin-graybox/blades-survey.png) · [连续走查](../media/twin-graybox/blades-walk.mp4) |
| [B · 穿空巨壁](../../prototypes/twin_review/window.tscn) | 112.40 秒 | 巨大的岩窗从远海就能识别。内港可透过开口看到山后的桥身，桥心回望能读出洞口的纵深。 | [平面与剖面](../media/twin-graybox/window-survey.png) · [连续走查](../media/twin-graybox/window-walk.mp4) |
| [C · 折峡叠峰](../../prototypes/twin_review/fold.tscn) | 129.83 秒 | 前后两排峭峰挡住弯折的进港水路，越过水道折角后，两个岛和对岸观测站才展开。 | [平面与剖面](../media/twin-graybox/fold-survey.png) · [连续走查](../media/twin-graybox/fold-walk.mp4) |

## 打开与操作

在 Godot 编辑器打开上表任意场景，按 F6。也可在包含本评审包的 worktree 根目录执行以下命令。首次使用新 worktree 先导入和编译。

```powershell
& .\tools\godot.ps1 --headless --import --build-solutions
& .\tools\godot.ps1 res://prototypes/twin_review/window.tscn
```

- **步行与登塔**。WASD 行走，鼠标观察。沿岸路到主灯塔基座，走塔外螺旋步道登上环廊，再从灯室开口入内。沿主路过钢悬廊，抵达对岸观测站。
- **潮洞**。Y 在低潮 −0.9 米和高潮 +0.9 米间切换。沿观测岛下行支路走到低位洞口和洞内高台。海面、玩家泳态和工作艇浮力使用同一潮位。
- **驾艇**。在出生泊位按 E 驾驶，T 解缆，W/S 推进或倒车，A/D 转向，R 起锚或下锚。返航后靠近泊位减速，T 系缆，E 上岸。自由航行时按 E 离开驾驶位。入水后可在船尾登梯，Home 会将人和船一起送回起始泊位。

## 评审条件

三案均以正式玩家 2.35 米/秒完成主线。实船从内港解缆出峡，掉头后再次穿过悬廊，减速系缆上岸。表中登塔、入洞从各自主路分岔点开始计时。

| 实测项目 | A 错刃海门 | B 穿空巨壁 | C 折峡叠峰 |
| --- | ---: | ---: | ---: |
| 工作艇峡道往返 | 106.35 秒 | 116.03 秒 | 113.77 秒 |
| 登上环廊并进入灯室 | 42.38 秒 | 46.90 秒 | 40.93 秒 |
| 低潮步行至洞内高台 | 46.37 秒 | 67.70 秒 | 63.57 秒 |
| 洞内岩顶净高 | 5.56 米 | 5.64 米 | 6.23 米 |
| 高潮撤回主路期间的游泳时间 | 4.05 秒 | 6.05 秒 | 6.42 秒 |

三案共用固定白昼光照、静水动力和 74° 视野。岩体、建筑和路面都使用有碰撞的实尺灰盒。剪影隐藏建筑、船和海面，仅保留平均水线以上的岩体。测绘图用同一尺幅，从实际三角网提取，而走查录像来自正式角色的连续物理步进。每段视频按实际时间播放。

图形验证使用 Godot 4.7.2 .NET、Forward+、D3D12。旧站对照在正式航区选择海风、14:30 和 −0.9 米潮位，同一视角规则下分别拍摄两个原有站点。旧站带有完整环境与材质。灰盒阶段评审地貌、行程及两塔的主次。完整的站点设备、风雨、生态、主海图与存档迁移随入选方案实施。

基准提交为 `b17a7ba`。RTX 4060 在 960×540 抓取六个旧站机位时，各机位帧间隔 P50 为 16.67–16.93 毫秒、P95 为 17.08–22.12 毫秒，进程工作集为 2302–3020 MiB。每个机位采 24 帧，同时有其他 Godot 进程运行。这组数据记录取景负载，入选成品的性能验收另用正式设置做配对复测。

## 可复现验证

在对应 worktree 根目录运行。将 `blades` 换成 `window` 或 `fold` 可复测另一案。在 PowerShell 中用引号保留传给 Godot 的参数分隔符。

```powershell
& .\tools\godot.ps1 --headless --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/qa/review.gd '--' blades walk
& .\tools\godot.ps1 --headless --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/qa/review.gd '--' blades boat
& .\tools\godot.ps1 --headless --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/play/branches.gd '--' blades tower
& .\tools\godot.ps1 --headless --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/play/branches.gd '--' blades cave
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1280x720 --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/qa/review.gd '--' blades capture
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 768x432 --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/qa/review.gd '--' blades film
```

[评审打包脚本](../../prototypes/twin_review/package_review.py)使用 Pillow 和 FFmpeg，从 `.godot/twin-review` 合成对照图与 12 fps 的走查录像。[测绘工具](../../prototypes/twin_review/drawings/render_surveys.py)从同一份布局数据重新生成等比例平面与剖面。
