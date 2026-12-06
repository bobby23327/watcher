# 岸声与海面雨声录音来源

## 既有岸声

四条均为 48 kHz、16 位单声道 PCM WAV。按照原录音的峰值和衰减包络选段，取所列声道，移除直流偏置，施加余弦淡入和淡出，再将样本峰值定到下表的电平。尾声保留相应录音里自然的衰减。

| 资源 | 原录音、作者与许可 | 原录音时间（秒） | 声道 | 淡入 / 淡出（毫秒） | 样本峰值 |
| --- | --- | --- | --- | --- | --- |
| `rock_light.wav` | Joseph SARDIN，Small waves, rocks and beach，[BigSoundBank · CC0](https://bigsoundbank.com/small-waves-rocks-and-beach-s1445.html) | 5.925–7.020 | 右 | 12 / 120 | −7 dBFS |
| `rock_heavy.wav` | Joseph SARDIN，Cliff #2，[BigSoundBank · CC0](https://bigsoundbank.com/cliff-2-s2572.html) | 20.065–22.590 | 左 | 15 / 240 | −4.5 dBFS |
| `rock_backwash.wav` | Joseph SARDIN，Small waves, rocks and beach，[BigSoundBank · CC0](https://bigsoundbank.com/small-waves-rocks-and-beach-s1445.html) | 17.080–18.440 | 右 | 65 / 230 | −12 dBFS |
| `beach_wash.wav` | Joseph SARDIN，Small Waves Back to the Ocean，[BigSoundBank · CC0](https://bigsoundbank.com/small-waves-back-to-the-ocean-s1047.html) | 69.237–71.250 | 左 | 35 / 220 | −9 dBFS |

## 岸声变体

变体均为 48 kHz、16 位单声道 PCM WAV。母带取所列声道，经高通去除低频底噪及直流偏置，用余弦淡入淡出保留自然衰减，再匹配样本峰值。两条桩脚声选自码头近水面实录，并收敛高频，保留贴桩的短促闷拍和溅水。

| 资源 | 原录音、作者与许可 | 原录音时间（秒） | 声道 | 淡入 / 淡出（毫秒） | RMS（dBFS） | 样本峰值（dBFS） |
| --- | --- | --- | --- | --- | ---: | ---: |
| `rock_light_02.wav` | Joseph SARDIN，Small waves, rocks and beach，[BigSoundBank · CC0][rock] | 40.540–41.620 | 右 | 20 / 145 | −22.05 | −7.00 |
| `rock_light_03.wav` | Joseph SARDIN，Small waves, rocks and beach，[BigSoundBank · CC0][rock] | 104.260–105.420 | 右 | 20 / 145 | −22.04 | −7.00 |
| `rock_heavy_02.wav` | Joseph SARDIN，Cliff #2，[BigSoundBank · CC0][cliff] | 144.180–146.200 | 左 | 20 / 235 | −19.61 | −4.50 |
| `rock_heavy_03.wav` | Joseph SARDIN，Cliff #2，[BigSoundBank · CC0][cliff] | 168.940–171.440 | 右 | 20 / 235 | −19.37 | −4.50 |
| `rock_backwash_02.wav` | Joseph SARDIN，Small waves, rocks and beach，[BigSoundBank · CC0][rock] | 109.360–110.720 | 右 | 65 / 230 | −27.58 | −12.00 |
| `beach_wash_02.wav` | Joseph SARDIN，Small Waves Back to the Ocean，[BigSoundBank · CC0][beach] | 25.140–27.140 | 左 | 32 / 215 | −26.45 | −9.00 |
| `beach_wash_03.wav` | Joseph SARDIN，Small Waves Back to the Ocean，[BigSoundBank · CC0][beach] | 1.560–3.320 | 右 | 32 / 215 | −29.99 | −9.00 |
| `pile_splash_01.wav` | richardemoore，WavesOnTheShore.wav，[Freesound · CC0 1.0][dock] | 20.360–21.180 | 左 | 12 / 170 | −24.34 | −8.00 |
| `pile_splash_02.wav` | SoundsLikeYukon，Atlin breakwater dock - outward，[Freesound · CC0 1.0][breakwater] | 31.600–32.500 | 右 | 12 / 180 | −23.92 | −8.00 |

## 海面雨声循环

[sea.wav](../../rain/sea.wav) 取自 TRP 在湖边录下的雨落水面，使用 202.000–217.000 秒，合并左右声道。经高通和低通后用 800 毫秒等功率交叠衔接，再做软限幅。成品为 14.200 秒、48 kHz、16 位单声道 PCM WAV，含完整区间的 RIFF `smpl` 前向循环标记。Godot 以 PCM 导入，保留接缝采样值。RMS 为 −18.00 dBFS，峰值为 −3.83 dBFS，首尾样本差 −78.27 dBFS，首尾各 150 毫秒的 RMS 差为 0.024 dB。[Freesound · 180723 Rain, on water lake · CC0 1.0][rain]

## 复现母带

将下列原站 MP3 预览以表中的文件名放入 `.godot/tmp_audio_cache/`。用 Python 3.11+ 安装 NumPy、SciPy 和 SoundFile，然后从仓库根运行 `python tools/build_shore_rain_audio.py`。实测使用 Python 3.12.11、NumPy 2.5.5、SciPy 1.18.1 和 SoundFile 0.14.0（libsndfile 1.2.2）。脚本在制作前核对输入文件的 SHA-256。[母带脚本](../../../../tools/build_shore_rain_audio.py)

| 缓存文件 | 原站媒体 |
| --- | --- |
| `1445.mp3` | [BigSoundBank 1445](https://bigsoundbank.com/UPLOAD/mp3/1445.mp3?v=d) |
| `2572.mp3` | [BigSoundBank 2572](https://bigsoundbank.com/UPLOAD/mp3/2572.mp3?v=d) |
| `1047.mp3` | [BigSoundBank 1047](https://bigsoundbank.com/UPLOAD/mp3/1047.mp3?v=d) |
| `260263.mp3` | [Freesound 260263 HQ](https://cdn.freesound.org/previews/260/260263_509379-hq.mp3) |
| `760613.mp3` | [Freesound 760613 HQ](https://cdn.freesound.org/previews/760/760613_1544275-hq.mp3) |
| `572429.mp3` | [Freesound 572429 HQ](https://cdn.freesound.org/previews/572/572429_97550-hq.mp3) |

[rock]: https://bigsoundbank.com/small-waves-rocks-and-beach-s1445.html
[cliff]: https://bigsoundbank.com/cliff-2-s2572.html
[beach]: https://bigsoundbank.com/small-waves-back-to-the-ocean-s1047.html
[dock]: https://freesound.org/people/richardemoore/sounds/260263/
[breakwater]: https://freesound.org/people/SoundsLikeYukon/sounds/760613/
[rain]: https://freesound.org/people/TRP/sounds/572429/
