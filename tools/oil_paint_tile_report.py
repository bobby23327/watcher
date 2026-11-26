"""Summarize paired 8 px and 10 px fused kernel captures."""

import csv
import json
from itertools import product
from zipfile import ZIP_DEFLATED, ZipFile

import numpy as np
from PIL import Image

from oil_paint_comparison import MEDIA, ROOT, RESOLUTIONS, grid, percentile


CAPTURES = ROOT / ".godot" / "oil-paint-tile-10"
RUNS = ("A1", "B1", "B2", "A2")
PRESETS = ("everyday", "landscape")
SAMPLE_COUNT = 96
FILE_PREFIX = "oil-paint-tile-10"
SCOPES = ("oil_gpu", "root_gpu", "wall")
RADII = {720: 3, 1080: 5, 2160: 10}
DIFF_GAIN = 32


def capture(run, filename):
    return CAPTURES / "runs" / run / filename


def draw_samples(run, height, preset):
    file = capture(run, f"{height}-{preset}.json")
    data = json.loads(file.read_text(encoding="utf-8"))
    if data["size"] != [height * 16 // 9, height] or data["msaa"] != 1:
        raise ValueError(f"Wrong native render target or MSAA in {file}")
    oil, root = zip(*data["gpu_oil_and_viewport_ms"], strict=True)
    samples = dict(zip(SCOPES, (oil, root, data["wall_ms"]), strict=True))
    if any(len(values) != SAMPLE_COUNT for values in samples.values()):
        raise ValueError(f"Incomplete timing coverage in {file}")
    return samples


def write_timings():
    file = MEDIA / f"{FILE_PREFIX}-timings.csv"
    with file.open("w", encoding="utf-8", newline="") as summary:
        output = csv.writer(summary)
        output.writerow(["run", "height", "preset", "scope", "samples", "p50_ms", "p95_ms", "p99_ms"])
        for height, preset in product(RESOLUTIONS, PRESETS):
            write_timing_group(output, height, preset)


def write_timing_group(output, height, preset):
    for run in RUNS:
        for scope, samples in draw_samples(run, height, preset).items():
            times = [f"{percentile(samples, fraction):.3f}" for fraction in (0.50, 0.95, 0.99)]
            output.writerow([run, height, preset, scope, len(samples), *times])


def load_frame(run, filename):
    with Image.open(capture(run, filename)) as image:
        return image.convert("RGB")


def pixel_delta(filename):
    images = [np.asarray(load_frame(run, filename), dtype=np.int16) for run in ("A1", "B1")]
    if images[0].shape != images[1].shape:
        raise ValueError(f"The captures of {filename} differ in extent")
    return np.abs(images[0] - images[1])


def write_pixel_report():
    with (MEDIA / f"{FILE_PREFIX}-pixels.csv").open("w", encoding="utf-8", newline="") as result:
        report = csv.writer(result)
        report.writerow(["frame", "pixels", "changed_pixels", "changes_gt_1", "max_rgb_code", "mean_rgb_code"])
        for height, subject in product(RESOLUTIONS, ("everyday-coast", "landscape-coast", "fixture")):
            frame = f"{height}-{subject}.png"
            delta = pixel_delta(frame)
            pixel_max = delta.max(axis=2)
            report.writerow([frame, pixel_max.size, int((pixel_max > 0).sum()), int((pixel_max > 1).sum()),
                             int(pixel_max.max()), f"{delta.mean():.9f}"])


def resize(image, width):
    return image.resize((width, round(image.height * width / image.width)), Image.Resampling.LANCZOS)


def write_visual_comparison():
    rows = []
    labels = ("A  Fused through 8 px", "B  Fused through 10 px")
    for height in RESOLUTIONS:
        prefix = "4K" if height == 2160 else f"{height}p"
        name = f"{height}-everyday-coast.png"
        rows.append([(f"{prefix} / {RADII[height]} px  {label}", resize(load_frame(run, name), 556))
                     for run, label in zip(("A1", "B1"), labels, strict=True)])
    grid(rows).save(MEDIA / f"{FILE_PREFIX}-comparison.jpg", quality=95)


def write_detail_comparison():
    name = "2160-fixture.png"
    crop = (1300, 970, 2950, 1310)
    images = [resize(load_frame(run, name).crop(crop), 630) for run in ("A1", "B1")]
    delta = pixel_delta(name)
    difference = Image.fromarray(np.clip(delta * DIFF_GAIN, 0, 255).astype(np.uint8)).crop(crop)
    grid([[('A  Striped reduction', images[0]), ('B  Fused 16x8 tile', images[1])],
          [(f"Absolute RGB difference x{DIFF_GAIN}, full-frame peak {delta.max()} / 255", resize(difference, 630))]]) \
        .save(MEDIA / f"{FILE_PREFIX}-detail.png")


def write_archive():
    with ZipFile(MEDIA / f"{FILE_PREFIX}-samples.zip", "w", ZIP_DEFLATED) as archive:
        for run in RUNS:
            for height, preset in product(RESOLUTIONS, PRESETS):
                file = capture(run, f"{height}-{preset}.json")
                archive.write(file, file.relative_to(CAPTURES))
            for suffix in ("preflight.csv", "gpu.csv", "pipeline.csv", "run.log"):
                file = CAPTURES / f"{run}-{suffix}"
                archive.write(file, file.name)
        for name in ("pixels.csv", "timings.csv"):
            file = MEDIA / f"{FILE_PREFIX}-{name}"
            archive.write(file, file.name)
        for name in ("paired-preparation.json", "prepare_pair.gd", "gpu-equivalence.log"):
            file = CAPTURES / name
            if file.is_file():
                archive.write(file, file.name)


if __name__ == "__main__":
    write_timings()
    write_pixel_report()
    write_visual_comparison()
    write_detail_comparison()
    write_archive()
