"""Reconstruct closed, time-corresponding water surfaces from the three-dimensional surge parcels."""

from pathlib import Path

import numpy as np
from PIL import Image

from bake_shore_spray import (DEPTH_METERS, DEPTH_SLICES, FRAME_COUNT, SEA_AT_V, SPRITE_METERS,
                              SURGE_ATLAS_COVERAGE, SURGE_FRAME_SECONDS, SURGES, TILE, launch_surge,
                              sample_clock, visible_surge_parcels, voxel_coordinates)


STATIONS = 23
SECTORS = 24
VERTICES = 2 + STATIONS * SECTORS
CORE_MASS_FRACTION = 0.065
MIN_WET_SECTION = 0.028
RANGE_X = np.arange(TILE)
PIXELS_PER_M = np.array([TILE / SPRITE_METERS, DEPTH_SLICES / DEPTH_METERS])
AZIMUTH = np.arange(SECTORS) * (2 * np.pi / SECTORS)
RAY_YZ = np.stack((-np.cos(AZIMUTH), np.sin(AZIMUTH)), axis=-1) * PIXELS_PER_M
# Sample more finely than a film texel so the liquid isosurface can cross between voxels.
RAY_METERS = np.linspace(0, SPRITE_METERS, 2 * TILE + 1)


def mass_grid(surge, clock):
    position, _, mass = visible_surge_parcels(surge, clock)
    position[:2] *= SURGE_ATLAS_COVERAGE
    x, y, z = voxel_coordinates(position)
    coords = np.column_stack((x, y, z)) + 0.5
    shape = (TILE, TILE, DEPTH_SLICES)
    density = np.histogramdd(coords, bins=shape, range=[(0, axis) for axis in shape], weights=mass)[0]
    # One compact reconstruction kernel bridges neighboring parcels without joining distant plumes.
    for axis in range(3):
        padded = np.pad(density, [(2, 2) if i == axis else (0, 0) for i in range(3)])
        density = sum(weight * np.take(padded, np.arange(shape[axis]) + i, axis=axis)
                      for i, weight in enumerate((1/16, 4/16, 6/16, 4/16, 1/16)))
    return density


def radial_density(section, center):
    positions = center + RAY_YZ[:, None] * RAY_METERS[None, :, None]
    y, z = positions.transpose(2, 0, 1)
    iy, iz = (np.floor(v).astype(int) for v in (y, z))
    fy, fz = y - iy, z - iz
    # Extend with air so an outermost voxel still has a continuous boundary.
    field = np.pad(section, 1)
    y0, y1 = (np.clip(iy + offset, 0, TILE + 1) for offset in (1, 2))
    z0, z1 = (np.clip(iz + offset, 0, DEPTH_SLICES + 1) for offset in (1, 2))
    near = (1 - fz) * field[y0, z0] + fz * field[y0, z1]
    far = (1 - fz) * field[y1, z0] + fz * field[y1, z1]
    return (1 - fy) * near + fy * far


def section_rim(section, threshold):
    mass = section.sum()
    center = np.array([section.sum(axis=1) @ RANGE_X, section.sum(axis=0) @ np.arange(DEPTH_SLICES)]) / mass
    samples = radial_density(section, center)
    wet = samples >= threshold
    # Detached rims can enclose an air pocket. Locate the outer (liquid to air) crossing.
    last = np.where(wet, np.arange(len(RAY_METERS)), 0).max(axis=1)
    next_index = np.minimum(last + 1, len(RAY_METERS) - 1)
    inside = samples[np.arange(SECTORS), last]
    outside = samples[np.arange(SECTORS), next_index]
    fraction = np.clip((inside - threshold) / np.maximum(inside - outside, 1e-9), 0, 1)
    radius = np.where(wet.any(axis=1), RAY_METERS[last] + (RAY_METERS[next_index] - RAY_METERS[last]) * fraction, 0)
    radius = 0.75 * radius + 0.125 * (np.roll(radius, 1) + np.roll(radius, -1))
    return (center + RAY_YZ * radius[:, None] + 0.5) / [TILE, DEPTH_SLICES], radius


def body_stations(grid):
    longitudinal = grid.sum(axis=(1, 2))
    present = np.flatnonzero(longitudinal >= max(0.035 * longitudinal.max(), MIN_WET_SECTION))
    if not len(present):
        return np.tile([0.5, SEA_AT_V, 0.5, 0.0], (STATIONS, SECTORS, 1))
    rings = []
    threshold = max(CORE_MASS_FRACTION * grid.max(), MIN_WET_SECTION)
    for x in np.linspace(present[0], present[-1], STATIONS + 2)[1:-1]:
        lo = int(x)
        section = (1 - x + lo) * grid[lo] + (x - lo) * grid[min(TILE-1, lo+1)]
        if section.sum() < MIN_WET_SECTION:
            rings.append(np.tile([x/TILE, SEA_AT_V, 0.5, 0.0], (SECTORS, 1)))
            continue
        yz, radius = section_rim(section, max(threshold, 0.10 * section.max()))
        chord = radius + np.roll(radius, SECTORS // 2)
        rings.append(np.column_stack((np.full(SECTORS, (x+0.5)/TILE), yz, np.clip(chord / DEPTH_METERS, 0, 1))))
    return np.array(rings)


def body_vertices(rings):
    tips = rings[[0, -1]].mean(axis=1)
    span = rings[-1, 0, 0] - rings[0, 0, 0]
    tips[:, 0] += np.array([-1, 1]) * span / (STATIONS - 1)
    tips[:, 3] = 0
    positions = np.vstack((tips[0], rings.reshape(-1, 4), tips[1]))
    neighbors = np.concatenate((np.broadcast_to(tips[0], (1, SECTORS, 4)), rings,
                                np.broadcast_to(tips[1], (1, SECTORS, 4))))
    along = neighbors[2:, :, :3] - neighbors[:-2, :, :3]
    around = np.roll(rings[:, :, :3], -1, axis=1) - np.roll(rings[:, :, :3], 1, axis=1)
    # In the atlas V points down; normals are stored in right/up/seaward coordinates.
    normals = np.cross(along * [1, -1, 1], around * [1, -1, 1])
    normals = -normals / np.maximum(np.linalg.norm(normals, axis=2, keepdims=True), 1e-9)
    normals = np.vstack(([-1, 0, 0], normals.reshape(-1, 3), [1, 0, 0]))
    lighting = np.column_stack((0.5 + 0.5*normals, np.ones(VERTICES)))
    return np.vstack((positions.clip(0, 1), lighting))


def bake():
    rows = []
    for variant, profile in enumerate(SURGES):
        burst = launch_surge(profile)
        for frame in range(FRAME_COUNT):
            clock = sample_clock(frame, SURGE_FRAME_SECONDS, True)
            rows.append(body_vertices(body_stations(mass_grid(burst, clock))))
        print(f"Reconstructed body {variant + 1}/{len(SURGES)}", flush=True)
    data = np.rint(np.array(rows).clip(0, 1) * 255).astype(np.uint8)
    target = Path(__file__).resolve().parents[1] / "art" / "surge_body.png"
    Image.fromarray(data).save(target, compress_level=9)
    # The GPU landing solve uses the same peak as the quantized surface it draws.
    tops = data[:, :VERTICES, 1].min(axis=1).reshape(len(SURGES), FRAME_COUNT) / 255
    heights = (SEA_AT_V - tops) / SURGE_ATLAS_COVERAGE
    print("Peak frame and relative height:", list(zip(heights.argmax(axis=1).tolist(), heights.max(axis=1).round(3).tolist())))


if __name__ == "__main__":
    bake()
