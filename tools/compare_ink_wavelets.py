"""Compare the original four-band sea, denser waves, and denser waves with crest ink."""

import argparse
import hashlib
from functools import lru_cache
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

if __package__:
    from .compare_reference_sea import WEATHER, VIEWS, band_summary, check_fields, check_motion_frames, timing
    from .reference_sea_io import read, require_same, typeface, write_json
else:
    from compare_reference_sea import WEATHER, VIEWS, band_summary, check_fields, check_motion_frames, timing
    from reference_sea_io import read, require_same, typeface, write_json


TRACKS = ("original", "denser", "with_ink")
PAIRS = ((0, 1, "wave_change"), (1, 2, "ink_change"), (0, 2, "combined_change"))
SHEET_VIEW = (352, 142)
BACKGROUND, TEXT, SECONDARY = "#15272e", "#f4f2e9", "#bfcecb"
CJK = next((p for p in (Path("C:/Windows/Fonts/msyh.ttc"),
                        Path("/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc")) if p.is_file()), None)


def label(zh, en):
    return zh if CJK else en


@lru_cache
def font(size):
    return ImageFont.truetype(str(CJK), size) if CJK else typeface(size)


def condition_pair(old, new, mode, sea):
    a, b = read(old, "conditions"), read(new, "conditions")
    check_fields(a, b, mode + " scene")
    require_same((a["mode"], a["weather"], a["bands"]), (mode, sea, 4), "four-band configuration")
    ink = read(new, "ink")
    require_same((ink["uniform"], ink["control"], ink["active"]), ("wavelet_ink_strength", "Pair", ink["authored"]),
                 "production ink configuration")
    if ink["active"] <= 0:
        raise ValueError("A density/ink pair requires positive production ink strength")
    return a, ink


def load_images(old, new, name):
    paths = [old / name, new / (Path(name).stem + "-no-ink.png"), new / name]
    images = []
    for path in paths:
        with Image.open(path) as im:
            images.append(np.asarray(im.convert("RGB")))
    require_same([im.shape for im in images], [images[0].shape] * 3, name + " image dimensions")
    return images


def code_difference(before, after):
    signed = after.astype("int16") - before
    magnitude = np.abs(signed)
    peak = magnitude.max(axis=2)
    axes = (0, 1)
    return dict(mean_abs_codes=float(magnitude.mean()), abs_mean_rgb=magnitude.mean(axis=axes).tolist(),
                signed_mean_rgb=signed.mean(axis=axes).tolist(), changed_by_two_rgb=(magnitude >= 2).sum(axis=axes).tolist(),
                pixels_changed=int((peak > 0).sum()), pixels_changed_by_two=int((peak >= 2).sum()),
                pixels=int(peak.size), peak_codes=int(peak.max()))


def metrics(images):
    return {key: code_difference(images[a], images[b]) for a, b, key in PAIRS}


def near_box(size):
    width, height = size
    w, h = SHEET_VIEW
    if min(width - w, height - h) < 0:
        raise ValueError(f"Viewport {size} is too small for a native {SHEET_VIEW} crop")
    # A fixed foreground patch makes smooth-water controls and both winds comparable.
    x, y = (width - w) // 2, round(.70 * height - h / 2)
    return (x, y, x + w, y + h)


def crop_arrays(images, box):
    x, y, right, bottom = box
    return [im[y:bottom, x:right] for im in images]


def texture_energy(image):
    y = image.astype("float32") @ np.array([.2126, .7152, .0722], dtype="float32")
    dx, dy = np.diff(y, axis=1), np.diff(y, axis=0)
    return dict(mean_abs_horizontal_codes=float(np.abs(dx).mean()), mean_abs_vertical_codes=float(np.abs(dy).mean()),
                gradient_rms_codes=float(np.sqrt(np.mean(dx[:-1]**2 + dy[:, :-1]**2))))


def phase_views(old, new, a, b):
    require_same((a["phase"], a["wave_seconds"]), (b["phase"], b["wave_seconds"]), "phase and wave seconds")
    require_same([v["name"] for v in a["views"]], list(VIEWS), "view list")
    results = []
    for left, right in zip(a["views"], b["views"], strict=True):
        require_same((left["name"], left["camera"]), (right["name"], right["camera"]), "fixed camera")
        name = f"{left['name']}-{a['phase']:02}.png"
        images = load_images(old, new, name)
        box = near_box((images[0].shape[1], images[0].shape[0]))
        sample = crop_arrays(images, box)
        whole = metrics(images)
        expected, ink = right["codes"]["ink"], whole["ink_change"]
        require_same((ink["mean_abs_codes"], ink["pixels_changed_by_two"], ink["peak_codes"]),
                     (expected["rgb_mean"], expected["changed_by_two"], expected["maximum"]), "Godot ink pixel readback")
        results.append(dict(file=name, camera=left["camera"], wave_seconds=a["wave_seconds"], full=whole,
                            crop_box=box, crop=metrics(sample), crop_luma_edges={k: texture_energy(v) for k, v in zip(TRACKS, sample)}))
    return results


def weather_comparison(before, after, sea):
    old, new = before / sea, after / sea
    conditions, ink = condition_pair(old, new, "capture", sea)
    a, b = read(old, "capture"), read(new, "capture")
    require_same([p["phase"] for p in a], [0, 1, 2], "three original phases")
    require_same([p["bands"][i]["name"] for p in a for i in range(4)],
                 [p["bands"][i]["name"] for p in b for i in range(4)], "shared FFT bands")
    frames = [v for left, right in zip(a, b, strict=True) for v in phase_views(old, new, left, right)]
    bands = {a[0]["bands"][i]["name"]: dict(before=physical_band(a, i), after=physical_band(b, i)) for i in range(4)}
    return dict(conditions=conditions, ink=ink, frames=frames, bands=bands, waterline=[p["parity"] for p in b])


def physical_band(phases, index):
    result = band_summary(phases, index)
    peaks = [p["bands"][index]["peak_shell_wavelength_m"] for p in phases]
    rates = [1 / peak for peak in peaks if peak is not None]
    result["dominant_cycles_per_m"] = float(np.mean(rates)) if rates else None
    result["domain_m"] = phases[0]["bands"][index]["domain_m"]
    return result


def draw_text(canvas, xy, words, size, fill=TEXT):
    ImageDraw.Draw(canvas).text(xy, words, font=font(size), fill=fill)


def track_headings(canvas, y, w):
    names = (label("原来的四带海面", "Original four-band sea"), label("加密浪形", "Denser waves"),
             label("加密浪形与水墨", "Denser waves with ink"))
    for i, name in enumerate(names):
        draw_text(canvas, (12 + i * (w + 8), y), name, 17)


def contact_sheet(before, after, cases, output):
    w, h = SHEET_VIEW
    rows = [("breeze", "near"), ("squall", "near"), ("breeze", "deep"), ("squall", "deep"),
            ("no-wind", "near"), ("dead-calm", "near")]
    names = dict(zip(WEATHER, [label("微风", "Breeze"), label("暴雨", "Squall"),
                               label("普通零风", "Zero wind"), label("异常静海", "Dead calm")]))
    canvas = Image.new("RGB", (3*w + 40, 114 + 6*(h + 31) + 2*(round(w*9/16)-h)), BACKGROUND)
    draw_text(canvas, (12, 8), label("外海小浪与水墨", "Offshore wavelets and ink"), 25)
    time = cases["breeze"]["frames"][3]["wave_seconds"]
    draw_text(canvas, (12, 49), label(f"同一镜头、种子与波时 {time:.3f} 秒。近景为原像素，远景保留完整透视。",
              f"Same camera, seed and wave time {time:.3f} s. Native near crops and full deep views."), 15, SECONDARY)
    track_headings(canvas, 82, w)
    y = 112
    for sea, view in rows:
        images = load_images(before / sea, after / sea, view + "-01.png")
        near = view == "near"
        region = near_box((images[0].shape[1], images[0].shape[0]))
        signed_view = label("近处海面 · 原像素", "Near • native") if near else label("远海 · 完整视野", "Deep • full view")
        draw_text(canvas, (12, y), f"{names[sea]}  {cases[sea]['conditions']['wind_mps']} m/s   ·   {signed_view}", 15, SECONDARY)
        for i, im in enumerate(crop_arrays(images, region) if near else images):
            picture = Image.fromarray(im)
            if not near: picture = picture.resize((w, round(w*picture.height/picture.width)), Image.Resampling.LANCZOS)
            canvas.paste(picture, (12 + i*(w+8), y+26))
        y += picture.height + 31
    canvas.save(output, lossless=True, method=5)


def localized_ink(images):
    w, h = 130, 75
    diff = np.abs(images[2].astype("int16") - images[1]).sum(2)
    cumul = np.pad(diff.cumsum(0).cumsum(1), ((1, 0), (1, 0)))
    sums = (cumul[h:, w:] - cumul[:-h, w:] - cumul[h:, :-w] + cumul[:-h, :-w])[::4, ::4]
    y, x = np.unravel_index(sums.argmax(), sums.shape)
    x, y = int(x)*4, int(y)*4
    if sums.max() == 0:
        x, y = (diff.shape[1]-w)//2, (diff.shape[0]-h)//2
    box = [x, y, x+w, y+h]
    return box, crop_arrays(images, box)


def ink_pixel_map(dense, marked):
    delta = marked.astype("int16") - dense
    changed = np.abs(delta).max(2) >= 2
    luma = delta.astype("float32") @ np.array([.2126, .7152, .0722], dtype="float32")
    lookup = np.full(delta.shape, (26, 43, 50), dtype="uint8")
    lookup[changed & (luma < 0)] = (83, 198, 201)
    lookup[changed & (luma >= 0)] = (248, 193, 117)
    return lookup


def ink_detail_sheet(before, after, output):
    canvas = Image.new("RGB", (1096, 488), BACKGROUND)
    draw_text(canvas, (12, 8), label("浪面上的水墨笔触", "Ink on the wave face"), 24)
    draw_text(canvas, (12, 47), label("各取近景中水墨改色总量最大的 130×75 框。原像素放大两倍。青色变暗，橙色变亮。",
              "Strongest 130×75 native patch per near view at 2×. Cyan darkens, amber brightens."), 15, SECONDARY)
    for i, words in enumerate((label("原来的四带海面", "Original sea"), label("加密浪形", "Denser waves"),
                               label("加密浪形与水墨", "Denser with ink"), label("水墨改色 ≥ 2 码值", "Ink difference ≥2 codes"))):
        draw_text(canvas, (12+i*270, 79), words, 16)
    found = {}
    for row, sea in enumerate(("breeze", "squall")):
        name, y = "near-01.png", 115+185*row
        images = load_images(before/sea, after/sea, name)
        box, sample = localized_ink(images)
        values = metrics(sample)
        changed = values["ink_change"]["pixels_changed_by_two"]
        label_sea = label("微风", "Breeze") if sea == "breeze" else label("暴雨", "Squall")
        draw_text(canvas, (12, y), f"{label_sea} · ({box[0]}, {box[1]}) px   ·   {changed}/{sample[0].shape[0]*sample[0].shape[1]} px ≥2", 15, SECONDARY)
        for i, image in enumerate([*sample, ink_pixel_map(sample[1], sample[2])]):
            canvas.paste(Image.fromarray(image).resize((260, 150), Image.Resampling.NEAREST), (12+i*270,y+25))
        found[sea] = dict(file=name, native_ltrb=box, measured=values)
    name = "ink-wavelet-detail.webp"
    canvas.save(output/name, lossless=True, method=5)
    return dict(image=name, example=found, selection="Highest summed absolute RGB ink change in each near-01 view. "
                "130×75 native pixels on a 4px grid. The contact sheet and all ordinary crop metrics use a fixed central region.")


def motion_picture(tracks, seconds):
    w, h = SHEET_VIEW
    canvas = Image.new("RGB", (3*w + 40, h + 78), BACKGROUND)
    track_headings(canvas, 4, w)
    for i, im in enumerate(tracks):
        canvas.paste(Image.fromarray(im), (12 + i*(w+8), 34))
    draw_text(canvas, (12, 42+h), label(f"微风近景 · 原像素 · 波时 {seconds:.3f} 秒",
              f"Breeze • native foreground • wave time {seconds:.3f} s"), 15, SECONDARY)
    return canvas


def motion_comparison(before, after, output):
    old, new = before / "motion-breeze", after / "motion-breeze"
    conditions, ink = condition_pair(old, new, "motion", "breeze")
    a, b = read(old, "motion"), read(new, "motion")
    frames, paired = a.pop("frames"), b.pop("frames")
    check_fields(a, b, "motion cadence")
    require_same((len(frames), a["fixed_hz"], a["stride"], a["duration_simulation_s"]), (37, 60, 4, 2.4), "motion sequence")
    check_motion_frames(frames, paired, conditions)
    panels, data, previous = [], [], None
    for frame in frames:
        images = load_images(old, new, frame["file"])
        box = near_box((images[0].shape[1], images[0].shape[0]))
        crops = crop_arrays(images, box)
        row = dict(**frame, full=metrics(images), crop=metrics(crops))
        if previous is not None:
            row["since_previous"] = {key: code_difference(p, c) for key, p, c in zip(TRACKS, previous, crops)}
        panels.append(motion_picture(crops, frame["wave_seconds"]))
        previous = crops
        data.append(row)
    name = "ink-wavelet-motion.webp"
    durations = [round((i+1)*1000*a["stride"]/a["fixed_hz"])-round(i*1000*a["stride"]/a["fixed_hz"]) for i in range(len(panels))]
    panels[0].save(output / name, save_all=True, append_images=panels[1:], duration=durations, loop=0, lossless=True, method=4)
    return dict(image=name, conditions=conditions, ink=ink, cadence=a, displayed_frame_ms=durations, crop_box=box, frames=data)


def timing_comparison(before, after):
    original, pairs = timing(before), timing(after)
    groups = {"original": original, "ink_off": [], "ink_on": []}
    for take in pairs:
        control = read(after / take["run"], "ink")
        name = {"On": "ink_on", "Off": "ink_off"}[control["control"]]
        require_same(control["active"], 0 if name == "ink_off" else control["authored"], "timed ink strength")
        groups[name].append(dict(**take, ink=control))
    if not all(groups.values()):
        raise ValueError("Timing needs archived four-band samples and both --ink-on and --ink-off samples")
    for group in groups.values():
        for take in group:
            check_fields(original[0]["conditions"], take["conditions"], "real-clock GPU conditions")
    medians = {k: {metric: float(np.median([run["root"][metric] for run in runs])) for metric in ("p50", "p95", "p99")}
               for k, runs in groups.items()}
    delta = {key: medians["ink_on"][key] - medians["ink_off"][key] for key in medians["ink_on"]}
    return dict(runs=groups, median_of_run_percentiles_ms=medians, ink_on_minus_off_ms=delta)


def measure_stamp(tile):
    values = np.asarray(tile)
    alpha = values[:, :, 3].astype("float32") / 255
    density = alpha * (1 - values[:, :, 0] / 255)
    visible = density >= .01
    ys, xs = np.nonzero(visible)
    if not len(xs):
        raise ValueError("An ink stamp contains no visible source density")
    bounds = [int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1]
    return dict(occupied_ltrb=bounds, pixels=alpha.size, transparent_pixels=int((alpha == 0).sum()),
                density_above_one_percent_pixels=int(visible.sum()), mean_alpha=float(alpha.mean()),
                mean_density=float(density.mean()), max_density=float(density.max()),
                mean_rgba_codes_occupied=values[visible].mean(axis=0).tolist())


def atlas_layer(path):
    with Image.open(path) as file:
        require_same(file.mode, "RGBA", "ink source channels")
        source = file.copy()
    w, h = source.size
    if w % 2 or h % 2:
        raise ValueError("Expected four equally sized ink cuts in a 2x2 image")
    width, height, box = w // 2, h // 2, (268, 100)
    canvas = Image.new("RGB", (2*box[0]+12, 2*box[1]+12), BACKGROUND)
    tiles = []
    for i in range(4):
        x, y = i % 2, i // 2
        tile = source.crop((x*width, y*height, (x+1)*width, (y+1)*height))
        values = measure_stamp(tile)
        detail = tile.crop(values["occupied_ltrb"])
        detail.thumbnail((box[0]-16, box[1]-12), Image.Resampling.LANCZOS)
        paper = Image.new("RGB", box, "#e8e5db")
        paper.paste(detail, ((box[0]-detail.width)//2, (box[1]-detail.height)//2), detail.getchannel("A"))
        canvas.paste(paper, (x*(box[0]+12), y*(box[1]+12)))
        tiles.append(dict(tile_xy=[x, y], **values))
    return canvas, dict(file=path.name, sha256=hashlib.sha256(path.read_bytes()).hexdigest(), size=[w, h],
                        density="Source alpha * (1 - red), before resampling and shader response.", tiles=tiles)


def packed_density(path):
    with Image.open(path) as file:
        require_same(file.size, (1024, 512), "packed pigment dimensions")
        if file.mode not in ("RGB", "RGBA"):
            raise ValueError(f"Packed pigment must carry independent red and green data, got {file.mode}")
        values = np.asarray(file)[:, :, :2]
    tiles = []
    width, height = values.shape[1] // 2, values.shape[0] // 2
    for i in range(4):
        x, y = i % 2, i // 2
        pixels = values[y*height:(y+1)*height, x*width:(x+1)*width]
        active = pixels >= 3
        tiles.append(dict(tile_xy=[x, y], pixels=pixels.shape[0]*pixels.shape[1],
                          mean_density_rg=(pixels.mean(axis=(0, 1)) / 255).tolist(),
                          peak_codes_rg=pixels.max(axis=(0, 1)).tolist(), zero_pixels_rg=(pixels == 0).sum(axis=(0, 1)).tolist(),
                          above_one_percent_rg=active.sum(axis=(0, 1)).tolist(), joint_above_one_percent=int(active.all(2).sum())))
    return dict(file=path.name, sha256=hashlib.sha256(path.read_bytes()).hexdigest(), size=[values.shape[1], values.shape[0]],
                channels=["brush_lines", "dilute_wash"], tiles=tiles)


def atlas_preview(path, output, wash=None, masks=None):
    panels = [atlas_layer(source) for source in (path, wash) if source is not None]
    width, height = panels[0][0].size
    canvas = Image.new("RGB", (12 + len(panels)*(width+12), height+117), BACKGROUND)
    draw_text(canvas, (12, 7), label("水墨切图片段", "Ink atlas cuts"), 23)
    draw_text(canvas, (12, 46), label("透明原图铺在浅底上，按笔触范围裁取。",
              "Source alpha over a light ground, cropped to each stroke."), 14, SECONDARY)
    headings = (label("勾线", "Brush lines"), label("淡染", "Dilute wash")) if wash else (label("笔触", "Brush"),)
    for i, (panel, layer) in enumerate(panels):
        left = 12+i*(width+12)
        draw_text(canvas, (left, 74), f"{headings[i]}   ·   {layer['file']}", 15)
        canvas.paste(panel, (left, 104))
    name = "ink-wavelet-atlas.webp"
    canvas.save(output/name, lossless=True, method=5)
    result = dict(image=name, **panels[0][1]) if not wash else dict(image=name, brush_lines=panels[0][1], dilute_wash=panels[1][1])
    if masks:
        result["runtime_masks"] = packed_density(masks)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("before", "after", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--motion", action="store_true", help="Include the 37 paired motion-breeze frames.")
    parser.add_argument("--timing", action="store_true", help="Include real-clock timing-* folders for original, ink off and ink on.")
    parser.add_argument("--atlas", nargs="+", type=Path, help="One or two 2x2 source atlases, brush lines first, then optional wash.")
    parser.add_argument("--masks", type=Path, help="Measure the actual runtime 1024x512 RG pigment_masks.png with both source atlases.")
    args = parser.parse_args()
    if args.atlas and len(args.atlas) > 2:
        parser.error("--atlas accepts one brush source and optionally one wash source")
    if args.masks and len(args.atlas or ()) != 2:
        parser.error("--masks requires --atlas BRUSH_LINES DILUTE_WASH")
    args.output.mkdir(parents=True, exist_ok=True)
    weather = {w: weather_comparison(args.before, args.after, w) for w in WEATHER}
    strength = weather["breeze"]["ink"]["authored"]
    require_same([weather[w]["ink"]["authored"] for w in WEATHER], [strength]*len(WEATHER), "authored strength across weather")
    sheet = "ink-wavelets.webp"
    contact_sheet(args.before, args.after, weather, args.output / sheet)
    record = dict(image=sheet, cases=TRACKS, weather=weather, detail=ink_detail_sheet(args.before, args.after, args.output),
                  metrics="Channel order R,G,B; 8-bit SDR sRGB display codes. "
                  "A fixed central foreground crop is measured at native resolution. Luma edges use adjacent display-code differences.")
    if args.motion:
        record["motion"] = motion_comparison(args.before, args.after, args.output)
    if args.timing:
        record["timing"] = timing_comparison(args.before, args.after)
    if args.atlas:
        wash = args.atlas[1] if len(args.atlas) == 2 else None
        record["atlas"] = atlas_preview(args.atlas[0], args.output, wash, args.masks)
    write_json(args.output / "ink-wavelets.json", record)


if __name__ == "__main__":
    main()
