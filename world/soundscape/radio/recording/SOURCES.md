# 手持电台演示语音来源

`sample.wav` 是一句用于试听接收链和字幕同步的英文测试语音，“Let's try this.”，在 Watcher 中没有剧情含义。

- 录音由 Sadiquecat 发布。使用完整公开 Ogg Vorbis 试听版本（0.0000000–1.5010625 秒），署名和 CC0 许可见[原始素材页](https://freesound.org/people/Sadiquecat/sounds/818213/)。[试听源文件](https://cdn.freesound.org/previews/818/818213_5287430-hq.ogg)的 SHA-256 为 `0d083df3f4fb6c38bffdc3b572d9862e997545d0214ac37652e0ddfa8246ed23`。
- 重采样为 48 kHz 单声道，去直流分量，首尾分别应用 3 ms 和 18 ms 余弦淡化，将采样峰值调至 −6 dBFS，前后分别补 40 ms 和 60 ms 静音。片首另接 150 ms 使用固定种子生成的短暂载波杂音。成品为 84,051 帧（1.7510625 秒），保存为 16 位 PCM，播放时经过接收链。
