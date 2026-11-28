"""Shared file conventions for the sea replay comparisons."""

import json
from pathlib import Path

from PIL import ImageFont


def read(root, filename):
    return json.loads((root / (filename + ".json")).read_text(encoding="utf-8"))


def write_json(path, record):
    path.write_text(json.dumps(record, indent=2), encoding="utf-8")


def require_same(a, b, label):
    if a != b:
        raise ValueError(f"Unpaired {label}: {a!r} and {b!r}")


def typeface(size):
    for path in (Path("C:/Windows/Fonts/segoeui.ttf"), Path("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf")):
        if path.is_file():
            return ImageFont.truetype(str(path), size)
    return ImageFont.load_default(size=size)
