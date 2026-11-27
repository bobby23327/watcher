"""Run with a NumPy/Pillow Python. Add --check to verify the committed GLB against its source."""

import argparse
import json
import os
import sys
import tempfile
from pathlib import Path

import numpy as np

from mesh_io import encode, layout_digest
from subdivision import shell
from weathering import seam_segments, weather_rock

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "drawings"))
from survey_geometry import ear_indices


def bake_rocks(layout):
    shared = seam_segments(layout["rocks"])
    for rock in layout["rocks"]:
        points, faces = shell(rock, ear_indices)
        worn, normals = weather_rock(rock, points, faces, layout, shared)
        if not np.isfinite(worn).all():
            raise ValueError(f"Non-finite eroded rock vertex: {rock['name']}")
        yield rock["name"], worn, normals, faces


def publish(path, blob):
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, suffix=".tmp", delete=False) as stream:
        pending = Path(stream.name)
    try:
        pending.write_bytes(blob)
        os.replace(pending, path)
    finally:
        pending.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--layout", type=Path, default=HERE.parent / "layouts/window.json")
    parser.add_argument("--output", type=Path, default=HERE / "window.glb")
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    layout = json.loads(args.layout.read_text(encoding="utf-8-sig"))
    meshes = list(bake_rocks(layout))
    blob = encode(meshes, layout_digest(layout))
    if args.check:
        if args.output.read_bytes() != blob:
            raise ValueError(f"Eroded mesh no longer matches the rock and route survey: {args.output}")
    else:
        publish(args.output, blob)
    counts = sum(len(mesh[1]) for mesh in meshes), sum(len(mesh[3]) for mesh in meshes)
    print(f"{len(meshes)} closed rocks, {counts[0]} vertices, {counts[1]} triangles, {len(blob)} bytes")


if __name__ == "__main__":
    main()
