"""Project Blender FLIP caches into Godot's density, motion, normal and six-way light atlases.

Run after bake_flip_strikes.py: python render_flip_strikes.py CACHE
"""

import argparse
import gzip
import struct
from pathlib import Path

import numpy as np
from PIL import Image

from bake_shore_spray import (DEPTH_METERS, DEPTH_SLICES, FRAME_COLUMNS, FRAME_COUNT, FRAME_ROWS, SEA_AT_V, SPRITE_METERS,
                              SPRAY_VARIANT_COLUMNS, TILE, allocate_atlases, cutout_outline, frame_textures, soft_ramp,
                              trilinear_splat)

# Physical dimensions of the simulation box written by bake_flip_strikes.py.
DOMAIN_M = np.array((8.0, 7.0, 5.8))
CENTER_M = np.array((0.0, 0.0, 2.5))
WATERLINE_M = 0.47
CAMERA_WIDTH_M = 5.3
FIRST_CONTACT_FRAME = 5
PARCEL_EXTINCTION_PER_M = 1.14
STRIKE_COUNT = 4
UNI_HEADER_BYTES = 292


def particle_data(file, magic, stride):
    data = gzip.decompress(file.read_bytes())
    count, nx, ny, nz, _, row_size = struct.unpack_from("<6i", data, 4)
    if data[:4] != magic or row_size != 4 * stride or len(data) != UNI_HEADER_BYTES + count * row_size:
        raise ValueError(f"Unexpected Mantaflow particle format in {file}")
    values = np.frombuffer(data, "<f4", offset=UNI_HEADER_BYTES).reshape(count, stride)
    return values[:, :3], np.array((nx, ny, nz))


def solver_clock(cache, frame):
    config = gzip.decompress((cache / "config" / f"config_{frame:04}.uni").read_bytes())
    clock, version = struct.unpack_from("<f4s", config, len(config) - 8)
    if version != b"C01\x00" or not np.isfinite(clock):
        raise ValueError(f"Invalid Mantaflow clock for frame {frame} in {cache}")
    return clock


def spray_mask(x, y, height):
    # Suppress the pool below the surface and outside the projection, retaining a smooth wet root.
    zoom = SPRITE_METERS / CAMERA_WIDTH_M
    mask = soft_ramp(height, 0.21) * soft_ramp(y + 1.0, 0.78)
    mask = mask * soft_ramp(CAMERA_WIDTH_M * 0.5 - np.abs(x) - 0.24, 0.55)
    mask = mask * soft_ramp(SEA_AT_V * CAMERA_WIDTH_M - height - 0.24, 0.42)
    return mask * soft_ramp(DEPTH_METERS * 0.5 - np.abs(y * zoom), 0.22)


def cached_grid(data, name, frame, channels):
    raw = gzip.decompress((data / f"{name}_{frame:04d}.uni").read_bytes())
    nx, ny, nz, _, _, stride = struct.unpack_from("<6i", raw, 4)
    if raw[:4] != b"MNT3" or stride != 4 * channels:
        raise ValueError(f"Unexpected {name} field in {data} at frame {frame}")
    return np.frombuffer(raw, "<f4", offset=UNI_HEADER_BYTES).reshape(nz, ny, nx, channels)


def atlas_axes():
    film = (np.arange(TILE) + 0.5) / TILE
    depth = (np.arange(DEPTH_SLICES) + 0.5) / DEPTH_SLICES
    zoom = SPRITE_METERS / CAMERA_WIDTH_M
    return ((film - 0.5) * CAMERA_WIDTH_M, (0.5 - depth) * DEPTH_METERS / zoom,
            (SEA_AT_V - film) * CAMERA_WIDTH_M + WATERLINE_M)


def resample_axis(field, coords, axis):
    at = coords.clip(0, field.shape[axis] - 1)
    first = at.astype(int)
    blend = (at - first).astype(np.float32)
    shape = [1, 1, 1]
    shape[axis] = len(blend)
    before = np.take(field, first, axis)
    after = np.take(field, np.minimum(first + 1, field.shape[axis] - 1), axis)
    return before + (after - before) * blend.reshape(shape)


def project_grid(field, axes, face_axis=None):
    extent = np.array(field.shape[::-1])
    for world_axis in range(3):
        grid = (axes[world_axis] - CENTER_M[world_axis]) / DOMAIN_M[world_axis] + 0.5
        offset = 0 if face_axis == world_axis else 0.5
        field = resample_axis(field, grid * extent[world_axis] - offset, 2 - world_axis)
    return field.transpose(1, 0, 2)


def liquid_core(data, frame):
    phi = cached_grid(data, "phi", frame, 1)[..., 0]
    mac = cached_grid(data, "vel", frame, 3)
    x, y, z = axes = atlas_axes()
    distance = project_grid(phi, axes)
    mask = spray_mask(x[None, None, :], y[:, None, None], z[None, :, None] - WATERLINE_M)
    # The zero isosurface is the FLIP free surface. A narrow interior band fills connected sheets
    # without widening the detached droplets or smearing them into the background.
    mass = 0.70 * soft_ramp(-distance, 0.80) * mask
    cell_m = DOMAIN_M / np.array(phi.shape[::-1])
    width_scale = SPRITE_METERS / CAMERA_WIDTH_M
    right = project_grid(mac[..., 0], axes, 0) * cell_m[0] * width_scale
    down = -project_grid(mac[..., 2], axes, 2) * cell_m[2] * width_scale
    return np.stack((mass, mass * right, mass * down)).astype(np.float32)


def airborne_parcels(data, frame):
    pos, grid = particle_data(data / f"pp_{frame:04d}.uni", b"PB02", 4)
    vel, vel_grid = particle_data(data / f"pVel_{frame:04d}.uni", b"PD01", 3)
    if pos.shape != vel.shape or not np.array_equal(grid, vel_grid):
        raise ValueError(f"Mismatched particle velocity cache at frame {frame}")
    cell_m = DOMAIN_M / grid
    x, y, z = (pos * cell_m + CENTER_M - 0.5 * DOMAIN_M).T
    z -= WATERLINE_M
    zoom = SPRITE_METERS / CAMERA_WIDTH_M
    positions = np.stack((x * zoom, z * zoom, -y * zoom))
    speed = (vel * cell_m * zoom).T[[0, 2, 1]]
    speed[2] *= -1
    # A FLIP marker represents cell volume. Its projected optical mass scales inversely with pixel area.
    pixel_area = (CAMERA_WIDTH_M / TILE)**2
    mass = PARCEL_EXTINCTION_PER_M * np.prod(cell_m) / pixel_area * spray_mask(x, y, z)
    wet = mass > 0
    return positions[:, wet], speed[:, wet], mass[wet]


def filter_parcels(volumes):
    # Each FLIP marker represents finite liquid volume. Apply the same kernel to mass and flux.
    for axis in (1, 2, 3):
        along = volumes.swapaxes(0, axis)
        filtered = 0.56 * along
        filtered[1:] += 0.22 * along[:-1]
        filtered[:-1] += 0.22 * along[1:]
        volumes = filtered.swapaxes(0, axis)
    return volumes


def project_frame(strike, frame):
    data = strike / "data"
    parcels = airborne_parcels(data, frame)
    grid = liquid_core(data, frame) + filter_parcels(trilinear_splat(*parcels))
    # Both MAC and particle velocities are in grid cells per Mantaflow time unit.
    interval = solver_clock(strike, frame + 1) - solver_clock(strike, frame)
    if interval <= 0:
        raise ValueError(f"Non-increasing simulation clock at frame {frame} in {strike}")
    return frame_textures(grid, interval, with_section=True)


def render_strike(cache, variant, images):
    for index in range(FRAME_COUNT):
        fields = project_frame(cache / str(variant), FIRST_CONTACT_FRAME + index)
        column = variant % SPRAY_VARIANT_COLUMNS * FRAME_COLUMNS + index % FRAME_COLUMNS
        row = variant // SPRAY_VARIANT_COLUMNS * FRAME_ROWS + index // FRAME_COLUMNS
        for name, field in zip(("density", "flow", "light_positive", "light_negative", "normal"), fields):
            h, w = field.shape[:2]
            images[name][row*h:(row+1)*h, column*w:(column+1)*w] = np.rint(np.clip(field, 0, 1) * 255)


def render(cache):
    images = allocate_atlases(range(STRIKE_COUNT), SPRAY_VARIANT_COLUMNS, surge=True)
    for variant in range(STRIKE_COUNT):
        render_strike(cache, variant, images)
        print(f"Projected strike {variant}: {FRAME_COUNT} solver frames.", flush=True)
    output = Path(__file__).resolve().parents[1] / "art"
    for name, pixels in images.items():
        Image.fromarray(pixels).save(output / f"flip_{name}.png", compress_level=9)
    height, width = images["density"].shape[:2]
    tiles = images["density"][..., 0].reshape(height // TILE, TILE, width // TILE, TILE)
    print("Column cutout vertices:", np.round(cutout_outline((tiles > 1).any(axis=(0, 2))), 4).tolist())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("cache", type=Path)
    render(parser.parse_args().cache)
