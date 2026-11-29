"""Measure the 48 kHz stereo float WAVs written by voyage-replay audio-probe."""

import argparse
import json
import math
from pathlib import Path
import struct

import numpy as np

RATE = 48000
LOUDNESS_OFFSET = -0.691
SHELF = (1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, 0.73248077421585)
HIGHPASS = (1.0, -2.0, 1.0, -1.99004745483398, 0.99007225036621)
# ITU-R BS.1770-5 Annex 2, in units of 1/8192. Phases 2 and 3 mirror 1 and 0.
PHASE_0 = [14, 90, -161, 272, -487, 1125, 7964, -838, 390, -218, 122, -68]
PHASE_1 = [-239, 240, -424, 730, -1364, 3810, 6388, -1641, 832, -477, 271, -155]
PHASES = np.array([PHASE_0, PHASE_1, PHASE_1[::-1], PHASE_0[::-1]]) / 8192.0


def chunks(wav):
    if wav[:4] != b"RIFF" or wav[8:12] != b"WAVE":
        raise ValueError("Expected a RIFF/WAVE file")
    position = 12
    while position < len(wav):
        name, size = struct.unpack_from("<4sI", wav, position)
        position += 8
        if position + size > len(wav):
            raise ValueError(f"Truncated WAV chunk {name!r}")
        yield name, wav[position : position + size]
        position += size + (size % 2)


def load_stereo(path):
    blocks = dict(chunks(path.read_bytes()))
    kind, channels, rate, _, stride, bits = struct.unpack_from("<HHIIHH", blocks[b"fmt "])
    if (kind, channels, rate, stride, bits) != (3, 2, RATE, 8, 32):
        raise ValueError("Expected 48 kHz, stereo, 32-bit floating-point WAV")
    pcm = np.frombuffer(blocks[b"data"], dtype="<f4").reshape(-1, 2)
    if len(pcm) < RATE * 0.4 or not np.isfinite(pcm).all():
        raise ValueError("Capture requires at least 400 ms of finite PCM")
    return pcm


def biquad(samples, coefficients):
    b0, b1, b2, a1, a2 = coefficients
    delay1 = delay2 = 0.0
    result = []
    for sample in samples:
        value = b0 * sample + delay1
        delay1 = b1 * sample - a1 * value + delay2
        delay2 = b2 * sample - a2 * value
        result.append(value)
    return result


def weighted_power(pcm):
    power = np.zeros(len(pcm))
    for channel in pcm.T:
        weighted = biquad(biquad(channel.tolist(), SHELF), HIGHPASS)
        power += np.square(weighted)
    return np.cumsum(np.concatenate(([0.0], power)))


def window_powers(sums, tenths):
    width = tenths * RATE // 10
    boundaries = np.arange(0, len(sums) - width, RATE // 10)
    return (sums[boundaries + width] - sums[boundaries]) / width


def loudness(power):
    return LOUDNESS_OFFSET + 10 * math.log10(power) if power > 0 else None


def integrated_loudness(blocks):
    audible = blocks[blocks > 10 ** ((-70 - LOUDNESS_OFFSET) / 10)]
    if not len(audible):
        return None
    retained = audible[audible > audible.mean() * 0.1]
    return loudness(retained.mean())


def peak_db(amplitude):
    return 20 * math.log10(amplitude) if amplitude > 0 else None


def measure(pcm):
    sample_peak = float(np.max(np.abs(pcm)))
    reconstructed = max(float(np.max(np.abs(np.convolve(channel, phase))))
                        for channel in pcm.T for phase in PHASES)
    sums = weighted_power(pcm)
    momentary = window_powers(sums, 4)
    short_term = window_powers(sums, 30)
    return {
        "seconds": len(pcm) / RATE,
        "integrated_lkfs": integrated_loudness(momentary),
        "max_momentary_lkfs": loudness(momentary.max(initial=0)),
        "max_short_term_lkfs": loudness(short_term.max(initial=0)),
        "sample_peak_dbfs": peak_db(sample_peak),
        "true_peak_dbtp": peak_db(max(sample_peak, reconstructed)),
        "frames_at_or_above_full_scale": int(np.count_nonzero(np.max(np.abs(pcm), axis=1) >= 1)),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("capture", type=Path)
    parser.add_argument("--max-true-peak", type=float)
    parser.add_argument("--target-lkfs", type=float)
    parser.add_argument("--tolerance-lu", type=float, default=2.0)
    args = parser.parse_args()
    report = measure(load_stereo(args.capture))
    print(json.dumps(report, indent=2, allow_nan=False))
    peak = report["true_peak_dbtp"]
    if args.max_true_peak is not None and peak is not None and peak > args.max_true_peak:
        raise SystemExit(f"True peak {peak:.2f} dBTP exceeded {args.max_true_peak:.2f} dBTP")
    level = report["integrated_lkfs"]
    if args.target_lkfs is not None and (level is None or abs(level - args.target_lkfs) > args.tolerance_lu):
        raise SystemExit(f"Integrated loudness outside {args.target_lkfs:g} ± {args.tolerance_lu:g} LU")


if __name__ == "__main__":
    main()
