"""Bake coast-local density, signed motion, visible-surface normals and six-way scattering."""

from dataclasses import dataclass
from pathlib import Path

import numpy as np
from PIL import Image


TILE = 128
NORMAL_TILE = TILE // 2
FRAME_COLUMNS = 4
FRAME_COUNT = FRAME_COLUMNS**2
VARIANT_COLUMNS = 2
DEPTH_SLICES = 40
VOLUME_SHAPE = (DEPTH_SLICES, TILE, TILE)
SPRITE_METERS = 5.8
DEPTH_METERS = 2.4
SEA_AT_V = 0.965
FRAME_SECONDS = 0.12
FIRST_SAMPLE_SECONDS = 0.045
GRAVITY_MPS2 = 9.81
FLOW_UV_RANGE = 0.5
FLOW_PADDING_PIXELS = 20
PARTICLE_COUNT = 64000
EMPTY = 1e-6
MIN_NORMAL_MASS = 1 / 255
FULL_NORMAL_MASS = 0.16


@dataclass(frozen=True)
class Breaker:
    seed: int
    spread: float
    lift: float
    lean: float
    lobes: int
    split: float


BREAKERS = (
    Breaker(401, 1.44, 8.5, -0.45, 4, 0.0),
    Breaker(709, 0.86, 9.4, 0.97, 3, 0.06),
    Breaker(1009, 1.50, 8.0, 0.28, 7, 0.28),
    Breaker(1511, 1.03, 9.1, -1.28, 5, 0.0),
)


def face_relief(u, v, rng):
    table = rng.normal(0, 0.54, (32, 32)).clip(-1, 1)
    i, j = np.floor(u).astype(int), np.floor(v).astype(int)
    du, dv = u - i, v - j
    du, dv = du**2 * (3 - 2 * du), dv**2 * (3 - 2 * dv)
    a, b = table[i % 32, j % 32], table[(i + 1) % 32, j % 32]
    c, d = table[i % 32, (j + 1) % 32], table[(i + 1) % 32, (j + 1) % 32]
    return (a + (b - a) * du) * (1 - dv) + (c + (d - c) * du) * dv


def launch_sheet(breaker):
    rng = np.random.default_rng(breaker.seed)
    # Adjacent water parcels inherit the same lateral impulse from a corrugated rock face.
    phase, roll = rng.uniform(0, 2 * np.pi, 2)
    across = rng.uniform(-1, 1, PARTICLE_COUNT)
    angle = across * np.pi
    rim = np.cos(angle / 2) ** 0.62
    birth = rng.beta(1.7, 3.5, PARTICLE_COUNT) * 0.59 + 0.13 * (1 - rim)
    fold = face_relief(across * 4, birth * 5, rng)
    rill = face_relief(across * 16, birth * 15, rng)
    fluting = np.sin(angle * breaker.lobes + 1.7 * np.sin(2 * angle + phase) + 8 * birth + 3 * fold + roll)
    impulse = (0.79 + 0.14 * fluting + 0.15 * fold + 0.07 * rill) * (1 - 0.7 * birth**1.3)
    lift = breaker.lift * (0.47 + 0.53 * rim) * impulse
    lateral = breaker.spread * across * (0.83 + 1.22 * rim) + breaker.lean * rim + 0.55 * fold
    depth = (0.43 * np.cos(2 * angle + roll) + 0.36 * fluting + 0.35 * fold) * impulse
    offset = np.sign(across) * breaker.split
    position = np.stack((0.56 * across + offset, np.zeros_like(across), 0.20 * np.sin(angle + roll)))
    velocities = np.stack((lateral, lift, depth)) + rng.normal(0, [[0.065], [0.12], [0.07]], position.shape)
    # Fine tears and thick ligaments travel with the water instead of changing pattern between frames.
    lace = np.exp(-4.0 * np.abs(1.7 * rill + fold))
    mass = rng.uniform(0.035, 0.080, PARTICLE_COUNT) * (0.08 + 2.6 * lace)
    drag = rng.uniform(0.10, 0.36, PARTICLE_COUNT)
    return position, velocities, birth, mass, drag


def visible_parcels(sheet, clock):
    origin, velocity, birth, mass, drag = sheet
    age = np.maximum(clock - birth, 0)
    inertia = -np.expm1(-drag * age) / drag
    position = origin + velocity * inertia
    position[1] -= GRAVITY_MPS2 * (age - inertia) / drag
    speed = velocity * np.exp(-drag * age)
    speed[1] -= GRAVITY_MPS2 * inertia
    visible = (clock >= birth) & (position[1] >= 0)
    return position[:, visible], speed[:, visible], mass[visible]


def voxel_coordinates(position):
    x, y, z = position
    return ((x / SPRITE_METERS + 0.5) * TILE - 0.5,
            (SEA_AT_V - y / SPRITE_METERS) * TILE - 0.5,
            (z / DEPTH_METERS + 0.5) * DEPTH_SLICES - 0.5)


def trilinear_splat(position, speed, mass):
    x, y, z = voxel_coordinates(position)
    ix, iy, iz = (np.floor(v).astype(np.int32) for v in (x, y, z))
    u, v, w = x - ix, y - iy, z - iz
    total = np.prod(VOLUME_SHAPE)
    volumes = np.zeros((3, total), dtype=np.float32)
    for dz, wz in enumerate((1 - w, w)):
        for dy, wy in enumerate((1 - v, v)):
            for dx, wx in enumerate((1 - u, u)):
                valid = ((ix + dx >= 0) & (ix + dx < TILE) & (iy + dy >= 0) & (iy + dy < TILE)
                         & (iz + dz >= 0) & (iz + dz < DEPTH_SLICES))
                at = (iz[valid] + dz) * TILE**2 + (iy[valid] + dy) * TILE + ix[valid] + dx
                amount = (mass * wx * wy * wz)[valid]
                for channel, values in enumerate((amount, amount * speed[0, valid], -amount * speed[1, valid])):
                    volumes[channel] += np.bincount(at, weights=values, minlength=total)
    return volumes.reshape((3,) + VOLUME_SHAPE)


def transmittance(tau, axis, from_high):
    path = np.flip(tau, axis) if from_high else tau
    optical_depth = np.cumsum(path, axis=axis) - 0.5 * path
    return np.exp(-np.flip(optical_depth, axis) if from_high else -optical_depth)


def extrapolate_flow(flow, present):
    # A backtrace landing just outside a moving contour still needs the contour's velocity.
    for _ in range(FLOW_PADDING_PIXELS):
        mask = np.pad(present.astype(np.float32), 1)
        vectors = np.pad(flow, ((1, 1), (1, 1), (0, 0))) * mask[..., None]
        neighbors = mask[2:, 1:-1] + mask[:-2, 1:-1] + mask[1:-1, 2:] + mask[1:-1, :-2]
        total = vectors[2:, 1:-1] + vectors[:-2, 1:-1] + vectors[1:-1, 2:] + vectors[1:-1, :-2]
        border = (~present) & (neighbors > 0)
        flow[border] = total[border] / neighbors[border, None]
        present |= border
    return flow


def normal_moments(visibility, projected):
    centers = ((np.arange(DEPTH_SLICES, dtype=np.float32) + 0.5) / DEPTH_SLICES - 0.5) * DEPTH_METERS
    depth_mass = np.einsum("z,zyx->yx", centers, visibility)
    moments = np.stack((projected, depth_mass), axis=-1)
    reduced = moments.reshape(NORMAL_TILE, TILE // NORMAL_TILE, NORMAL_TILE, TILE // NORMAL_TILE, 2).mean(axis=(1, 3))
    # Filter moments before dividing so empty neighbors cannot drag the front surface back to the origin.
    padded = np.pad(reduced, ((1, 1), (1, 1), (0, 0)), mode="edge")
    rows = (padded[:-2] + 2 * padded[1:-1] + padded[2:]) * 0.25
    smooth = (rows[:, :-2] + 2 * rows[:, 1:-1] + rows[:, 2:]) * 0.25
    return reduced[..., 0], smooth[..., 0], smooth[..., 1]


def visible_surface_normal(visibility, projected):
    coverage, mass, depth_mass = normal_moments(visibility, projected)
    depth = depth_mass / np.maximum(mass, EMPTY)
    # The quotient rule avoids a fictitious cliff where a neighbor has no water.
    cell_m = SPRITE_METERS / NORMAL_TILE
    row_mass, col_mass = np.gradient(mass, cell_m)
    row_flux, col_flux = np.gradient(depth_mass, cell_m)
    confidence = np.clip((coverage - MIN_NORMAL_MASS) / FULL_NORMAL_MASS, 0, 1)
    gain = confidence / np.maximum(mass, EMPTY)
    right = -(col_flux - depth * col_mass) * gain
    up = (row_flux - depth * row_mass) * gain
    normal = np.stack((right, up, np.ones_like(right)), axis=-1)
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
    return (128 + 127 * normal) / 255


def frame_textures(volumes):
    density, x_flux, y_flux = volumes
    front = transmittance(density, axis=0, from_high=True)
    visibility = density * front
    projected = visibility.sum(axis=0)
    inverse_mass = 1 / np.maximum(projected, EMPTY)
    opacity = -np.expm1(-density.sum(axis=0))
    velocity = np.stack(((x_flux * front).sum(axis=0), (y_flux * front).sum(axis=0)), axis=-1)
    flow = velocity * inverse_mass[..., None] * (FRAME_SECONDS / SPRITE_METERS / FLOW_UV_RANGE)
    flow = 0.5 + extrapolate_flow(flow, opacity > 1 / 255)
    axis_length = (DEPTH_METERS / DEPTH_SLICES, SPRITE_METERS / TILE, SPRITE_METERS / TILE)
    lighting = []
    for positive in (True, False):
        channels = []
        for axis in (2, 1, 0):
            # Raster rows point down. Light from above therefore enters through the low Y index.
            incident = transmittance(density * (axis_length[axis] / axis_length[0]), axis, positive != (axis == 1))
            channels.append((incident * visibility).sum(axis=0) * inverse_mass)
        lighting.append(np.stack(channels, axis=-1))
    return opacity[..., None], np.dstack((flow, np.zeros_like(opacity))), *lighting, visible_surface_normal(visibility, projected)


def render_atlases():
    tiles = FRAME_COLUMNS * VARIANT_COLUMNS
    images = {key: np.zeros((tile * tiles, tile * tiles, channels), np.uint8) for key, tile, channels in
              (("density", TILE, 1), ("flow", TILE, 3), ("light_positive", TILE, 3),
               ("light_negative", TILE, 3), ("normal", NORMAL_TILE, 3))}
    for variant, breaker in enumerate(BREAKERS):
        sheet = launch_sheet(breaker)
        for frame in range(FRAME_COUNT):
            column = variant % VARIANT_COLUMNS * FRAME_COLUMNS + frame % FRAME_COLUMNS
            row = variant // VARIANT_COLUMNS * FRAME_COLUMNS + frame // FRAME_COLUMNS
            parcels = visible_parcels(sheet, FIRST_SAMPLE_SECONDS + frame * FRAME_SECONDS)
            for image, field in zip(images.values(), frame_textures(trilinear_splat(*parcels)), strict=True):
                h, w = field.shape[:2]
                image[row*h:(row+1)*h, column*w:(column+1)*w] = np.rint(np.clip(field, 0, 1) * 255).astype(np.uint8)
    return images


def bake():
    destination = Path(__file__).resolve().parents[1] / "art"
    destination.mkdir(exist_ok=True)
    for channel, pixels in render_atlases().items():
        image = Image.fromarray(pixels.squeeze())
        image.save(destination / f"spray_{channel}.png", compress_level=9)


if __name__ == "__main__":
    bake()
