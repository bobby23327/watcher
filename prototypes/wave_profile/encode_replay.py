"""Encode matched Godot readbacks. Run from the prototype worktree root."""
import csv
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

FRAMES = Path(".godot/wave-profile-comparison/motion")
MEDIA = Path("docs/media")
FPS = 20
DURATION_SECONDS = 7
CHANNEL_STEP = 8
LABEL_HEIGHT = 30
BREAKING_AREA = (0.40, 0.22, 1.0, 0.94)


def read_report():
    with (FRAMES / "frames.csv").open(encoding="utf-8") as stream:
        rows = list(csv.DictReader(stream))
    expected = list(range(FPS * DURATION_SECONDS))
    if [int(row["frame"]) for row in rows] != expected:
        raise ValueError("Missing or unordered paired frames")
    times = np.array([float(row["clock"]) for row in rows])
    if not np.allclose(np.diff(times), 1 / FPS, atol=0.001):
        raise ValueError("The carrier did not advance on a continuous 20 Hz clock")
    return rows


def captions(width, baseline_label):
    header = Image.new("RGB", (2 * width, LABEL_HEIGHT), "#152125")
    draw = ImageDraw.Draw(header)
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 16)
    for x, label in [(0, baseline_label), (width, "优化后")]:
        draw.text((x + 12, 3), label, fill="#f2f5f4", font=font)
    return header


def breaking_box(size):
    w, h = size
    return tuple(round(part * span) for part, span in zip(BREAKING_AREA, (w, h, w, h)))


def comparison_board(old, new, labels, box):
    width, height = box[2] - box[0], box[3] - box[1]
    board = Image.new("RGB", (2 * width, height + LABEL_HEIGHT))
    board.paste(labels, (0, 0))
    board.paste(old.crop(box), (0, LABEL_HEIGHT))
    board.paste(new.crop(box), (width, LABEL_HEIGHT))
    return board


def split_frames(rows):
    revised, comparisons, changed = [], [], []
    for row in rows:
        index = int(row["frame"])
        with Image.open(FRAMES / f"{index:04d}.png") as pair:
            pair = pair.convert("RGB")
        w, h = pair.width // 2, pair.height
        if pair.width % 2 or (revised and revised[0].size != (w, h)):
            raise ValueError(f"Unexpected paired viewport dimensions at frame {index}")
        old = pair.crop((0, 0, w, h))
        new = pair.crop((w, 0, w * 2, h))
        difference = np.abs(np.asarray(old, dtype=np.int16) - np.asarray(new, dtype=np.int16))
        changed.append(int((difference.max(axis=2) >= CHANNEL_STEP).sum()))
        if not revised:
            box = breaking_box(new.size)
            labels = captions(box[2] - box[0], "上一版")
        comparisons.append(comparison_board(old, new, labels, box))
        revised.append(new)
    return revised, comparisons, changed


def game_comparison(revised, rows):
    box = breaking_box(revised[0].size)
    labels = captions(box[2] - box[0], "游戏原有浪唇")
    frames = []
    for index, new in enumerate(revised):
        with Image.open(FRAMES / "native" / f"{index:04d}.png") as old:
            if old.size != new.size:
                raise ValueError(f"Game viewport dimensions differ at frame {index}")
            if int(rows[index]["active"]) == 0:
                delta = np.abs(np.asarray(old, dtype=np.int16) - np.asarray(new, dtype=np.int16))
                if delta.max() >= CHANNEL_STEP:
                    raise ValueError(f"Background changed with no bay event at frame {index}")
            frames.append(comparison_board(old, new, labels, box))
    return frames


def save_animation(frames, name):
    path = MEDIA / name
    frames[0].save(path, format="WEBP", save_all=True, append_images=frames[1:],
                   duration=1000 // FPS, loop=0, quality=83, method=4)
    with Image.open(path) as movie:
        if not movie.is_animated or movie.n_frames != len(frames):
            raise ValueError(f"Incomplete animation: {path}")
        duration = 0
        for index in range(movie.n_frames):
            movie.seek(index)
            movie.load()
            duration += movie.info["duration"]
        if duration != len(frames) * (1000 // FPS):
            raise ValueError(f"Unexpected animation duration: {duration}")
    print(f"{path}: {len(frames)} frames, {duration} ms, {path.stat().st_size:,} bytes")


def main():
    rows = read_report()
    revised, comparisons, changed = split_frames(rows)
    if max(changed) < 200 or sum(v >= 50 for v in changed) < FPS:
        raise ValueError("Too little visible breaking surf for a representative comparison")
    print(f"Changed pixels: peak {max(changed)} at {changed.index(max(changed))}, "
          f"{sum(v >= 50 for v in changed)}/{len(rows)} frames with at least 50")
    save_animation(revised, "south-bay-breaker.webp")
    save_animation(comparisons, "south-bay-breaker-comparison.webp")
    comparisons.clear()
    save_animation(game_comparison(revised, rows), "south-bay-breaker-native.webp")


if __name__ == "__main__":
    main()
