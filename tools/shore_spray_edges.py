"""Measure paired native GPU captures and build nearest-neighbour edge strips."""

import argparse
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont


VISIBILITY_CODES = 12
COLOR_TOLERANCE_CODES = 2
MINIMUM_PROBES = 20
TRANSMISSION_TOLERANCE = 0.10
CROP_PIXELS = (118, 80)
DISPLAY_ZOOM = 3


def read_rgb(folder, stem):
    with Image.open(folder / f"{stem}.png") as image:
        return np.array(image.convert("RGB"), dtype=np.int16)


def difference(left, right):
    if left.shape != right.shape:
        raise ValueError(f"Mismatched captures: {left.shape} and {right.shape}")
    return np.abs(left - right).max(axis=2)


def erode(mask):
    return np.asarray(Image.fromarray(mask.astype("uint8") * 255).filter(ImageFilter.MinFilter(5))) == 255


def masks_for(capture, exposed):
    mask = capture["mask"].min(axis=2)
    if mask.max() < 225 or mask.min() > 4:
        raise ValueError("Geometry mask requires an opaque white interior and a black background.")
    solid = mask >= mask.max() - 1
    clear = mask <= 1
    partial = ~solid & ~clear & exposed
    return (solid & ~erode(solid) & exposed, clear & ~erode(clear) & exposed, partial)


def linear(codes):
    v = codes.astype(np.float64) / 255.0
    return np.where(v <= 0.04045, v / 12.92, ((v + 0.055) / 1.055) ** 2.4)


def partial_transmission(captures, opened, blank, partial):
    if partial.sum() < 5:
        raise ValueError(f"Too few partially covered spray-backed MSAA samples ({partial.sum()}).")
    background = linear(blank[partial])
    bare = linear(captures["bare"][partial])
    transmission = {}
    for mode, unobstructed in opened.items():
        spray = linear(unobstructed[partial]) - background
        observed = linear(captures[mode][partial]) - bare
        # Projection uses each path's local RGB spray signal, so changes in the flipbook itself cancel.
        transmission[mode] = (spray * observed).sum(axis=1) / (spray * spray).sum(axis=1)
    return transmission


def report_partial(label, phase, captures, opened, blank, partial):
    transmission = partial_transmission(captures, opened, blank, partial)
    mask = captures["mask"].min(axis=2)
    expected = 1.0 - linear(mask[partial]) / linear(mask.max())
    for mode, observed in transmission.items():
        error = observed - expected
        print(f"{label},{phase},{mode},MSAA_geometry_excess_gt10pp={(error > TRANSMISSION_TOLERANCE).sum()},"
              f"MSAA_geometry_loss_gt10pp={(error < -TRANSMISSION_TOLERANCE).sum()},"
              f"peak_geometry_excess_pp={max(0, error.max()) * 100:.1f},peak_geometry_loss_pp={max(0, -error.min()) * 100:.1f}")
    delta = transmission["half"] - transmission["full"]
    excess = delta > TRANSMISSION_TOLERANCE
    loss = delta < -TRANSMISSION_TOLERANCE
    print(f"{label},{phase},MSAA partial={delta.size},excess_gt10pp={excess.sum()},loss_gt10pp={loss.sum()},"
          f"peak_excess_pp={max(0, delta.max()) * 100:.1f},peak_loss_pp={max(0, -delta.min()) * 100:.1f}")
    severity = np.zeros(partial.shape, dtype=np.float32)
    severity[partial] = np.abs(delta)
    return severity


def analysis(folder, label, phase, background, open_spray):
    captures = {name: read_rgb(folder, f"{label}-{phase}-{name}") for name in ("bare", "mask", "full", "half")}
    full_signal = difference(open_spray["full"], background)
    half_signal = difference(open_spray["half"], background)
    exposed = np.minimum(full_signal, half_signal) >= VISIBILITY_CODES
    inside, outside, partial = masks_for(captures, exposed)
    if min(inside.sum(), outside.sum()) < MINIMUM_PROBES:
        raise ValueError(f"{label} {phase}: too few spray-backed edge probes (in {inside.sum()}, out {outside.sum()}).")
    for mode in ("full", "half"):
        blocked = difference(captures[mode], captures["bare"])[inside]
        visible = difference(captures[mode], captures["bare"])[outside]
        open_delta = difference(captures[mode], open_spray[mode])[outside]
        print(f"{label},{phase},{mode},inside={inside.sum()},leaks={sum(blocked > COLOR_TOLERANCE_CODES)},"
              f"peak_rgb_codes={blocked.max()},outside={outside.sum()},visible={sum(visible >= VISIBILITY_CODES)},"
              f"outside_changed_gt2={sum(open_delta > COLOR_TOLERANCE_CODES)}")
        if np.median(visible) < VISIBILITY_CODES:
            raise ValueError(f"{label} {phase}: {mode} lost the visible spray immediately outside the object.")
    severity = report_partial(label, phase, captures, open_spray, background, partial)
    inside_delta = difference(captures["half"], captures["bare"])[inside]
    severity[inside] = inside_delta / np.maximum(half_signal[inside], 1)
    return captures, inside | partial, severity


def crop_box(inside, severity):
    density = np.asarray(Image.fromarray(inside.astype("uint8") * 255).filter(ImageFilter.BoxBlur(12)))
    # If transmission changes, show the worst affected run even when a quieter edge has more probes.
    eligible = np.where(inside, severity + density / 25500.0, -1)
    y, x = np.unravel_index(eligible.argmax(), eligible.shape)
    w, h = CROP_PIXELS
    x = min(max(x - w // 2, 0), inside.shape[1] - w)
    y = min(max(y - h // 2, 0), inside.shape[0] - h)
    return int(x), int(y), int(x + w), int(y + h)


def typeface(size):
    for name in ("segoeui.ttf", "DejaVuSans.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    return ImageFont.load_default(size=size)


def make_strip(label, phase, captures, inside, severity, output):
    box = crop_box(inside, severity)
    w, h = (n * DISPLAY_ZOOM for n in CROP_PIXELS)
    margin, gutter, header, footer = 14, 8, 37, 27
    strip = Image.new("RGB", (2 * margin + 3 * w + 2 * gutter, header + h + footer), "#17252b")
    draw = ImageDraw.Draw(strip)
    names = (("bare", "Spray off"), ("full", "Full resolution"), ("half", "Half + depth-aware upsample"))
    for index, (key, title) in enumerate(names):
        x = margin + index * (w + gutter)
        draw.text((x, 7), title, font=typeface(17), fill="#eef5f4")
        patch = Image.fromarray(captures[key].astype("uint8")).crop(box).resize((w, h), Image.Resampling.NEAREST)
        strip.paste(patch, (x, header))
    draw.text((margin, h + header + 3), f"{label}   |   phase {phase}   |   {CROP_PIXELS[0]} x {CROP_PIXELS[1]} source pixels   |   "
              f"{DISPLAY_ZOOM}x nearest-neighbour   |   crop origin ({box[0]}, {box[1]})", font=typeface(14), fill="#bdd0cf")
    strip.save(output)


def main():
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("--input", type=Path, default=Path(".godot/spray-edge-frames"))
    args.add_argument("--output", type=Path, default=Path("docs/media"))
    run = args.parse_args()
    run.output.mkdir(parents=True, exist_ok=True)
    blank = read_rgb(run.input, "background")
    opened = {key: read_rgb(run.input, "open-" + key) for key in ("full", "half")}
    if not (np.any(difference(opened["half"], blank) > VISIBILITY_CODES)):
        raise ValueError("The half-resolution fixture produced no visible spray.")
    for label, display in (("rock", "Basalt outcrop"), ("pile", "Splintered jetty pile")):
        phases = [analysis(run.input, label, phase, blank, opened) for phase in range(2)]
        worst = max(range(len(phases)), key=lambda i: float(phases[i][2].max()))
        make_strip(display, worst, *phases[worst], run.output / f"shore-spray-edge-{label}.png")


if __name__ == "__main__":
    main()
