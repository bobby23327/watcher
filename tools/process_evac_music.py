"""Mastering and seamless-loop pipeline for Watcher evacuation score.

Decodes raw Suno tracks in ``assets_raw/music/`` into 48 kHz stereo Ogg Vorbis
files under ``world/soundscape/music/evac/``. Continuous stage loops use
phase-aligned equal-power tail-wrap crossfades with automated seam checks;
transition stingers keep natural attack and smooth cosine decay tails. All
outputs are DC-cleaned and calibrated by ITU-R BS.1770-5 integrated loudness.
"""

from __future__ import annotations

import argparse
import math
import os
import shutil
import subprocess
import tempfile
import wave
from dataclasses import dataclass
from pathlib import Path

import numpy as np
from scipy.signal import butter, lfilter, sosfiltfilt

REPO_ROOT = Path(__file__).resolve().parent.parent
RAW_DIR = REPO_ROOT / "assets_raw" / "music"
OUT_DIR = REPO_ROOT / "world" / "soundscape" / "music" / "evac"
SAMPLE_RATE = 48000
VORBIS_QUALITY = "6"
HIGHPASS_HZ = 22.0
ALIGN_LOW_HZ = 60.0
ALIGN_HIGH_HZ = 1200.0
MAX_PEAK_DBFS = -2.5
MAX_SEAM_JUMP = 0.025
MAX_SEAM_RMS_STEP_DB = 2.0

SHELF_B = np.array([1.53512485958697, -2.69169618940638, 1.19839281085285])
SHELF_A = np.array([1.0, -1.69065929318241, 0.73248077421585])
HP_B = np.array([1.0, -2.0, 1.0])
HP_A = np.array([1.0, -1.99004745483398, 0.99007225036621])

FFMPEG_FALLBACKS = (
    Path(r"H:\RVC\RVC20240604Nvidia\ffmpeg.exe"),
    Path(r"H:\Topaz_my\ffmpeg.exe"),
    Path(r"H:\GPT_Sovits\GPT-SoVITS-v5\ffmpeg.exe"),
)
SOX_FALLBACK = Path(r"H:\sox-14-4-2\sox.exe")


@dataclass(frozen=True)
class LoopSpec:
    output_stem: str
    source_name: str
    start_s: float
    end_s: float
    fade_s: float
    target_lufs: float
    refine_s: float = 0.15


@dataclass(frozen=True)
class StingerSpec:
    output_stem: str
    source_name: str
    start_s: float
    end_s: float
    fade_in_s: float
    fade_out_s: float
    target_lufs: float


LOOP_SPECS: tuple[LoopSpec, ...] = (
    LoopSpec("stage1_dark_harbour", "stage1_dark_harbour.mp3", 74.0, 163.5, 3.0, -21.0),
    LoopSpec("stage2_midnight_voyage", "stage2_midnight_voyage.mp3", 44.5, 107.0, 3.0, -19.5),
    # Stay strictly inside the pure orchestral 24..86s section to avoid the electronic beat at 88s.
    LoopSpec("stage3_closing_storm", "stage3_closing_storm.mp3", 26.8, 57.4, 2.8, -19.0),
    LoopSpec("stage4_race_to_watch", "stage4_race_to_watch.mp3", 41.0, 108.0, 2.2, -18.0),
    LoopSpec("stage5_blackout_eight_seconds", "stage5_blackout_eight_seconds.mp3", 38.5, 100.5, 3.0, -20.5),
)

STINGER_SPECS: tuple[StingerSpec, ...] = (
    StingerSpec("stinger_beacon_ignition", "stinger_beacon_ignition.mp3", 12.8, 18.5, 0.16, 0.90, -17.5),
    StingerSpec("stinger_blackout_drop", "stinger_blackout_drop.mp3", 0.75, 4.65, 0.04, 0.90, -18.0),
)


def find_ffmpeg() -> Path:
    env_path = os.environ.get("FFMPEG_BIN")
    if env_path and Path(env_path).is_file():
        return Path(env_path)
    which = shutil.which("ffmpeg")
    if which:
        return Path(which)
    for candidate in FFMPEG_FALLBACKS:
        if candidate.is_file():
            return candidate
    raise FileNotFoundError("ffmpeg executable not found; set FFMPEG_BIN or add ffmpeg to PATH.")


def find_sox() -> Path:
    env_path = os.environ.get("SOX_BIN")
    if env_path and Path(env_path).is_file():
        return Path(env_path)
    which = shutil.which("sox")
    if which:
        return Path(which)
    if SOX_FALLBACK.is_file():
        return SOX_FALLBACK
    raise FileNotFoundError(f"SoX executable not found at {SOX_FALLBACK}; set SOX_BIN.")


def decode_stereo_clean(source: Path, ffmpeg: Path) -> np.ndarray:
    if not source.is_file():
        raise FileNotFoundError(f"Missing raw music source: {source}")
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tf:
        tmp = Path(tf.name)
    try:
        cmd = [str(ffmpeg), "-y", "-loglevel", "error", "-i", str(source),
               "-ac", "2", "-ar", str(SAMPLE_RATE), "-sample_fmt", "s16", str(tmp)]
        subprocess.run(cmd, check=True)
        with wave.open(str(tmp), "rb") as wf:
            raw = wf.readframes(wf.getnframes())
    finally:
        if tmp.exists():
            tmp.unlink()
    pcm = np.frombuffer(raw, dtype=np.int16).astype(np.float64).reshape(-1, 2) / 32768.0
    sos = butter(2, HIGHPASS_HZ / (SAMPLE_RATE * 0.5), btype="highpass", output="sos")
    return sosfiltfilt(sos, pcm, axis=0)


def integrated_lufs(audio: np.ndarray) -> float:
    power = np.zeros(len(audio))
    for ch in range(2):
        weighted = lfilter(HP_B, HP_A, lfilter(SHELF_B, SHELF_A, audio[:, ch]))
        power += weighted * weighted
    cumsum = np.cumsum(np.concatenate(([0.0], power)))
    width = int(0.4 * SAMPLE_RATE)
    step = int(0.1 * SAMPLE_RATE)
    indices = np.arange(0, len(audio) - width, step)
    if not len(indices):
        raise ValueError("Audio clip too short for ITU-R BS.1770-5 loudness measurement.")
    blocks = (cumsum[indices + width] - cumsum[indices]) / width
    audible = blocks[blocks > 10.0 ** ((-70.0 + 0.691) / 10.0)]
    if not len(audible):
        raise ValueError("Audio clip is silent.")
    retained = audible[audible > audible.mean() * 0.1]
    return -0.691 + 10.0 * math.log10(float(retained.mean()))


def calibrate_loudness(audio: np.ndarray, target_lufs: float) -> tuple[np.ndarray, float, float]:
    current = integrated_lufs(audio)
    gain = 10.0 ** ((target_lufs - current) / 20.0)
    scaled = audio * gain
    peak = float(np.max(np.abs(scaled)))
    ceiling = 10.0 ** (MAX_PEAK_DBFS / 20.0)
    if peak > ceiling:
        scaled *= ceiling / peak
    final_lufs = integrated_lufs(scaled)
    final_peak_db = 20.0 * math.log10(float(np.max(np.abs(scaled))) + 1e-12)
    return scaled, final_lufs, final_peak_db


def find_phase_aligned_end(audio: np.ndarray, start_idx: int, end_idx: int, fade_n: int, refine_n: int) -> int:
    sos = butter(2, [ALIGN_LOW_HZ / (SAMPLE_RATE * 0.5), ALIGN_HIGH_HZ / (SAMPLE_RATE * 0.5)],
                 btype="bandpass", output="sos")
    ref = sosfiltfilt(sos, audio[start_idx : start_idx + fade_n].mean(axis=1))
    ref -= ref.mean()
    ref_norm = float(np.linalg.norm(ref)) + 1e-12
    win_lo = max(0, end_idx - refine_n)
    win_hi = min(len(audio), end_idx + refine_n + fade_n)
    cand_band = sosfiltfilt(sos, audio[win_lo:win_hi].mean(axis=1))
    best_off = _search_correlation(cand_band, ref, ref_norm, end_idx - win_lo, fade_n, -refine_n, refine_n, 16)
    best_off = _search_correlation(cand_band, ref, ref_norm, end_idx - win_lo, fade_n, best_off - 16, best_off + 16, 1)
    return end_idx + best_off


def _search_correlation(
    band: np.ndarray, ref: np.ndarray, ref_norm: float, origin: int, fade_n: int, lo: int, hi: int, step: int
) -> int:
    best_off, best_corr = 0, -1e9
    for off in range(lo, hi + 1, step):
        rel = origin + off
        if rel < 0 or rel + fade_n > len(band):
            continue
        seg = band[rel : rel + fade_n]
        corr = float(np.dot(ref, seg) / (ref_norm * (float(np.linalg.norm(seg)) + 1e-12)))
        if corr > best_corr:
            best_corr, best_off = corr, off
    return best_off


def build_seamless_loop(audio: np.ndarray, spec: LoopSpec) -> tuple[np.ndarray, float, float]:
    start_idx = int(round(spec.start_s * SAMPLE_RATE))
    end_guess = int(round(spec.end_s * SAMPLE_RATE))
    fade_n = int(round(spec.fade_s * SAMPLE_RATE))
    refine_n = int(round(spec.refine_s * SAMPLE_RATE))
    end_idx = find_phase_aligned_end(audio, start_idx, end_guess, fade_n, refine_n)
    if end_idx + fade_n > len(audio):
        raise ValueError(f"{spec.output_stem}: loop tail exceeds source duration.")
    body = audio[start_idx:end_idx].copy()
    tail = audio[end_idx : end_idx + fade_n]
    # Sample 0 equals tail[0] == audio[end_idx], making the wrap edge sample-continuous with body[-1].
    u = np.linspace(0.0, 1.0, fade_n, endpoint=False)[:, None]
    body[:fade_n] = np.sin(0.5 * math.pi * u) * body[:fade_n] + np.cos(0.5 * math.pi * u) * tail
    jump, rms_step = verify_loop_seam(body, fade_n, spec.output_stem)
    return body, jump, rms_step


def verify_loop_seam(body: np.ndarray, fade_n: int, label: str) -> tuple[float, float]:
    jump = float(np.max(np.abs(body[0] - body[-1])))
    pre_rms = 20.0 * math.log10(math.sqrt(float(np.mean(body[-SAMPLE_RATE * 2 :] ** 2))) + 1e-12)
    mid_rms = 20.0 * math.log10(math.sqrt(float(np.mean(body[:fade_n] ** 2))) + 1e-12)
    rms_step = abs(pre_rms - mid_rms)
    if jump > MAX_SEAM_JUMP:
        raise RuntimeError(f"{label}: seam discontinuity {jump:.4f} exceeds {MAX_SEAM_JUMP}.")
    if rms_step > MAX_SEAM_RMS_STEP_DB:
        raise RuntimeError(f"{label}: seam RMS jump {rms_step:.2f} dB exceeds {MAX_SEAM_RMS_STEP_DB} dB.")
    return jump, rms_step


def build_stinger(audio: np.ndarray, spec: StingerSpec) -> np.ndarray:
    start_idx = int(round(spec.start_s * SAMPLE_RATE))
    end_idx = int(round(spec.end_s * SAMPLE_RATE))
    if not (0 <= start_idx < end_idx <= len(audio)):
        raise ValueError(f"{spec.output_stem}: invalid trim range [{spec.start_s}, {spec.end_s}].")
    clip = audio[start_idx:end_idx].copy()
    fade_in_n = int(round(spec.fade_in_s * SAMPLE_RATE))
    fade_out_n = int(round(spec.fade_out_s * SAMPLE_RATE))
    clip[:fade_in_n] *= (0.5 - 0.5 * np.cos(math.pi * np.linspace(0.0, 1.0, fade_in_n)))[:, None]
    clip[-fade_out_n:] *= (0.5 + 0.5 * np.cos(math.pi * np.linspace(0.0, 1.0, fade_out_n)))[:, None]
    return clip


def write_ogg_vorbis(path: Path, audio: np.ndarray, sox: Path) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    pcm = (np.clip(audio, -0.9999, 0.9999) * 32767.0).astype("<i2")
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tf:
        tmp = Path(tf.name)
    try:
        with wave.open(str(tmp), "wb") as wf:
            wf.setnchannels(2)
            wf.setsampwidth(2)
            wf.setframerate(SAMPLE_RATE)
            wf.writeframes(pcm.tobytes())
        subprocess.run([str(sox), str(tmp), "-C", VORBIS_QUALITY, str(path)],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
    finally:
        if tmp.exists():
            tmp.unlink()


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--raw-dir", type=Path, default=RAW_DIR)
    parser.add_argument("--out-dir", type=Path, default=OUT_DIR)
    args = parser.parse_args()
    ffmpeg = find_ffmpeg()
    sox = find_sox()

    for spec in LOOP_SPECS:
        raw = decode_stereo_clean(args.raw_dir / spec.source_name, ffmpeg)
        body, jump, rms_step = build_seamless_loop(raw, spec)
        mastered, lufs_val, peak_db = calibrate_loudness(body, spec.target_lufs)
        out_path = args.out_dir / f"{spec.output_stem}.ogg"
        write_ogg_vorbis(out_path, mastered, sox)
        print(f"[LOOP]    {out_path.name:36s} {len(mastered)/SAMPLE_RATE:5.2f}s  "
              f"LUFS={lufs_val:5.1f}  peak={peak_db:5.1f}dBFS  jump={jump:.4f}  dRMS={rms_step:.2f}dB")

    for spec in STINGER_SPECS:
        raw = decode_stereo_clean(args.raw_dir / spec.source_name, ffmpeg)
        clip = build_stinger(raw, spec)
        mastered, lufs_val, peak_db = calibrate_loudness(clip, spec.target_lufs)
        out_path = args.out_dir / f"{spec.output_stem}.ogg"
        write_ogg_vorbis(out_path, mastered, sox)
        print(f"[STINGER] {out_path.name:36s} {len(mastered)/SAMPLE_RATE:5.2f}s  "
              f"LUFS={lufs_val:5.1f}  peak={peak_db:5.1f}dBFS")


if __name__ == "__main__":
    main()
