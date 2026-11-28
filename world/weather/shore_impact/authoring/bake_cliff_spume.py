"""Bake three shore-impact aerosol volumes (linear thickness, view normal XY, sky visibility)."""

import argparse
from dataclasses import dataclass
from pathlib import Path

import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter, map_coordinates

from bake_shore_spray import soft_ramp


TILE, DEPTH, FRAMES = 256, 40, 20
DEPTH_SPAN = 0.46
ROOT_V = 0.95
LAYOUT = (10, 6)
GRAVITY = 10.4
STREAMS = 460
PARCELS = 215000
LEE_SHEET_Z = -0.016
TARGET = Path(__file__).resolve().parents[1] / "art/cliff_spume.png"


@dataclass
class Injection:
    form: int
    birth: np.ndarray
    start: np.ndarray
    speed: np.ndarray
    release: np.ndarray
    drift: np.ndarray
    mass: np.ndarray
    fine: np.ndarray


def noise_table(seed):
    field = np.random.default_rng(seed).normal(size=(32, 32, 32)).astype("float32")
    field = gaussian_filter(field, 0.70, mode="wrap")
    return field / field.std()


def noise(table, point, frequency, offset):
    coords = (point * frequency + np.asarray(offset)[:, None]).astype("float32")
    return map_coordinates(table, coords, order=1, mode="grid-wrap", prefilter=False)


def launch_profile(form, across):
    if form == 0:
        return 3.30 - 0.85 * across ** 2 + 0.54 * np.exp(-((across + 0.35) / 0.26) ** 2), 0.50 * across - 0.045
    if form == 1:
        counterjet = np.exp(-((across + 0.70) / 0.27) ** 2)
        return 2.44 + 0.94 * soft_ramp(across + 0.46, 0.92) + 0.34 * counterjet, 0.28 + 1.15 * across
    return 2.85 + 0.58 * across + 0.33 * np.exp(-((across + 0.34) / 0.28) ** 2), -0.12 + 0.48 * across


def injection(form):
    rng = np.random.default_rng(97451 + form * 401)
    seams = rng.choice([-0.79, -0.44, -0.14, 0.24, 0.56, 0.85], STREAMS, p=[0.10,0.22,0.23,0.18,0.18,0.09])
    across = np.clip(seams + rng.normal(0, 0.14, STREAMS), -1.0, 1.0)
    speed_y, speed_x = launch_profile(form, across)
    speed_y *= rng.uniform(0.84, 1.16, STREAMS)
    width = (0.026, 0.104, 0.100)[form]
    sheet = np.stack((width * across, rng.uniform(-0.008, 0.012, STREAMS), rng.normal(0, 0.031, STREAMS)))
    speed = np.stack((speed_x + rng.normal(0, 0.115, STREAMS), speed_y, rng.normal(0, 0.29, STREAMS)))
    source_id = rng.integers(0, STREAMS, PARCELS)
    start = sheet[:, source_id] + rng.normal(size=(3, PARCELS)) * np.array([[0.008], [0.004], [0.006]])
    velocity = speed[:, source_id] * rng.normal(1, 0.042, PARCELS) + rng.normal(size=(3, PARCELS)) * 0.053
    pulse = rng.uniform(0.015, 0.17, STREAMS)[source_id]
    birth = np.maximum(0.0, pulse + rng.normal(0, 0.030, PARCELS)) + 0.32 * rng.beta(1.0, 3.3, PARCELS)
    fine = rng.random(PARCELS) < 0.58
    release = np.clip(rng.normal(0.195, 0.055, STREAMS)[source_id] + rng.normal(0, 0.038, PARCELS), 0.060, 0.34)
    drift = rng.normal(size=(3, PARCELS)) * np.array([[0.095], [0.074], [0.067]])
    mass = rng.uniform(0.60, 1.40, PARCELS) * np.exp(-2.2 * np.maximum(0, birth - 0.17))
    if form == 1:
        mass *= 0.72 + 1.68 * soft_ramp(across[source_id] + 0.39, 1.0)
    if form == 2:
        lee = start[2] > LEE_SHEET_Z
        velocity[1] *= np.where(lee, 1.0, 0.86)
        mass *= np.where(lee & (across[source_id] < -0.36), 1.60, 1.0)
        release, drift = shear_exits(across[source_id], lee, velocity, release, drift, rng)
    return Injection(form, birth, start, velocity, release, drift, mass, fine)


def shear_exits(across, lee, speed, release, drift, rng):
    # The thin lip sheds at several heights. Drag arrests its rise while tangential momentum stretches each ribbon.
    band = np.digitize(across, (-0.36, 0.34))
    height = np.choose(band, (0.135, 0.285, 0.47)) + rng.normal(0.0, 0.010, across.size)
    height = np.minimum(height, 0.47 * speed[1]**2 / GRAVITY)
    shed = (speed[1] - np.sqrt(np.maximum(0, speed[1]**2 - 2 * GRAVITY * height))) / GRAVITY
    release = np.where(lee, shed, release)
    spread = rng.beta(0.90, 2.0, across.size)
    drift[0] += lee * (0.32 + 1.65 * spread) * np.choose(band, (1.87, 1.14, 0.92))
    drift[1] += lee * np.choose(band, (-0.015, 0.010, 0.032))
    return release, drift


def bend_lee_ribbons(source, position, air):
    # Seaward mist is entrained along the rock lip. The sheltered portion leaves the same impact as a slower upright plume.
    wake = (source.start[2] > LEE_SHEET_Z) * soft_ramp(air, 0.11)
    release = source.release
    base = source.start + source.speed * release
    base[1] -= 0.5 * GRAVITY * release ** 2
    speed = np.maximum(0, source.drift[0])
    runout = 0.19 + 0.31 * np.clip(speed / 1.85, 0, 1)
    reach = runout * (1.0 - np.exp(-speed * air / runout))
    lift = np.minimum(0.55, np.maximum(0, base[1]))
    wave = np.sin(15 * reach - 8 * lift + 19 * source.start[2])
    endpoint = base[1] + reach * (-0.060 + 0.72 * lift) + wave * (0.010 + 0.044 * reach) + 0.30 * source.drift[1] * air
    position[0] += wake * (base[0] + reach - position[0])
    position[1] += wake * (endpoint - position[1])
    return wake


def positions(source, time, table):
    age = np.maximum(0, time - source.birth)
    attached = np.where(source.fine, np.minimum(age, source.release), age)
    air = age - attached
    position = source.start + source.speed * attached
    position[1] -= 0.5 * GRAVITY * attached ** 2
    release_speed = source.speed.copy()
    release_speed[1] -= GRAVITY * source.release
    inertia = (1 - np.exp(-7.4 * air)) / 7.4
    position += release_speed * inertia + source.drift * air
    position[1] -= 0.18 * (air - inertia)
    if source.form == 1:
        travel = np.maximum(0, position[0] - source.start[0])
        position[0] += -travel + np.log1p(1.8 * travel) / 1.8
    wake = bend_lee_ribbons(source, position, air) if source.form == 2 else 0
    # Rippling sheets shear into frayed, connected filaments. Sample a convected 3-D field for temporal coherence.
    material = position.copy()
    material[1] -= 0.48 * time
    scale = soft_ramp(age, 0.19) * (0.022 + 0.080 * air) * (1.0 - 0.76 * wake)
    for axis in range(3):
        bend = noise(table, material, 7.4, (4 + 8 * axis, 6, 2 + 3 * axis))
        fold = noise(table, material, 21, (7 + 6 * axis, 8, 4 + 9 * axis))
        position[axis] += scale * (bend + 0.33 * fold)
    return position, age, air, material


def weights(source, pos, age, air, material, time, table):
    sheet = material * np.array([[1.0], [0.79], [0.57]])
    erosion = 0.74 * noise(table, sheet, 8.0, (4, 2, 7)) + 0.39 * noise(table, sheet, 29.0, (9, 4, 5))
    grain = 0.75 + 0.68 * np.tanh(1.22 * erosion)
    envelope = soft_ramp(1.0 - time, 0.27) * (1.0 - soft_ramp(air - 0.29, 0.52))
    edge = soft_ramp(0.487 - np.abs(pos[0]), 0.050) * soft_ramp(0.923 - pos[1], 0.065)
    # Light mist persists above falling water; the dense liquid disappears promptly on re-entry.
    wet = soft_ramp(pos[1] + 0.012, 0.022) * soft_ramp(age, 0.025)
    breakup = 1.0 - 0.89 * soft_ramp(age - 0.75 * source.speed[1] / GRAVITY, 0.26) * (~source.fine)
    if source.form != 0:
        grain *= torn_sheet(source.form, material, pos, air, age, time, table)
        if source.form == 2:
            downstream = soft_ramp(pos[0] - source.start[0] - 0.065, 0.34) * soft_ramp(air, 0.14)
            thread = material * np.array([[0.83], [3.4], [0.34]])
            thread[1] -= (0.13 * pos[0] + 0.016 * np.sin(19 * pos[0])) * 3.4
            vapour = soft_ramp(noise(table, thread, 16, (10, 2, 9)) + 0.62, 1.28)
            grain *= 1.0 - downstream * (0.86 - 0.36 * vapour)
        toe = 0.019 * (1.0 - np.cos(38 * pos[0] - 23 * pos[2] + 3.2 * time))
        toe += 0.007 * np.sin(81 * pos[0] + 47 * pos[2] - 5.3 * time)
        wet *= soft_ramp(pos[1] - toe + 0.005, 0.048)
        breakup *= 1.0 - 0.70 * (~source.fine) * soft_ramp(age - source.speed[1] / GRAVITY, 0.19)
    return source.mass * grain * envelope * edge * wet * breakup * np.exp(-2.7 * air)


def torn_sheet(form, material, pos, air, age, time, table):
    # An elongated low-density fold lets the cliff show through between the denser windward ligaments.
    flow = material.copy()
    flow[0] = (pos[0] - 0.32 * air) * 0.61
    flow[1] = (pos[1] - 0.23 * pos[0] - 0.22 * time) * 1.45
    flow[2] *= 0.38
    strands = noise(table, flow, 7.1, (0.23, 6.3, 3.1)) + 0.30 * noise(table, flow, 21, (3, 2, 7))
    surface = soft_ramp(pos[1]-0.08, 0.24) * soft_ramp(age, 0.16)
    contrast = 0.76 if form == 2 else 0.53
    return 1.0 - surface * contrast * (1.0 - soft_ramp(strands + 0.58, 0.87))


def voxelize(pos, weight, sigma):
    cells = np.floor((pos * np.array([[1], [-1], [1 / DEPTH_SPAN]]) +
                      np.array([[0.5], [ROOT_V], [0.5]])) * np.array([[TILE], [TILE], [DEPTH]])).astype(np.int32)
    x, y, z = cells
    valid = (x >= 0) & (x < TILE) & (y >= 0) & (y < TILE) & (z >= 0) & (z < DEPTH)
    flat = (z[valid] * TILE + y[valid]) * TILE + x[valid]
    volume = np.bincount(flat, weight[valid], minlength=DEPTH*TILE*TILE).reshape(DEPTH, TILE, TILE).astype("float32")
    return gaussian_filter(volume, sigma=sigma, mode="constant", truncate=3.1)


def density(source, time, table):
    pos, age, air, material = positions(source, time, table)
    mass = weights(source, pos, age, air, material, time, table)
    fog = source.fine & (air > 0)
    haze = soft_ramp(air, 0.17)
    liquid = voxelize(pos[:, ~fog], mass[~fog], (0.64, 0.94, 0.83))
    young = voxelize(pos[:, fog], (mass * (1.0 - haze))[fog], (1.08, 1.53, 1.28))
    old_kernel = (1.56, 1.64, 2.30) if source.form == 2 else (1.73, 2.75, 2.33)
    old = voxelize(pos[:, fog], (mass * haze)[fog], old_kernel)
    return 0.093 * (liquid + 0.88 * young + 0.79 * old)


def project(volume):
    z_step = DEPTH_SPAN / DEPTH
    transmission = np.exp(-1.8 * (np.cumsum(volume[::-1], axis=0)[::-1] - 0.5 * volume))
    visible = volume * transmission
    mass = np.maximum(visible.sum(axis=0), 1e-6)
    above = (np.cumsum(volume, axis=1) - 0.5 * volume) / (TILE * z_step)
    overhead = np.sum(visible * np.exp(-1.40 * above), axis=0) / mass
    seaward = np.sum(visible * transmission, axis=0) / mass
    sky = 0.74 * overhead + 0.26 * seaward
    # A gradient through the projected front surface retains relief in overlapping curtains and fine tendrils.
    front = (visible * np.linspace(0, DEPTH_SPAN, DEPTH, dtype="float32")[:, None, None]).sum(axis=0)
    fine = gaussian_filter(front, 1.5) / np.maximum(gaussian_filter(mass, 1.5), 1e-6)
    coarse = gaussian_filter(front, 4.2) / np.maximum(gaussian_filter(mass, 4.2), 1e-6)
    gy, gx = np.gradient(0.66 * coarse + 0.19 * fine, 1.0 / TILE)
    norm = np.sqrt(1 + gx*gx + gy*gy)
    thickness = 1 - np.exp(-volume.sum(axis=0))
    occupied = soft_ramp(thickness, 0.052)
    return np.stack((thickness, 0.5 - 0.5 * occupied*gx/norm, 0.5 + 0.5 * occupied*gy/norm,
                     1.0 - occupied * (1.0 - sky)), axis=-1)


def lit(frame, warm):
    r, g, b, a = np.moveaxis(frame, -1, 0)
    nx, ny = 2*g-1, 2*b-1
    nz = np.sqrt(np.maximum(0, 1-nx*nx-ny*ny))
    light = np.maximum(0, (0.65 if warm else -0.65)*nx + 0.54*ny + 0.53*nz)
    shade = a[..., None]
    fill = np.array((0.24, 0.34, 0.42)) + shade * (0.29, 0.32, 0.33)
    key = np.array((0.54, 0.41, 0.26) if warm else (0.37, 0.45, 0.52))
    water = fill + np.sqrt(light[...,None]) * key * (0.28 + 0.72*shade)
    opacity = (1.0 - np.exp(-2.4*r))[..., None]
    return Image.fromarray(np.uint8(255 * np.clip(water*opacity + (1-opacity)*(0.095,0.14,0.17), 0, 1)))


def bake(args):
    atlas = Image.new("RGBA", (TILE * LAYOUT[0], TILE * LAYOUT[1]))
    proof = Image.new("RGB", (7 * 160, 6 * 160))
    samples = (2, 4, 6, 8, 10, 13, 16)
    for form in range(3):
        source, table = injection(form), noise_table(879 + form)
        for step, time in enumerate(np.linspace(0, 1, FRAMES)):
            frame = project(density(source, time, table))
            layer = form * FRAMES + step
            tile = Image.fromarray(np.uint8(np.rint(255 * np.clip(frame, 0, 1))))
            atlas.paste(tile, (layer % LAYOUT[0] * TILE, layer // LAYOUT[0] * TILE))
            if args.preview and step in samples:
                for warm in (False, True):
                    picture = lit(frame, warm).resize((160, 160), Image.Resampling.LANCZOS)
                    proof.paste(picture, (samples.index(step)*160, (form*2+int(warm))*160))
        print(f"Projected form {form}.", flush=True)
    atlas.save(args.out)
    if args.preview:
        proof.save(args.preview)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, default=TARGET)
    parser.add_argument("--preview", type=Path)
    bake(parser.parse_args())
