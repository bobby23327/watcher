"""Unified mastering & seamless-loop pipeline for Watcher raw sound effects.

Processes raw audio collected in ``assets_raw/sounds/`` into uniform 48 kHz mono
16-bit PCM WAVs (with RIFF ``smpl`` loop metadata + Godot ``.wav.import`` loop
mode for genuinely continuous loops) and Ogg Vorbis thunder clips.

Rules enforced:
- Only genuinely continuous mechanical/environmental beds are made seamless loops
  (phase-locked cross-correlation or equal-power overlap-add + automated seam check).
- Impacts, bells, horns, chain clanks, and thunder remain crisp one-shots with
  natural attack and smooth cosine decay tails.
- All outputs are DC-free, high-pass cleaned, loudness/peak calibrated for
  Watcher's mixer (+4 dB pre-gain into -2 dBFS master limiter).
- Only verified CC0-1.0 / CC-BY-3.0 / CC-BY-4.0 raw recordings are used.
"""

from __future__ import annotations

import math
import os
import struct
import subprocess
import tempfile
import time
import wave
from pathlib import Path

import numpy as np
from scipy.signal import butter, sosfiltfilt

REPO_ROOT = Path(__file__).resolve().parent.parent
RAW_DIR = REPO_ROOT / "assets_raw" / "sounds"
SOX_BIN = Path(os.environ.get("SOX_BIN", r"H:\sox-14-4-2\sox.exe"))
SAMPLE_RATE = 48000


def _require_sox() -> Path:
    if not SOX_BIN.is_file():
        raise FileNotFoundError(f"SoX executable not found at {SOX_BIN}")
    return SOX_BIN


def load_raw_mono(filename: str, pitch_semitones: float = 0.0) -> np.ndarray:
    """Decode any supported raw audio file via SoX to 48 kHz mono float64."""
    src = RAW_DIR / filename
    if not src.is_file():
        raise FileNotFoundError(f"Missing raw sound file: {src}")
    sox = _require_sox()
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tf:
        tmp = Path(tf.name)
    try:
        cmd = [str(sox), str(src), "-c", "1", "-b", "32", "-e", "floating-point", str(tmp)]
        if abs(pitch_semitones) > 1e-4:
            # Speed + VHQ resample shifts pitch cleanly without metallic granular artifacts.
            ratio = 2.0 ** (pitch_semitones / 12.0)
            cmd.extend(["speed", f"{ratio:.6f}"])
        cmd.extend(["rate", "-v", str(SAMPLE_RATE)])
        subprocess.run(cmd, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
        return read_wav_float(tmp)
    finally:
        if tmp.exists():
            tmp.unlink()


def read_wav_float(path: Path) -> np.ndarray:
    data = path.read_bytes()
    if data[:4] != b"RIFF" or data[8:12] != b"WAVE":
        raise ValueError(f"Invalid WAV container: {path}")
    pos = 12
    fmt = None
    pcm = None
    while pos + 8 <= len(data):
        cid, size = struct.unpack_from("<4sI", data, pos)
        pos += 8
        chunk = data[pos : pos + size]
        pos += size + (size % 2)
        if cid == b"fmt ":
            fmt = struct.unpack_from("<HHIIHH", chunk, 0)
        elif cid == b"data":
            pcm = chunk
    if fmt is None or pcm is None:
        raise ValueError(f"Incomplete WAV chunks: {path}")
    kind, ch, sr, _, _, bits = fmt
    if ch != 1 or sr != SAMPLE_RATE:
        raise ValueError(f"Expected 48 kHz mono WAV, got {ch}ch {sr}Hz in {path}")
    if kind == 3 and bits == 32:
        x = np.frombuffer(pcm, dtype="<f4").astype(np.float64)
    elif kind == 1 and bits == 16:
        x = np.frombuffer(pcm, dtype="<i2").astype(np.float64) / 32768.0
    else:
        raise ValueError(f"Unsupported WAV format kind={kind}, bits={bits}")
    return x - np.mean(x)


def slice_sec(x: np.ndarray, start_s: float, end_s: float | None = None) -> np.ndarray:
    a = max(0, int(round(start_s * SAMPLE_RATE)))
    b = len(x) if end_s is None else min(len(x), int(round(end_s * SAMPLE_RATE)))
    if b <= a:
        raise ValueError(f"Empty slice [{start_s}, {end_s}] for length {len(x)/SAMPLE_RATE:.3f}s")
    return x[a:b].copy()


def highpass(x: np.ndarray, hz: float, order: int = 3) -> np.ndarray:
    if hz <= 0:
        return x
    sos = butter(order, hz / (SAMPLE_RATE * 0.5), btype="highpass", output="sos")
    return sosfiltfilt(sos, x)


def lowpass(x: np.ndarray, hz: float, order: int = 3) -> np.ndarray:
    if hz <= 0 or hz >= SAMPLE_RATE * 0.48:
        return x
    sos = butter(order, hz / (SAMPLE_RATE * 0.5), btype="lowpass", output="sos")
    return sosfiltfilt(sos, x)


def bandpass(x: np.ndarray, lo_hz: float, hi_hz: float, order: int = 2) -> np.ndarray:
    sos = butter(order, [lo_hz / (SAMPLE_RATE * 0.5), hi_hz / (SAMPLE_RATE * 0.5)], btype="bandpass", output="sos")
    return sosfiltfilt(sos, x)


def cosine_fade(x: np.ndarray, in_s: float = 0.0, out_s: float = 0.0) -> np.ndarray:
    y = x.copy()
    n_in = min(len(y), int(round(in_s * SAMPLE_RATE)))
    n_out = min(len(y), int(round(out_s * SAMPLE_RATE)))
    if n_in > 0:
        t = np.linspace(0.0, math.pi, n_in, endpoint=False)
        y[:n_in] *= 0.5 * (1.0 - np.cos(t))
    if n_out > 0:
        t = np.linspace(0.0, math.pi, n_out, endpoint=True)
        y[-n_out:] *= 0.5 * (1.0 + np.cos(t))
    return y


def soft_limit(x: np.ndarray, ceiling_db: float) -> np.ndarray:
    ceil = 10.0 ** (ceiling_db / 20.0)
    peak = float(np.max(np.abs(x)))
    if peak <= ceil:
        return x
    # Gentle transparent knee above 85% of ceiling, never hard-clipping.
    knee = ceil * 0.85
    mag = np.abs(x)
    over = np.maximum(0.0, mag - knee)
    span = ceil - knee
    shaped = np.where(mag > knee, knee + span * np.tanh(over / max(span, 1e-6)), mag)
    return np.sign(x) * shaped


def calibrate_level(x: np.ndarray, target_rms_db: float | None = None, peak_ceiling_db: float = -5.0) -> np.ndarray:
    y = x - np.mean(x)
    rms = float(np.sqrt(np.mean(y**2) + 1e-18))
    peak = float(np.max(np.abs(y)))
    if peak < 1e-9:
        raise ValueError("Signal is silent after processing")
    if target_rms_db is not None:
        gain = (10.0 ** (target_rms_db / 20.0)) / rms
        y = y * gain
        y = soft_limit(y, peak_ceiling_db)
    else:
        ceil = 10.0 ** (peak_ceiling_db / 20.0)
        y = y * (ceil / peak)
    # Final hard safety margin against sample peak overflow
    max_pk = 10.0 ** (peak_ceiling_db / 20.0)
    cur_pk = float(np.max(np.abs(y)))
    if cur_pk > max_pk:
        y *= max_pk / cur_pk
    return y


def apply_varispeed(x: np.ndarray, speed_curve: np.ndarray) -> np.ndarray:
    """Resample a loopable mono source along a sample-rate speed_curve (1.0 = original pitch)."""
    phase = np.cumsum(np.maximum(0.05, speed_curve))
    phase -= phase[0]
    idx = np.mod(phase, len(x) - 1)
    lo = np.floor(idx).astype(np.int64)
    frac = idx - lo
    hi = (lo + 1) % len(x)
    return x[lo] * (1.0 - frac) + x[hi] * frac


def apply_coastal_reverb(x: np.ndarray, pad_s: float = 2.8) -> np.ndarray:
    """Apply diffuse maritime canyon/cliff reverb via SoX (wet-only tail for separate spatial routing)."""
    sox = _require_sox()
    padded = np.concatenate([x, np.zeros(int(round(pad_s * SAMPLE_RATE)), dtype=np.float64)])
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as f_in, tempfile.NamedTemporaryFile(
        suffix=".wav", delete=False
    ) as f_out:
        p_in, p_out = Path(f_in.name), Path(f_out.name)
    try:
        write_pcm16_wav(p_in, np.clip(padded, -0.99, 0.99), loop=False)
        subprocess.run(
            [
                str(sox),
                str(p_in),
                "-c",
                "1",
                "-b",
                "32",
                "-e",
                "floating-point",
                str(p_out),
                "reverb",
                "-w",
                "82",
                "62",
                "100",
                "100",
                "28",
                "3",
            ],
            check=True,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.PIPE,
        )
        return read_wav_float(p_out)
    finally:
        for p in (p_in, p_out):
            if p.exists():
                p.unlink()


def make_seamless_loop(
    x: np.ndarray,
    xfade_s: float = 0.45,
    phase_lock: bool = True,
    search_s: float = 0.25,
) -> tuple[np.ndarray, dict[str, float]]:
    """Build a click-free, loudness-stable seamless loop via overlap-add.

    For periodic mechanical/engine sounds (``phase_lock=True``), searches within
    ``±search_s`` around the nominal loop length for the highest normalized
    cross-correlation between the head and tail overlap windows so cyclic beats
    stay in phase across the loop seam without comb-filtering or stumble.
    """
    xf = int(round(xfade_s * SAMPLE_RATE))
    if len(x) < xf * 3:
        xf = len(x) // 4
    nominal_loop = len(x) - xf
    best_loop = nominal_loop
    best_corr = 0.0

    if phase_lock:
        max_shift = min(int(round(search_s * SAMPLE_RATE)), max(0, nominal_loop - xf * 2))
        head = x[:xf]
        head_norm = head - np.mean(head)
        h_energy = float(np.sqrt(np.sum(head_norm**2) + 1e-18))
        # Coarse search (stride 16 samples = 0.33 ms) then fine search around peak.
        best_pos = nominal_loop
        best_val = -2.0
        lo = max(xf, nominal_loop - max_shift)
        hi = nominal_loop
        for cand in range(lo, hi + 1, 16):
            seg = x[cand : cand + xf]
            seg_norm = seg - np.mean(seg)
            denom = h_energy * float(np.sqrt(np.sum(seg_norm**2) + 1e-18))
            c = float(np.dot(head_norm, seg_norm) / denom)
            if c > best_val:
                best_val = c
                best_pos = cand
        for cand in range(max(lo, best_pos - 24), min(hi, best_pos + 24) + 1):
            seg = x[cand : cand + xf]
            seg_norm = seg - np.mean(seg)
            denom = h_energy * float(np.sqrt(np.sum(seg_norm**2) + 1e-18))
            c = float(np.dot(head_norm, seg_norm) / denom)
            if c > best_val:
                best_val = c
                best_pos = cand
        best_loop = best_pos
        best_corr = best_val

    head = x[:xf]
    tail = x[best_loop : best_loop + xf]
    body = x[xf:best_loop]

    # Correlated waveforms (engines/pulses) blend smoothly with raised-cosine linear
    # weights so summed amplitude stays constant; uncorrelated textures (chain/fan/wipers)
    # use equal-power sin/cos weights so RMS energy stays flat across the seam.
    t = np.linspace(0.0, 1.0, xf, endpoint=False)
    if phase_lock and best_corr > 0.45:
        w_in = 0.5 * (1.0 - np.cos(math.pi * t))
        w_out = 1.0 - w_in
    else:
        w_in = np.sin(0.5 * math.pi * t)
        w_out = np.cos(0.5 * math.pi * t)

    seam = tail * w_out + head * w_in
    looped = np.concatenate([seam, body])
    looped -= np.mean(looped)

    # Rotate start to a quiet near-zero-crossing point so initial playback from t=0 has no click
    # and the wrap boundary sits in a smooth low-slope spot.
    win = min(len(looped), int(1.5 * SAMPLE_RATE))
    prev = np.roll(looped, 1)
    jump_cost = np.abs(looped[:win] - prev[:win]) + 0.6 * np.abs(looped[:win])
    shift = int(np.argmin(jump_cost))
    if shift > 0:
        looped = np.roll(looped, -shift)

    # Audit metrics across the wrap boundary.
    seam_jump = float(abs(looped[0] - looped[-1]))
    seam_jump_db = 20.0 * math.log10(seam_jump + 1e-12)
    win_rms = min(len(looped) // 4, int(0.10 * SAMPLE_RATE))
    rms_head = float(np.sqrt(np.mean(looped[:win_rms] ** 2) + 1e-18))
    rms_tail = float(np.sqrt(np.mean(looped[-win_rms:] ** 2) + 1e-18))
    rms_step_db = abs(20.0 * math.log10(rms_head / rms_tail))

    return looped, {
        "duration_s": len(looped) / SAMPLE_RATE,
        "corr": best_corr,
        "seam_jump_db": seam_jump_db,
        "rms_step_db": rms_step_db,
    }


def write_pcm16_wav(path: Path, samples: np.ndarray, loop: bool) -> dict[str, float]:
    """Write 48 kHz mono 16-bit PCM WAV, adding RIFF ``smpl`` loop chunk if ``loop=True``."""
    path.parent.mkdir(parents=True, exist_ok=True)
    clipped = np.clip(samples, -0.9999, 0.9999)
    pcm = np.round(clipped * 32767.0).astype("<i2").tobytes()
    n_samples = len(clipped)

    fmt_chunk = struct.pack("<4sIHHIIHH", b"fmt ", 16, 1, 1, SAMPLE_RATE, SAMPLE_RATE * 2, 2, 16)
    data_chunk = struct.pack("<4sI", b"data", len(pcm)) + pcm

    extra = b""
    if loop:
        # Standard RIFF 'smpl' chunk: 36-byte header + one 24-byte forward sample loop (type 0).
        smpl_header = struct.pack(
            "<IIIIIIIII",
            0,  # manufacturer
            0,  # product
            int(round(1e9 / SAMPLE_RATE)),  # sample period (ns)
            60,  # MIDI unity note
            0,  # MIDI pitch fraction
            0,  # SMPTE format
            0,  # SMPTE offset
            1,  # num sample loops
            0,  # sampler data bytes
        )
        loop_entry = struct.pack("<IIIIII", 0, 0, 0, n_samples - 1, 0, 0)
        smpl_body = smpl_header + loop_entry
        extra = struct.pack("<4sI", b"smpl", len(smpl_body)) + smpl_body

    payload = b"WAVE" + fmt_chunk + data_chunk + extra
    riff = struct.pack("<4sI", b"RIFF", len(payload)) + payload
    if not (path.is_file() and path.read_bytes() == riff):
        tmp = path.with_suffix(path.suffix + ".tmp")
        tmp.write_bytes(riff)
        for attempt in range(5):
            try:
                os.replace(tmp, path)
                break
            except OSError:
                if attempt == 4:
                    tmp.unlink(missing_ok=True)
                    raise
                time.sleep(0.15)

    pk = float(np.max(np.abs(clipped)))
    rms = float(np.sqrt(np.mean(clipped**2) + 1e-18))
    return {
        "duration_s": n_samples / SAMPLE_RATE,
        "peak_db": 20.0 * math.log10(pk + 1e-12),
        "rms_db": 20.0 * math.log10(rms + 1e-12),
    }


def write_ogg_vorbis(path: Path, samples: np.ndarray, quality: float = 6.0) -> dict[str, float]:
    """Encode 48 kHz mono float samples to Ogg Vorbis via SoX."""
    path.parent.mkdir(parents=True, exist_ok=True)
    sox = _require_sox()
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tf, tempfile.NamedTemporaryFile(
        suffix=".ogg", delete=False
    ) as tf_ogg:
        tmp = Path(tf.name)
        tmp_ogg = Path(tf_ogg.name)
    try:
        stats = write_pcm16_wav(tmp, samples, loop=False)
        subprocess.run(
            [str(sox), str(tmp), "-C", f"{quality:.1f}", str(tmp_ogg)],
            check=True,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.PIPE,
        )
        encoded = tmp_ogg.read_bytes()
        if not (path.is_file() and path.read_bytes() == encoded):
            staged = path.with_suffix(path.suffix + ".tmp")
            staged.write_bytes(encoded)
            for attempt in range(5):
                try:
                    os.replace(staged, path)
                    break
                except OSError:
                    if attempt == 4:
                        staged.unlink(missing_ok=True)
                        raise
                    time.sleep(0.15)
        return stats
    finally:
        for p in (tmp, tmp_ogg):
            if p.exists():
                p.unlink()


def ensure_wav_import_loop_mode(wav_path: Path, loop: bool) -> None:
    """Update existing ``.wav.import`` loop_mode (2=Forward, 0/1=Disabled) if present."""
    imp = wav_path.with_suffix(wav_path.suffix + ".import")
    if not imp.is_file():
        return
    text = imp.read_text(encoding="utf-8")
    target = "edit/loop_mode=2" if loop else "edit/loop_mode=0"
    lines = []
    found = False
    for line in text.splitlines():
        if line.startswith("edit/loop_mode="):
            lines.append(target)
            found = True
        else:
            lines.append(line)
    if found:
        imp.write_text("\n".join(lines) + "\n", encoding="utf-8")


def build_all(audit_dir: Path | None = None) -> None:
    report: list[str] = []

    def emit_loop(rel: str, y: np.ndarray, meta: dict[str, float]) -> None:
        out = REPO_ROOT / rel
        stats = write_pcm16_wav(out, y, loop=True)
        ensure_wav_import_loop_mode(out, loop=True)
        if audit_dir is not None:
            audit_dir.mkdir(parents=True, exist_ok=True)
            tiled = np.concatenate([y, y, y])
            write_pcm16_wav(audit_dir / ("loop3x_" + Path(rel).name), tiled, loop=False)
        if meta["seam_jump_db"] > -34.0:
            raise RuntimeError(f"Loop seam discontinuity too large in {rel}: {meta['seam_jump_db']:.1f} dB")
        report.append(
            f"[LOOP] {rel:56s} | {stats['duration_s']:5.2f}s | pk {stats['peak_db']:5.1f}dB rms {stats['rms_db']:5.1f}dB "
            f"| corr={meta['corr']:+.2f} jump={meta['seam_jump_db']:5.1f}dB step={meta['rms_step_db']:.2f}dB"
        )

    def emit_oneshot(rel: str, y: np.ndarray, ogg: bool = False) -> None:
        out = REPO_ROOT / rel
        if ogg:
            stats = write_ogg_vorbis(out, y)
        else:
            stats = write_pcm16_wav(out, y, loop=False)
            ensure_wav_import_loop_mode(out, loop=False)
        report.append(
            f"[SHOT] {rel:56s} | {stats['duration_s']:5.2f}s | pk {stats['peak_db']:5.1f}dB rms {stats['rms_db']:5.1f}dB"
        )

    # -------------------------------------------------------------------------
    # 1. Station Harbour Stationary Diesel (LOOP) — 679693 (CC0-1.0)
    # -------------------------------------------------------------------------
    t4 = load_raw_mono("679693__grauxonen__t4-19td-2000-engine-loop.wav")
    diesel_raw = lowpass(highpass(t4, 28.0), 5800.0)
    diesel_loop, meta = make_seamless_loop(diesel_raw, xfade_s=0.35, phase_lock=True, search_s=0.30)
    diesel_loop = calibrate_level(diesel_loop, target_rms_db=-15.5, peak_ceiling_db=-6.5)
    emit_loop("world/soundscape/diesel.wav", diesel_loop, meta)

    # -------------------------------------------------------------------------
    # 2. Workboat Engine Idle (LOOP) — 843123 (CC0-1.0, preserve native seamless cycle)
    # -------------------------------------------------------------------------
    inboard = load_raw_mono("843123__fnakez__engine-idle-cut.ogg")
    idle_raw = lowpass(highpass(inboard, 30.0), 4200.0)
    # 843123 is pre-cut to an exact engine cycle; circular wrap over 25 ms keeps rhythm rock-steady.
    idle_two = np.concatenate([idle_raw, idle_raw])
    idle_loop, meta = make_seamless_loop(idle_two, xfade_s=0.045, phase_lock=True, search_s=0.06)
    idle_loop = calibrate_level(idle_loop, target_rms_db=-9.5, peak_ceiling_db=-2.5)
    emit_loop("game/voyage/boat/audio/engine_idle.wav", idle_loop, meta)

    # -------------------------------------------------------------------------
    # 3. Workboat Engine Load / Upper Mechanical Layer (LOOP) — 679693 + 768640
    # -------------------------------------------------------------------------
    mech = load_raw_mono("768640__qopsinonstudios__toyota-altezza-lexus-is200-1g-fe-cold-start-idle-loop.wav")
    mech_clean = bandpass(mech, 160.0, 5200.0, order=2)
    mech_loop, _ = make_seamless_loop(mech_clean, xfade_s=0.45, phase_lock=True, search_s=0.30)
    mech_loop = calibrate_level(mech_loop, target_rms_db=-16.5, peak_ceiling_db=-6.0)
    # Blend diesel combustion grit (higher HPF so idle stem owns the sub-bass) with crisp mechanical top-end.
    chug = lowpass(highpass(diesel_loop, 80.0), 4800.0)
    chug = calibrate_level(chug, target_rms_db=-11.5, peak_ceiling_db=-3.5)
    # Tile chug twice (~4s) and match mech_loop length smoothly, then re-loop seamlessly.
    target_len = min(len(mech_loop), len(chug) * 2)
    chug_tiled = np.tile(chug, 3)[:target_len]
    load_mix = chug_tiled + 0.62 * mech_loop[:target_len]
    load_loop, meta = make_seamless_loop(load_mix, xfade_s=0.40, phase_lock=True, search_s=0.28)
    load_loop = calibrate_level(load_loop, target_rms_db=-9.0, peak_ceiling_db=-2.5)
    emit_loop("game/voyage/boat/audio/engine_load.wav", load_loop, meta)

    # -------------------------------------------------------------------------
    # 3b. Workboat Diesel Starter Crank + Ignition Catch (ONE-SHOT) — 768640 + 679693 + 861969 + 843123 + 134964
    # -------------------------------------------------------------------------
    # Timeline matches BoatEngine.StarterSeconds (0.45 s):
    #   0.00-0.045 s: heavy marine starter solenoid clack
    #   0.03-0.46 s: 3 unmistakable heavy compression cranking beats (lugging electric starter gear + low diesel compression)
    #   0.44-0.96 s: live cylinder ignition catch flaring up to ~1150 RPM and gliding down into ~800 RPM idle
    #   0.88-1.40 s: smooth cosine handoff melting directly into engine_idle.wav
    starter_dur = 1.40
    n_st = int(round(starter_dur * SAMPLE_RATE))
    t_st = np.arange(n_st) / SAMPLE_RATE

    # Solenoid engagement clack (0.00-0.05 s)
    wipers_st = load_raw_mono("134964__jjastr1__wipers.wav", pitch_semitones=-4.0)
    solenoid_raw = lowpass(highpass(slice_sec(wipers_st, 1.36, 1.45), 140.0), 3600.0)
    solenoid_raw = cosine_fade(solenoid_raw, in_s=0.002, out_s=0.030)
    solenoid_raw = calibrate_level(solenoid_raw, peak_ceiling_db=-9.0)
    solenoid = np.zeros(n_st)
    sol_len = min(len(solenoid_raw), n_st)
    solenoid[:sol_len] = solenoid_raw[:sol_len] * 0.65

    # 3 distinct heavy compression cycles across 0.03-0.46 s (~6.7 Hz -> 3 full beats)
    crank_t = np.maximum(0.0, t_st - 0.03)
    crank_env = np.clip((t_st - 0.025) / 0.035, 0.0, 1.0) * np.clip((0.49 - t_st) / 0.055, 0.0, 1.0)
    # Deep rhythmic modulation: starter strains on compression peak, accelerates between TDCs
    lug_wave = np.sin(2.0 * math.pi * 6.7 * crank_t - 0.55)
    compression_pulse = 0.24 + 0.76 * (0.5 + 0.5 * lug_wave) ** 1.65
    starter_speed = 1.0 - 0.16 * lug_wave + 0.10 * np.clip(crank_t / 0.42, 0.0, 1.0)

    # Electric starter pinion gear whine (861969 pitched +11 st, varispeed-lugged against compression)
    starter_gear_base = load_raw_mono("861969__qubodup__retro-1930-space-ship-engine-loop-1.wav", pitch_semitones=11.0)
    starter_gear_loop, _ = make_seamless_loop(bandpass(starter_gear_base, 260.0, 2600.0, order=2), xfade_s=0.25, phase_lock=True)
    starter_gear = apply_varispeed(starter_gear_loop, starter_speed)
    starter_gear = calibrate_level(starter_gear, target_rms_db=-16.5, peak_ceiling_db=-6.5)

    # Deep diesel compression chug (diesel_loop pitched ~0.62x with compression lugging)
    crank_diesel = apply_varispeed(diesel_loop, 0.64 * starter_speed)
    crank_diesel = lowpass(highpass(crank_diesel, 35.0), 1400.0)
    crank_diesel = calibrate_level(crank_diesel, target_rms_db=-14.5, peak_ceiling_db=-5.5)

    # Starter pinion / valvetrain clatter (mech_loop)
    crank_mech = apply_varispeed(mech_loop, 0.92 * starter_speed)
    crank_mech = calibrate_level(crank_mech, target_rms_db=-19.0, peak_ceiling_db=-9.0)

    crank_layer = (0.72 * crank_diesel + 0.56 * starter_gear + 0.32 * crank_mech) * crank_env * compression_pulse

    # Ignition catch & warm RPM flare (0.43-1.40 s): flares up to 1.24x pitch (~1150 RPM) then glides to 0.96x idle
    catch_t = np.maximum(0.0, t_st - 0.43)
    flare_speed = 0.94 + 0.34 * np.exp(-((catch_t - 0.09) / 0.16) ** 2) + 0.14 * np.exp(-catch_t / 0.36)
    catch_idle = apply_varispeed(idle_loop, flare_speed)
    catch_load = apply_varispeed(load_loop, flare_speed * 1.02)
    catch_idle = calibrate_level(catch_idle, target_rms_db=-13.5, peak_ceiling_db=-5.0)
    catch_load = calibrate_level(catch_load, target_rms_db=-14.0, peak_ceiling_db=-5.0)

    catch_in = 0.5 * (1.0 - np.cos(math.pi * np.clip((t_st - 0.42) / 0.065, 0.0, 1.0)))
    catch_out = 0.5 * (1.0 + np.cos(math.pi * np.clip((t_st - 0.86) / (starter_dur - 0.86), 0.0, 1.0)))
    # Load layer pops strongly on ignition bark then tucks away so idle warmth takes over cleanly
    load_bark = 0.85 * np.exp(-((catch_t - 0.11) / 0.22) ** 2) + 0.22
    catch_layer = (0.68 * catch_idle + 0.62 * load_bark * catch_load) * catch_in * catch_out

    starter_shot = cosine_fade(solenoid + crank_layer + catch_layer, in_s=0.003, out_s=0.18)
    starter_shot = calibrate_level(starter_shot, target_rms_db=-9.0, peak_ceiling_db=-2.0)
    emit_oneshot("game/voyage/boat/audio/engine_starter.wav", starter_shot)

    # -------------------------------------------------------------------------
    # 4. Workboat Anchor Windlass Chain + Motor (LOOP) — 61685 + subtle 861969
    # -------------------------------------------------------------------------
    chain_full = load_raw_mono("61685__benboncan__anchor-chain.wav")
    chain_seg = lowpass(highpass(slice_sec(chain_full, 14.2, 20.8), 55.0), 9500.0)
    chain_loop, meta = make_seamless_loop(chain_seg, xfade_s=0.65, phase_lock=False)
    chain_loop = calibrate_level(chain_loop, target_rms_db=-17.0, peak_ceiling_db=-5.5)

    motor_src = load_raw_mono("861969__qubodup__retro-1930-space-ship-engine-loop-1.wav")
    motor_hum = bandpass(motor_src, 68.0, 520.0, order=2)
    motor_loop, _ = make_seamless_loop(motor_hum, xfade_s=0.35, phase_lock=True, search_s=0.25)
    motor_loop = calibrate_level(motor_loop, target_rms_db=-26.5, peak_ceiling_db=-16.0)
    # Tile motor smoothly to match chain_loop length and re-verify seam.
    reps = int(math.ceil(len(chain_loop) / len(motor_loop))) + 1
    windlass_raw = chain_loop + np.tile(motor_loop, reps)[: len(chain_loop)]
    windlass_loop, meta = make_seamless_loop(windlass_raw, xfade_s=0.55, phase_lock=False)
    windlass_loop = calibrate_level(windlass_loop, target_rms_db=-16.0, peak_ceiling_db=-5.5)
    emit_loop("game/voyage/boat/audio/windlass_chain_loop.wav", windlass_loop, meta)

    # -------------------------------------------------------------------------
    # 5. Workboat Bilge Pump 12V Motor (LOOP) — 242042 pitched -4 semitones (CC0)
    # -------------------------------------------------------------------------
    fan_pitched = load_raw_mono("242042__ezcah__computer-fan-loop.flac", pitch_semitones=-4.0)
    bilge_seg = lowpass(highpass(slice_sec(fan_pitched, 5.0, 11.8), 45.0), 2600.0)
    bilge_loop, meta = make_seamless_loop(bilge_seg, xfade_s=0.60, phase_lock=False)
    bilge_loop = calibrate_level(bilge_loop, target_rms_db=-18.0, peak_ceiling_db=-7.5)
    emit_loop("game/voyage/boat/equipment/bilge_pump_loop.wav", bilge_loop, meta)

    # -------------------------------------------------------------------------
    # 6. Workboat Windscreen Defrost Blower (LOOP) — 812600 (CC0-1.0)
    # -------------------------------------------------------------------------
    vent = load_raw_mono("812600__modusmogulus__rooftop-vent-fan-seamless-loop.wav")
    # Avoid minor tail level bump near 4.2s; select smooth steady core [0.15, 3.85].
    defrost_seg = lowpass(highpass(slice_sec(vent, 0.15, 3.85), 60.0), 2800.0)
    defrost_loop, meta = make_seamless_loop(defrost_seg, xfade_s=0.55, phase_lock=False)
    defrost_loop = calibrate_level(defrost_loop, target_rms_db=-21.0, peak_ceiling_db=-10.0)
    emit_loop("game/voyage/boat/windscreen/defrost_blower_loop.wav", defrost_loop, meta)

    # -------------------------------------------------------------------------
    # 7. Workboat Windscreen Wiper Sweep (LOOP) + Relay Click (ONE-SHOT) — 134964
    # -------------------------------------------------------------------------
    wipers = load_raw_mono("134964__jjastr1__wipers.wav")
    wipers_hp = lowpass(highpass(wipers, 110.0), 6200.0)
    glide_a = slice_sec(wipers_hp, 0.58, 0.96)
    glide_b = slice_sec(wipers_hp, 1.32, 1.78)
    # Join steady rubber-on-glass segments with wide equal-power blend for continuous smooth texture.
    ov = int(0.14 * SAMPLE_RATE)
    t_ov = np.linspace(0.0, 1.0, ov, endpoint=False)
    joined = np.concatenate([
        glide_a[:-ov],
        glide_a[-ov:] * np.cos(0.5 * math.pi * t_ov) + glide_b[:ov] * np.sin(0.5 * math.pi * t_ov),
        glide_b[ov:],
    ])
    wiper_loop, meta = make_seamless_loop(joined, xfade_s=0.16, phase_lock=False)
    wiper_loop = calibrate_level(wiper_loop, target_rms_db=-18.5, peak_ceiling_db=-7.5)
    emit_loop("game/voyage/boat/windscreen/wiper_sweep_loop.wav", wiper_loop, meta)

    relay = slice_sec(wipers_hp, 1.03, 1.18)
    relay = cosine_fade(relay, in_s=0.004, out_s=0.038)
    relay = calibrate_level(relay, peak_ceiling_db=-7.0)
    emit_oneshot("game/voyage/boat/windscreen/wiper_relay_click.wav", relay)

    # -------------------------------------------------------------------------
    # 8. Whirlpool Hydrophone Deep Pulse (LOOP) — 162147 (CC-BY-4.0, preserve native cycle)
    # -------------------------------------------------------------------------
    rumble = load_raw_mono("162147__beerbelly38__spaceship_engine_rumble_loop_norm.wav")
    # Pad circularly before filtering so Butterworth transient never creates a boundary dip.
    rumble_pad = np.concatenate([rumble, rumble, rumble])
    pulse_filt = lowpass(highpass(rumble_pad, 24.0), 460.0)[len(rumble) : 2 * len(rumble)]
    pulse_two = np.concatenate([pulse_filt, pulse_filt])
    # Tiny 20 ms wrap seam preserves the full 1.756s pulse rhythm with zero beat stumble.
    pulse_loop, meta = make_seamless_loop(pulse_two, xfade_s=0.025, phase_lock=True, search_s=0.03)
    pulse_loop = calibrate_level(pulse_loop, target_rms_db=-17.5, peak_ceiling_db=-6.0)
    emit_loop("game/voyage/whirlpools/audio/whirlpool_deep_pulse.wav", pulse_loop, meta)

    # -------------------------------------------------------------------------
    # 9. Offshore Megastructure Structural Resonance (LOOP) — 861970 (CC0-1.0)
    # -------------------------------------------------------------------------
    retro2 = load_raw_mono("861970__qubodup__retro-1930-space-ship-engine-loop-2.wav")
    # Heavy low-pass removes retro sci-fi upper harmonics, leaving dark hollow concrete/steel swell hum.
    res_raw = lowpass(highpass(retro2, 28.0), 340.0, order=4)
    res_loop, meta = make_seamless_loop(res_raw, xfade_s=0.65, phase_lock=True, search_s=0.35)
    res_loop = calibrate_level(res_loop, target_rms_db=-18.0, peak_ceiling_db=-7.0)
    emit_loop("world/voyage/obstacles/audio/obstacle_resonance_loop.wav", res_loop, meta)

    # -------------------------------------------------------------------------
    # 10. Rogue Wave Deep Water-Wall Roar (LOOP) — 861969 + 162147 + filtered surf body
    # -------------------------------------------------------------------------
    rw_a = lowpass(highpass(motor_src, 26.0), 210.0, order=4)
    rw_a_loop, _ = make_seamless_loop(rw_a, xfade_s=0.35, phase_lock=True, search_s=0.25)
    rw_b = lowpass(highpass(rumble, 24.0), 310.0, order=3)
    rw_b_loop, _ = make_seamless_loop(rw_b, xfade_s=0.30, phase_lock=True, search_s=0.25)
    rw_len = int(4.4 * SAMPLE_RATE)
    a_tile = np.tile(rw_a_loop, int(math.ceil(rw_len / len(rw_a_loop))) + 1)[:rw_len]
    b_tile = np.tile(rw_b_loop, int(math.ceil(rw_len / len(rw_b_loop))) + 1)[:rw_len]
    # Add gentle brown-filtered broadband ocean turbulence so it reads unmistakably as heavy water.
    rng = np.random.default_rng(202604)
    white = rng.standard_normal(rw_len)
    water_body = lowpass(highpass(white, 38.0), 420.0, order=2)
    water_body = calibrate_level(water_body, target_rms_db=-20.0, peak_ceiling_db=-9.0)
    a_tile = calibrate_level(a_tile, target_rms_db=-20.5, peak_ceiling_db=-10.0)
    b_tile = calibrate_level(b_tile, target_rms_db=-19.5, peak_ceiling_db=-9.0)
    rw_mix = 0.65 * water_body + 0.45 * b_tile + 0.30 * a_tile
    rw_loop, meta = make_seamless_loop(rw_mix, xfade_s=0.65, phase_lock=False)
    rw_loop = calibrate_level(rw_loop, target_rms_db=-16.5, peak_ceiling_db=-6.0)
    emit_loop("game/voyage/rogue_waves/audio/rogue_wave_roar_loop.wav", rw_loop, meta)

    # =========================================================================
    # ONE-SHOT / BURST SOUNDS (NEVER LOOPED — CRISP ATTACK & NATURAL DECAY)
    # =========================================================================

    # -------------------------------------------------------------------------
    # 11. Station Harbour Warning Buoy Bell — 554655 (CC0-1.0)
    # -------------------------------------------------------------------------
    low_bell = load_raw_mono("554655__hmtsccsound__bec-low-bell-solo.wav")
    harbour_bell = highpass(slice_sec(low_bell, 0.41, 6.90), 45.0)
    harbour_bell = cosine_fade(harbour_bell, in_s=0.006, out_s=1.65)
    harbour_bell = calibrate_level(harbour_bell, peak_ceiling_db=-6.5)
    emit_oneshot("world/soundscape/bell.wav", harbour_bell)

    # -------------------------------------------------------------------------
    # 12. Route Channel Buoy Bell — 370507 (CC-BY-3.0)
    # -------------------------------------------------------------------------
    route_bell_src = load_raw_mono("370507__craigmaloney__bell.wav")
    route_bell = highpass(slice_sec(route_bell_src, 0.055, 3.65), 80.0)
    route_bell = cosine_fade(route_bell, in_s=0.004, out_s=0.85)
    route_bell = calibrate_level(route_bell, peak_ceiling_db=-5.0)
    emit_oneshot("game/voyage/buoys/audio/bell_strike.wav", route_bell)

    # -------------------------------------------------------------------------
    # 13. Shoal Hazard Fog Bell — 76405 (CC0-1.0)
    # -------------------------------------------------------------------------
    shoal_bell_src = load_raw_mono("76405__dsp9000__old-church-bell.wav")
    shoal_bell = highpass(slice_sec(shoal_bell_src, 0.0, 4.15), 55.0)
    shoal_bell = cosine_fade(shoal_bell, in_s=0.004, out_s=0.75)
    shoal_bell = calibrate_level(shoal_bell, peak_ceiling_db=-6.0)
    emit_oneshot("world/voyage/obstacles/audio/shoal_bell.wav", shoal_bell)

    # -------------------------------------------------------------------------
    # 14. Workboat Launch Horn Direct + Reflected (0.56s exact single short blast) — 346108 (CC0-1.0)
    # -------------------------------------------------------------------------
    horn_src = highpass(load_raw_mono("346108__pearcewilsonking__boat-horn.wav"), 65.0)
    # Splice real attack/body [0.460, 0.875] (0.415s) into real valve release [3.040, 3.245] (0.205s)
    # with a 60 ms phase-matched crossfade -> exact 0.560s (fits LaunchDeckDevicesTest 0.40..0.60s!).
    h_head = slice_sec(horn_src, 0.460, 0.875)
    h_tail = slice_sec(horn_src, 3.040, 3.245)
    h_ov = int(0.060 * SAMPLE_RATE)
    t_hov = np.linspace(0.0, 1.0, h_ov, endpoint=False)
    horn_direct = np.concatenate([
        h_head[:-h_ov],
        h_head[-h_ov:] * np.cos(0.5 * math.pi * t_hov) + h_tail[:h_ov] * np.sin(0.5 * math.pi * t_hov),
        h_tail[h_ov:],
    ])
    exact_horn_samples = int(round(0.560 * SAMPLE_RATE))
    horn_direct = horn_direct[:exact_horn_samples]
    horn_direct = cosine_fade(horn_direct, in_s=0.014, out_s=0.140)
    horn_direct = calibrate_level(horn_direct, peak_ceiling_db=-4.5)
    emit_oneshot("game/voyage/instruments/deck_devices/audio/launch_horn_direct.wav", horn_direct)

    # Matched coastal cliff reflection: 630 Hz LPF matching LaunchHornTone.EchoCutoff + softer attack.
    horn_refl = lowpass(horn_direct, 630.0, order=2)
    horn_refl = cosine_fade(horn_refl, in_s=0.025, out_s=0.150)
    horn_refl = calibrate_level(horn_refl, peak_ceiling_db=-6.5)
    emit_oneshot("game/voyage/instruments/deck_devices/audio/launch_horn_reflected.wav", horn_refl)

    # -------------------------------------------------------------------------
    # 15. Route Whistling/Horn Buoy Variant 1 — 340140 (CC0-1.0)
    # -------------------------------------------------------------------------
    warm_horn = highpass(load_raw_mono("340140__terry93d__warm-horn-fs2.wav"), 45.0)
    buoy_horn_1 = slice_sec(warm_horn, 0.25, 2.35)
    # Wave-compression swell envelope: smooth rise, resonant groan, slow pressure fall-off.
    buoy_horn_1 = cosine_fade(buoy_horn_1, in_s=0.28, out_s=0.88)
    buoy_horn_1 = calibrate_level(buoy_horn_1, target_rms_db=-14.0, peak_ceiling_db=-4.5)
    emit_oneshot("game/voyage/buoys/audio/air_horn.wav", buoy_horn_1)

    # -------------------------------------------------------------------------
    # 16. Route Whistling/Horn Buoy Variant 2 — 441223 blast 3 (CC0-1.0)
    # -------------------------------------------------------------------------
    ship_horn = highpass(load_raw_mono("441223__devy32__boat-horn.aiff"), 55.0)
    buoy_horn_2 = slice_sec(ship_horn, 16.45, 19.65)
    buoy_horn_2 = cosine_fade(buoy_horn_2, in_s=0.12, out_s=0.80)
    buoy_horn_2 = calibrate_level(buoy_horn_2, target_rms_db=-14.5, peak_ceiling_db=-4.5)
    emit_oneshot("game/voyage/buoys/audio/air_horn_deep.wav", buoy_horn_2)

    # -------------------------------------------------------------------------
    # 17. Route Buoy Mooring Chain Tension Clank — 61685 (CC-BY-4.0)
    # -------------------------------------------------------------------------
    chain_shot = lowpass(highpass(slice_sec(chain_full, 3.82, 5.22), 55.0), 9500.0)
    chain_shot = cosine_fade(chain_shot, in_s=0.010, out_s=0.26)
    chain_shot = calibrate_level(chain_shot, peak_ceiling_db=-5.0)
    emit_oneshot("game/voyage/buoys/audio/chain_load.wav", chain_shot)

    # -------------------------------------------------------------------------
    # 18. Active Lighthouse 4-Hour Diaphone Foghorn (Direct + Coastal Spatial Echo) — 882934 + 340140 (CC0-1.0)
    # -------------------------------------------------------------------------
    # Full twin-blast lighthouse watch signal (0.00-10.80 s) with full-range 28-6000 Hz brass bite and 49 Hz G1 sub body.
    foghorn_src = load_raw_mono("882934__qvantor__foghorn.wav")
    foghorn_core = lowpass(highpass(slice_sec(foghorn_src, 0.00, 10.80), 28.0), 6000.0)
    # Reinforce sustained blast warmth with 340140 pitched +1.0 st (F#2 -> G2 = 98 Hz, exact 2nd harmonic of 882934's 49 Hz).
    warm_g2 = load_raw_mono("340140__terry93d__warm-horn-fs2.wav", pitch_semitones=1.0)
    warm_body = lowpass(highpass(slice_sec(warm_g2, 0.25, 2.75), 42.0), 420.0)
    warm_body = cosine_fade(warm_body, in_s=0.22, out_s=0.55)
    warm_body = calibrate_level(warm_body, target_rms_db=-16.0, peak_ceiling_db=-7.0)
    fg_reinf = np.zeros_like(foghorn_core)
    for start_s in (0.18, 4.18):
        pos = int(round(start_s * SAMPLE_RATE))
        span = min(len(warm_body), len(fg_reinf) - pos)
        if span > 0:
            fg_reinf[pos : pos + span] += warm_body[:span]
    foghorn_direct = cosine_fade(foghorn_core + 0.24 * fg_reinf, in_s=0.025, out_s=1.80)
    foghorn_direct = calibrate_level(foghorn_direct, target_rms_db=-13.5, peak_ceiling_db=-2.5)
    emit_oneshot("world/soundscape/foghorn.wav", foghorn_direct)

    # Spatial coastal cliff & open-sea reverberant tail stem (played on offset 3D azimuths after wavefront arrival).
    # Air-absorption low-pass (780 Hz) + multi-tap headland reflections + wet SoX maritime cavern reverb.
    echo_dry = lowpass(highpass(foghorn_direct, 38.0), 780.0, order=2)
    echo_wet = apply_coastal_reverb(echo_dry, pad_s=2.40)
    # Layer distinct distant cliff slapback taps with alternating polarity for natural oceanic dispersion
    echo_buf = np.zeros(int(round(12.40 * SAMPLE_RATE)), dtype=np.float64)
    wet_len = min(len(echo_wet), len(echo_buf))
    echo_buf[:wet_len] += 0.72 * echo_wet[:wet_len]
    for delay_s, gain, cutoff in (
        (0.18, 0.42, 680.0),
        (0.56, -0.32, 540.0),
        (1.08, 0.24, 420.0),
        (1.72, -0.17, 340.0),
    ):
        tap = lowpass(echo_dry, cutoff, order=2) * gain
        off = int(round(delay_s * SAMPLE_RATE))
        span = min(len(tap), len(echo_buf) - off)
        if span > 0:
            echo_buf[off : off + span] += tap[:span]
    foghorn_echo = cosine_fade(highpass(echo_buf, 36.0), in_s=0.14, out_s=2.40)
    foghorn_echo = calibrate_level(foghorn_echo, target_rms_db=-16.5, peak_ceiling_db=-4.5)
    emit_oneshot("world/soundscape/foghorn_echo.wav", foghorn_echo)

    # -------------------------------------------------------------------------
    # 19. Storm Thunder Close Crack + Roll Variants (OGG) — 121946 (CC-BY-3.0)
    # -------------------------------------------------------------------------
    thunder_src = load_raw_mono("121946__hantorio__thunder_close_boem.wav")
    crack = highpass(slice_sec(thunder_src, 0.88, 2.10), 165.0)
    crack = cosine_fade(crack, in_s=0.004, out_s=0.34)
    crack = calibrate_level(crack, peak_ceiling_db=-2.5)
    emit_oneshot("world/soundscape/thunder/crack_close.ogg", crack, ogg=True)

    # Cut cleanly at 11.40s (well before distant bird chirps starting ~12.5s) with 2.0s smooth tail fade.
    roll = highpass(slice_sec(thunder_src, 0.86, 11.40), 28.0)
    roll = cosine_fade(roll, in_s=0.012, out_s=2.00)
    roll = calibrate_level(roll, peak_ceiling_db=-2.5)
    emit_oneshot("world/soundscape/thunder/roll_close_boem.ogg", roll, ogg=True)

    # -------------------------------------------------------------------------
    # 20. Workboat Bow Slam Water Impact — 207755 dry sculpted 0.54s hull thud (CC-BY-4.0)
    # -------------------------------------------------------------------------
    boom = load_raw_mono("207755__hykenfreak__movie-trailer-boom.wav")
    hull_thud = lowpass(highpass(slice_sec(boom, 0.025, 0.565), 32.0), 260.0, order=3)
    t_thud = np.arange(len(hull_thud)) / SAMPLE_RATE
    # Steep physical hull-on-water damping eliminates cinematic trailer boom tail completely.
    hull_thud *= np.exp(-6.0 * t_thud)
    # Pair with subtle crisp spray burst so bow impact feels wet and nautical.
    spray_rng = np.random.default_rng(91219)
    spray = bandpass(spray_rng.standard_normal(len(hull_thud)), 320.0, 2800.0, order=2)
    spray *= np.exp(-8.5 * t_thud) * 0.22 * (float(np.max(np.abs(hull_thud))) / (float(np.max(np.abs(spray))) + 1e-9))
    bow_impact = cosine_fade(hull_thud + spray, in_s=0.006, out_s=0.14)
    bow_impact = calibrate_level(bow_impact, peak_ceiling_db=-5.0)
    emit_oneshot("game/voyage/boat/audio/bow_impact.wav", bow_impact)

    # -------------------------------------------------------------------------
    # 21. Blowhole Compressed-Air Vent Warning — 812600 sculpted air-surge burst (CC0-1.0)
    # -------------------------------------------------------------------------
    vent_surge = lowpass(highpass(slice_sec(vent, 0.20, 2.05), 30.0), 1900.0, order=3)
    t_vs = np.arange(len(vent_surge)) / SAMPLE_RATE
    # Smooth pressurized-air swell envelope (rise 0.45s -> crest -> 0.85s release)
    dur_vs = len(vent_surge) / SAMPLE_RATE
    env_vs = np.sin(math.pi * np.clip(t_vs / dur_vs, 0.0, 1.0)) ** 1.35
    vent_shot = cosine_fade(vent_surge * env_vs, in_s=0.08, out_s=0.45)
    vent_shot = calibrate_level(vent_shot, target_rms_db=-17.0, peak_ceiling_db=-5.5)
    emit_oneshot("world/voyage/obstacles/audio/vent_warning.wav", vent_shot)

    # -------------------------------------------------------------------------
    # 22. Drift Canister & Climate Instrument Metallic Ring — 858147 tightened steel clink (CC0-1.0)
    # -------------------------------------------------------------------------
    tbell = load_raw_mono("858147__bassimat__tubular-bell-bb4.wav", pitch_semitones=3.0)
    canister = highpass(slice_sec(tbell, 0.0, 0.92), 280.0)
    t_can = np.arange(len(canister)) / SAMPLE_RATE
    canister *= np.exp(-3.4 * t_can)
    canister = cosine_fade(canister, in_s=0.003, out_s=0.22)
    canister = calibrate_level(canister, peak_ceiling_db=-6.5)
    emit_oneshot("game/voyage/offshore/audio/canister_ring.wav", canister)

    print("\n".join(report))


if __name__ == "__main__":
    audit = Path(os.environ["WATCHER_AUDIO_AUDIT_DIR"]) if "WATCHER_AUDIO_AUDIT_DIR" in os.environ else None
    build_all(audit_dir=audit)
