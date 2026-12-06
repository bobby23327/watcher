"""Master Watcher's wind and water field recordings as 48 kHz PCM16 WAVs.

Use Python 3 with NumPy, SciPy, and SoundFile 0.13.1.
Store the three public downloads below in .godot/tmp_audio_cache and pass the
local sound2 directory as --raw-dir. Use --measure-only to audit existing WAVs.

The forward loops have a guard frame for Godot's default loop end (-1).
The RIFF sampler loop ends at the last frame of the mastered take.
The Godot sidecars import loops as PCM so quantization preserves the splice.

All recordings below are CC0 1.0 (https://creativecommons.org/publicdomain/zero/1.0/).

wind.wav uses Tom_Kaszuba's Wind at Ocean shore.
https://freesound.org/people/Tom_Kaszuba/sounds/659004/
https://cdn.freesound.org/previews/659/659004_11673893-hq.mp3
Save as fs_659004_wind_at_ocean_shore.mp3.

wind_gust.wav uses bruno.auzet's strong wind on coastal path.wav.
https://freesound.org/people/bruno.auzet/sounds/706471/
https://cdn.freesound.org/previews/706/706471_11519060-hq.mp3
Save as fs_706471_strong_wind_coastal_path.mp3.

surf.wav uses Joseph Sardin's Sea of the beach of Dellec #3 (ORTF recording).
https://bigsoundbank.com/sea-of-the-beach-of-dellec-3-s2566.html
https://bigsoundbank.com/UPLOAD/bwf-en/2566.wav
Save as bsb_2566_dellec_waves.wav.

The local web_cc0 directory supplies the water and splash recordings.
705058, felix.blume, Sea waves underwater, back and forth, close to the rocks with water bubbles
https://freesound.org/people/felix.blume/sounds/705058/
852478, KolbyRFX, WATRUndwtr_Underwater Bubble Flow Loop_KOLBYR_FREE SOUNDS
https://freesound.org/people/KolbyRFX/sounds/852478/
547521, colorsCrimsonTears, Splash
https://freesound.org/people/colorsCrimsonTears/sounds/547521/
415670, wormer2, Water splash, emptying a bucket 2
https://freesound.org/people/wormer2/sounds/415670/
807962, Logicogonist, splash 1b
https://freesound.org/people/Logicogonist/sounds/807962/
442773, qubodup, Big Water Splash
https://freesound.org/people/qubodup/sounds/442773/
"""

from __future__ import annotations

import argparse
from dataclasses import dataclass
import json
from pathlib import Path
import struct

import numpy as np
import soundfile as sf
from scipy.ndimage import gaussian_filter1d
from scipy.signal import butter, correlate, resample, resample_poly, sosfiltfilt

from measure_audio_pcm import chunks
from process_raw_sounds import REPO_ROOT, SAMPLE_RATE, cosine_fade, soft_limit

PCM_SCALE = 32768
EDGE_SECONDS = 0.15
LEVEL_BLOCK_SECONDS = 0.02
WIND_SECONDS = 18.0
SURF_SECONDS = 20.0
WATER_SECONDS = 14.0
PLUNGE_SECONDS = 1.36
RESURFACE_SECONDS = 1.32
BAND_EDGES = (0, 120, 500, 2000, 8000, SAMPLE_RATE // 2)
# StormAcousticsTest replays these excerpts to compare the panner at several headings.
WIND_CAPTURE_PHASES = {"wind.wav": 0.0, "wind_gust.wav": 0.36}
CAPTURE_LEAD_FRAMES = 1024
CAPTURE_FRAMES = 8192
WIND_BALANCE_LIMIT_DB = 0.3


@dataclass(frozen=True)
class Master:
    seconds: float
    channels: int
    rms_dbfs: float
    peak_dbfs: float
    seam_dbfs: float | None = None
    step_db: float = 1.0


MASTERS = {
    "wind.wav": Master(WIND_SECONDS, 2, -14.5, -3.0, -65.0),
    "wind_gust.wav": Master(WIND_SECONDS, 1, -14.0, -2.5, -65.0),
    "surf.wav": Master(SURF_SECONDS, 2, -14.5, -3.5, -65.0),
    "water_bed.wav": Master(WATER_SECONDS, 2, -19.5, -6.0, -70.0, 0.8),
    "plunge.wav": Master(PLUNGE_SECONDS, 1, -17.0, -3.0),
    "resurface.wav": Master(RESURFACE_SECONDS, 1, -17.0, -3.0),
}


def frames(seconds: float) -> int:
    return round(seconds * SAMPLE_RATE)


def rms(samples: np.ndarray) -> float:
    return float(np.sqrt(np.mean(np.square(samples))))


def amp(db: float | np.ndarray) -> float | np.ndarray:
    return 10.0 ** (db / 20.0)


def power_db(power: float | np.ndarray) -> float | np.ndarray:
    return 10.0 * np.log10(np.maximum(power, 1e-12))


def bandpass(samples: np.ndarray, low: float, high: float) -> np.ndarray:
    poles = butter(2, (low, high), "bandpass", fs=SAMPLE_RATE, output="sos")
    return sosfiltfilt(poles, samples, axis=0)


def read_take(path: Path, start: float, seconds: float, low: float, high: float) -> np.ndarray:
    lead = min(start, EDGE_SECONDS)
    with sf.SoundFile(path) as source:
        rate = source.samplerate
        source.seek(round((start - lead) * rate))
        decoded = source.read(round((seconds + lead + EDGE_SECONDS) * rate), always_2d=True)
    if rate != SAMPLE_RATE:
        decoded = resample_poly(decoded, SAMPLE_RATE, rate, axis=0)
    end = frames(lead) + frames(seconds)
    if len(decoded) < end:
        raise ValueError(f"{path.name} ends before {start + seconds:.3f} s")
    return bandpass(decoded, low, high)[frames(lead):end]


def phase_aligned_end(samples: np.ndarray, nominal: int, overlap: int, radius: int) -> int:
    # Match the low-frequency waveform at the center of the fade with a common stereo lag.
    width = frames(0.28)
    start = (overlap - width) // 2
    head = bandpass(samples[start:start + width], 65, 600)
    tail = nominal + start - radius
    search = bandpass(samples[tail:tail + width + 2 * radius], 65, 600)
    covariance = correlate(search, head, mode="valid", method="fft")[:, 0]
    power = np.r_[0.0, np.cumsum(np.square(search).sum(axis=1))]
    correlation = covariance / np.sqrt(np.maximum(power[width:] - power[:-width], 1e-12))
    return nominal + int(np.argmax(correlation)) - radius


def overlap_take(samples: np.ndarray, seconds: float, fade_seconds: float) -> np.ndarray:
    count, overlap, radius = frames(seconds), frames(fade_seconds), frames(0.015)
    if len(samples) < count + overlap + radius:
        raise ValueError("The selected field take is too short for the loop overlap")
    end = phase_aligned_end(samples, count, overlap, radius)
    t = np.linspace(0.0, 1.0, overlap)[:, None]
    angle = 0.5 * np.pi * t**2 * (3 - 2 * t)
    seam = samples[end:end + overlap] * np.cos(angle) + samples[:overlap] * np.sin(angle)
    loop = np.concatenate((seam, samples[overlap:end]))
    # Resample the closed loop by the fractional length correction so the wind phases stay aligned.
    return resample(loop, count, axis=0) if end != count else loop


def level_bed(samples: np.ndarray, compression: float, balance: bool = False) -> np.ndarray:
    stride = frames(LEVEL_BLOCK_SECONDS)
    power = np.square(samples).reshape(-1, stride, samples.shape[1]).mean(axis=1)
    overall = power.mean(axis=1, keepdims=True)
    slow_db = power_db(gaussian_filter1d(overall, 0.22 / LEVEL_BLOCK_SECONDS, axis=0, mode="wrap"))
    gain_db = np.clip(compression * (np.median(slow_db) - slow_db), -8.0, 5.0)
    if balance:
        stereo = gaussian_filter1d(power, 0.035 / LEVEL_BLOCK_SECONDS, axis=0, mode="wrap")
        gain_db = gain_db + power_db(stereo.mean(axis=1, keepdims=True)) - power_db(stereo)
    anchors = (np.arange(len(power)) + 0.5) * stride
    indices = np.arange(len(samples))
    gains = np.column_stack([np.interp(indices, anchors, channel, period=len(samples))
                             for channel in gain_db.T])
    return samples * amp(gains)


def place_cut(samples: np.ndarray, master: Master, balance: bool) -> np.ndarray:
    # Pick a quiet, nearly level sample inside the overlap without tapering the bed to silence.
    edge = frames(EDGE_SECONDS)
    choices = np.arange(frames(0.75))
    padded = np.concatenate((samples[-edge:], samples[:len(choices) + frames(0.5)]))
    power = np.vstack((np.zeros(samples.shape[1]), np.cumsum(padded**2, axis=0)))
    cuts = choices + edge
    before = power[cuts] - power[cuts - edge]
    after = power[cuts + edge] - power[cuts]
    steps = np.max(np.abs(power_db(after) - power_db(before)), axis=1)
    jump = np.max(np.abs(padded[cuts] - padded[cuts - 1]), axis=1)
    valid = (steps < master.step_db - 0.12) & (jump < amp(master.seam_dbfs - 2.0))
    if balance:
        for start, span in ((0, frames(0.5)), (CAPTURE_LEAD_FRAMES, CAPTURE_FRAMES)):
            energy = power[cuts + start + span] - power[cuts + start]
            valid &= np.abs(power_db(energy[:, 0]) - power_db(energy[:, 1])) < WIND_BALANCE_LIMIT_DB - 0.05
    if not np.any(valid):
        raise ValueError("No low-slope splice meets the level and stereo constraints")
    cost = np.max(np.abs(padded[cuts]), axis=1) + 4 * jump
    shift = int(np.argmin(np.where(valid, cost, np.inf)))
    return np.roll(samples, -shift, axis=0)


def master_level(samples: np.ndarray, master: Master) -> np.ndarray:
    centered = samples - samples.mean(axis=0)
    if rms(centered) < 1e-9:
        raise ValueError("Cannot master a silent take")
    leveled = centered * (amp(master.rms_dbfs) / rms(centered))
    # Link stereo gain at the crest so peak control leaves the image centered.
    peak = np.max(np.abs(leveled), axis=1, keepdims=True)
    limited = soft_limit(peak, master.peak_dbfs - 0.05)
    return leveled * np.divide(limited, peak, out=np.ones_like(peak), where=peak > 0)


def field_loop(path: Path, start: float, duration: float, fade: float,
               low: float, high: float, mono: bool = False) -> np.ndarray:
    take = read_take(path, start, duration + fade + 0.02, low, high)
    if mono:
        take = take.mean(axis=1, keepdims=True)
    return overlap_take(take, duration, fade)


def build_beds(cache: Path, water: Path) -> dict[str, np.ndarray]:
    wind = field_loop(cache / "fs_659004_wind_at_ocean_shore.mp3", 8.45, WIND_SECONDS, 1.55, 96, 8400)
    gust = field_loop(cache / "fs_706471_strong_wind_coastal_path.mp3", 11.20, WIND_SECONDS,
                      1.4, 80, 10200, mono=True)
    surf = field_loop(cache / "bsb_2566_dellec_waves.wav", 137.2, SURF_SECONDS, 1.85, 33, 11500)
    surf += 1.25 * bandpass(np.tile(surf, (3, 1)), 35, 260)[len(surf):2 * len(surf)]
    waves = field_loop(water / "fs_705058_underwater_waves_bubbles.ogg", 5.22, WATER_SECONDS, 1.45, 27, 720)
    bubbles = field_loop(water / "fs_852478_underwater_bubble_flow.ogg", 28.30, WATER_SECONDS, 1.55, 80, 1650)
    water_bed = waves / rms(waves) + 0.46 * bubbles / rms(bubbles)
    return {
        "wind.wav": level_bed(wind, 0.75, balance=True),
        "wind_gust.wav": level_bed(gust, 0.50),
        "surf.wav": level_bed(surf, 0.28),
        "water_bed.wav": level_bed(water_bed, 0.52),
    }


def put_layer(bus: np.ndarray, path: Path, *, start: float, duration: float, offset: float,
              passband: tuple[float, float], gain: float, fades: tuple[float, float]) -> None:
    field = read_take(path, start, duration, *passband).mean(axis=1)
    clip = cosine_fade(field, *fades)
    at = frames(offset)
    bus[at:at + len(clip)] += gain * clip


def build_crossings(water: Path) -> dict[str, np.ndarray]:
    plunge = np.zeros(frames(PLUNGE_SECONDS))
    put_layer(plunge, water / "fs_547521_deep_plunge_splash.ogg", start=0.07, duration=1.11,
              offset=0.0, passband=(32, 4200), gain=1.0, fades=(0.01, 0.16))
    put_layer(plunge, water / "fs_415670_heavy_water_dump.ogg", start=0.37, duration=0.68,
              offset=0.01, passband=(43, 350), gain=0.95, fades=(0.02, 0.16))
    put_layer(plunge, water / "fs_705058_underwater_waves_bubbles.ogg", start=5.81, duration=1.20,
              offset=0.16, passband=(34, 1180), gain=0.72, fades=(0.12, 0.32))

    surface = np.zeros(frames(RESURFACE_SECONDS))
    put_layer(surface, water / "fs_852478_underwater_bubble_flow.ogg", start=28.3, duration=0.33,
              offset=0.0, passband=(45, 840), gain=0.88, fades=(0.035, 0.13))
    put_layer(surface, water / "fs_807962_splash_1b.ogg", start=0.12, duration=0.62,
              offset=0.09, passband=(120, 11800), gain=1.0, fades=(0.01, 0.11))
    put_layer(surface, water / "fs_442773_big_water_splash.ogg", start=1.32, duration=0.84,
              offset=0.48, passband=(260, 10800), gain=0.65, fades=(0.09, 0.15))
    return {"plunge.wav": plunge[:, None], "resurface.wav": surface[:, None]}


def riff_chunk(name: bytes, payload: bytes) -> bytes:
    return struct.pack("<4sI", name, len(payload)) + payload


def encode_wav(samples: np.ndarray, loop: bool) -> bytes:
    channels = samples.shape[1]
    stride = channels * 2
    pcm = np.rint(samples * PCM_SCALE).astype("<i2")
    fmt = struct.pack("<HHIIHH", 1, channels, SAMPLE_RATE, SAMPLE_RATE * stride, stride, 16)
    data = pcm.tobytes()
    if loop:
        # The mixer can consume the boundary frame before wrapping in the same buffer.
        data += data[:stride]
    payload = b"WAVE" + riff_chunk(b"fmt ", fmt) + riff_chunk(b"data", data)
    if loop:
        sampler = struct.pack("<9I", 0, 0, round(1e9 / SAMPLE_RATE), 60, 0, 0, 0, 1, 0)
        forward = struct.pack("<6I", 0, 0, 0, len(pcm) - 1, 0, 0)
        payload += riff_chunk(b"smpl", sampler + forward)
    return riff_chunk(b"RIFF", payload)


def band_energy(samples: np.ndarray, rate: int) -> dict[str, float]:
    energy = np.square(np.abs(np.fft.rfft(samples, axis=0))).sum(axis=1)
    non_nyquist_end = -1 if len(samples) % 2 == 0 else None
    energy[1:non_nyquist_end] *= 2.0
    freq = np.fft.rfftfreq(len(samples), 1.0 / rate)
    boundaries = np.searchsorted(freq, BAND_EDGES)
    boundaries[-1] = len(freq)
    return {f"{lo}-{hi}": 100.0 * energy[first:last].sum() / energy.sum()
            for lo, hi, first, last in zip(BAND_EDGES, BAND_EDGES[1:], boundaries, boundaries[1:])}


def stereo_difference(samples: np.ndarray) -> float:
    levels = power_db(np.mean(samples**2, axis=0))
    return float(abs(levels[0] - levels[1]))


def decode_master(wav: bytes) -> tuple[np.ndarray, int, bool]:
    blocks = dict(chunks(wav))
    kind, channels, rate, _, _, bits = struct.unpack_from("<HHIIHH", blocks[b"fmt "])
    if kind != 1 or bits != 16:
        raise ValueError("Expected a PCM16 WAV")
    samples = np.frombuffer(blocks[b"data"], dtype="<i2").reshape(-1, channels) / PCM_SCALE
    loop = riff_loop(blocks, len(samples))
    if loop:
        if not np.array_equal(samples[0], samples[-1]):
            raise ValueError("The loop guard must equal the first sample frame")
        samples = samples[:-1]
    return samples, rate, loop


def measure(wav: bytes, capture_phase: float | None) -> dict:
    samples, rate, loop = decode_master(wav)
    channels = samples.shape[1]
    edge = round(EDGE_SECONDS * rate)
    step = power_db(np.mean(samples[:edge]**2, axis=0)) - power_db(np.mean(samples[-edge:]**2, axis=0))
    report = {
        "sample_rate_hz": rate, "bits": 16, "channels": channels, "seconds": len(samples) / rate,
        "rms_dbfs": float(power_db(rms(samples)**2)),
        "peak_dbfs": float(power_db(np.max(np.abs(samples))**2)),
        "band_energy_percent": band_energy(samples, rate),
        "seam_jump_dbfs": float(power_db(np.max(np.abs(samples[0] - samples[-1]))**2)),
        "edge_step_max_db": float(np.max(np.abs(step))),
        "loop": loop, "pcm_frames": len(samples) + int(loop),
    }
    if channels == 2:
        report["stereo_balance_db"] = stereo_difference(samples)
        report["first_500_ms_stereo_balance_db"] = stereo_difference(samples[:rate // 2])
    if capture_phase is not None:
        start = round(len(samples) * capture_phase) + CAPTURE_LEAD_FRAMES
        excerpt = samples[start:start + CAPTURE_FRAMES]
        report["wind_capture_rms_dbfs"] = float(power_db(rms(excerpt)**2))
        if channels == 2:
            report["wind_capture_balance_db"] = stereo_difference(excerpt)
    return report


def riff_loop(blocks: dict[bytes, bytes], count: int) -> bool:
    if b"smpl" not in blocks:
        return False
    loops, _, _, kind, first, last, fraction, repeats = struct.unpack_from("<8I", blocks[b"smpl"], 28)
    if (loops, kind, first, last, fraction, repeats) != (1, 0, 0, count - 2, 0, 0):
        raise ValueError("The smpl chunk must loop forward up to the guard frame")
    return True


def verify(name: str, master: Master, report: dict) -> None:
    loop = master.seam_dbfs is not None
    layout = tuple(report[key] for key in ("sample_rate_hz", "channels", "seconds", "loop"))
    if layout != (SAMPLE_RATE, master.channels, master.seconds, loop):
        raise ValueError(f"{name} has unexpected PCM layout or loop metadata: {layout}")
    if report["peak_dbfs"] > master.peak_dbfs or abs(report["rms_dbfs"] - master.rms_dbfs) > (0.5 if loop else 1.0):
        raise ValueError(f"{name} falls outside its mastering levels: {report}")
    if loop and (report["seam_jump_dbfs"] >= master.seam_dbfs or report["edge_step_max_db"] >= master.step_db):
        raise ValueError(f"{name} falls outside its loop seam limits: {report}")
    if name == "wind.wav":
        balance = max(report[key] for key in ("stereo_balance_db", "first_500_ms_stereo_balance_db",
                                              "wind_capture_balance_db"))
        if balance >= WIND_BALANCE_LIMIT_DB:
            raise ValueError(f"{name} falls outside its stereo balance limit: {report}")
    if name in WIND_CAPTURE_PHASES and abs(report["wind_capture_rms_dbfs"] - master.rms_dbfs) > 1.0:
        raise ValueError(f"{name} falls outside its wind capture level: {report}")


def build(cache: Path, water: Path) -> dict[str, bytes]:
    stems = build_beds(cache, water) | build_crossings(water)
    encoded = {}
    for name, master in MASTERS.items():
        samples = master_level(stems[name], master)
        loop = master.seam_dbfs is not None
        if loop:
            samples = place_cut(samples, master, balance=name == "wind.wav")
        else:
            samples = cosine_fade(samples[:, 0], 0.004, 0.06)[:, None]
        encoded[name] = encode_wav(samples, loop)
    return encoded


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--raw-dir", type=Path, default=REPO_ROOT / "assets_raw" / "sound2")
    parser.add_argument("--cache-dir", type=Path, default=REPO_ROOT / ".godot" / "tmp_audio_cache")
    parser.add_argument("--output-dir", type=Path, default=REPO_ROOT / "world" / "soundscape")
    parser.add_argument("--measure-only", action="store_true")
    args = parser.parse_args()
    if args.measure_only:
        encoded = {name: (args.output_dir / name).read_bytes() for name in MASTERS}
    else:
        encoded = build(args.cache_dir, args.raw_dir / "web_cc0")
    report = {name: measure(wav, WIND_CAPTURE_PHASES.get(name)) for name, wav in encoded.items()}
    for name, master in MASTERS.items():
        verify(name, master, report[name])
    if not args.measure_only:
        args.output_dir.mkdir(parents=True, exist_ok=True)
        for name, wav in encoded.items():
            (args.output_dir / name).write_bytes(wav)
    print(json.dumps(report, indent=2, allow_nan=False))


if __name__ == "__main__":
    main()
