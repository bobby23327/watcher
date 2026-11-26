"""Assemble the SDR evidence and raw timings from the OilPaintComparison replay."""

import csv
import json
import math
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

import numpy as np
from PIL import Image, ImageDraw, ImageFont


ROOT = Path(__file__).resolve().parents[1]
CAPTURES = ROOT / ".godot" / "oil-paint-first-pass"
MEDIA = ROOT / "docs" / "media"
RESOLUTIONS = (720, 1080, 2160)
STAGES = ("ranked", "soft", "reference")
JPEG_QUALITY = 94
BACKGROUND = "#171c24"
TEXT = "#f0f4f7"
MARGIN = 14
LABEL_HEIGHT = 33
FONT = ImageFont.truetype("arial.ttf", 17)
PAN_FRAMES = 48
PAN_SPAN_DEGREES = 2.4
HEADLAND_FOV = 34
HEADLAND_SIGHTLINE = (-60.0, -19.5, -96.0)
PAN_REGIONS = {"west_cliff": (104, 399, 355, 519), "main_island": (612, 343, 999, 540)}


def render(stage, filename, width, crop=None):
    with Image.open(CAPTURES / stage / filename) as raw:
        image = raw.convert("RGB")
    if crop:
        image = image.crop(tuple(round(value * side) for value, side in zip(crop, image.size * 2)))
    return image.resize((width, round(width * image.height / image.width)), Image.Resampling.LANCZOS)


def grid(rows):
    row_heights = [max(image.height for _, image in row) + LABEL_HEIGHT for row in rows]
    width = max(sum(image.width for _, image in row) + MARGIN * (1 + len(row)) for row in rows)
    canvas = Image.new("RGB", (width, sum(row_heights) + MARGIN * (len(rows) + 1)), BACKGROUND)
    draw = ImageDraw.Draw(canvas)
    y = MARGIN
    for row, height in zip(rows, row_heights):
        x = MARGIN
        for label, image in row:
            draw.text((x, y + 3), label, font=FONT, fill=TEXT)
            canvas.paste(image, (x, y + LABEL_HEIGHT))
            x += image.width + MARGIN
        y += height + MARGIN
    return canvas


def write_soft_comparison():
    labels = ("A  Ranked coverage", "B  Soft weights, same radius")
    coast = [(label, render(stage, "1080-landscape-coast.png", 670))
             for stage, label in zip(STAGES, labels)]
    crop = (0.11, 0.36, 0.48, 0.73)
    relief = [("Cliff and bridge", render(stage, "1080-landscape-coast.png", 670, crop))
              for stage in STAGES[:2]]
    grid([coast, relief]).save(MEDIA / "oil-paint-soft-weights.jpg", quality=JPEG_QUALITY)


def write_scale_comparison():
    radii = {720: 8, 1080: 12, 2160: 24}
    crop = (0.38, 0.24, 0.96, 0.81)
    rows = []
    for height in RESOLUTIONS:
        name = f"{height}-landscape-coast.png"
        label = "4K" if height == 2160 else f"{height}p"
        rows.append([(f"{label}  B  Soft, 12 internal px", render("soft", name, 570, crop)),
                     (f"{label}  C  Soft, {radii[height]} internal px", render("reference", name, 570, crop))])
    grid(rows).save(MEDIA / "oil-paint-reference-scale.jpg", quality=JPEG_QUALITY)


def write_fixture_comparison():
    crop = (0.355, 0.39, 0.83, 0.60)
    labels = ("A  Ranked, 12 px", "B  Soft, 12 px", "C  Soft, reference scale")
    rows = [[(f"{height}p  {label}", render(stage, f"{height}-fixture.png", 382, crop))
             for stage, label in zip(STAGES, labels)] for height in RESOLUTIONS]
    grid(rows).save(MEDIA / "oil-paint-depth-fixture.jpg", quality=JPEG_QUALITY)


def write_pan_comparison():
    labels = ("A  Ranked coverage", "B  Soft weights", "C  Soft weights + reference scale")
    frames = [grid([[(label, render(stage, f"pan-{i:03d}.png", 425))
                     for stage, label in zip(STAGES, labels)]]) for i in range(PAN_FRAMES)]
    duration_ms = 42
    frames[0].save(MEDIA / "oil-paint-slow-pan.webp", save_all=True,
                   append_images=frames[1:] + frames[-2:0:-1], duration=duration_ms, loop=0, quality=84)


def percentile(values, fraction):
    ordered = sorted(values)
    return ordered[math.ceil(len(ordered) * fraction) - 1]


def write_timings():
    summary = MEDIA / "oil-paint-first-pass-timings.csv"
    raw = CAPTURES / "timings-all-samples.csv"
    with summary.open("w", newline="", encoding="utf-8") as summary_file, \
            raw.open("w", newline="", encoding="utf-8") as raw_file:
        totals, samples = csv.writer(summary_file), csv.writer(raw_file)
        totals.writerow(["run", "height", "preset", "scope", "samples", "p50_ms", "p95_ms", "p99_ms"])
        samples.writerow(["run", "height", "preset", "scope", "sample", "ms"])
        for stage in STAGES:
            directory = CAPTURES / stage
            for file in sorted(directory.glob("*-*.json")):
                add_timings(directory.name, file, totals, samples)


def add_timings(run, file, totals, samples):
    height, preset = file.stem.split("-")
    data = json.loads(file.read_text(encoding="utf-8"))
    oil, view = zip(*data["gpu_oil_and_viewport_ms"], strict=True)
    for scope, values in (("oil_gpu", oil), ("root_gpu", view), ("wall", data["wall_ms"])):
        tags = (run, height, preset, scope)
        quantiles = [f"{percentile(values, p):.3f}" for p in (0.5, 0.95, 0.99)]
        totals.writerow((*tags, len(values), *quantiles))
        samples.writerows((*tags, index, round(value, 6)) for index, value in enumerate(values))


def previous_pixel_grid(bounds):
    # Headland has a fixed eye position. Undo the one-frame world-yaw step before comparing pixels.
    eye = np.array(HEADLAND_SIGHTLINE)
    eye /= np.linalg.norm(eye)
    right = np.cross(eye, (0, 1, 0))
    right /= np.linalg.norm(right)
    camera_up = np.cross(right, eye)
    axis = (right[1], camera_up[1], -eye[1])
    width, height = 1280, 720
    focal = height / 2 / math.tan(math.radians(HEADLAND_FOV / 2))
    angle = math.radians(PAN_SPAN_DEGREES / (PAN_FRAMES - 1))
    x0, y0, x1, y1 = bounds
    y, x = np.mgrid[y0:y1, x0:x1]
    ray = np.stack(((x + 0.5 - width / 2) / focal, -(y + 0.5 - height / 2) / focal, -np.ones_like(x)), axis=-1)
    previous = (ray * math.cos(angle) + np.cross(axis, ray) * math.sin(angle)
                + np.sum(ray * axis, axis=-1)[..., None] * axis * (1 - math.cos(angle)))
    u = width / 2 - 0.5 - previous[..., 0] / previous[..., 2] * focal
    v = height / 2 - 0.5 + previous[..., 1] / previous[..., 2] * focal
    i, j = np.floor(u).astype(int), np.floor(v).astype(int)
    return x, y, i, j, (u - i)[..., None], (v - j)[..., None]


def motion_residual(stage, bounds):
    x, y, i, j, a, b = previous_pixel_grid(bounds)
    previous = None
    differences = []
    for frame in range(PAN_FRAMES):
        with Image.open(CAPTURES / stage / f"pan-{frame:03d}.png") as source:
            current = np.asarray(source, dtype=np.float32)
        if previous is not None:
            top = (1 - a) * previous[j, i] + a * previous[j, i + 1]
            bottom = (1 - a) * previous[j + 1, i] + a * previous[j + 1, i + 1]
            reprojected = (1 - b) * top + b * bottom
            differences.append(np.abs(current[y, x] - reprojected).mean(axis=-1).ravel())
        previous = current
    residuals = np.concatenate(differences)
    return {"mean_rgb_codes": float(residuals.mean()), "p95_rgb_codes": float(np.quantile(residuals, 0.95)),
            "p99_rgb_codes": float(np.quantile(residuals, 0.99))}


def resolution_error(stage, height, suffix):
    paths = (f"1080-{suffix}.png", f"{height}-{suffix}.png")
    first, second = (np.asarray(render(stage, path, 1280), dtype=np.int16) for path in paths)
    delta = np.abs(first - second)
    return float(delta.mean())


def write_image_metrics():
    motion = {stage: {name: motion_residual(stage, bounds) for name, bounds in PAN_REGIONS.items()}
              for stage in STAGES}
    scale = {stage: {f"{height}-{suffix}": resolution_error(stage, height, suffix)
                     for height in (720, 2160) for suffix in ("landscape-coast", "fixture")}
             for stage in STAGES[1:]}
    metrics = {"pan": motion, "resolution_mean_rgb_codes_against_1080p": scale}
    (CAPTURES / "image-metrics.json").write_text(json.dumps(metrics, indent=2), encoding="utf-8")


def archive_samples():
    output = MEDIA / "oil-paint-first-pass-samples.zip"
    with ZipFile(output, "w", ZIP_DEFLATED) as archive:
        for stage in STAGES:
            for file in sorted((CAPTURES / stage).glob("*-*.json")):
                archive.write(file, file.relative_to(CAPTURES))
        for name in ("timings-all-samples.csv", "image-metrics.json"):
            archive.write(CAPTURES / name, name)


if __name__ == "__main__":
    write_soft_comparison()
    write_scale_comparison()
    write_fixture_comparison()
    write_pan_comparison()
    write_timings()
    write_image_metrics()
    archive_samples()
