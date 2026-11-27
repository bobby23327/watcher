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
RAY_METERS = np.linspace(0, SPRITE_METERS, 112)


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


def section_rim(section, threshold):
    mass = section.sum()
    center = np.array([section.sum(axis=1) @ RANGE_X, section.sum(axis=0) @ np.arange(DEPTH_SLICES)]) / mass
    samples = center + RAY_YZ[:, None] * RAY_METERS[None, :, None]
    iy, iz = np.rint(samples).astype(int).transpose(2, 0, 1)
    valid = (iy >= 0) & (iy < TILE) & (iz >= 0) & (iz < DEPTH_SLICES)
    wet = valid & (section[iy.clip(0, TILE-1), iz.clip(0, DEPTH_SLICES-1)] >= threshold)
    # Outer connected liquid and the ruffled crown can be separated by a pocket of entrained air.
    radius = np.where(wet, RAY_METERS, 0).max(axis=1)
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
    for profile in SURGES:
        burst = launch_surge(profile)
        for frame in range(FRAME_COUNT):
            clock = sample_clock(frame, SURGE_FRAME_SECONDS, True)
            rows.append(body_vertices(body_stations(mass_grid(burst, clock))))
    data = np.rint(np.array(rows).clip(0, 1) * 255).astype(np.uint8)
    target = Path(__file__).resolve().parents[1] / "art" / "surge_body.png"
    Image.fromarray(data).save(target, compress_level=9)


if __name__ == "__main__":
    bake()
