"""Bake coast-local density, signed motion, visible-surface normals and six-way scattering."""

from argparse import ArgumentParser
from dataclasses import dataclass
from enum import Enum
from math import ceil
from pathlib import Path

import numpy as np
from PIL import Image


TILE = 192
NORMAL_TILE = TILE // 2
FRAME_COLUMNS = 8
FRAME_ROWS = 6
FRAME_COUNT = FRAME_COLUMNS * FRAME_ROWS
LEGACY_TILE = 128
LEGACY_FRAME_COLUMNS = 4
SPRAY_VARIANT_COLUMNS = 2
SURGE_VARIANT_COLUMNS = 4
DEPTH_SLICES = 40
SPRITE_METERS = 5.8
DEPTH_METERS = 2.4
SEA_AT_V = 0.965
FRAME_SECONDS = 0.12
FIRST_SAMPLE_SECONDS = 0.045
GRAVITY_MPS2 = 9.81
FLOW_UV_RANGE = 0.5
FLOW_PADDING_PIXELS = 20
PARTICLE_COUNT = 64000
# Keep the optical mass per projected pixel constant when increasing the film resolution.
SURGE_PARCEL_COUNT = 405000
SURGE_DURATION_S = 2.25
SURGE_FRAME_SECONDS = 0.15
BURST_LAST_FRAME = 12
BURST_END_SECONDS = 0.35
RIM_SPOKES = 8
RIM_PADDING_UV = 0.048
RIM_MASS_FRACTION = 0.12
SURGE_ATLAS_COVERAGE = 0.80
SURGE_WATER_BLEND_M = 0.16
SURGE_EDGE_BLEND_M = 0.42
SURGE_EDGE_INSET_M = 0.11
EMPTY = 1e-6
MIN_NORMAL_MASS = 1 / 255
FULL_NORMAL_MASS = 0.16


class AtlasFamily(Enum):
    COLUMN = "spray"
    SURGE = "surge"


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

@dataclass(frozen=True)
class SurgeProfile:
    seed: int
    half_span: float
    pulse: float
    lift: float
    spread: float
    lean: float
    bias: float
    curl: float
    ribs: int
    density: float
    split: float = 0.0
    lace: float = 0.0


@dataclass(frozen=True)
class SurgeSheet:
    parcels: tuple
    roll_phase: np.ndarray
    roll_radius: np.ndarray


# Layout follows the family indices used by the surge material.
SURGES = (
    SurgeProfile(1871, 0.63, 0.72, 10.9, 0.78, -0.14, -0.06, 0.26, 2, 1.18),  # Crown
    SurgeProfile(2281, 0.64, 0.84, 9.7, 0.87, 1.12, 0.24, 0.42, 3, 1.10),  # Leaning wall
    SurgeProfile(2521, 0.89, 0.76, 9.1, 1.80, -0.22, -0.03, 0.23, 5, 0.94),  # Fan
    SurgeProfile(2797, 0.67, 1.05, 9.2, 1.53, -0.75, -0.25, 0.39, 5, 0.74, 0.11, 0.48),  # Torn flank
    SurgeProfile(3053, 0.92, 0.78, 7.7, 1.17, 1.25, -0.16, 0.53, 3, 0.92),  # Skimming roll
    SurgeProfile(3301, 0.46, 0.97, 9.8, 1.19, -0.03, -0.19, 0.33, 3, 1.02, 0.40),  # Split reef
    SurgeProfile(3557, 1.05, 1.38, 6.1, 1.58, -0.25, 0.04, 0.20, 4, 1.16),  # Apron
    SurgeProfile(3911, 1.22, 1.52, 4.6, 1.61, 0.48, -0.09, 0.22, 6, 0.63, 0.0, 0.39),  # Runout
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


def launch_surge(profile):
    rng = np.random.default_rng(profile.seed)
    across = rng.uniform(-1, 1, SURGE_PARCEL_COUNT)
    shoulder = np.sqrt(1 - across**2)
    feeder = rng.random(across.size) < 0.34
    birth = profile.pulse * rng.beta(1.55, 3.2, across.size)
    birth += feeder * rng.uniform(0.24, 0.80, across.size) + 0.15 * (1 - shoulder)
    birth += 0.38 * profile.split * np.clip(across, 0, None)
    fold = face_relief(across * 3 + birth * 3, birth * 6, rng)
    grain = face_relief(across * 17, birth * 17, rng)
    phase = np.pi * profile.ribs * across + 5.0 * birth + 2.35 * fold
    depth = 0.34 * np.sin(phase) + 0.25 * grain
    position = np.stack((across * profile.half_span + np.sign(across) * profile.split - 0.3 * profile.lean,
                         rng.uniform(0, 0.15, across.size), depth + rng.normal(0, 0.15, across.size)))
    velocity = surge_launch_velocity(profile, across, shoulder, birth, fold, phase, feeder, rng)
    mist = rng.random(across.size) < 0.17
    ligament = np.exp(-3.0 * np.abs(1.2 * grain + fold))
    texture = (0.93 + 0.21 * np.cos(phase) + 0.14 * grain) * (1.0 + profile.lace * (2.4 * ligament - 1.0))
    mass = rng.uniform(0.080, 0.145, across.size) * profile.density * texture
    mass *= np.where(mist, 0.19, np.where(feeder, 1.12, 1.0))
    drag = rng.uniform(0.10, 0.28, across.size) + 0.22 * mist
    roll_radius = profile.curl * (0.62 + 0.38 * shoulder) * np.where(feeder, 0.42, 1.0)
    return SurgeSheet((position, velocity, birth, mass, drag), phase, roll_radius)


def surge_launch_velocity(profile, across, shoulder, birth, fold, phase, feeder, rng):
    crest = 0.65 + 0.35 * shoulder + profile.bias * across
    lift = profile.lift * crest * (1.0 - 0.32 * birth) + 0.50 * np.cos(phase) + 0.35 * fold
    lift += rng.normal(0, 0.55, lift.size)
    lift[feeder] *= rng.uniform(0.42, 0.76, feeder.sum())
    lateral = (profile.spread * across + profile.lean) * (0.72 + 0.44 * shoulder)
    lateral += 0.27 * fold + 0.26 * np.sin(phase)
    depth = 0.24 * np.sin(phase + 2.5 * birth) + 0.37 * fold
    shape = (3, across.size)
    return np.stack((lateral, lift, depth)) + rng.normal(0, [[0.24], [0.0], [0.21]], shape)


def ballistic_parcels(sheet, clock):
    origin, velocity, birth, mass, drag = sheet
    age = np.maximum(clock - birth, 0)
    inertia = -np.expm1(-drag * age) / drag
    position = origin + velocity * inertia
    position[1] -= GRAVITY_MPS2 * (age - inertia) / drag
    speed = velocity * np.exp(-drag * age)
    speed[1] -= GRAVITY_MPS2 * inertia
    return position, speed, age, birth, mass


def visible_parcels(sheet, clock):
    position, speed, _, birth, mass = ballistic_parcels(sheet, clock)
    visible = (clock >= birth) & (position[1] >= 0)
    return position[:, visible], speed[:, visible], mass[visible]


def roll_surge(position, speed, age, phase, radius):
    turn_speed = 3.4
    angle = phase - turn_speed * age
    growth = 1.0 - np.exp(-2.9 * age)
    growth_speed = 2.9 * (1.0 - growth)
    path = np.stack((np.sin(angle), 0.52 * np.cos(angle), 0.48 * np.sin(angle + 0.9)))
    tangent = np.stack((-np.cos(angle), 0.52 * np.sin(angle), -0.48 * np.cos(angle + 0.9)))
    position += radius * growth * path
    speed += radius * (growth_speed * path + growth * turn_speed * tangent)


def soft_ramp(distance, span):
    fraction = np.clip(distance / span, 0.0, 1.0)
    return fraction**2 * (3 - 2 * fraction)


def visible_surge_parcels(sheet, clock):
    position, speed, age, birth, mass = ballistic_parcels(sheet.parcels, clock)
    roll_surge(position, speed, age, sheet.roll_phase, sheet.roll_radius)
    spray_m = SPRITE_METERS / SURGE_ATLAS_COVERAGE
    border = np.minimum(spray_m / 2 - np.abs(position[0]), SEA_AT_V * spray_m - position[1])
    coverage = soft_ramp(border - SURGE_EDGE_INSET_M, SURGE_EDGE_BLEND_M)
    coverage *= soft_ramp(position[1], SURGE_WATER_BLEND_M) * soft_ramp(clock - birth, 0.06)
    coverage *= np.exp(-0.95 * np.maximum(0.0, age - 0.78))
    visible = coverage > EMPTY
    return position[:, visible], speed[:, visible], mass[visible] * coverage[visible]


def voxel_coordinates(position, tile=TILE):
    x, y, z = position
    return ((x / SPRITE_METERS + 0.5) * tile - 0.5,
            (SEA_AT_V - y / SPRITE_METERS) * tile - 0.5,
            (z / DEPTH_METERS + 0.5) * DEPTH_SLICES - 0.5)


def trilinear_splat(position, speed, mass, tile=TILE):
    x, y, z = voxel_coordinates(position, tile)
    ix, iy, iz = (np.floor(v).astype(np.int32) for v in (x, y, z))
    u, v, w = x - ix, y - iy, z - iz
    shape = (DEPTH_SLICES, tile, tile)
    total = np.prod(shape)
    volumes = np.zeros((3, total), dtype=np.float32)
    for dz, wz in enumerate((1 - w, w)):
        for dy, wy in enumerate((1 - v, v)):
            for dx, wx in enumerate((1 - u, u)):
                valid = ((ix + dx >= 0) & (ix + dx < tile) & (iy + dy >= 0) & (iy + dy < tile)
                         & (iz + dz >= 0) & (iz + dz < DEPTH_SLICES))
                at = (iz[valid] + dz) * tile**2 + (iy[valid] + dy) * tile + ix[valid] + dx
                amount = (mass * wx * wy * wz)[valid]
                for channel, values in enumerate((amount, amount * speed[0, valid], -amount * speed[1, valid])):
                    volumes[channel] += np.bincount(at, weights=values, minlength=total)
    return volumes.reshape((3,) + shape)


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
    half = projected.shape[0] // 2
    reduced = moments.reshape(half, 2, half, 2, 2).mean(axis=(1, 3))
    # Filter moments before dividing so empty neighbors cannot drag the front surface back to the origin.
    padded = np.pad(reduced, ((1, 1), (1, 1), (0, 0)), mode="edge")
    rows = (padded[:-2] + 2 * padded[1:-1] + padded[2:]) * 0.25
    smooth = (rows[:, :-2] + 2 * rows[:, 1:-1] + rows[:, 2:]) * 0.25
    return reduced[..., 0], smooth[..., 0], smooth[..., 1]


def visible_surface_normal(visibility, projected):
    coverage, mass, depth_mass = normal_moments(visibility, projected)
    depth = depth_mass / np.maximum(mass, EMPTY)
    # The quotient rule avoids a fictitious cliff where a neighbor has no water.
    cell_m = SPRITE_METERS / coverage.shape[0]
    row_mass, col_mass = np.gradient(mass, cell_m)
    row_flux, col_flux = np.gradient(depth_mass, cell_m)
    confidence = np.clip((coverage - MIN_NORMAL_MASS) / FULL_NORMAL_MASS, 0, 1)
    gain = confidence / np.maximum(mass, EMPTY)
    right = -(col_flux - depth * col_mass) * gain
    up = (row_flux - depth * row_mass) * gain
    normal = np.stack((right, up, np.ones_like(right)), axis=-1)
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
    return (128 + 127 * normal) / 255


def water_section(density, opacity):
    # Mass quantiles ignore isolated spray in front of or behind the connected water core.
    mass = np.cumsum(density, axis=0)
    back = np.argmax(mass >= 0.10 * mass[-1], axis=0)
    front = np.argmax(mass >= 0.90 * mass[-1], axis=0)
    thickness = (front - back + 1) / DEPTH_SLICES
    return np.dstack((opacity, thickness * (opacity > EMPTY), (front + 0.5) / DEPTH_SLICES))


def frame_textures(volumes, frame_seconds, with_section):
    density, x_flux, y_flux = volumes
    front = transmittance(density, axis=0, from_high=True)
    visibility = density * front
    projected = visibility.sum(axis=0)
    inverse_mass = 1 / np.maximum(projected, EMPTY)
    opacity = -np.expm1(-density.sum(axis=0))
    velocity = np.stack(((x_flux * front).sum(axis=0), (y_flux * front).sum(axis=0)), axis=-1)
    flow = velocity * inverse_mass[..., None] * (frame_seconds / SPRITE_METERS / FLOW_UV_RANGE)
    flow = 0.5 + extrapolate_flow(flow, opacity > 1 / 255)
    pixel_m = SPRITE_METERS / projected.shape[0]
    axis_length = (DEPTH_METERS / DEPTH_SLICES, pixel_m, pixel_m)
    lighting = []
    for positive in (True, False):
        channels = []
        for axis in (2, 1, 0):
            # Raster rows point down. Light from above therefore enters through the low Y index.
            incident = transmittance(density * (axis_length[axis] / axis_length[0]), axis, positive != (axis == 1))
            channels.append((incident * visibility).sum(axis=0) * inverse_mass)
        lighting.append(np.stack(channels, axis=-1))
    section = water_section(density, opacity) if with_section else opacity[..., None]
    return section, np.dstack((flow, np.zeros_like(opacity))), *lighting, visible_surface_normal(visibility, projected)


def sample_clock(frame, frame_seconds, surge):
    if not surge:
        return FIRST_SAMPLE_SECONDS + frame * frame_seconds
    if frame <= BURST_LAST_FRAME:
        return FIRST_SAMPLE_SECONDS + (BURST_END_SECONDS - FIRST_SAMPLE_SECONDS) * frame / BURST_LAST_FRAME
    tail = (frame - BURST_LAST_FRAME) / (FRAME_COUNT - 1 - BURST_LAST_FRAME)
    end = FIRST_SAMPLE_SECONDS + SURGE_DURATION_S
    return BURST_END_SECONDS + (end - BURST_END_SECONDS) * tail * (1 + tail) * 0.5


def allocate_atlases(breakers, variant_columns, surge, tile=TILE, frame_columns=FRAME_COLUMNS, frame_rows=FRAME_ROWS):
    columns = frame_columns * variant_columns
    rows = frame_rows * ceil(len(breakers) / variant_columns)
    return {key: np.zeros((size * rows, size * columns, channels), np.uint8) for key, size, channels in
              (("density", tile, 3 if surge else 1), ("flow", tile, 3), ("light_positive", tile, 3),
               ("light_negative", tile, 3), ("normal", tile // 2, 3))}


def visible_rim(alpha):
    peak = alpha.max()
    if peak < EMPTY:
        return np.tile([0.5, SEA_AT_V], (RIM_SPOKES, 1))
    occupied = alpha >= RIM_MASS_FRACTION * peak
    columns = np.flatnonzero(occupied.any(axis=0))
    # Median column tops suppress isolated spray flecks while preserving the two outside shoulders.
    tops = np.argmax(occupied[:, columns], axis=0)
    points = []
    for index in np.rint(np.linspace(0, len(columns) - 1, RIM_SPOKES)).astype(int):
        neighbors = np.abs(columns - columns[index]) <= 2
        points.append([columns[index] + 0.5, np.median(tops[neighbors]) + 0.5])
    return np.asarray(points) / TILE


def cutout_outline(mask):
    y, x = np.nonzero(mask)
    if not x.size:
        raise ValueError("A surge variant must contain visible water.")
    points = (np.column_stack((x, y)) + 0.5) / TILE
    angles = np.arange(RIM_SPOKES) * (2 * np.pi / RIM_SPOKES) - np.pi / 2
    axes = np.column_stack((np.cos(angles), np.sin(angles)))
    support = (points @ axes.T).max(axis=0) + RIM_PADDING_UV
    support[::2] = np.minimum(support[::2], [0, 1, 1, 0])
    vertices = []
    for spoke in range(RIM_SPOKES):
        pair = [spoke - 1, spoke]
        vertices.append(np.linalg.solve(axes[pair], support[pair]))
    return np.clip(vertices, 0, 1)


def pack_frame(images, fields, column, row):
    if len(fields) != len(images):
        raise ValueError("The projection must produce one field per atlas channel.")
    for image, field in zip(images.values(), fields):
        h, w = field.shape[:2]
        image[row*h:(row+1)*h, column*w:(column+1)*w] = np.rint(np.clip(field, 0, 1) * 255).astype(np.uint8)


def render_atlases(breakers, launch, visible, frame_seconds, atlas_coverage, variant_columns, surge):
    tile, columns, rows = (TILE, FRAME_COLUMNS, FRAME_ROWS) if surge else (LEGACY_TILE, LEGACY_FRAME_COLUMNS, LEGACY_FRAME_COLUMNS)
    images = allocate_atlases(breakers, variant_columns, surge, tile, columns, rows)
    rims = np.empty((len(breakers), columns * rows, RIM_SPOKES * 2, 2))
    for variant, breaker in enumerate(breakers):
        sheet = launch(breaker)
        occupied = np.zeros((tile, tile), dtype=bool)
        for frame in range(columns * rows):
            column = variant % variant_columns * columns + frame % columns
            row = variant // variant_columns * rows + frame // columns
            position, speed, mass = visible(sheet, sample_clock(frame, frame_seconds, surge))
            position[:2] *= atlas_coverage
            speed[:2] *= atlas_coverage
            fields = frame_textures(trilinear_splat(position, speed, mass, tile), frame_seconds, surge)
            if surge:
                alpha = fields[0][..., 0]
                occupied |= alpha > 1 / 510
                rims[variant, frame, :RIM_SPOKES] = visible_rim(alpha)
            pack_frame(images, fields, column, row)
        if surge:
            rims[variant, :, RIM_SPOKES:] = cutout_outline(occupied)
        print(f"Projected variant {variant + 1}/{len(breakers)}", flush=True)
    if surge:
        coords = rims.reshape(-1, RIM_SPOKES * 2, 2)
        images["rim"] = np.rint(np.dstack((coords, np.zeros(coords.shape[:2]))) * 255).astype(np.uint8)
    return images


def bake(family, breakers, launch, visible, frame_seconds, variant_columns, atlas_coverage=1.0):
    destination = Path(__file__).resolve().parents[1] / "art"
    destination.mkdir(exist_ok=True)
    atlases = render_atlases(breakers, launch, visible, frame_seconds, atlas_coverage, variant_columns, family is AtlasFamily.SURGE)
    for channel, pixels in atlases.items():
        image = Image.fromarray(pixels.squeeze())
        image.save(destination / f"{family.value}_{channel}.png", compress_level=9)


if __name__ == "__main__":
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("--surge", action="store_true", help="Bake the eight storm impact and return-water shapes.")
    if parser.parse_args().surge:
        bake(AtlasFamily.SURGE, SURGES, launch_surge, visible_surge_parcels, SURGE_FRAME_SECONDS,
             SURGE_VARIANT_COLUMNS, SURGE_ATLAS_COVERAGE)
    else:
        bake(AtlasFamily.COLUMN, BREAKERS, launch_sheet, visible_parcels, FRAME_SECONDS, SPRAY_VARIANT_COLUMNS)
