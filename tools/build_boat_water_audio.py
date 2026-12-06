"""Master the two workboat water loops from CC0 1.0 recordings.

Run ``python tools/build_boat_water_audio.py`` with Python 3.12, numpy 1.26.4,
scipy 1.15.2 and soundfile 0.13.1. Copy the two named ``web_cc0`` inputs from
``assets_raw/sound2/web_cc0`` into ``.godot/tmp_audio_cache``. The other source
files are the public Freesound HQ Vorbis previews and are cached there on demand.
All inputs are checked by SHA-256. License: https://creativecommons.org/publicdomain/zero/1.0/
"""

from hashlib import sha256
from io import BytesIO
from math import gcd
from pathlib import Path
from tempfile import TemporaryDirectory
from urllib.request import urlopen

import numpy as np
import soundfile as sf
from scipy.signal import resample, resample_poly

from process_raw_sounds import (
    REPO_ROOT,
    SAMPLE_RATE,
    bandpass,
    calibrate_level,
    cosine_fade,
    make_seamless_loop,
    write_pcm16_wav,
)

CACHE = REPO_ROOT / ".godot/tmp_audio_cache"
OUTPUT = REPO_ROOT / "game/voyage/boat/audio"
PREVIEW_ROOT = "https://cdn.freesound.org/previews/"
PCM_SCALE = 32768
PEAK_OVERSAMPLE = 4
LIMITER_HEADROOM_DB = 0.55
SEAM_WINDOW_SECONDS = 0.150
MAXIMUM_SEAM_JUMP_DB = -70.0
MAXIMUM_SEAM_STEP_DB = 0.8
BAND_EDGES = (0, 250, 1500, 5500, SAMPLE_RATE // 2)

# myLoop, Sailboat Bow. https://freesound.org/people/myLoop/sounds/852108/
SAILBOAT_BOW = (
    "fs_852108_sailboat_bow.ogg", "c03cf2213124be6857144dd31aea16996ca4b412fca9d430149a21b6191d9014",
    "852/852108_18387771-hq.ogg",
)
# craigsmith, Excursion boat with water surges on bow. https://freesound.org/people/craigsmith/sounds/675800/
EXCURSION_BOW = (
    "fs_675800_excursion_bow.ogg", "0e8cbff89de86b913647c78e3ff788516821e81d4aae9911278d80d1b9750b49",
    "675/675800_2524442-hq.ogg",
)
# VMan533, 3. waves, close recording, beach, portugal. https://freesound.org/people/VMan533/sounds/575894/
CLOSE_SURF = (
    "fs_575894_close_beach_waves.ogg", "07f938b5223772ff57d341723cdead43649d7e81562170d852079a4e3652713d",
    "575/575894_3283195-hq.ogg",
)
# craigsmith, Submarine prop churning. https://freesound.org/people/craigsmith/sounds/675799/
PROPELLER_CHURN = (
    "fs_675799_prop_churning.ogg", "67276f3b98123b400ea7ebd21b3b7838a85d8da9e65c659c2a6018bee038a102",
    "675/675799_2524442-hq.ogg",
)
# felix.blume, Sea waves underwater, close to the rocks with water bubbles (web_cc0).
# https://freesound.org/people/felix.blume/sounds/705058/
UNDERWATER_WAVES = (
    "fs_705058_underwater_waves_bubbles.ogg", "3d8332d0061fe1ca706f1ff1f91ca694560d650adc48b7d5e4135fa4239c573a",
)
# wormer2, Water splash, emptying a bucket 2 (web_cc0). https://freesound.org/people/wormer2/sounds/415670/
WATER_SPLASH = (
    "fs_415670_heavy_water_dump.ogg", "d40c0e920d119fa7594ceb293fbceea63996ffc4c4e6cf074f90f9214ef9a94a",
)


def samples(seconds: float) -> int:
    return round(seconds * SAMPLE_RATE)


def rms(audio: np.ndarray) -> float:
    return float(np.sqrt(np.mean(audio ** 2)))


def read_recording(name: str, expected_sha: str, preview: str | None = None) -> np.ndarray:
    path = CACHE / name
    download = preview is not None and not path.exists()
    if download:
        with urlopen(PREVIEW_ROOT + preview, timeout=30) as response:
            data = response.read()
    else:
        data = path.read_bytes()
    if sha256(data).hexdigest() != expected_sha:
        raise ValueError(f"Unexpected source checksum for {path}")
    if download:
        path.write_bytes(data)
    source, rate = sf.read(BytesIO(data), always_2d=True)
    divisor = gcd(rate, SAMPLE_RATE)
    return resample_poly(source.mean(axis=1), SAMPLE_RATE // divisor, rate // divisor)


def recorded_bed(recording: tuple[str, ...], start: float, length: int, overlap: float,
                 band: tuple[float, float]) -> np.ndarray:
    search = 0.064
    source = bandpass(read_recording(*recording), *band, order=3)
    offset = samples(start)
    span = length + samples(overlap + search / 2)
    excerpt = source[offset:offset + span]
    if len(excerpt) != span:
        raise ValueError(f"Recording {recording[0]} does not cover the loop excerpt")
    loop, _ = make_seamless_loop(excerpt, xfade_s=overlap, phase_lock=True, search_s=search)
    loop = resample(loop, length)
    return loop / rms(loop)


def hull_surf(length: int) -> np.ndarray:
    flow = recorded_bed(SAILBOAT_BOW, 2.76, length, 0.78, (105, 5800))
    hull = recorded_bed(EXCURSION_BOW, 9.43, length, 0.66, (74, 3700))
    foam = recorded_bed(CLOSE_SURF, 15.45, length, 0.92, (1450, 12200))
    return 0.82 * flow + 0.57 * hull + 0.40 * foam


def propeller_scrub(length: int) -> np.ndarray:
    churn = recorded_bed(PROPELLER_CHURN, 1.24, length, 0.68, (155, 4650))
    bubbles = recorded_bed(UNDERWATER_WAVES, 12.56, length, 0.88, (66, 1720))
    scrub = 0.65 * churn + 0.86 * bubbles
    splash = bandpass(read_recording(*WATER_SPLASH), 160, 3150, order=3)
    for cut, duration, position, level in ((0.26, 0.72, 1.18, 1.05), (1.24, 0.75, 3.38, 0.72)):
        tap = cosine_fade(splash[samples(cut):samples(cut + duration)], in_s=0.03, out_s=0.12)
        start = samples(position)
        scrub[start:start + len(tap)] += level * tap / np.max(np.abs(tap))
    return scrub


def place_loop_boundary(audio: np.ndarray) -> np.ndarray:
    # Equal edge samples let Godot wrap at either side of the final index without changing the waveform.
    pcm = np.rint(audio * (PCM_SCALE - 1)).astype(np.int32)
    window = samples(SEAM_WINDOW_SECONDS)
    circular_energy = np.concatenate((audio[-window:], audio, audio[:window])) ** 2
    integral = np.concatenate(([0.0], np.cumsum(circular_energy)))
    index = np.arange(len(audio))
    before = integral[index + window] - integral[index]
    after = integral[index + 2 * window] - integral[index + window]
    step_db = np.abs(10 * np.log10(after / before))
    eligible = (pcm == np.roll(pcm, 1)) & (step_db < MAXIMUM_SEAM_STEP_DB)
    if not np.any(eligible):
        raise ValueError("No level-matched PCM loop point was found")
    cost = step_db + np.abs(audio) / rms(audio)
    start = int(np.argmin(np.where(eligible, cost, np.inf)))
    return np.roll(audio, -start)


def measure_master(path: Path, rms_db: float, peak_db: float) -> None:
    info = sf.info(path)
    if (info.samplerate, info.channels, info.subtype) != (SAMPLE_RATE, 1, "PCM_16"):
        raise ValueError(f"Unexpected WAV format for {path}")
    pcm, rate = sf.read(path)
    measured_rms = 20 * np.log10(rms(pcm))
    measured_peak = 20 * np.log10(np.max(np.abs(pcm)))
    oversampled = resample_poly(pcm, PEAK_OVERSAMPLE, 1, padtype="wrap")
    true_peak = 20 * np.log10(np.max(np.abs(oversampled)))
    seam_jump = abs(pcm[0] - pcm[-1])
    seam_db = 20 * np.log10(seam_jump) if seam_jump else -np.inf
    window = samples(SEAM_WINDOW_SECONDS)
    step_db = abs(20 * np.log10(rms(pcm[:window]) / rms(pcm[-window:])))
    if abs(measured_rms - rms_db) > 0.3 or max(measured_peak, true_peak) > peak_db:
        raise ValueError(f"{path.name}: RMS {measured_rms:.2f} or true peak {true_peak:.2f} outside budget")
    if seam_db >= MAXIMUM_SEAM_JUMP_DB or step_db >= MAXIMUM_SEAM_STEP_DB:
        raise ValueError(f"{path.name}: seam {seam_db:.2f} dBFS or RMS step {step_db:.3f} dB outside budget")
    frequencies = np.fft.rfftfreq(len(pcm), d=1 / rate)
    power = np.abs(np.fft.rfft(pcm)) ** 2
    band_power, _ = np.histogram(frequencies, bins=BAND_EDGES, weights=power)
    bands = ", ".join(f"{hz0}-{hz1} Hz {100 * energy / power.sum():.1f}%"
                      for hz0, hz1, energy in zip(BAND_EDGES, BAND_EDGES[1:], band_power))
    print(f"{path.name}: {rate} Hz, mono PCM16, {len(pcm) / rate:.3f} s, "
          f"RMS {measured_rms:.2f} dBFS, peak {measured_peak:.2f} dBFS, true peak {true_peak:.2f} dBTP, "
          f"seam {seam_db:.2f} dBFS, 150 ms step {step_db:.3f} dB; {bands}")


def write_master(path: Path, audio: np.ndarray, rms_db: float, peak_db: float) -> None:
    # The oversampled limiter preserves headroom during the game's pitch sweeps.
    oversampled = resample_poly(audio, PEAK_OVERSAMPLE, 1, padtype="wrap")
    limited = calibrate_level(oversampled, target_rms_db=rms_db, peak_ceiling_db=peak_db - LIMITER_HEADROOM_DB)
    mastered = resample_poly(limited, 1, PEAK_OVERSAMPLE, padtype="wrap")
    write_pcm16_wav(path, place_loop_boundary(mastered), loop=True)
    measure_master(path, rms_db, peak_db)


def main() -> None:
    CACHE.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=CACHE) as staging:
        hull = Path(staging) / "hull_surf_loop.wav"
        scrub = Path(staging) / "propeller_scrub_loop.wav"
        write_master(hull, hull_surf(samples(6.2)), rms_db=-14.5, peak_db=-3.5)
        write_master(scrub, propeller_scrub(samples(5.1)), rms_db=-15.5, peak_db=-4.0)
        for path in (hull, scrub):
            target = OUTPUT / path.name
            if not target.exists() or path.read_bytes() != target.read_bytes():
                path.replace(target)


if __name__ == "__main__":
    main()
