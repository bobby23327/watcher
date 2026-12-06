"""Master the CC0 field recordings listed in world/soundscape/shore/recordings/SOURCES.md.

Place the listed preview MP3s in .godot/tmp_audio_cache, then run this script
with Python 3.11+ and NumPy, SciPy, and SoundFile installed.
"""

import argparse
from dataclasses import dataclass
import hashlib
from math import gcd
from pathlib import Path
import struct

import numpy as np
from scipy import signal
import soundfile as sf


ROOT = Path(__file__).resolve().parents[1]
SOUNDSCAPE = ROOT / "world" / "soundscape"
RATE = 48_000
BITS = 16
FULL_SCALE = 1 << (BITS - 1)
RAIN_RMS_DB = -18.0
RAIN_PEAK_LIMIT_DB = -3.5
RAIN_CROSSFADE_SECONDS = 0.8
RAIN_SEAM_FRAME = 102_725
RAIN_SEAM_WINDOW_SECONDS = 0.150

SOURCE_SHA256 = {
    # Joseph SARDIN, BigSoundBank (CC0). Small waves, rocks and beach / Cliff #2 /
    # Small Waves Back to the Ocean. The source pages link to these MP3 previews.
    "1445.mp3": "9fa3e495fb27f6ec9caeee69825666b3963bb6a3fd7a2673fd13bd8d2a7a0e68",
    "2572.mp3": "38a1f2a564bf5f56d6f02f55771e0d95bbf8b8b4838d73e8647526f32630beb9",
    "1047.mp3": "140a7644b7c04be70473b20ac13d88fd4653463c9c3d104c4983df74c174c7e6",
    # Freesound HQ previews (CC0 1.0): richardemoore, WavesOnTheShore.wav;
    # SoundsLikeYukon, Atlin breakwater dock - outward; TRP, 180723 Rain, on water lake.
    "260263.mp3": "7adb52777919034dcf4a5af1dd95556181eb021a9368b39b5cc1e52508725560",
    "760613.mp3": "cb3fa304f4a6439ed04b5cbd5ee3195f11410e6383a3cf4735dda73ef16fa6ff",
    "572429.mp3": "c27bcbedd3e1b9b12ded820a9b2e4e8c76d061acca80951bde208f5d26067c41",
}


@dataclass(frozen=True)
class Take:
    name: str
    source: str
    start: float
    end: float
    channel: int
    fade_in: float
    fade_out: float
    peak_db: float
    highpass: float
    lowpass: float | None = None


TAKES = (
    Take("rock_light_02", "1445.mp3", 40.540, 41.620, 1, 0.020, 0.145, -7.0, 55),
    Take("rock_light_03", "1445.mp3", 104.260, 105.420, 1, 0.020, 0.145, -7.0, 55),
    Take("rock_heavy_02", "2572.mp3", 144.180, 146.200, 0, 0.020, 0.235, -4.5, 45),
    Take("rock_heavy_03", "2572.mp3", 168.940, 171.440, 1, 0.020, 0.235, -4.5, 45),
    Take("rock_backwash_02", "1445.mp3", 109.360, 110.720, 1, 0.065, 0.230, -12.0, 75),
    Take("beach_wash_02", "1047.mp3", 25.140, 27.140, 0, 0.032, 0.215, -9.0, 70),
    Take("beach_wash_03", "1047.mp3", 1.560, 3.320, 1, 0.032, 0.215, -9.0, 70),
    Take("pile_splash_01", "260263.mp3", 20.360, 21.180, 0, 0.012, 0.170, -8.0, 60, 6500),
    Take("pile_splash_02", "760613.mp3", 31.600, 32.500, 1, 0.012, 0.180, -8.0, 65, 4500),
)


def verify_sources(directory):
    for name, expected in SOURCE_SHA256.items():
        path = directory / name
        with path.open("rb") as source:
            actual = hashlib.file_digest(source, "sha256").hexdigest()
        if actual != expected:
            raise ValueError(f"Source SHA-256 differs for {path}. Get the preview listed in SOURCES.md.")


def read_excerpt(path, start, end, channel):
    with sf.SoundFile(path) as source:
        rate = source.samplerate
        first, last = round(start * rate), round(end * rate)
        source.seek(first)
        stereo = source.read(last - first, always_2d=True)
    if len(stereo) != last - first:
        raise ValueError(f"Incomplete source excerpt in {path}.")
    samples = stereo.mean(axis=1) if channel is None else stereo[:, channel]
    if rate != RATE:
        divisor = gcd(rate, RATE)
        samples = signal.resample_poly(samples, RATE // divisor, rate // divisor)
    return samples


def filter_recording(samples, highpass, lowpass):
    high = signal.butter(2, highpass, "highpass", fs=RATE, output="sos")
    samples = signal.sosfiltfilt(high, samples)
    if lowpass is not None:
        low = signal.butter(2, lowpass, "lowpass", fs=RATE, output="sos")
        samples = signal.sosfiltfilt(low, samples)
    return samples - samples.mean()


def cosine_fade(seconds):
    phase = np.linspace(0, np.pi, round(seconds * RATE))
    return 0.5 * (1.0 - np.cos(phase))


def linear(db):
    return 10 ** (db / 20)


def dbfs(amplitude):
    return float(20 * np.log10(amplitude)) if amplitude > 0 else -np.inf


def rms(samples):
    return float(np.sqrt(np.mean(samples ** 2)))


def master_take(directory, take):
    source = read_excerpt(directory / take.source, take.start, take.end, take.channel)
    samples = filter_recording(source, take.highpass, take.lowpass)
    fade_in, fade_out = cosine_fade(take.fade_in), cosine_fade(take.fade_out)
    samples[:len(fade_in)] *= fade_in
    samples[-len(fade_out):] *= fade_out[::-1]
    return samples * (linear(take.peak_db) / np.max(np.abs(samples)))


def soft_limit(samples, knee, ceiling):
    magnitude = np.abs(samples)
    span = ceiling - knee
    excess = np.maximum(magnitude - knee, 0)
    limited = np.minimum(magnitude, knee) + span * np.tanh(excess / span)
    return np.copysign(limited, samples)


def master_rain(directory):
    source = read_excerpt(directory / "572429.mp3", 202.000, 217.000, channel=None)
    samples = filter_recording(source, highpass=160, lowpass=12_000)
    overlap = round(RAIN_CROSSFADE_SECONDS * RATE)
    phase = np.linspace(0, np.pi / 2, overlap)
    transition = samples[-overlap:] * np.cos(phase) + samples[:overlap] * np.sin(phase)
    loop = np.concatenate((samples[overlap:-overlap], transition))
    target = linear(RAIN_RMS_DB)
    gain = target / rms(loop)
    for _ in range(4):
        master = soft_limit(loop * gain, knee=linear(-9.0), ceiling=linear(-3.55))
        gain *= target / rms(master)
    # Split contiguous samples away from the overlap where both prior samples match the new start.
    return np.roll(master, -RAIN_SEAM_FRAME)


def quantize(samples):
    pcm = np.rint(samples * FULL_SCALE)
    if not np.isfinite(pcm).all() or np.max(np.abs(pcm)) >= FULL_SCALE:
        raise ValueError("Master contains invalid or clipped samples.")
    return pcm.astype("<i2")


def riff_chunk(tag, data):
    return tag + struct.pack("<I", len(data)) + data


def write_wav(path, pcm, loop):
    bytes_per_frame = BITS // 8
    fmt = struct.pack("<HHIIHH", 1, 1, RATE, RATE * bytes_per_frame, bytes_per_frame, BITS)
    chunks = [b"WAVE", riff_chunk(b"fmt ", fmt)]
    if loop:
        # RIFF smpl uses an inclusive end index and loop type 0 for forward playback.
        sampler = struct.pack("<15I", 0, 0, round(1e9 / RATE), 60, 0, 0, 0, 1, 0,
                              0, 0, 0, len(pcm) - 1, 0, 0)
        chunks.append(riff_chunk(b"smpl", sampler))
    chunks.append(riff_chunk(b"data", pcm.tobytes()))
    path.write_bytes(riff_chunk(b"RIFF", b"".join(chunks)))


def report(path, pcm, loop):
    audio = pcm.astype(np.float64) / FULL_SCALE
    rms_db = dbfs(rms(audio))
    peak_db = dbfs(np.max(np.abs(audio)))
    print(f"{path.name:23} {RATE} Hz  mono  {BITS} bit  {len(pcm) / RATE:6.3f} s  "
          f"RMS {rms_db:6.2f} dBFS  peak {peak_db:6.2f} dBFS")
    if loop:
        edge = round(RAIN_SEAM_WINDOW_SECONDS * RATE)
        jump_db = dbfs(abs(audio[0] - audio[-1]))
        mixer_jump_db = dbfs(abs(audio[0] - audio[-2]))
        step_db = abs(dbfs(rms(audio[:edge])) - dbfs(rms(audio[-edge:])))
        print(f"{'':23} seam {jump_db:.2f} dBFS  mixer seam {mixer_jump_db:.2f} dBFS  150 ms RMS step {step_db:.3f} dB")
        if (abs(rms_db - RAIN_RMS_DB) > 0.1 or peak_db > RAIN_PEAK_LIMIT_DB
                or max(jump_db, mixer_jump_db) >= -70 or step_db >= 0.8):
            raise ValueError("Rain loop is outside the mastering limits.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-dir", type=Path, default=ROOT / ".godot" / "tmp_audio_cache")
    args = parser.parse_args()
    verify_sources(args.source_dir)

    rain_path = SOUNDSCAPE / "rain" / "sea.wav"
    rain = quantize(master_rain(args.source_dir))
    report(rain_path, rain, loop=True)
    write_wav(rain_path, rain, loop=True)

    recordings = SOUNDSCAPE / "shore" / "recordings"
    for take in TAKES:
        path = recordings / f"{take.name}.wav"
        pcm = quantize(master_take(args.source_dir, take))
        report(path, pcm, loop=False)
        write_wav(path, pcm, loop=False)


if __name__ == "__main__":
    main()
