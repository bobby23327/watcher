# 深海巨兽音效槽位

把素材放到 `game/voyage/leviathan/audio/`，按下表命名。每个槽位可用 WAV PCM 或 Ogg Vorbis，使用 Ogg 时把扩展名改为 `.ogg`。两个版本同时存在时优先用 `.wav`。缺少素材的槽位会自动使用程序化占位，八个槽位可以逐个替换。

| 文件名 | 用途 | 播放 | 建议时长 | 寻音参考 | 参考响度（LUFS-I） |
| --- | --- | --- | --- | --- | --- |
| `leviathan_submerge_rumble_loop.wav` | 深水逼近，水听器下放后更响、听得更远 | 循环 | 4–8 秒 | 深水压力低鸣、断续的低频脉动，保留约 30–100 Hz 的厚度 | −29 至 −23 |
| `leviathan_ring_wave_roar_loop.wav` | 环形巨浪推进，声音跟随镜头最近的浪壁 | 循环 | 4–10 秒 | 近录大浪滚动、持续水体崩塌和白沫摩擦 | −24 至 −19 |
| `leviathan_pre_breach_boil.wav` | 跃海前翻涌预警 | 单次 | 1–2.5 秒 | 水下气泡从零散变密，吸水声逐渐鼓起 | −25 至 −20 |
| `leviathan_breach_erupt.wav` | 巨兽破水腾空 | 单次 | 1–2.5 秒 | 明确的破水起音，接厚实的水幕撕裂与流水 | −21 至 −16 |
| `leviathan_splashdown_impact.wav` | 巨躯砸海，远距离可闻 | 单次 | 2–5 秒 | 沉重的水体冲击，接水柱爆发和快速拉开的浪尾 | −18 至 −13 |
| `leviathan_tail_slap.wav` | 大尾鳍拍击海面 | 单次 | 0.7–1.8 秒 | 宽而短的闷响，尾端带清晰的飞溅 | −22 至 −17 |
| `leviathan_blow_exhale.wav` | 鲸息喷雾 | 单次 | 0.8–2 秒 | 高压气流冲起，接细密、渐弱的水雾嘶声 | −26 至 −20 |
| `leviathan_call_distant.wav` | 远海长鸣，水听器下放后更突出 | 单次 | 2–6 秒 | 水听器录制质感的低频长鸣，或一组清晰的抹香鲸咔哒 | −27 至 −20 |

交付给游戏的文件优先用 48 kHz 单声道干声。WAV 推荐 16-bit PCM，瞬态峰值建议在 −8 至 −4 dBFS。两条循环要先剪成首尾连续的片段，循环由游戏开启。单次音效可保留自然衰减。素材来源和授权按项目音效指南登记。 [非人声音频素材需求指南](../../../../docs/sfx-requirements-guide.md)

从项目根目录运行导入命令，然后重启游戏或重新进入航程，让巨兽音频重新加载槽位。

```powershell
& .\tools\godot.ps1 --headless --import
```

在运行日志里查找 `VoyageLeviathanAudio sounds`。文件名后的 `[external]` 表示已加载对应 WAV 或 Ogg，`[synth fallback]` 表示该槽位正在使用程序化占位。发行包需重新导出以打包新素材。
