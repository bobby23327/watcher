"""Render the short spring-gate strike used by the keeper's chest hooks."""
from math import exp, sin, tau
from pathlib import Path
from random import Random
from struct import pack
from wave import open as open_wave

RATE = 44100
noise = Random(1206)
frames = bytearray()
for index in range(round(RATE * .09)):
    t = index / RATE
    impact = noise.uniform(-1, 1) * .42 * exp(-t * 650)
    ring = sum(gain * exp(-decay * t) * sin(tau * hz * t)
               for hz, gain, decay in ((1480, .24, 145), (3290, .18, 110), (5720, .10, 190)))
    frames.extend(pack("<h", round(32767 * min(1, t * 6000) * (impact + ring))))

with open_wave(str(Path(__file__).resolve().parents[1] / "hook_snap.wav"), "wb") as audio:
    audio.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
    audio.writeframes(frames)
