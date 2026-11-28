"""Pack two 2x2 RGBA spray sheets. Print the world-space card width/height for each layer."""

import argparse
from pathlib import Path

import numpy as np
from PIL import Image
from scipy.ndimage import distance_transform_edt


TILE = (768, 512)
FOOT_UV = (0.5, 0.95)
TOP_V = 0.05
DEFAULT_OUT = Path(__file__).resolve().parents[1] / "art/tall_spray_shapes.png"


def smoothstep(lo, hi, value):
    t = np.clip((value - lo) / (hi - lo), 0, 1)
    return t * t * (3 - 2 * t)


def shapes(sheet):
    if sheet.mode != "RGBA":
        raise ValueError("The input spray sheets require straight RGBA with a transparent background.")
    w, h = sheet.size
    seam_y = round(h * 0.505)
    for top, bottom, split in [(0, seam_y, 0.45), (seam_y, h, 0.50)]:
        seam_x = round(w * split)
        for x0, x1 in [(0, seam_x), (seam_x, w)]:
            yield np.asarray(sheet.crop((x0, top, x1, bottom)), dtype=np.float32) / 255


def root_geometry(alpha):
    y, x = np.where(alpha > 0.020)
    if not x.size:
        raise ValueError("A spray tile contains no water.")
    top, foot = y.min(), y.max()
    height = foot - top
    # The body that feeds the jet defines its launch point, including asymmetric sheets.
    base = alpha[round(foot - height * 0.11):round(foot - height * 0.025)].sum(axis=0)
    root = np.searchsorted(base.cumsum(), 0.5 * base.sum())
    half_span = max(root - x.min(), x.max() - root)
    x_scale = TILE[0] * 0.455 / half_span
    y_scale = TILE[1] * (FOOT_UV[1] - TOP_V) / height
    return root, foot, height, x_scale, y_scale


def fit_channel(values, scale, offset):
    h, w = values.shape
    scaled = Image.fromarray(values).resize((round(w * scale[0]), round(h * scale[1])), Image.Resampling.LANCZOS)
    tile = Image.new("F", TILE)
    tile.paste(scaled, offset)
    return np.asarray(tile)


def pack_layer(source):
    rgb = source[..., :3]
    alpha = source[..., 3] * smoothstep(0.012, 0.085, source[..., 3])
    root, foot, height, sx, sy = root_geometry(alpha)
    y, x = np.indices(alpha.shape)
    # The source contact foot is cut by its water plane; soften and stagger the submerging edge.
    roll = 0.009 + 0.005 * np.sin(x * 0.058) + 0.004 * np.sin(x * 0.031 + 1.73)
    alpha *= smoothstep(0.0, 0.030, (foot - y) / height - roll)
    offset = (round(TILE[0] * FOOT_UV[0] - root * sx), round(TILE[1] * FOOT_UV[1] - foot * sy))
    coverage = np.clip(fit_channel(alpha.astype("float32"), (sx, sy), offset), 0, 1)
    rgba = np.zeros((*coverage.shape, 4), dtype=np.uint8)
    rows, cols = np.indices(coverage.shape)
    edge = np.minimum(np.minimum(rows, TILE[1] - 1 - rows), np.minimum(cols, TILE[0] - 1 - cols))
    rgba[..., 3] = np.rint(255 * coverage * smoothstep(4, 17, edge))
    # Filter associated linear color; an almost-transparent fringe must not tint the whitewater.
    linear = np.where(rgb <= 0.04045, rgb / 12.92, ((rgb + 0.055) / 1.055) ** 2.4)
    for i in range(3):
        color = fit_channel((linear[..., i] * alpha).astype("float32"), (sx, sy), offset)
        color = np.clip(color / np.maximum(coverage, 0.0001), 0, 1)
        srgb = np.where(color <= 0.0031308, 12.92 * color, 1.055 * color ** (1 / 2.4) - 0.055)
        rgba[..., i] = np.rint(srgb * 255)
    # Pad each isolated layer from its own water color for bilinear filtering and smaller mip levels.
    distance, nearest = distance_transform_edt(rgba[..., 3] < 12, return_indices=True)
    guard = (distance > 0) & (distance <= 16)
    rgba[guard, :3] = rgba[nearest[0][guard], nearest[1][guard], :3]
    rgba[(distance > 16) & (rgba[..., 3] == 0), :3] = 0
    if np.any(rgba[:4, :, 3]) or np.any(rgba[-4:, :, 3]) or np.any(rgba[:, :4, 3]) or np.any(rgba[:, -4:, 3]):
        raise ValueError("A layer crosses its transparent guard band.")
    return Image.fromarray(rgba), TILE[0] * sy / (TILE[1] * sx)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("sheets", type=Path, nargs=2)
    parser.add_argument("--out", type=Path, default=DEFAULT_OUT)
    args = parser.parse_args()
    atlas = Image.new("RGBA", (4 * TILE[0], 2 * TILE[1]))
    for row, path in enumerate(args.sheets):
        with Image.open(path) as image:
            for col, source in enumerate(shapes(image)):
                tile, aspect = pack_layer(source)
                atlas.paste(tile, (col * TILE[0], row * TILE[1]))
                print(f"{4 * row + col}: card width/height = {aspect:.3f}")
    atlas.save(args.out)


if __name__ == "__main__":
    main()
