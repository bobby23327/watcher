"""Measure the production foam captures at their native pixel and chart coordinates."""

from ast import literal_eval
from dataclasses import dataclass

import numpy as np
from PIL import Image, ImageDraw

if __package__:
    from .reference_sea_io import read, require_same, typeface, write_json
else:
    from reference_sea_io import read, require_same, typeface, write_json


STEM = "reference-sea-foam"
SEAS = ("breeze", "squall")
RANGES = ("0-36", "36-88", "88+")
BANDS = ("swell", "wind", "chop", "ripple")
CROP = (320, 148)
PHASE = 1
BACKGROUND = "#16252c"
MUTED = "#b7ccd0"
TEXT = "#f4f7f4"


@dataclass
class Take:
    record: dict
    pictures: tuple
    near: np.ndarray
    fields: np.ndarray
    source_map: Image.Image


def pixels(folder, name):
    with Image.open(folder / (name + ".png")) as image:
        return np.asarray(image.convert("RGB"))


def same_scene(capture, other, mode):
    require_same(other["mode"], mode, "foam scene mode")
    require_same({**other, "mode": "capture"}, capture, f"{mode} scene conditions")


def phase_cameras(capture):
    phases = capture["water"]
    require_same([p["shot"] for p in phases], [0, 1, 2], "source history phases")
    if not phases[0]["wave_seconds"] < phases[1]["wave_seconds"] < phases[2]["wave_seconds"]:
        raise ValueError("Foam history must advance the wave clock between snapshots")
    keys = [(s["shot"], s["view"]) for s in capture["shots"]]
    require_same(sorted(keys), [(p, v) for p in range(3) for v in ("close", "deep", "transition")], "foam snapshots")
    cameras = {}
    for shot in capture["shots"]:
        require_same(shot["wave_seconds"], phases[shot["shot"]]["wave_seconds"], "camera and foam field time")
        reference = cameras.setdefault(shot["view"], shot["camera"])
        require_same(reference, shot["camera"], "frozen foam camera")
    return cameras


def coverage_integrals(shots):
    values = {}
    for i, distance in enumerate(RANGES):
        bands = [s["bands"][i] for s in shots]
        require_same([b["range"] for b in bands], [distance] * len(shots), "camera range bins")
        keys = ("pixels", "existing_sum", "reference_sum", "absolute_difference_sum", "changed_by_half_percent")
        row = {key: sum(b[key] for b in bands) for key in keys}
        row["reference_over_existing"] = row["reference_sum"] / row["existing_sum"]
        values[distance] = row
    return values


def chart_trace(fields, water):
    _, h, w, _ = fields.shape
    domain = literal_eval(water[0]["chart_domain"])
    require_same([(p["chart_domain"], p["side"]) for p in water], [(water[0]["chart_domain"], w)] * 3, "foam window")
    if w != h or domain[2] <= 0 or domain[3] <= 0:
        raise ValueError("Expected an active square chart window")
    source, film = fields[:, :, :, 0], fields[:, :, :, 1]
    crossing = (source[0] > 51) & (source[1] == 0) & (source[2] == 0)
    valid = crossing & (film[0] > film[1]) & (film[1] > film[2]) & (film[2] >= 7)
    count = int(valid.sum())
    interior = np.zeros_like(valid)
    interior[6:h-6, 12:w-12] = True
    if not (valid & interior).any():
        raise ValueError("No interior cell shows a crest followed by two source-free, declining film samples")
    y, x = map(int, np.unravel_index(np.where(valid & interior, film[2].astype(int), -1).argmax(), valid.shape))
    size = 1 / (w * domain[2])
    chart = [round(c + (i + 0.5 - w / 2) * size, 4) for c, i in zip(domain[:2], (x, y))]
    samples = [dict(wave_seconds=p["wave_seconds"], file=f"field-{i:02}.png", source_u8=int(source[i, y, x]),
                    film_u8=int(film[i, y, x])) for i, p in enumerate(water)]
    return dict(cell_xy=[x, y], chart_xz_m=chart, comparable_cells=count, cell_m=round(size, 6), samples=samples)


def selected_position(mask, previous, current):
    if not mask.any():
        return None
    change = np.abs(previous.astype("int16") - current.astype("int16"))
    y, x = map(int, np.unravel_index(np.where(mask, change, -1).argmax(), mask.shape))
    return dict(x=x, y=y, central_green=int(previous[y, x]), spectral_green=int(current[y, x]))


def position_map(water, retained, added, removed):
    def shrink(mask):
        image = Image.fromarray(mask.astype("uint8") * 255)
        return np.asarray(image.resize((192, 108), Image.Resampling.BOX)) > 0

    markers = np.full((108, 192, 3), (26, 41, 47), dtype="uint8")
    markers[shrink(water)] = (52, 68, 74)
    markers[shrink(retained)] = (94, 113, 121)
    plus, minus = shrink(added), shrink(removed)
    markers[plus] = (83, 216, 205)
    markers[minus] = (255, 160, 107)
    markers[plus & minus] = (247, 228, 157)
    return Image.fromarray(markers)


def derivative_comparison(folder, wave_seconds):
    data = read(folder, "derivatives")
    require_same(data["wave_seconds"], wave_seconds, "breaking-source wave time")
    previous, current = (pixels(folder, "source-" + suffix) for suffix in ("central", "spectral"))
    require_same(previous.shape, current.shape, "derivative source dimensions")
    water = np.minimum(previous, current)[:, :, (0, 2)].min(axis=2) >= 240
    a, b = previous[:, :, 1], current[:, :, 1]
    old, new = water & (a >= 80), water & (b >= 80)
    both, added, removed = old & new, new & ~old, old & ~new
    masks = (water, old, new, both, added, removed)
    keys = ("shared_water_pixels", "central_active", "spectral_active", "retained", "new_positions", "removed_positions")
    require_same(data["source"], {k: int(m.sum()) for k, m in zip(keys, masks)}, "derivative pixel counts")
    data["examples_xy_from_top_left"] = dict(added=selected_position(added, a, b), removed=selected_position(removed, a, b))
    data["files"] = ["source-central.png", "source-spectral.png"]
    return data, position_map(water, both, added, removed)


def near_pixels(folder, prefix):
    masks = [pixels(folder, prefix + "-mask-" + name) for name in ("procedural", "reference")]
    return np.logical_and.reduce([(m[:, :, 0] <= 1) & (m[:, :, 1] <= 188) & (m[:, :, 2] >= 250) for m in masks])


def read_take(root, sea):
    folder, shelf = root / f"foam-{sea}-capture", root / f"foam-{sea}-shelf"
    conditions, data = read(folder, "conditions"), read(folder, "capture")
    require_same((conditions["sea"], conditions["mode"]), (sea, "capture"), "foam weather and mode")
    same_scene(conditions, read(shelf, "conditions"), "shelf")
    cameras = phase_cameras(data)
    shot = next(s for s in data["shots"] if s["shot"] == PHASE and s["view"] == "close")
    prefix = f"close-{PHASE:02}"
    pictures = tuple(pixels(folder, prefix + "-" + name) for name in ("procedural", "reference"))
    require_same(pictures[0].shape, pictures[1].shape, "paired beauty dimensions")
    fields = np.stack([pixels(folder, f"field-{p['shot']:02}") for p in data["water"]])
    derivatives, lookup = derivative_comparison(folder, data["water"][0]["wave_seconds"])
    record = dict(conditions=conditions, cameras=cameras, trace=chart_trace(fields, data["water"]),
                  capture=folder.name, shelf_capture=shelf.name, shelf=read(shelf, "shelf"), derivatives=derivatives,
                  water=data["water"], adjacent_after_crest_samples=data["after_crest_samples"],
                  coverage=coverage_integrals(data["shots"]), density=dict(phase=PHASE, view="close", prefix=prefix,
                  camera=shot["camera"], wave_seconds=shot["wave_seconds"], whole_frame=shot["texture_effect"]))
    return Take(record, pictures, near_pixels(folder, prefix), fields, lookup)


def window_sums(array):
    w, h = CROP
    cumulative = np.pad(array.cumsum(0, dtype="int64").cumsum(1), ((1, 0), (1, 0)))
    return (cumulative[h:, w:] - cumulative[:-h, w:] - cumulative[h:, :-w] + cumulative[:-h, :-w])[::8, ::8]


def density_crop(takes):
    scores, masks = [], []
    w, h = CROP
    for take in takes:
        a, b = take.pictures
        diff = np.abs(a.astype("int16") - b)
        whole = take.record["density"]["whole_frame"]
        require_same((float(diff.mean()), int((diff.max(2) >= 2).sum()), int(diff.max())),
                     (whole["rgb_mean_codes"], whole["pixels_at_least_two_codes"], whole["peak_channel_codes"]), "density PNGs")
        scores.append(window_sums(diff.sum(2)))
        masks.append(window_sums(take.near) >= .96 * w * h)
    valid = np.logical_and.reduce(masks)
    if not valid.any():
        raise ValueError("No common 96%-near camera patch for the density comparison")
    y, x = np.unravel_index(np.where(valid, np.sum(scores, axis=0), -1).argmax(), valid.shape)
    box = (int(x) * 8, int(y) * 8, int(x) * 8 + w, int(y) * 8 + h)
    for take in takes:
        a, b = (im[box[1]:box[3], box[0]:box[2]] for im in take.pictures)
        delta = np.abs(a.astype("int16") - b)
        take.record["density"]["raw_crop"] = dict(box_ltrb=box, mean_abs_rgb_codes=float(delta.mean()),
                pixels_at_least_two_codes=int((delta.max(2) >= 2).sum()), pixels=w * h, peak_channel_codes=int(delta.max()))
    return box


def lifecycle(root, takes):
    folder = root / "lifecycle"
    conditions = read(folder, "conditions")
    same_scene(takes[conditions["sea"]].record["conditions"], conditions, "lifecycle")
    bands, levels = read(folder, "band-film"), read(folder, "foam-levels")
    bands["live_max_by_band"] = dict(zip(BANDS, bands["live_max"], strict=True))
    labels = (*BANDS, "no_birth_control")
    for row in ("near_birth", "far_birth", "back_birth"):
        levels[row] = dict(zip(labels, levels[row], strict=True))
    return dict(folder=folder.name, conditions=conditions, bands=bands, windows=levels,
                aggregate_decay=read(folder, "decay"), contact=read(folder, "contact-film"))


def draw_text(canvas, at, message, size=16, color=TEXT):
    ImageDraw.Draw(canvas).text(at, message, font=typeface(size), fill=color)


def draw_field_cell(canvas, take, x, y, phase, channel):
    cx, cy = take.record["trace"]["cell_xy"]
    area = take.fields[phase, cy-6:cy+7, cx-12:cx+13, channel]
    size = (area.shape[1] * 4, area.shape[0] * 4)
    canvas.paste(Image.fromarray(area).resize(size, Image.Resampling.NEAREST), (x, y))
    draw = ImageDraw.Draw(canvas)
    mx, my = x + size[0] // 2, y + size[1] // 2
    for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        line = [(mx + dx * d, my + dy * d) for d in (4, 9)]
        draw.line(line, fill="#172729", width=3)
        draw.line(line, fill="#9bf9ec", width=1)


def draw_trace(canvas, take, y):
    trace = take.record["trace"]
    cx, cz = trace["chart_xz_m"]
    draw_text(canvas, (699, y), f"One chart cell   ({cx:.2f}, {cz:.2f}) m", 20)
    draw_text(canvas, (699, y+62), "Source", 15, MUTED)
    draw_text(canvas, (699, y+137), "Film", 15, MUTED)
    for i, sample in enumerate(trace["samples"]):
        x = 786 + i*155
        draw_text(canvas, (x, y+29), f"{sample['wave_seconds']:.3f} s", 15, MUTED)
        for channel, key in enumerate(("source_u8", "film_u8")):
            top = y + 53 + 74*channel
            draw_field_cell(canvas, take, x, top, i, channel)
            draw_text(canvas, (x, top+51), f"{sample[key]/255:.3f}", 14)


def draw_weather(canvas, take, box, y):
    record = take.record
    density, conditions = record["density"], record["conditions"]
    label = f"{conditions['sea'].title()}    {conditions['wind_m_s']} m/s"
    draw_text(canvas, (24, y), label, 21)
    for i, (image, name) in enumerate(zip(take.pictures, ("Existing density", "sea_foam.png"))):
        x = 24 + 332*i
        draw_text(canvas, (x, y+29), name, 15, MUTED)
        canvas.paste(Image.fromarray(image).crop(box), (x, y+53))
    crop = density["raw_crop"]
    percent = 100 * crop["pixels_at_least_two_codes"] / crop["pixels"]
    draw_text(canvas, (24, y+201), f"Mean |RGB difference| {crop['mean_abs_rgb_codes']:.2f} / 255     "
              f"{percent:.1f}% of crop pixels change by at least 2 codes", 14, MUTED)
    draw_trace(canvas, take, y)


def draw_breaking(canvas, takes, top):
    draw_text(canvas, (24, top), "Breaking pixels after spectral slopes", 20)
    draw_text(canvas, (24, top+32), "Added", 15, "#53d8cd")
    draw_text(canvas, (83, top+32), "Lost", 15, "#ffa06b")
    draw_text(canvas, (126, top+32), "Both in tile", 15, "#f7e49d")
    draw_text(canvas, (220, top+32), "Retained", 15, "#a2b2bc")
    for i, (name, take) in enumerate(takes.items()):
        x = 24 + 202 * i
        canvas.paste(take.source_map, (x, top+62))
        data = take.record["derivatives"]["source"]
        draw_text(canvas, (x, top+177), f"{name.title()}  +{data['new_positions']}  /  -{data['removed_positions']}", 15)
    draw_text(canvas, (24, top+212), "5 × 5 screen pixels per tile at 960 × 540", 14, MUTED)


def draw_coverage(canvas, takes, top):
    x = 453
    draw_text(canvas, (x, top), "Coverage integral", 20)
    draw_text(canvas, (x, top+32), "Texture / existing, across nine observations", 15, MUTED)
    draw_text(canvas, (x, top+62), "Range", 15, MUTED)
    for i, distance in enumerate(("0–36 m", "36–88 m", "88+ m")):
        draw_text(canvas, (x+83+82*i, top+62), distance, 14, MUTED)
    for j, (name, take) in enumerate(takes.items()):
        y = top+89+24*j
        draw_text(canvas, (x, y), name.title(), 15)
        for i, row in enumerate(take.record["coverage"].values()):
            draw_text(canvas, (x+83+82*i, y), f"{row['reference_over_existing']*100:.3f}%", 15)
    draw_text(canvas, (x, top+154), "Shelf cover   ·   2 m  /  7 m  /  15 m", 16, MUTED)
    for j, (name, take) in enumerate(takes.items()):
        shelf = take.record["shelf"]
        levels = "    /    ".join(f"{100*shelf[key]:.2f}%" for key in ("shallow_2m", "middle_7m", "deep_15m"))
        draw_text(canvas, (x, top+184+j*24), f"{name.title():8}    {levels}", 15)


def draw_band_film(canvas, life, top):
    x, bands = 847, life["bands"]
    draw_text(canvas, (x, top), "Four-band residual film", 20)
    draw_text(canvas, (x, top+32), f"Live near-field maxima  ·  {life['conditions']['sea']}", 15, MUTED)
    for i, (name, peak) in enumerate(bands["live_max_by_band"].items()):
        draw_text(canvas, (x+90*i, top+62), name.title(), 15, MUTED)
        draw_text(canvas, (x+90*i, top+89), f"{peak:.4f}", 15)
    draw_text(canvas, (x, top+130), "Controlled swell then ripple pulses", 16, MUTED)
    draw_text(canvas, (x, top+160), f"Combined {bands['combined_coverage']:.3f}   ·   strongest {bands['strongest_channel']:.3f}", 15)
    draw_text(canvas, (x, top+190), "Film retained after 1 s", 15, MUTED)
    draw_text(canvas, (x, top+213), f"Swell {100*bands['swell_retention_1s']:.1f}%    ·    "
              f"Ripple {100*bands['ripple_retention_1s']:.1f}%", 15)


def draw_sheet(takes, life, box, output):
    canvas = Image.new("RGB", (1240, 805), BACKGROUND)
    conditions = takes["breeze"].record["conditions"]
    time = takes["breeze"].record["density"]["wave_seconds"]
    draw_text(canvas, (24, 12), "Offshore foam", 30)
    draw_text(canvas, (24, 56), f"Native 1:1 crops  ·  {time:.3f} s  ·  seed {conditions['seed']}  ·  same camera and history", 16, MUTED)
    draw_text(canvas, (699, 56), "Chart samples  ·  linear 0–1  ·  reticle marks the measured cell", 16, MUTED)
    for i, take in enumerate(takes.values()):
        draw_weather(canvas, take, box, 90+228*i)
    ImageDraw.Draw(canvas).line((24, 550, canvas.width-24, 550), fill="#486068")
    draw_breaking(canvas, takes, 563)
    draw_coverage(canvas, takes, 563)
    draw_band_film(canvas, life, 563)
    canvas.save(output / (STEM + ".webp"), lossless=True, method=5)


def foam_comparison(root, output):
    takes = {name: read_take(root, name) for name in SEAS}
    first, second = (case.record for case in takes.values())
    omit = ("sea", "wind_m_s")
    require_same({k: v for k, v in first["conditions"].items() if k not in omit},
                 {k: v for k, v in second["conditions"].items() if k not in omit}, "two foam weather conditions")
    require_same(first["cameras"], second["cameras"], "two foam camera poses")
    require_same([p["wave_seconds"] for p in first["water"]], [p["wave_seconds"] for p in second["water"]], "foam phase times")
    box, life = density_crop(takes.values()), lifecycle(root, takes)
    draw_sheet(takes, life, box, output)
    methods = dict(density="Native close-view center-phase PNGs. Common 320x148 crop, highest summed absolute RGB "
                           "difference on an 8px grid with at least 96% shared near-water pixels in both weathers.",
                   history="Outer chart diagnostic R = active source, G = film, both linear codes /255. Choose the "
                           "largest third film among fully displayable cells with initial source >0.20, two subsequent "
                           "zero source codes, strictly decreasing film and final film >=0.025.",
                   coverage="Reference density sum / existing density sum over the same range-tagged sea pixels in "
                            "three cameras x three phases. Duplicated observations across views are counted.",
                   slopes="Compared wind/chop/ripple central and spectral atlas derivatives. Active green >=80 on "
                          "shared water pixels with both red and blue >=240. Examples maximize absolute code change.",
                   shelf="Mean residual coverage at fixed depth over shared near pixels with deep coverage >=0.01.",
                   bands="Per-band maxima come from the live 128x128 close field. Overlap and 1s retention come "
                         "from separate, time-staggered production-response pulses.")
    detail = dict(image=STEM + ".webp", measurements=STEM + ".json", methods=methods,
                  weather={name: case.record for name, case in takes.items()}, lifecycle=life)
    write_json(output / detail["measurements"], detail)
    return {k: detail[k] for k in ("image", "measurements")}
