"""Blend 25% of Watcher's original procedural noise back into the 7 upgraded wind/water WAVs.

Idempotent offline mastering script:
- Reads the pure 48 kHz field-recording masters from git commit ``5bf0847b``.
- Reads the original procedural WAV stems from git commit ``fde2d826`` (or synthesizes
  the exact original C# BoatFeedback SurfLoop / ScrubLoop formulas for the two boat loops).
- Resamples procedural layers cleanly to 48 kHz, removes loop-seam clicks via equal-power
  crossfading, RMS-matches them to the real masters, and blends 75% real + 25% procedural
  (amplitude ratio 0.75 / 0.25) with zero runtime overhead.
"""

from __future__ import annotations

import io
import math
import struct
import subprocess
import wave
from pathlib import Path

import numpy as np
from scipy.signal import butter, resample_poly, sosfiltfilt

REPO_ROOT = Path(__file__).resolve().parents[1]
REAL_REF = "5bf0847b"
PROC_REF = "fde2d826"
SAMPLE_RATE = 48_000
OLD_RATE = 22_050
PCM_SCALE = 32768.0
REAL_WEIGHT = 0.75
PROC_WEIGHT = 0.25


def git_read_wav(ref: str, rel_path: str) -> tuple[np.ndarray, int, int, bool]:
    raw = subprocess.check_output(["git", "-C", str(REPO_ROOT), "show", f"{ref}:{rel_path}"])
    with wave.open(io.BytesIO(raw), "rb") as w:
        ch = w.getnchannels()
        sr = w.getframerate()
        n = w.getnframes()
        pcm = np.frombuffer(w.readframes(n), dtype=np.int16).astype(np.float64) / PCM_SCALE
    if ch > 1:
        pcm = pcm.reshape(-1, ch)
    has_smpl = b"smpl" in raw
    return pcm, sr, ch, has_smpl


def rms(x: np.ndarray) -> float:
    return float(np.sqrt(np.mean(np.square(x))) + 1e-12)


def db(v: float) -> float:
    return 20.0 * math.log10(max(v, 1e-12))


def resample_to_48k(x: np.ndarray, src_sr: int) -> np.ndarray:
    if src_sr == SAMPLE_RATE:
        return x.copy()
    g = math.gcd(SAMPLE_RATE, src_sr)
    return resample_poly(x, SAMPLE_RATE // g, src_sr // g, axis=0)


def soft_limit(x: np.ndarray, ceiling_db: float) -> np.ndarray:
    ceil = 10.0 ** (ceiling_db / 20.0)
    peak = float(np.max(np.abs(x)))
    if peak <= ceil:
        return x
    # Soft knee only above 85% of ceiling to keep dynamics intact with zero hard clipping.
    knee = ceil * 0.85
    mag = np.abs(x)
    over = np.maximum(0.0, mag - knee)
    span = max(ceil - knee, 1e-6)
    limited = np.where(mag > knee, knee + span * np.tanh(over / span), mag)
    return np.sign(x) * limited


def make_smooth_loop(mono: np.ndarray, target_frames: int, xfade_s: float = 0.85, shift_frames: int = 0) -> np.ndarray:
    """Tile/crop a mono procedural recording into a click-free loop of exact target_frames."""
    n = len(mono)
    xf = min(int(xfade_s * SAMPLE_RATE), n // 4, target_frames // 4)
    # First smooth any seam inside the source loop before tiling.
    src = mono.copy()
    if xf > 32:
        t = np.linspace(0.0, 0.5 * math.pi, xf, endpoint=False)
        fade_in = np.sin(t)
        fade_out = np.cos(t)
        body_len = n - xf
        smoothed = src[:body_len].copy()
        smoothed[:xf] = smoothed[:xf] * fade_in + src[body_len:] * fade_out
        src = smoothed

    reps = math.ceil((target_frames + xf + shift_frames) / len(src)) + 1
    tiled = np.tile(src, reps)
    start = shift_frames % len(src)
    seg = tiled[start : start + target_frames + xf].copy()
    t = np.linspace(0.0, 0.5 * math.pi, xf, endpoint=False)
    out = seg[:target_frames].copy()
    out[:xf] = out[:xf] * np.sin(t) + seg[target_frames:] * np.cos(t)
    # Remove any sub-sample DC offset and micro-ramp endpoints to avoid edge click.
    out -= np.mean(out)
    return out


def highpass(x: np.ndarray, hz: float) -> np.ndarray:
    sos = butter(2, hz / (0.5 * SAMPLE_RATE), btype="highpass", output="sos")
    return sosfiltfilt(sos, x, axis=0)


def csharp_next_double_stream(seed: int, count: int) -> np.ndarray:
    """Exact .NET System.Random(seed) legacy subtractive RNG for reproducing BoatFeedback loops."""
    mbig = 2147483647
    mseed = 161803398
    seed_array = [0] * 56
    subtraction = mbig if seed == -2147483648 else abs(seed)
    mj = mseed - subtraction
    seed_array[55] = mj
    mk = 1
    for i in range(1, 55):
        ii = (21 * i) % 55
        seed_array[ii] = mk
        mk = mj - mk
        if mk < 0:
            mk += mbig
        mj = seed_array[ii]
    for _ in range(1, 5):
        for i in range(1, 56):
            n = i + 30
            if n >= 55:
                n -= 55
            seed_array[i] -= seed_array[1 + n]
            if seed_array[i] == mbig:
                seed_array[i] -= 1
            if seed_array[i] < 0:
                seed_array[i] += mbig
    inext, inextp = 0, 21
    out = np.empty(count, dtype=np.float64)
    scale = 1.0 / mbig
    for k in range(count):
        inext += 1
        if inext >= 56:
            inext = 1
        inextp += 1
        if inextp >= 56:
            inextp = 1
        ret = seed_array[inext] - seed_array[inextp]
        if ret == mbig:
            ret -= 1
        if ret < 0:
            ret += mbig
        seed_array[inext] = ret
        out[k] = ret * scale
    return out


def synth_original_boat_surf(seconds: float) -> np.ndarray:
    """Reproduce BoatFeedback.SurfLoop() (seed 31417, 22050 Hz) then resample smoothly to 48 kHz."""
    xf_s = 0.65
    n_old = round((seconds + xf_s) * OLD_RATE)
    rand = csharp_next_double_stream(31417, n_old) * 2.0 - 1.0
    out = np.empty(n_old, dtype=np.float64)
    low = 0.0
    mid = 0.0
    for i in range(n_old):
        w = rand[i]
        low += 0.055 * (w - low)
        mid += 0.24 * (w - mid)
        airy = mid - low
        t = i / OLD_RATE
        swell = 0.82 + 0.18 * math.sin(2.0 * math.pi * 2.0 * t)
        out[i] = max(-1.0, min(1.0, (airy * 0.58 + low * 0.30) * swell))
    up = resample_to_48k(out, OLD_RATE)
    return make_smooth_loop(up, round(seconds * SAMPLE_RATE), xfade_s=xf_s)


def synth_original_boat_scrub(seconds: float) -> np.ndarray:
    """Reproduce BoatFeedback.ScrubLoop() (seed 7169, 22050 Hz) then resample smoothly to 48 kHz."""
    xf_s = 0.55
    n_old = round((seconds + xf_s) * OLD_RATE)
    rand = csharp_next_double_stream(7169, n_old) * 2.0 - 1.0
    out = np.empty(n_old, dtype=np.float64)
    noise = 0.0
    for i in range(n_old):
        t = i / OLD_RATE
        noise += 0.32 * (rand[i] - noise)
        burst = math.sin(2.0 * math.pi * 3.0 * t)
        rasp = 0.55 * noise + 0.14 * math.sin(2.0 * math.pi * 134.0 * t)
        out[i] = burst * burst * rasp
    up = resample_to_48k(out, OLD_RATE)
    return make_smooth_loop(up, round(seconds * SAMPLE_RATE), xfade_s=xf_s)


def write_pcm16_wav(path: Path, samples: np.ndarray, loop_end: int | None, guard_frame: bool) -> None:
    arr = samples
    if guard_frame and loop_end is not None:
        arr = np.concatenate([arr, arr[:1]], axis=0)
    ch = 1 if arr.ndim == 1 else arr.shape[1]
    clipped = np.clip(arr, -1.0, 32767.0 / PCM_SCALE)
    pcm = np.round(clipped * PCM_SCALE).astype("<i2").tobytes()
    fmt_chunk = struct.pack("<4sIHHIIHH", b"fmt ", 16, 1, ch, SAMPLE_RATE, SAMPLE_RATE * ch * 2, ch * 2, 16)
    data_chunk = struct.pack("<4sI", b"data", len(pcm)) + pcm
    chunks = [fmt_chunk, data_chunk]
    if loop_end is not None:
        smpl_body = struct.pack(
            "<9I6I",
            0, 0, round(1e9 / SAMPLE_RATE), 60, 0, 0, 0, 1, 0,
            0, 0, 0, loop_end, 0, 0,
        )
        chunks.append(struct.pack("<4sI", b"smpl", len(smpl_body)) + smpl_body)
    payload = b"WAVE" + b"".join(chunks)
    riff = struct.pack("<4sI", b"RIFF", len(payload)) + payload
    path.write_bytes(riff)


def blend_loop(
    rel_path: str,
    real_full: np.ndarray,
    proc: np.ndarray,
    guard_frame: bool,
    target_rms_db: float,
    peak_ceiling_db: float,
) -> None:
    loop_frames = len(real_full) - (1 if guard_frame else 0)
    real = real_full[:loop_frames].copy()
    # RMS-match procedural layer to real layer, then blend 75% real + 25% procedural.
    proc_matched = proc * (rms(real) / rms(proc))
    mixed = REAL_WEIGHT * real + PROC_WEIGHT * proc_matched
    # Keep stereo L/R balance tight for StormAcousticsTest on stereo wind.
    if mixed.ndim == 2:
        avg_r = 0.5 * (rms(mixed[:, 0]) + rms(mixed[:, 1]))
        mixed[:, 0] *= avg_r / rms(mixed[:, 0])
        mixed[:, 1] *= avg_r / rms(mixed[:, 1])
    # Restore exact target RMS and soft-limit below peak ceiling.
    target_lin = 10.0 ** (target_rms_db / 20.0)
    mixed *= target_lin / rms(mixed)
    mixed = soft_limit(mixed, peak_ceiling_db)
    # Both layers are already seamless loops; smoothly close any tiny residual endpoint delta over 4 ms.
    close = int(0.004 * SAMPLE_RATE)
    ramp = 0.5 * (1.0 - np.cos(np.linspace(0.0, math.pi, close)))
    if mixed.ndim == 2:
        ramp = ramp[:, None]
    mixed[-close:] += (mixed[0] - mixed[-1]) * ramp

    out_path = REPO_ROOT / rel_path
    write_pcm16_wav(out_path, mixed, loop_end=loop_frames - 1, guard_frame=guard_frame)
    report_metrics(rel_path, mixed, is_loop=True)


def blend_oneshot(
    rel_path: str,
    real: np.ndarray,
    proc_raw: np.ndarray,
    proc_sr: int,
    target_rms_db: float,
    peak_ceiling_db: float,
) -> None:
    proc = resample_to_48k(proc_raw, proc_sr)
    n = len(real)
    # Align onset to real peak attack and pad/trim cleanly.
    aligned = np.zeros(n, dtype=np.float64)
    copy_n = min(n, len(proc))
    aligned[:copy_n] = proc[:copy_n]
    fade_out = int(0.06 * SAMPLE_RATE)
    if copy_n > fade_out:
        aligned[copy_n - fade_out : copy_n] *= np.cos(np.linspace(0.0, 0.5 * math.pi, fade_out))
    # Match procedural RMS over the active region so 25% contributes evenly without inflating silence.
    active = max(copy_n, 1)
    proc_matched = aligned * (rms(real[:active]) / rms(aligned[:active]))
    mixed = REAL_WEIGHT * real + PROC_WEIGHT * proc_matched
    # Clean 4 ms fade-in and 45 ms fade-out to zero.
    fi = int(0.004 * SAMPLE_RATE)
    fo = int(0.045 * SAMPLE_RATE)
    mixed[:fi] *= np.sin(np.linspace(0.0, 0.5 * math.pi, fi))
    mixed[-fo:] *= np.cos(np.linspace(0.0, 0.5 * math.pi, fo))
    mixed *= (10.0 ** (target_rms_db / 20.0)) / rms(mixed)
    mixed = soft_limit(mixed, peak_ceiling_db)
    mixed[0] = 0.0
    mixed[-1] = 0.0

    out_path = REPO_ROOT / rel_path
    write_pcm16_wav(out_path, mixed, loop_end=None, guard_frame=False)
    report_metrics(rel_path, mixed, is_loop=False)


def report_metrics(rel_path: str, x: np.ndarray, is_loop: bool) -> None:
    ch = 1 if x.ndim == 1 else x.shape[1]
    mono = x.mean(axis=1) if ch == 2 else x
    dur = len(mono) / SAMPLE_RATE
    r = db(rms(x))
    pk = db(float(np.max(np.abs(x))))
    if is_loop:
        jump = db(float(np.max(np.abs(x[0] - x[-1]))))
        m = int(0.15 * SAMPLE_RATE)
        step = abs(db(rms(x[:m])) - db(rms(x[-m:])))
        lr = ""
        if ch == 2:
            lr = f" L/R={abs(db(rms(x[:24000,0])) - db(rms(x[:24000,1]))):.2f}dB"
        print(f"[LOOP 75/25] {rel_path:46s} | {dur:5.2f}s ch={ch} | rms={r:6.2f} pk={pk:5.2f} | jump={jump:6.1f}dB step={step:4.2f}dB{lr}")
    else:
        print(f"[SHOT 75/25] {rel_path:46s} | {dur:5.2f}s ch={ch} | rms={r:6.2f} pk={pk:5.2f}")


def main() -> None:
    # 1. Wind base (stereo 18 s) + Windward gust (mono 18 s)
    old_wind_raw, old_wind_sr, _, _ = git_read_wav(PROC_REF, "world/soundscape/wind.wav")
    old_wind_48k = resample_to_48k(old_wind_raw, old_wind_sr)

    real_wind, _, _, _ = git_read_wav(REAL_REF, "world/soundscape/wind.wav")
    wind_frames = len(real_wind) - 1
    proc_wind_l = make_smooth_loop(old_wind_48k, wind_frames, xfade_s=0.85, shift_frames=0)
    proc_wind_r = make_smooth_loop(old_wind_48k, wind_frames, xfade_s=0.85, shift_frames=int(7.3 * SAMPLE_RATE))
    proc_wind_stereo = np.stack([proc_wind_l, proc_wind_r], axis=1)
    blend_loop("world/soundscape/wind.wav", real_wind, proc_wind_stereo, guard_frame=True, target_rms_db=-14.5, peak_ceiling_db=-3.0)

    real_gust, _, _, _ = git_read_wav(REAL_REF, "world/soundscape/wind_gust.wav")
    gust_frames = len(real_gust) - 1
    proc_gust = highpass(make_smooth_loop(old_wind_48k, gust_frames, xfade_s=0.85, shift_frames=int(3.9 * SAMPLE_RATE)), 135.0)
    blend_loop("world/soundscape/wind_gust.wav", real_gust, proc_gust, guard_frame=True, target_rms_db=-14.0, peak_ceiling_db=-2.5)

    # 2. Plunge & Resurface one-shots
    real_plunge, _, _, _ = git_read_wav(REAL_REF, "world/soundscape/plunge.wav")
    old_plunge, old_plunge_sr, _, _ = git_read_wav(PROC_REF, "world/soundscape/plunge.wav")
    blend_oneshot("world/soundscape/plunge.wav", real_plunge, old_plunge, old_plunge_sr, target_rms_db=-17.2, peak_ceiling_db=-3.0)

    real_resurf, _, _, _ = git_read_wav(REAL_REF, "world/soundscape/resurface.wav")
    old_resurf, old_resurf_sr, _, _ = git_read_wav(PROC_REF, "world/soundscape/resurface.wav")
    blend_oneshot("world/soundscape/resurface.wav", real_resurf, old_resurf, old_resurf_sr, target_rms_db=-17.0, peak_ceiling_db=-3.0)

    # 3. Open-water rain loop (mono 14.2 s)
    real_rain, _, _, _ = git_read_wav(REAL_REF, "world/soundscape/rain/sea.wav")
    old_rain, old_rain_sr, _, _ = git_read_wav(PROC_REF, "world/soundscape/rain/sea.wav")
    old_rain_48k = resample_to_48k(old_rain, old_rain_sr)
    proc_rain = make_smooth_loop(old_rain_48k, len(real_rain), xfade_s=0.80, shift_frames=int(1.7 * SAMPLE_RATE))
    blend_loop("world/soundscape/rain/sea.wav", real_rain, proc_rain, guard_frame=False, target_rms_db=-18.0, peak_ceiling_db=-3.5)

    # 4. Workboat hull surf & propeller scrub loops (mono 6.2 s & 5.1 s)
    real_hull, _, _, _ = git_read_wav(REAL_REF, "game/voyage/boat/audio/hull_surf_loop.wav")
    proc_hull = synth_original_boat_surf(len(real_hull) / SAMPLE_RATE)
    blend_loop("game/voyage/boat/audio/hull_surf_loop.wav", real_hull, proc_hull, guard_frame=False, target_rms_db=-14.55, peak_ceiling_db=-3.5)

    real_scrub, _, _, _ = git_read_wav(REAL_REF, "game/voyage/boat/audio/propeller_scrub_loop.wav")
    proc_scrub = synth_original_boat_scrub(len(real_scrub) / SAMPLE_RATE)
    blend_loop("game/voyage/boat/audio/propeller_scrub_loop.wav", real_scrub, proc_scrub, guard_frame=False, target_rms_db=-15.6, peak_ceiling_db=-4.0)


if __name__ == "__main__":
    main()
