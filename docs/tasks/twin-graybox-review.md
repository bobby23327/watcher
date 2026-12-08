# 新双岛 · B 穿空巨壁

**正式 WATCH 采用 B · 穿空巨壁。** [F5 游戏入口](../../game/startup.tscn)从内港开始巡视。左侧沿岸走可跨过钢桥到观测站，右侧转入背海山径，绕上百米岩冠进入灯塔。站内沿用可操作的塔门、值班室、船钟和菲涅尔灯室。[独立灰盒](../../prototypes/twin_review/window.tscn)保留选型时的白昼和外梯模型，便于复测地形。

![从正式 WATCH 港外望向岩窗和山顶的菲涅尔灯室](../media/twin-graybox/watch-window.webp)

正式游戏的截图取自 Forward+ 海风天气，15:16 从港外向西崖和灯室取景。内港工作艇、柴油棚和绞盘的近照拍于 15:18。[内港近景](../media/twin-graybox/watch-harbour.webp)

正式玩家从木泊道经山路和塔内双层盘梯抵达灯室，用时 188.30 秒。塔基海拔 100.00 米，灯室地面 115.84 米，灯芯 118.84 米。另一条岸路通往五处可实操工位，巡检用时 134.87 秒。工作艇从内港解缆、两次穿桥、系缆并上岸，往返用时 116.13 秒。在低潮进入潮洞时，门槛高 −0.40 米，内侧避潮岩面高 1.55 米。

![灰盒同机位对照穿空巨壁的迎海面和登顶路](../media/twin-graybox/window-erosion.webp)

B 案的迎海坡由开裂的西拱脚、较高的灯塔岩柱和两者之间的低鞍组成。登塔路从港边转入背坡，在沟槽之间折返。码头、跨峡钢桥和塔身外梯保留清楚的人工轮廓，山路则沿裸岩通过，陡处能看到局部凿阶和短扶手。

地形分两步生成。先确定岩窗、山脊、岸脚和可走的路线，再在实际三角网上沿节理、弱岩层和潮间带向内削岩。网格在离线烘焙时定型；游戏内的岩面、物理碰撞和测绘剖面使用同一批三角形。

## 三种双岛的海上轮廓

下列三案机位、塔尖标高和通行数据均来自独立灰盒。B 的正式站使用同一份岩面、山径和航道，塔内楼梯及设备使用正式资产。

![三种双岛从海上接近时的实际轮廓](../media/twin-graybox/sea-approaches.webp)

[峰顶塔基近景](../media/twin-graybox/summits.webp) · [三案实机同类视角与纯地形剪影](../media/twin-graybox/compare.webp) · [原版 LEGACY 与上一版 WATCH 的实机对照](../media/twin-graybox/references.webp)

| 场景 | 主线普通步行 | 选型重点 | 测绘和实走 |
| --- | ---: | --- | --- |
| [A · 错刃海门](../../prototypes/twin_review/blades.tscn) | 119.38 秒 | 主灯塔立在倾斜刀峰的顶端。登顶路沿西崖绕过北侧风口，回头可见悬廊横跨水道。 | [平面与剖面](../media/twin-graybox/blades-survey.png) · [连续走查](../media/twin-graybox/blades-walk.mp4) |
| [B · 穿空巨壁](../../prototypes/twin_review/window.tscn) | 112.82 秒 | 从外海看，左侧断崖与右侧灯塔岩柱围出通透的岩窗，桥身从洞中露出。登顶路绕入岩柱背后。 | [平面与剖面](../media/twin-graybox/window-survey.png) · [连续走查](../media/twin-graybox/window-walk.mp4) |
| [C · 折峡叠峰](../../prototypes/twin_review/fold.tscn) | 129.83 秒 | 灯塔立在折峡的西侧主峰。工作艇顺两排岩脊之间的水道转弯，进港后可从山鞍沿外海侧登顶。 | [平面与剖面](../media/twin-graybox/fold-survey.png) · [连续走查](../media/twin-graybox/fold-walk.mp4) |

## 打开与操作

在 Godot 编辑器打开上表任意场景，按 F6。也可在包含本评审包的 worktree 根目录执行以下命令。首次使用新 worktree 先导入和编译。

```powershell
& .\tools\godot.ps1 --headless --import --build-solutions
& .\tools\godot.ps1 res://prototypes/twin_review/window.tscn
```

- **步行与登塔**。WASD 行走，鼠标观察。在 B 案，离开泊位后沿右手的岸路绕向灯塔岩柱背面，循沟中折返的石径登顶，再沿塔外螺旋步道走进灯室。左侧的主路经钢悬廊通往对岸观测站。
- **潮洞**。Y 在低潮 −0.9 米和高潮 +0.9 米间切换。沿观测岛下行支路走到低位洞口和洞内高台。海面、玩家泳态和工作艇浮力使用同一潮位。
- **驾艇**。在出生泊位按 E 驾驶，T 解缆，W/S 推进或倒车，A/D 转向，R 起锚或下锚。返航后靠近泊位减速，T 系缆，E 上岸。自由航行时按 E 离开驾驶位。入水后可在船尾登梯，Home 会将人和船一起送回起始泊位。

## 评审条件

海拔以平均海面为零。峰顶检查遍历两座岛实际可见岩体的全部网格顶点，再从塔轴中心和半径 5.55 米圆周上的 32 个位置向下探测岩面，标高允许误差为 2 厘米。海上、泊位和桥心三个机位分别检查岩体是否遮挡灯室，以及塔尖是否完整入画。

三案均以正式玩家 2.35 米/秒完成主线。工作艇从内港解缆出峡，掉头后再次穿过悬廊，减速系缆上岸。表中登塔、入洞从各自主路分岔点开始计时。登塔时间包含山路和塔身外梯。

| 实测项目 | A 错刃海门 | B 穿空巨壁 | C 折峡叠峰 |
| --- | ---: | ---: | ---: |
| 双岛最高岩面与塔基海拔 | 100.00 米 | 100.00 米 | 101.00 米 |
| 塔尖海拔 | 130.78 米 | 130.78 米 | 131.78 米 |
| 工作艇峡道往返 | 106.35 秒 | 116.03 秒 | 113.67 秒 |
| 从主路岔口经峰顶进入灯室 | 160.30 秒 | 196.83 秒 | 156.22 秒 |
| 低潮步行至洞内高台 | 46.37 秒 | 67.80 秒 | 63.57 秒 |
| 洞内岩顶净高 | 5.56 米 | 6.50 米 | 6.23 米 |
| 高潮撤回主路期间的游泳时间 | 4.05 秒 | 6.07 秒 | 6.42 秒 |

三案共用固定白昼光照、静水动力和 74° 视野。岩体、建筑和路面都使用有碰撞的实尺灰盒。剪影隐藏建筑、船和海面，仅保留平均水线以上的岩体。测绘图用同一尺幅，从实际三角网提取，而走查录像来自正式角色的连续物理步进。每段视频按实际时间播放。

图形验证使用 Godot 4.7.2 .NET、Forward+、D3D12。旧站对照在正式航区选择海风、14:30 和 −0.9 米潮位，同一视角规则下分别拍摄两个原有站点。旧站带有完整环境与材质。灰盒阶段评审地貌、行程及两塔的主次。完整的站点设备、风雨、生态、主海图与存档迁移随入选方案实施。

基准提交为 `b17a7ba`。RTX 4060 在 960×540 抓取六个旧站机位时，各机位帧间隔 P50 为 16.67–16.93 毫秒、P95 为 17.08–22.12 毫秒，进程工作集为 2302–3020 MiB。每个机位采 24 帧，同时有其他 Godot 进程运行。这组数据记录取景负载，入选成品的性能验收另用正式设置做配对复测。

## 可复现验证

在对应 worktree 根目录运行。下列命令复测入选的 B 案。通行检查中的 `window` 也可换成 `blades` 或 `fold`。在 PowerShell 中用引号保留传给 Godot 的参数分隔符。

```powershell
& .\tools\godot.ps1 --headless --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/qa/window_eroded.gd '--' aperture
& .\tools\godot.ps1 --headless --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/qa/review.gd '--' window walk
& .\tools\godot.ps1 --headless --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/qa/review.gd '--' window boat
& .\tools\godot.ps1 --headless --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/play/branches.gd '--' window tower
& .\tools\godot.ps1 --headless --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/play/branches.gd '--' window cave
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1280x720 --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/qa/review.gd '--' window capture
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 1280x720 --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/qa/window_eroded.gd '--' capture
& .\tools\godot.ps1 --rendering-driver d3d12 --resolution 768x432 --audio-driver Dummy --fixed-fps 60 --script res://prototypes/twin_review/qa/review.gd '--' window film
```

[评审打包脚本](../../prototypes/twin_review/package_review.py)使用 Pillow 和 FFmpeg，从 `.godot/twin-review` 合成对照图与 12 fps 的走查录像。[测绘工具](../../prototypes/twin_review/drawings/render_surveys.ps1)先用 Godot 导出实际网格，再绘制等比例平面和经过塔轴的地形剖面。将下方参数指向安装了 Pillow 和 NumPy 的 Python。

```powershell
& .\prototypes\twin_review\drawings\render_surveys.ps1 -PythonPath python
```

复现 B 案原型时，用地形生成脚本生成原型布局，再无参运行 `bake.py` 烘焙原型岩体。`--check` 校验提交的原型网格能否从该布局复现。[B 案地形生成脚本](../../prototypes/twin_review/window_landforms.py) · [侵蚀工具](../../prototypes/twin_review/erosion/bake.py)

```powershell
python -B prototypes/twin_review/window_landforms.py
python -B prototypes/twin_review/erosion/bake.py
python -B prototypes/twin_review/erosion/bake.py --check
& .\tools\godot.ps1 --headless --import
```

更新正式 WATCH 岩体时，显式指定生产布局和输出。用同一路径执行 `--check` 校验生产网格。[生产布局与后续烘焙](../guides/assets.md#watch-岩体与大陆架重烘)

```powershell
python -B prototypes/twin_review/erosion/bake.py --layout world/island/window_station/window_layout.json --output world/island/window_station/window.glb
python -B prototypes/twin_review/erosion/bake.py --layout world/island/window_station/window_layout.json --output world/island/window_station/window.glb --check
& .\tools\godot.ps1 --headless --import
```
