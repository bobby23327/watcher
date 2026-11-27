"""Bake periodic liquid ligaments, satellite drops and two signed surface slopes."""

from pathlib import Path

import numpy as np
from PIL import Image


SIDE = 512
CELLS = 9
SEED = 71423


def worley_distances(u, v, cells, rng):
    centers = rng.uniform(0.12, 0.88, (cells, cells, 2))
    x, y = u * cells, v * cells
    col, row = np.floor(x).astype(int), np.floor(y).astype(int)
    closest, second = np.full(x.shape, np.inf), np.full(x.shape, np.inf)
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            jitter = centers[(row + dy) % cells, (col + dx) % cells]
            d = np.hypot(col + dx + jitter[..., 0] - x, row + dy + jitter[..., 1] - y)
            second = np.minimum(second, np.maximum(closest, d))
            closest = np.minimum(closest, d)
    return closest, second


def bake(destination):
    rng = np.random.default_rng(SEED)
    v, u = (np.indices((SIDE, SIDE)) + 0.5) / SIDE
    phase = 2 * np.pi
    u += 0.034 * np.sin(phase * (2 * v + 0.22 * np.sin(phase * u)))
    v += 0.025 * np.cos(phase * (u + 3 * v))
    first, second = worley_distances(u, v, CELLS, rng)
    bead, _ = worley_distances(u, v, 2 * CELLS, rng)
    filament = np.exp(-7.5 * (second - first) ** 1.2)
    drops = np.exp(-12 * bead**2) * (0.55 + 0.45 * filament)
    relief = 0.68 * filament + 0.32 * drops
    slopes = [0.5 + 2.7 * (np.roll(relief, 1, axis) - np.roll(relief, -1, axis)) for axis in (1, 0)]
    channels = np.dstack((filament, drops, *slopes))
    Image.fromarray(np.rint(np.clip(channels, 0, 1) * 255).astype(np.uint8)).save(destination, compress_level=9)


if __name__ == "__main__":
    bake(Path(__file__).resolve().parents[1] / "art" / "spray_filaments.png")
