# 灯塔连续光照与月潮

| 项目 | 约定 |
| --- | --- |
| 负责人 | `fixtures` |
| 分支和起始提交 | `codex/daylight-fixtures`，`773760e` |
| 范围 | 站点、灯塔、岛时、潮位与定向回归 |
| 集成 | 天气将 `IslandClock.SampleMoon()` 的方向与光强分发到各渲染路径 |

灯塔订阅连续太阳方向。值班室钟表仍从 `MinuteChanged` 读取时间。调用 `SetHour()` 在同一分钟内拨动太阳时，例如暂停在晨曦时慢慢追光，仍会刷新灯塔的下倾灯、可见光束和灯口。当昼光权重到达恒定区间，灯塔跳过重复的光学参数写入。 [岛时](../../world/weather/IslandClock.cs) · [灯塔](../../world/lighthouse/LighthouseBeacon.cs)

在 `IslandClock` 的检查器中将 `Moon Mode` 选为 `Synodic` 可启用可变月相。朔望周期为 29.53059 岛日，从满月起步。月球沿固定秋季黄道的圆轨道运动。模型使用地轴倾角、由圆轨道算出的月球赤纬和相位散射系数。`Hour` 影响观察方向，累计的 `PlaybackSeconds` 决定月龄。航程存档已有这两个量，旧存档缺少累计秒数时从满月起步。默认 `LockedFullMoon` 沿用对日月亮与 12 岛时小时的潮位周期。 [月相模型](../../world/weather/LunarCycle.cs) · [航程存档](../../game/voyage/persistence/VoyageSnapshot.cs) · [NASA 朔望月](https://eclipse.gsfc.nasa.gov/phase/phasecat.html)

朔望模式叠加太阳和月亮的半日潮主项，月相决定两项的相位差。以默认潮幅为基准，满月和新月的潮幅约 1.2 m，上弦和下弦约 0.6 m。实际潮时还会受观测地点、陆架几何等影响。测试通过模拟时钟控制月龄，场景保留手动潮位覆盖入口。 [潮位](../../world/weather/Ocean.Tides.cs) · [NOAA 潮汐分量](https://tidesandcurrents.noaa.gov/about_harmonic_constituents)

## 验证

```powershell
& .\tools\godot.ps1 --headless --editor --build-solutions --quit
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/LunarCycleTest.cs
& .\tools\godot.ps1 --headless --fixed-fps 60 --script res://tests/StationConfigurationTest.cs
```

Godot 4.7.2 无界面构建通过。`LunarCycleTest` 覆盖固定满月、每四分之一朔望月的月相与潮位、暂停、太阳时跨午夜、同一分钟内的灯塔亮度和站点重新进入场景树，退出码为 0。`StationConfigurationTest` 的双站隔离和重新入树通过，退出码为 0。月相的渲染验收由集成 worktree 运行。
