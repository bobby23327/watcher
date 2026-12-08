"""Mastering pipeline for Leviathan 8-slot audio pack & sound2 environmental upgrades.

Produces:
- 8 plug-and-play Leviathan slots in ``game/voyage/leviathan/audio/`` (48 kHz mono 16-bit PCM WAV,
  with RIFF ``smpl`` loop metadata + Godot ``edit/loop_mode=2`` on the 2 ``*_loop.wav`` stems and
  ``edit/loop_mode=0`` on the 6 one-shot cues), calibrated to ``VoyageLeviathanAudio`` loudness specs.
- Environmental upgrades on ``main`` from ``assets_raw/sound2/`` and verified CC0/PD sources:
  real coastal gull calls, real hydrophone underwater bed, real coastal surf bed, extra deep distant
  storm thunder roll, and real offshore ambient whale blow/call.
"""

from __future__ import annotations

import math
import subprocess
import tempfile
from pathlib import Path

import numpy as np
from scipy.signal import butter, sosfiltfilt

from process_raw_sounds import (
    REPO_ROOT,
    SAMPLE_RATE,
    _require_sox,
    apply_coastal_reverb,
    apply_varispeed,
    bandpass,
    calibrate_level,
    cosine_fade,
    ensure_wav_import_loop_mode,
    highpass,
    lowpass,
    make_seamless_loop,
    read_wav_float,
    slice_sec,
    write_ogg_vorbis,
    write_pcm16_wav,
)

RAW2_DIR = REPO_ROOT / "assets_raw" / "sound2"
WEB_DIR = RAW2_DIR / "web_cc0"


def load_audio_mono(path: Path, pitch_semitones: float = 0.0) -> np.ndarray:
    """Decode any audio file via SoX to 48 kHz mono float64 with optional VHQ pitch shift."""
    if not path.is_file():
        raise FileNotFoundError(f"Missing audio source: {path}")
    sox = _require_sox()
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tf:
        tmp = Path(tf.name)
    try:
        cmd = [str(sox), str(path), "-c", "1", "-b", "32", "-e", "floating-point", str(tmp)]
        if abs(pitch_semitones) > 1e-4:
            ratio = 2.0 ** (pitch_semitones / 12.0)
            cmd.extend(["speed", f"{ratio:.6f}"])
        cmd.extend(["rate", "-v", str(SAMPLE_RATE)])
        subprocess.run(cmd, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
        return read_wav_float(tmp)
    finally:
        if tmp.exists():
            tmp.unlink()


def place(buf: np.ndarray, clip: np.ndarray, start_s: float, gain: float = 1.0) -> None:
    """Mix ``clip`` into ``buf`` starting at ``start_s`` seconds."""
    off = int(round(start_s * SAMPLE_RATE))
    if off >= len(buf) or off + len(clip) <= 0:
        return
    src_a = max(0, -off)
    dst_a = max(0, off)
    span = min(len(clip) - src_a, len(buf) - dst_a)
    if span > 0:
        buf[dst_a : dst_a + span] += clip[src_a : src_a + span] * gain


def tile_to(x: np.ndarray, n: int) -> np.ndarray:
    reps = int(math.ceil(n / max(1, len(x)))) + 1
    return np.tile(x, reps)[:n]


def build_all() -> None:
    report: list[str] = []

    def emit_loop(rel: str, y: np.ndarray, meta: dict[str, float]) -> None:
        out = REPO_ROOT / rel
        stats = write_pcm16_wav(out, y, loop=True)
        ensure_wav_import_loop_mode(out, loop=True)
        report.append(
            f"[LOOP] {rel:56s} | {stats['duration_s']:5.2f}s | pk {stats['peak_db']:5.1f}dB rms {stats['rms_db']:5.1f}dB "
            f"| jump={meta['seam_jump_db']:5.1f}dB step={meta['rms_step_db']:4.2f}dB"
        )

    def emit_shot(rel: str, y: np.ndarray, ogg: bool = False) -> None:
        out = REPO_ROOT / rel
        if ogg:
            stats = write_ogg_vorbis(out, y)
        else:
            stats = write_pcm16_wav(out, y, loop=False)
            ensure_wav_import_loop_mode(out, loop=False)
        report.append(
            f"[SHOT] {rel:56s} | {stats['duration_s']:5.2f}s | pk {stats['peak_db']:5.1f}dB rms {stats['rms_db']:5.1f}dB"
        )

    # Preload shared source material cleanly
    seaside_full = load_audio_mono(RAW2_DIR / "400632__inspectorj__ambience-seaside-waves-close-a.wav")
    seaside_low = load_audio_mono(RAW2_DIR / "400632__inspectorj__ambience-seaside-waves-close-a.wav", pitch_semitones=-4.0)
    river_full = load_audio_mono(RAW2_DIR / "469009__innorecords__relaxing-mountains-rivers-streams-running-water.wav")
    bombing_full = load_audio_mono(RAW2_DIR / "342136__filo_rossi__distant-bombing.wav")
    bass_boom = load_audio_mono(RAW2_DIR / "160688__cosmicembers__cinematic-bass-boom.wav")
    horror_drone = load_audio_mono(RAW2_DIR / "277193__thedweebman__horror-background-sound-or-music.wav")
    rock_heavy = load_audio_mono(REPO_ROOT / "world/soundscape/shore/recordings/rock_heavy.wav")
    rock_heavy_deep = load_audio_mono(REPO_ROOT / "world/soundscape/shore/recordings/rock_heavy.wav", pitch_semitones=-3.5)
    rock_light_deep = load_audio_mono(REPO_ROOT / "world/soundscape/shore/recordings/rock_light.wav", pitch_semitones=-2.5)
    uw_waves = load_audio_mono(WEB_DIR / "fs_705058_underwater_waves_bubbles.ogg")
    uw_waves_deep = load_audio_mono(WEB_DIR / "fs_705058_underwater_waves_bubbles.ogg", pitch_semitones=-3.0)
    uw_bubbles = load_audio_mono(WEB_DIR / "fs_852478_underwater_bubble_flow.ogg")
    big_splash_mid = load_audio_mono(WEB_DIR / "fs_442773_big_water_splash.ogg", pitch_semitones=-3.5)
    big_splash_huge = load_audio_mono(WEB_DIR / "fs_442773_big_water_splash.ogg", pitch_semitones=-7.5)
    plunge_deep = load_audio_mono(WEB_DIR / "fs_547521_deep_plunge_splash.ogg", pitch_semitones=-2.0)
    water_dump = load_audio_mono(WEB_DIR / "fs_415670_heavy_water_dump.ogg", pitch_semitones=-2.5)
    slap_splash = load_audio_mono(WEB_DIR / "fs_807962_splash_1b.ogg", pitch_semitones=-4.5)
    steam_hiss = load_audio_mono(WEB_DIR / "fs_438640_steam_hiss.ogg")
    steam_deep = load_audio_mono(WEB_DIR / "fs_438640_steam_hiss.ogg", pitch_semitones=-8.5)
    vent_air = load_audio_mono(REPO_ROOT / "assets_raw/sounds/812600__modusmogulus__rooftop-vent-fan-seamless-loop.wav", pitch_semitones=-5.0)
    sperm_clicks = load_audio_mono(WEB_DIR / "noaa_sperm_whale_slow_clicks.ogg")

    # =========================================================================
    # PART A: 8 PLUG-AND-PLAY LEVIATHAN SLOTS (game/voyage/leviathan/audio/)
    # =========================================================================

    # -------------------------------------------------------------------------
    # L1. leviathan_splashdown_impact.wav (ONE-SHOT, 4.80 s — CORE 40-ton sea slam)
    # -------------------------------------------------------------------------
    n_sd = int(round(4.80 * SAMPLE_RATE))
    t_sd = np.arange(n_sd) / SAMPLE_RATE
    sd = np.zeros(n_sd, dtype=np.float64)

    # Layer 1: Crisp wide surface slap-crack at t=0.00 (immediate physical water impact)
    sd_crack = cosine_fade(highpass(big_splash_mid[: int(2.0 * SAMPLE_RATE)], 85.0), in_s=0.004, out_s=0.45)
    sd_crack = calibrate_level(sd_crack, peak_ceiling_db=-4.0)
    place(sd, sd_crack, 0.00, 0.72)

    # Layer 2: Colossal 40-ton sub-surface thunder shockwave (160688 tight sub + 342136 heavy boom)
    sub_hit = lowpass(highpass(bass_boom[: int(2.6 * SAMPLE_RATE)], 26.0), 160.0, order=3)
    sub_hit *= np.exp(-1.55 * (np.arange(len(sub_hit)) / SAMPLE_RATE))
    sub_hit = cosine_fade(calibrate_level(sub_hit, peak_ceiling_db=-3.5), in_s=0.006, out_s=0.55)
    place(sd, sub_hit, 0.015, 0.92)

    bomb_hit = lowpass(highpass(slice_sec(bombing_full, 4.72, 7.60), 28.0), 240.0, order=3)
    bomb_hit = cosine_fade(calibrate_level(bomb_hit, peak_ceiling_db=-4.5), in_s=0.02, out_s=0.85)
    place(sd, bomb_hit, 0.03, 0.65)

    # Layer 3: Towering erupting water column (rock_heavy pitched down + huge deep splash)
    col_a = cosine_fade(highpass(rock_heavy_deep, 42.0), in_s=0.025, out_s=0.65)
    col_a = calibrate_level(col_a, target_rms_db=-14.0, peak_ceiling_db=-4.5)
    place(sd, col_a, 0.04, 0.85)

    col_b = cosine_fade(highpass(big_splash_huge, 40.0), in_s=0.02, out_s=0.60)
    col_b = calibrate_level(col_b, target_rms_db=-14.5, peak_ceiling_db=-5.0)
    place(sd, col_b, 0.08, 0.78)

    # Layer 4: Massive falling water curtain & expanding whitewater washout (0.75-4.80 s)
    curtain_dump = cosine_fade(highpass(slice_sec(water_dump, 0.15, 3.60), 140.0), in_s=0.22, out_s=1.20)
    curtain_dump = calibrate_level(curtain_dump, target_rms_db=-17.0, peak_ceiling_db=-6.5)
    place(sd, curtain_dump, 0.72, 0.62)

    curtain_wave = cosine_fade(highpass(slice_sec(seaside_full, 69.8, 73.9), 70.0), in_s=0.40, out_s=1.55)
    curtain_wave = calibrate_level(curtain_wave, target_rms_db=-17.5, peak_ceiling_db=-7.0)
    place(sd, curtain_wave, 0.70, 0.58)

    sd = cosine_fade(highpass(sd, 26.0), in_s=0.005, out_s=1.45)
    sd = calibrate_level(sd, target_rms_db=-15.5, peak_ceiling_db=-4.2)
    emit_shot("game/voyage/leviathan/audio/leviathan_splashdown_impact.wav", sd)

    # -------------------------------------------------------------------------
    # L2. leviathan_breach_erupt.wav (ONE-SHOT, 3.40 s — tearing out of sea + torrents pouring off back)
    # -------------------------------------------------------------------------
    n_br = int(round(3.40 * SAMPLE_RATE))
    br = np.zeros(n_br, dtype=np.float64)

    # Rising surface-rupture suction burst (0.00-0.25 s) into explosive breach tear
    rupture_surge = slice_sec(plunge_deep, 0.05, 0.55)[::-1]  # reversed plunge gives instant upward tear!
    rupture_surge = cosine_fade(lowpass(highpass(rupture_surge, 40.0), 1600.0), in_s=0.08, out_s=0.08)
    rupture_surge = calibrate_level(rupture_surge, peak_ceiling_db=-6.0)
    place(br, rupture_surge, 0.00, 0.55)

    # Explosive upward breach burst (0.04-2.10 s)
    br_splash = cosine_fade(highpass(big_splash_mid, 65.0), in_s=0.012, out_s=0.55)
    br_splash = calibrate_level(br_splash, target_rms_db=-15.0, peak_ceiling_db=-4.5)
    place(br, br_splash, 0.04, 0.88)

    br_crash = cosine_fade(highpass(rock_heavy, 55.0), in_s=0.025, out_s=0.70)
    br_crash = calibrate_level(br_crash, target_rms_db=-16.0, peak_ceiling_db=-5.0)
    place(br, br_crash, 0.06, 0.72)

    # Deep wet cavitation mass lift (lighter than splashdown so splashdown remains heaviest)
    br_body = lowpass(highpass(slice_sec(bombing_full, 1.68, 3.15), 32.0), 210.0, order=3)
    br_body = cosine_fade(calibrate_level(br_body, peak_ceiling_db=-5.5), in_s=0.02, out_s=0.50)
    place(br, br_body, 0.05, 0.58)

    # Thick torrents of water cascading off 40-ton back (0.35-3.40 s)
    torrent_a = cosine_fade(bandpass(slice_sec(river_full, 22.0, 25.0), 160.0, 5600.0, order=2), in_s=0.30, out_s=1.10)
    torrent_a = calibrate_level(torrent_a, target_rms_db=-17.5, peak_ceiling_db=-7.0)
    place(br, torrent_a, 0.36, 0.75)

    torrent_b = cosine_fade(highpass(slice_sec(water_dump, 0.25, 3.10), 130.0), in_s=0.20, out_s=0.95)
    torrent_b = calibrate_level(torrent_b, target_rms_db=-18.0, peak_ceiling_db=-7.5)
    place(br, torrent_b, 0.45, 0.65)

    br = cosine_fade(highpass(br, 30.0), in_s=0.015, out_s=1.05)
    br = calibrate_level(br, target_rms_db=-17.5, peak_ceiling_db=-4.5)
    emit_shot("game/voyage/leviathan/audio/leviathan_breach_erupt.wav", br)

    # -------------------------------------------------------------------------
    # L3. leviathan_pre_breach_boil.wav (ONE-SHOT, 2.45 s — accelerating upward surge & surface boil)
    # -------------------------------------------------------------------------
    n_pb = int(round(2.45 * SAMPLE_RATE))
    t_pb = np.arange(n_pb) / SAMPLE_RATE
    prog = t_pb / 2.45

    # Accelerating underwater surge (real felix.blume hydrophone waves varisped 0.82x -> 1.24x)
    uw_src = lowpass(highpass(slice_sec(uw_waves, 2.0, 12.0), 30.0), 1400.0)
    surge_speed = 0.82 + 0.42 * (prog**1.4)
    pb_surge = apply_varispeed(uw_src, surge_speed)
    pb_surge = calibrate_level(pb_surge, target_rms_db=-18.0, peak_ceiling_db=-7.0)

    # Escalating bubbling boil (KolbyRFX underwater bubble flow + rising broadband boil)
    bub_raw = highpass(slice_sec(uw_bubbles, 12.0, 15.0), 90.0)
    bub_speed = 0.85 + 0.38 * (prog**1.2)
    pb_bub_lo = lowpass(apply_varispeed(bub_raw, bub_speed), 750.0, order=2)
    pb_bub_hi = bandpass(apply_varispeed(bub_raw, bub_speed), 750.0, 3800.0, order=2)
    pb_bub = pb_bub_lo + (0.20 + 0.95 * (prog**1.8)) * pb_bub_hi
    pb_bub = calibrate_level(pb_bub, target_rms_db=-18.5, peak_ceiling_db=-7.0)

    # Rising surface suction & whitewater churn right before breach (1.1-2.45 s)
    boil_foam = bandpass(slice_sec(river_full, 45.0, 47.45), 260.0, 4800.0, order=2)
    boil_foam = calibrate_level(boil_foam, target_rms_db=-20.0, peak_ceiling_db=-8.0)

    # Dark sub-pressure swell climbing from below
    sub_swell = lowpass(highpass(slice_sec(horror_drone, 38.0, 40.45), 28.0), 130.0, order=3)
    sub_swell = calibrate_level(sub_swell, target_rms_db=-19.0, peak_ceiling_db=-8.0)

    # Smooth accelerating crescendo peaking at ~2.15 s then cleanly tapering out at 2.45 s
    rise_env = (0.18 + 0.82 * (np.sin(0.5 * math.pi * np.clip(t_pb / 2.15, 0.0, 1.0)) ** 1.35))
    foam_env = np.clip((t_pb - 0.85) / 1.25, 0.0, 1.0) ** 1.5
    pb = (0.72 * pb_surge + 0.62 * pb_bub + 0.48 * sub_swell) * rise_env + 0.58 * boil_foam * foam_env
    pb = cosine_fade(highpass(pb, 28.0), in_s=0.14, out_s=0.28)
    pb = calibrate_level(pb, target_rms_db=-21.5, peak_ceiling_db=-5.5)
    emit_shot("game/voyage/leviathan/audio/leviathan_pre_breach_boil.wav", pb)

    # -------------------------------------------------------------------------
    # L4. leviathan_ring_wave_roar_loop.wav (SEAMLESS LOOP, ~6.4 s — 360° giant wave wall roar)
    # -------------------------------------------------------------------------
    # Heavy close breaking surf core + pitched-down giant wave wall body + foaming crest rush
    rw_hi = lowpass(highpass(slice_sec(seaside_full, 58.0, 65.4), 75.0), 5400.0)
    rw_hi = calibrate_level(rw_hi, target_rms_db=-18.0, peak_ceiling_db=-7.0)

    rw_wall = lowpass(highpass(slice_sec(seaside_low, 95.0, 102.4), 30.0), 460.0, order=3)
    rw_wall = calibrate_level(rw_wall, target_rms_db=-17.5, peak_ceiling_db=-7.0)

    rw_foam = bandpass(slice_sec(river_full, 70.0, 77.4), 520.0, 6200.0, order=2)
    rw_foam = calibrate_level(rw_foam, target_rms_db=-23.5, peak_ceiling_db=-12.0)

    rw_sub = lowpass(highpass(slice_sec(uw_waves_deep, 4.0, 11.4), 28.0), 150.0, order=3)
    rw_sub = calibrate_level(rw_sub, target_rms_db=-21.0, peak_ceiling_db=-10.0)

    n_rw = min(len(rw_hi), len(rw_wall), len(rw_foam), len(rw_sub))
    rw_mix = 0.65 * rw_hi[:n_rw] + 0.78 * rw_wall[:n_rw] + 0.42 * rw_foam[:n_rw] + 0.45 * rw_sub[:n_rw]
    rw_loop, meta_rw = make_seamless_loop(rw_mix, xfade_s=0.95, phase_lock=False)
    rw_loop = calibrate_level(rw_loop, target_rms_db=-20.5, peak_ceiling_db=-5.8)
    emit_loop("game/voyage/leviathan/audio/leviathan_ring_wave_roar_loop.wav", rw_loop, meta_rw)

    # -------------------------------------------------------------------------
    # L5. leviathan_submerge_rumble_loop.wav (SEAMLESS LOOP, ~6.8 s — deep hull-shaking abyssal pressure)
    # -------------------------------------------------------------------------
    sr_dur = 7.75
    n_sr = int(round(sr_dur * SAMPLE_RATE))

    # Abyssal low-end pressure tremor (277193 strictly sub-115 Hz so zero musical pitch!)
    abyss_sub = lowpass(highpass(slice_sec(horror_drone, 42.0, 42.0 + sr_dur), 26.0), 115.0, order=4)
    abyss_sub = calibrate_level(abyss_sub, target_rms_db=-20.0, peak_ceiling_db=-9.0)

    # Real hydrophone underwater motion (felix.blume pitched -3 st, murky 34-620 Hz)
    hydro_body = lowpass(highpass(slice_sec(uw_waves_deep, 5.0, 5.0 + sr_dur), 34.0), 620.0, order=3)
    hydro_body = calibrate_level(hydro_body, target_rms_db=-22.0, peak_ceiling_db=-10.0)

    # Subtle hydrodynamic tail-stroke pressure undulation (2 colossal slow strokes per loop cycle!)
    sr_raw = 0.78 * abyss_sub[:n_sr] + 0.62 * hydro_body[:n_sr]
    sr_loop, meta_sr = make_seamless_loop(sr_raw, xfade_s=0.95, phase_lock=False)
    # Apply exact integer-cycle slow tail-stroke modulation AFTER looping so seam remains 100% continuous!
    t_srl = np.arange(len(sr_loop)) / SAMPLE_RATE
    loop_sec = len(sr_loop) / SAMPLE_RATE
    tail_pulse = 0.80 + 0.20 * np.cos(2.0 * math.pi * 2.0 * t_srl / loop_sec)
    sr_loop = calibrate_level(sr_loop * tail_pulse, target_rms_db=-24.5, peak_ceiling_db=-6.5)
    emit_loop("game/voyage/leviathan/audio/leviathan_submerge_rumble_loop.wav", sr_loop, meta_sr)

    # -------------------------------------------------------------------------
    # L6. leviathan_tail_slap.wav (ONE-SHOT, 2.10 s — crisp broad fluke slap on water + flying spray)
    # -------------------------------------------------------------------------
    n_ts = int(round(2.10 * SAMPLE_RATE))
    ts = np.zeros(n_ts, dtype=np.float64)

    # Broad sharp surface smack (Logicogonist splash 1b pitched -4.5 st + qubodup crisp attack)
    ts_smack = cosine_fade(highpass(slap_splash[: int(1.95 * SAMPLE_RATE)], 65.0), in_s=0.003, out_s=0.45)
    ts_smack = calibrate_level(ts_smack, peak_ceiling_db=-4.0)
    place(ts, ts_smack, 0.00, 0.90)

    ts_snap = cosine_fade(bandpass(big_splash_mid[: int(1.20 * SAMPLE_RATE)], 140.0, 6800.0, order=2), in_s=0.003, out_s=0.35)
    ts_snap = calibrate_level(ts_snap, peak_ceiling_db=-4.5)
    place(ts, ts_snap, 0.004, 0.62)

    # Tight damped low-mid fluke chest thump (short 0.28 s decay — crisp, NOT booming like splashdown)
    ts_thump = lowpass(highpass(bass_boom[: int(0.45 * SAMPLE_RATE)], 42.0), 190.0, order=3)
    ts_thump *= np.exp(-9.5 * (np.arange(len(ts_thump)) / SAMPLE_RATE))
    ts_thump = cosine_fade(calibrate_level(ts_thump, peak_ceiling_db=-4.5), in_s=0.003, out_s=0.10)
    place(ts, ts_thump, 0.002, 0.72)

    # Sharp flying water-spray tail (rock_light deep)
    ts_spray = cosine_fade(highpass(rock_light_deep, 180.0), in_s=0.03, out_s=0.45)
    ts_spray = calibrate_level(ts_spray, target_rms_db=-19.0, peak_ceiling_db=-7.0)
    place(ts, ts_spray, 0.08, 0.55)

    ts = cosine_fade(highpass(ts, 36.0), in_s=0.003, out_s=0.42)
    ts = calibrate_level(ts, target_rms_db=-18.5, peak_ceiling_db=-4.5)
    emit_shot("game/voyage/leviathan/audio/leviathan_tail_slap.wav", ts)

    # -------------------------------------------------------------------------
    # L7. leviathan_blow_exhale.wav (ONE-SHOT, 2.05 s — pressurized sperm-whale blowhole mist burst)
    # -------------------------------------------------------------------------
    # Pure non-vocal high-pressure blowhole exhale: wet valve pop -> deep cavernous air-chuff ->
    # varispeed descending pressure blast -> trailing fine cold mist spray (zero vocal honk!).
    n_bl = int(round(2.05 * SAMPLE_RATE))
    t_bl = np.arange(n_bl) / SAMPLE_RATE
    # Natural descending lung-pressure curve (1.16x onset -> 0.84x tail as massive lungs empty)
    blow_speed = 0.84 + 0.34 * np.exp(-t_bl / 0.52)

    # 1. Deep cavernous hollow blowhole air-chuff (craigsmith steam -8.5 st + modusmogulus 812600 air column)
    chuff_a = bandpass(apply_varispeed(slice_sec(steam_deep, 2.0, 7.0), blow_speed), 85.0, 1250.0, order=2)
    chuff_b = bandpass(apply_varispeed(slice_sec(vent_air, 0.4, 3.8), blow_speed), 75.0, 820.0, order=2)
    chuff_env = (1.0 - np.exp(-t_bl / 0.045)) * (0.95 * np.exp(-2.3 * np.maximum(0.0, t_bl - 0.14)) + 0.08 * np.exp(-0.9 * t_bl))
    chuff = calibrate_level((0.72 * calibrate_level(chuff_a, target_rms_db=-18.0) + 0.52 * calibrate_level(chuff_b, target_rms_db=-19.0)) * chuff_env, target_rms_db=-19.5, peak_ceiling_db=-6.0)

    # 2. High-velocity pressurized mist jet (craigsmith CC0 steam hiss varisped)
    jet_src = bandpass(apply_varispeed(slice_sec(steam_hiss, 3.0, 9.0), blow_speed), 480.0, 7200.0, order=2)
    jet_env = (1.0 - np.exp(-t_bl / 0.055)) * (0.92 * np.exp(-2.0 * np.maximum(0.0, t_bl - 0.16)) + 0.14 * np.exp(-0.75 * t_bl))
    jet = calibrate_level(jet_src * jet_env, target_rms_db=-20.5, peak_ceiling_db=-6.5)

    # 3. Wet blowhole surface-break burst at t=0.00 + fine airborne spray fallout
    valve_wet = cosine_fade(bandpass(big_splash_mid[: int(0.42 * SAMPLE_RATE)], 180.0, 3200.0, order=2), in_s=0.006, out_s=0.18)
    valve_wet = calibrate_level(valve_wet, peak_ceiling_db=-7.5)
    spray_mist = cosine_fade(highpass(slice_sec(river_full, 12.0, 14.0), 1600.0), in_s=0.18, out_s=0.85)
    spray_mist = calibrate_level(spray_mist, target_rms_db=-26.0, peak_ceiling_db=-12.0)

    bl = 0.88 * chuff + 0.78 * jet
    place(bl, valve_wet, 0.00, 0.36)
    place(bl, spray_mist, 0.08, 0.45)
    bl = cosine_fade(highpass(bl, 65.0), in_s=0.014, out_s=0.52)
    bl = calibrate_level(bl, target_rms_db=-21.5, peak_ceiling_db=-5.5)
    emit_shot("game/voyage/leviathan/audio/leviathan_blow_exhale.wav", bl)

    # -------------------------------------------------------------------------
    # L8. leviathan_call_distant.wav (ONE-SHOT, 5.20 s — deep sperm whale abyssal groan + metallic clicks)
    # -------------------------------------------------------------------------
    n_cl = int(round(5.20 * SAMPLE_RATE))
    cl = np.zeros(n_cl, dtype=np.float64)

    # Deep menacing abyssal leviathan howl (563690 CC0 pitched -3.5 st, warm underwater LPF)
    howl_deep = load_audio_mono(RAW2_DIR / "563690__jrmythical__long-howl-whale-and-monster.wav", pitch_semitones=-3.5)
    howl_seg = lowpass(highpass(slice_sec(howl_deep, 0.25, 4.85), 36.0), 860.0, order=3)
    howl_seg = cosine_fade(howl_seg, in_s=0.42, out_s=1.25)
    howl_seg = calibrate_level(howl_seg, target_rms_db=-20.5, peak_ceiling_db=-6.0)
    place(cl, howl_seg, 0.45, 0.85)

    # Subtle distant pelagic whale song harmonic shimmer (684188 CC0 pitched -5 st)
    song_deep = load_audio_mono(RAW2_DIR / "684188__muri_kuri__whale-song.wav", pitch_semitones=-5.0)
    song_seg = lowpass(highpass(slice_sec(song_deep, 0.40, 4.60), 75.0), 1100.0, order=2)
    song_seg = cosine_fade(song_seg, in_s=0.55, out_s=1.35)
    song_seg = calibrate_level(song_seg, target_rms_db=-27.0, peak_ceiling_db=-12.0)
    place(cl, song_seg, 0.65, 0.45)

    # Authentic NOAA Public Domain metallic sperm whale echolocation clicks (slow probing sonar clacks!)
    clicks_clean = bandpass(sperm_clicks, 340.0, 5200.0, order=3)
    # Extract crisp 0.28s click bursts from verified peak timestamps and arrange a haunting rhythmic coda
    click_sources = [(0.92, 1.24, 0.10, 0.58), (1.96, 2.30, 0.82, 0.72), (3.76, 4.10, 2.95, 0.62), (5.56, 5.90, 3.72, 0.48)]
    for src_a, src_b, dst_t, g in click_sources:
        ck = cosine_fade(slice_sec(clicks_clean, src_a, src_b), in_s=0.01, out_s=0.08)
        ck = calibrate_level(ck, peak_ceiling_db=-7.5)
        place(cl, ck, dst_t, g)

    # Subtle deep oceanic canyon tail so the call hangs in dark water
    cl_wet = apply_coastal_reverb(lowpass(cl, 700.0, order=2), pad_s=1.2)[:n_cl]
    cl_wet = calibrate_level(cl_wet, target_rms_db=-27.5, peak_ceiling_db=-13.0)
    cl = cosine_fade(highpass(cl + 0.34 * cl_wet, 32.0), in_s=0.06, out_s=1.10)
    cl = calibrate_level(cl, target_rms_db=-22.5, peak_ceiling_db=-5.5)
    emit_shot("game/voyage/leviathan/audio/leviathan_call_distant.wav", cl)

    # =========================================================================
    # PART B: ENVIRONMENTAL UPGRADES ON MAIN (sound2 + verified CC0/PD)
    # =========================================================================

    # -------------------------------------------------------------------------
    # E1. Real Coastal Seagull Calls (3 variants for GullCalls.cs) — 263786 (CC0-1.0)
    # -------------------------------------------------------------------------
    gull_src_a = load_audio_mono(RAW2_DIR / "263786__steaq__seagull-single-call.ogg", pitch_semitones=0.6)
    gull_src_b = load_audio_mono(RAW2_DIR / "263786__steaq__seagull-single-call.ogg", pitch_semitones=-1.4)
    gull_src_c = load_audio_mono(RAW2_DIR / "263786__steaq__seagull-single-call.ogg", pitch_semitones=2.1)

    # Launch: energetic 2-syllable takeoff cry
    g_a = cosine_fade(highpass(gull_src_a, 420.0), in_s=0.008, out_s=0.05)
    g_a2 = cosine_fade(highpass(gull_src_c, 450.0), in_s=0.008, out_s=0.06)
    g_launch = np.zeros(int(round(0.76 * SAMPLE_RATE)), dtype=np.float64)
    place(g_launch, g_a, 0.00, 0.85)
    place(g_launch, g_a2, 0.34, 1.00)
    g_launch = calibrate_level(cosine_fade(g_launch, in_s=0.006, out_s=0.08), peak_ceiling_db=-5.5)
    emit_shot("world/weather/gulls/audio/gull_launch.wav", g_launch)

    # Cruise: mellow gliding cry (slightly warmer LPF for open-sky distance)
    g_cruise = cosine_fade(lowpass(highpass(gull_src_b, 380.0), 5400.0), in_s=0.010, out_s=0.08)
    g_cruise = calibrate_level(g_cruise, peak_ceiling_db=-6.5)
    emit_shot("world/weather/gulls/audio/gull_cruise.wav", g_cruise)

    # Perch: crisp short call
    g_perch = cosine_fade(highpass(gull_src_c[: int(0.30 * SAMPLE_RATE)], 460.0), in_s=0.006, out_s=0.07)
    g_perch = calibrate_level(g_perch, peak_ceiling_db=-6.5)
    emit_shot("world/weather/gulls/audio/gull_perch.wav", g_perch)

    # -------------------------------------------------------------------------
    # E2. Offshore Ambient Whale Blow & Call — craigsmith 438640 + 684188 (CC0-1.0) + 186899 (CC-BY-3.0)
    # -------------------------------------------------------------------------
    # Slightly lighter, breezier pelagic whale blow (distinct pitch & timing from Leviathan blow)
    n_ob = int(round(1.90 * SAMPLE_RATE))
    t_ob = np.arange(n_ob) / SAMPLE_RATE
    ob_speed = 0.96 + 0.30 * np.exp(-t_ob / 0.45)
    ob_chuff = bandpass(apply_varispeed(slice_sec(steam_deep, 9.0, 14.0), ob_speed), 110.0, 1450.0, order=2)
    ob_jet = bandpass(apply_varispeed(slice_sec(steam_hiss, 12.0, 17.0), ob_speed), 520.0, 6800.0, order=2)
    ob_env = (1.0 - np.exp(-t_ob / 0.05)) * (0.92 * np.exp(-2.5 * np.maximum(0.0, t_ob - 0.12)) + 0.10 * np.exp(-0.85 * t_ob))
    off_blow = (0.76 * calibrate_level(ob_chuff, target_rms_db=-19.0) + 0.72 * calibrate_level(ob_jet, target_rms_db=-20.0)) * ob_env
    place(off_blow, spray_mist[: int(1.65 * SAMPLE_RATE)], 0.08, 0.35)
    off_blow = calibrate_level(cosine_fade(highpass(off_blow, 75.0), in_s=0.016, out_s=0.48), target_rms_db=-21.0, peak_ceiling_db=-5.5)
    emit_shot("game/voyage/offshore/audio/whale_blow.wav", off_blow)

    # Pelagic ambient whale call (warm majestic song from 684188 CC0 + 186899 CC-BY-3.0)
    song_pelagic = load_audio_mono(RAW2_DIR / "684188__muri_kuri__whale-song.wav", pitch_semitones=-2.0)
    cry_pelagic = load_audio_mono(RAW2_DIR / "186899__adrian_gomar__whale.wav", pitch_semitones=-2.5)
    n_oc = int(round(4.80 * SAMPLE_RATE))
    oc = np.zeros(n_oc, dtype=np.float64)
    oc_a = cosine_fade(lowpass(highpass(slice_sec(song_pelagic, 0.30, 4.90), 55.0), 1400.0), in_s=0.40, out_s=1.20)
    oc_a = calibrate_level(oc_a, target_rms_db=-19.0, peak_ceiling_db=-6.0)
    oc_b = cosine_fade(lowpass(highpass(slice_sec(cry_pelagic, 0.80, 4.80), 48.0), 950.0), in_s=0.55, out_s=1.15)
    oc_b = calibrate_level(oc_b, target_rms_db=-21.0, peak_ceiling_db=-7.5)
    place(oc, oc_a, 0.05, 0.78)
    place(oc, oc_b, 0.40, 0.62)
    oc = calibrate_level(cosine_fade(highpass(oc, 42.0), in_s=0.25, out_s=1.10), target_rms_db=-18.5, peak_ceiling_db=-5.0)
    emit_shot("game/voyage/offshore/audio/whale_call.wav", oc)

    # -------------------------------------------------------------------------
    # E3. Real Hydrophone Underwater Bed (LOOP, ~11.4 s) — felix.blume 705058 (CC0-1.0)
    # -------------------------------------------------------------------------
    # Smooth, continuous underwater sea surge without scuba regulator noise; calibrated to match existing -20.1 dB RMS.
    wb_raw = lowpass(highpass(slice_sec(uw_waves, 1.8, 14.4), 32.0), 1150.0, order=3)
    wb_loop, meta_wb = make_seamless_loop(wb_raw, xfade_s=1.20, phase_lock=False)
    wb_loop = calibrate_level(wb_loop, target_rms_db=-20.0, peak_ceiling_db=-6.5)
    emit_loop("world/soundscape/water_bed.wav", wb_loop, meta_wb)

    # -------------------------------------------------------------------------
    # E4. Real Coastal Ocean Surf Bed (LOOP, ~16.5 s) — InspectorJ 400632 (CC-BY-4.0)
    # -------------------------------------------------------------------------
    # Verified bird-free, click-free steady rolling surf window [74.5, 92.6]; calibrated to match existing -14.2 dB RMS.
    sf_raw = lowpass(highpass(slice_sec(seaside_full, 74.5, 92.6), 34.0), 6800.0, order=2)
    sf_loop, meta_sf = make_seamless_loop(sf_raw, xfade_s=1.60, phase_lock=False)
    sf_loop = calibrate_level(sf_loop, target_rms_db=-14.5, peak_ceiling_db=-4.0)
    emit_loop("world/soundscape/surf.wav", sf_loop, meta_sf)

    # -------------------------------------------------------------------------
    # E5. Extra Deep Distant Storm Thunder Roll (OGG, 9.60 s) — Filo_Rossi 342136 (CC-BY-4.0)
    # -------------------------------------------------------------------------
    # Multi-wave abyssal low-frequency storm roll (28-950 Hz) + natural dark tail matching existing rolls (-2.5 dB peak).
    tr_raw = lowpass(highpass(slice_sec(bombing_full, 1.55, 11.15), 28.0), 950.0, order=2)
    tr_shot = cosine_fade(tr_raw, in_s=0.06, out_s=2.10)
    tr_shot = calibrate_level(tr_shot, peak_ceiling_db=-2.5)
    emit_shot("world/soundscape/thunder/roll_distant_boom.ogg", tr_shot, ogg=True)

    print("\n".join(report))


if __name__ == "__main__":
    build_all()
