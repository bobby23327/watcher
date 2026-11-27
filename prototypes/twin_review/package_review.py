"""Package the Godot review captures and real-time traversals for layout selection."""

import argparse
import json
import subprocess
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


CANDIDATES = (("blades", "A  错刃海门"), ("window", "B  穿空巨壁"), ("fold", "C  折峡叠峰"))
VIEWS = (
    ("sea", "海上接近"), ("summit", "峰顶塔基"), ("port", "内港仰望"), ("bridge", "桥心望向主灯塔"),
    ("bridge-needle", "桥心望向气象针塔"), ("silhouette", "岩体剪影"),
)
CELL = (780, 439)
GUTTER = 18
MARGIN = 40
LABEL_HEIGHT = 48
HEADER_HEIGHT = 76
BACKGROUND = "#e9ebe7"
INK = "#243a3a"
FILM_FPS = 12
SEA_OVERVIEW_FRAME = (0.19, 0.13, 0.85, 0.79)
SUMMIT_OVERVIEW_FRAME = (0.13, 0.10, 0.87, 0.84)
WINDOW_REVIEW_VIEWS = (
    ("cliff-oblique", "外海望向岩窗", (0.035, 0.04, 0.935, 0.94)),
    ("summit", "峰顶回望", SUMMIT_OVERVIEW_FRAME),
)


def read_options():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Godot capture directory (.godot/twin-review)")
    parser.add_argument("destination", type=Path)
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/msyh.ttc"))
    parser.add_argument("--ffmpeg", type=Path, help="also encode uninterrupted walk films")
    parser.add_argument("--window-before", type=Path, help="previous B captures for a fixed-camera comparison")
    return parser.parse_args()


def read_view(source, case, key):
    with Image.open(source / case / f"{key}.png") as image:
        width, height = image.size
        if abs(width / height - 16 / 9) > 0.01:
            raise ValueError(f"{case}/{key} requires a widescreen capture, got {image.size}")
        return image.convert("RGB").resize(CELL, Image.Resampling.LANCZOS)


def make_sheet(source, destination, font_path):
    width = MARGIN * 2 + len(CANDIDATES) * CELL[0] + GUTTER * (len(CANDIDATES) - 1)
    height = MARGIN * 2 + HEADER_HEIGHT + len(VIEWS) * (CELL[1] + LABEL_HEIGHT)
    sheet = Image.new("RGB", (width, height), BACKGROUND)
    draw = ImageDraw.Draw(sheet)
    title = ImageFont.truetype(str(font_path), 42)
    label = ImageFont.truetype(str(font_path), 25)
    for col, (case, name) in enumerate(CANDIDATES):
        x = MARGIN + col * (CELL[0] + GUTTER)
        draw.text((x, MARGIN), name, fill=INK, font=title)
        for row, (key, caption) in enumerate(VIEWS):
            y = MARGIN + HEADER_HEIGHT + row * (CELL[1] + LABEL_HEIGHT)
            draw.text((x, y), caption, fill=INK, font=label)
            sheet.paste(read_view(source, case, key), (x, y + LABEL_HEIGHT))
    sheet.save(destination / "compare.webp", quality=91, method=6)


def crop_view(path, frame, size):
    with Image.open(path) as image:
        width, height = image.size
        bounds = tuple(round(value * extent) for value, extent in zip(frame, (width, height, width, height)))
        return image.crop(bounds).convert("RGB").resize(size, Image.Resampling.LANCZOS)


def make_location_strip(source, destination, font_path, view, filename, frame):
    tile = (640, 360)
    width = tile[0] * len(CANDIDATES) + GUTTER * (len(CANDIDATES) + 1)
    page = Image.new("RGB", (width, tile[1] + LABEL_HEIGHT + GUTTER * 2), BACKGROUND)
    draw = ImageDraw.Draw(page)
    font = ImageFont.truetype(str(font_path), 28)
    for col, (case, name) in enumerate(CANDIDATES):
        picture = crop_view(source / case / f"{view}.png", frame, tile)
        x = GUTTER + col * (tile[0] + GUTTER)
        page.paste(picture, (x, GUTTER))
        draw.text((x, tile[1] + GUTTER + 7), name, font=font, fill=INK)
    page.save(destination / filename, quality=92, method=6)


def make_window_revision(before, after, destination, font_path):
    size = (800, 450)
    row_height = size[1] + LABEL_HEIGHT + GUTTER
    page = Image.new("RGB", (2 * size[0] + 3 * GUTTER, 2 * row_height + GUTTER), BACKGROUND)
    draw = ImageDraw.Draw(page)
    font = ImageFont.truetype(str(font_path), 26)
    for row, (view, label, frame) in enumerate(WINDOW_REVIEW_VIEWS):
        y = GUTTER + row * row_height
        for col, (directory, stage) in enumerate(((before, "原坡面"), (after, "重塑后"))):
            x = GUTTER + col * (size[0] + GUTTER)
            draw.text((x, y), f"{label} · {stage}", font=font, fill=INK)
            page.paste(crop_view(directory / f"{view}.png", frame, size), (x, y + LABEL_HEIGHT))
    page.save(destination / "window-erosion.webp", quality=93, method=6)


def encode_film(executable, directory, output):
    capture = json.loads((directory / "film.json").read_text(encoding="utf-8-sig"))
    count = capture["frames"]
    if type(count) is not int or count <= 0 or capture["fps"] != FILM_FPS:
        raise ValueError(f"Invalid walk recording manifest in {directory}")
    frames = directory / "frames"
    if any(not (frames / f"{index:05d}.jpg").is_file() for index in range(count)):
        raise FileNotFoundError(f"Missing walk frames in {frames}")
    subprocess.run([
        str(executable), "-hide_banner", "-loglevel", "error", "-y", "-framerate", str(FILM_FPS),
        "-i", str(frames / "%05d.jpg"), "-frames:v", str(count), "-c:v", "libx264",
        "-preset", "medium", "-crf", "24", "-pix_fmt", "yuv420p", "-movflags", "+faststart",
        str(output),
    ], check=True)


def main():
    options = read_options()
    options.destination.mkdir(parents=True, exist_ok=True)
    make_sheet(options.source, options.destination, options.font)
    make_location_strip(options.source, options.destination, options.font, "sea", "sea-approaches.webp", SEA_OVERVIEW_FRAME)
    make_location_strip(options.source, options.destination, options.font, "summit", "summits.webp", SUMMIT_OVERVIEW_FRAME)
    if options.window_before:
        make_window_revision(options.window_before, options.source / "window", options.destination, options.font)
    if options.ffmpeg:
        for case, _ in CANDIDATES:
            encode_film(options.ffmpeg, options.source / case, options.destination / f"{case}-walk.mp4")


if __name__ == "__main__":
    main()
