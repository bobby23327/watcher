"""Compare paired ReferenceSeaReplay outputs and render their fixed camera views."""

import argparse
import shutil
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

if __package__:
    from .reference_sea_foam import foam_comparison
    from .reference_sea_io import read, require_same, typeface, write_json
else:
    from reference_sea_foam import foam_comparison
    from reference_sea_io import read, require_same, typeface, write_json


WEATHER = ("breeze", "squall", "no-wind", "dead-calm")
VIEWS = ("near", "transition", "deep")


def rgb_error(first, second):
    require_same(first.size, second.size, "image dimensions")
    values = np.abs(np.array(first.convert("RGB"), dtype="int16") - np.array(second.convert("RGB"), dtype="int16"))
    return dict(rgb_mean=float(values.mean()), changed_by_two=int((values.max(axis=2) >= 2).sum()))


def picture_error(path_a, path_b):
    with Image.open(path_a) as first, Image.open(path_b) as second:
        return rgb_error(first, second)


def band_summary(phases, index):
    bands = [p["bands"][index] for p in phases]
    result = {}
    for key in ("rms_height_m", "rms_slope", "rms_vertical_speed_mps", "peak_shell_wavelength_m", "patch_rms_p10_m", "patch_rms_p90_m"):
        populated = [b[key] for b in bands if b[key] is not None]
        result[key] = float(np.mean(populated)) if populated else None
    return result


def compare_weather(before, after, weather):
    left, right = before / weather, after / weather
    a, b = read(left, "conditions"), read(right, "conditions")
    require_same((a.pop("bands"), b.pop("bands")), (2, 4), "baseline and current band counts")
    require_same(a, b, weather + " capture conditions")
    old, current = read(left, "capture"), read(right, "capture")
    require_same(len(old), len(current), weather + " phase count")
    frames = []
    for previous, present in zip(old, current):
        require_same(previous["wave_seconds"], present["wave_seconds"], "wave time")
        for v1, v2 in zip(previous["views"], present["views"], strict=True):
            require_same((v1["name"], v1["camera"]), (v2["name"], v2["camera"]), "camera")
            name = f'{v1["name"]}-{present["phase"]:02}.png'
            frames.append(dict(image=name, full_change=picture_error(left / name, right / name), isolation=v2["codes"]))
    stats = {band["name"]: band_summary(current, i) for i, band in enumerate(current[0]["bands"])}
    if weather in ("breeze", "squall"):
        check_visible_detail(stats, frames)
    return dict(conditions=a, bands=stats, frames=frames, parity=[p["parity"] for p in current])


def check_visible_detail(stats, frames):
    for name in ("chop", "ripple"):
        band = stats[name]
        if min(band["rms_height_m"], band["rms_slope"], band["rms_vertical_speed_mps"]) <= 0:
            raise ValueError(f"{name} did not produce moving displaced geometry")
    if not any(view["isolation"]["both"]["changed_by_two"] for view in frames):
        raise ValueError("No camera detected the short bands in the production surface")


def comparison_sheet(before, after, weather, output):
    source = read(after / weather, "capture")[1]
    width, height = 432, 243
    canvas = Image.new("RGB", (3 * width + 32, 3 * height + 164), "#17282f")
    draw = ImageDraw.Draw(canvas)
    draw.text((8, 8), f'{weather.title()}   |   Wave time {source["wave_seconds"]:.3f} s', font=typeface(23), fill="white")
    for i, label in enumerate(("Original two bands", "Updated, extra bands suppressed", "Updated, four bands")):
        draw.text((8 + i * (width + 8), 48), label, font=typeface(18), fill="#cfdddf")
    for row, view in enumerate(VIEWS):
        y = 79 + row * (height + 28)
        draw.text((8, y), view.title(), fill="white", font=typeface(16))
        files = [(before, f"{view}-01.png"), (after, f"{view}-01-two.png"), (after, f"{view}-01.png")]
        for col, (folder, name) in enumerate(files):
            with Image.open(folder / weather / name) as image:
                canvas.paste(image.convert("RGB").resize((width, height), Image.Resampling.LANCZOS), (8 + col * (width + 8), y + 23))
    canvas.save(output / ("reference-sea-" + weather + ".webp"), lossless=True, method=5)


def timing(root):
    runs = sorted(path for path in root.glob("timing-*") if path.is_dir())
    result = []
    for run in runs:
        data = read(run, "timing")
        conditions = read(run, "conditions")
        require_same(conditions["mode"], "timing", "GPU replay mode")
        result.append(dict(run=run.name, root=data["root_gpu_ms"], wall=data["wall_ms"],
                           sea_process=data["sea_process_ms"], video_bytes=data["video_bytes"], conditions=conditions,
                           children=[dict(path=p["path"], gpu_ms=p["gpu_ms"], per_frame_ms=p["wall_period_mean_ms"])
                                     for p in data["passes"] if p["path"] != "root"]))
    return result


def verify_timing_conditions(before, after):
    reference = None
    for expected, rounds in ((2, before), (4, after)):
        for run in rounds:
            conditions = dict(run["conditions"])
            require_same(conditions.pop("bands"), expected, run["run"] + " FFT bands")
            if reference is None:
                reference = conditions
            else:
                check_fields(reference, conditions, run["run"] + " GPU conditions")


def check_fields(a, b, label):
    require_same(set(a), set(b), label + " fields")
    for key in a:
        require_same(a[key], b[key], f"{label}.{key}")


def animation_frame(left, right, name, time, labels):
    with Image.open(left / name) as a, Image.open(right / name) as b:
        error = rgb_error(a, b)
        width = min(a.width, 640)
        height = round(a.height * width / a.width)
        canvas = Image.new("RGB", (2 * width + 20, height + 42), "#17282f")
        draw = ImageDraw.Draw(canvas)
        for i, (source, label) in enumerate(zip((a, b), labels, strict=True)):
            x = 6 + i * (width + 8)
            draw.text((x, 7), label, font=typeface(18), fill="white")
            canvas.paste(source.convert("RGB").resize((width, height), Image.Resampling.LANCZOS), (x, 35))
        draw.text((canvas.width - 8, 10), f"{time:.3f} wave s", anchor="ra", font=typeface(15), fill="#c5d7dc")
    return canvas, error


def render_animation(before, after, labels, shots, duration, output):
    images, errors = [], []
    for name, seconds in shots:
        image, error = animation_frame(before, after, name, seconds, labels)
        images.append(image)
        errors.append(dict(file=name, wave_seconds=seconds, difference=error))
    # Lossy coding gives identical side-by-side controls different residuals at block boundaries.
    images[0].save(output, save_all=True, append_images=images[1:], duration=duration, loop=0, lossless=True, method=4)
    return errors


def motion_comparison(before, after, output):
    a, b = read(before, "conditions"), read(after, "conditions")
    bands = (a.pop("bands"), b.pop("bands"))
    if before.resolve() != after.resolve():
        require_same(bands, (2, 4), "motion baseline and current band counts")
    check_fields(a, b, "motion conditions")
    require_same(a["mode"], "motion", "motion replay mode")
    first, second = read(before, "motion"), read(after, "motion")
    frames, compare = first.pop("frames"), second.pop("frames")
    check_fields(first, second, "motion cadence")
    require_same((first["fixed_hz"], first["stride"], first["duration_simulation_s"]), (60, 4, 2.4), "motion cadence")
    require_same((len(frames), len(compare)), (37, 37), "motion sample count")
    check_motion_frames(frames, compare, a)
    weather = a["weather"]
    stem = "reference-sea-motion-" + weather
    labels = tuple(f"{side}   |   {weather.title()}   |   {count} FFT bands" for side, count in zip(("A", "B"), bands))
    sample_ms = first["stride"] * 1000 / first["fixed_hz"]
    durations = [round((i + 1) * sample_ms) - round(i * sample_ms) for i in range(len(frames))]
    shots = [(f["file"], f["wave_seconds"]) for f in frames]
    errors = render_animation(before, after, labels, shots, durations, output / (stem + ".webp"))
    detail = dict(conditions=a, bands=list(bands), cadence=first, encoded_durations_ms=durations, frames=frames, differences=errors)
    write_json(output / (stem + ".json"), detail)
    return dict(weather=weather, image=stem + ".webp", data=stem + ".json", frames=len(frames))


def check_motion_frames(frames, compare, conditions):
    first_camera = frames[0]["camera"]
    require_same(frames[0]["wave_seconds"], conditions["wave_seconds"], "motion start time")
    weather = conditions["weather"]
    flags = (float(weather == "squall"), float(weather == "dead-calm"))
    for i, (frame, match) in enumerate(zip(frames, compare, strict=True)):
        label = f"motion frame {i * 4}"
        check_fields(frame, match, label)
        require_same((frame["simulation_frame"], frame["file"]), (i * 4, f"motion-{i * 4:03}.png"), label + " sequence")
        require_same(frame["camera"], first_camera, label + " fixed pose")
        require_same((frame["wind_mps"], frame["tide_m"]), (conditions["wind_mps"], conditions["tide_m"]), label + " weather")
        require_same((frame["squall"], frame["anomaly"]), flags, label + " sea state")
        if i > 0 and frame["wave_seconds"] <= frames[i - 1]["wave_seconds"]:
            raise ValueError(f"Non-advancing wave clock at {label}")


def validate_helm(before, after):
    old, new = read(before, "capture"), read(after, "capture")
    require_same(set(old), set(new), "full-game capture fields")
    check_fields(old["metadata"], new["metadata"], "full-game helm metadata")
    require_same(old["metadata"]["camera"], "Helm", "player camera")
    require_same(len(old["shots"]), len(new["shots"]), "full-game helm shots")
    if not old["shots"]:
        raise ValueError("Empty full-game helm capture")
    for i, (a, b) in enumerate(zip(old["shots"], new["shots"], strict=True)):
        require_same(a["file"], b["file"], f"helm shot {i} file")
        check_fields(a["state"], b["state"], f"helm shot {i}")
    return old


def compare_helms(pairs, output):
    takes, result = {}, {}
    for before, after in pairs:
        take = validate_helm(before, after)
        weather = take["metadata"]["sea"].lower()
        if weather in takes:
            raise ValueError(f"Repeated helm weather {weather}")
        takes[weather] = (before, after, take)
    for weather, (before, after, take) in takes.items():
        stem = "reference-sea-helm-" + weather
        labels = (f"A   |   {weather.title()} helm", f"B   |   {weather.title()} helm")
        shots = [(s["file"], s["state"]["wave_seconds"]) for s in take["shots"]]
        errors = render_animation(before, after, labels, shots, 600, output / (stem + ".webp"))
        write_json(output / (stem + ".json"), dict(**take, differences=errors))
        result[weather] = dict(image=stem + ".webp", data=stem + ".json", differences=errors)
    record = dict(helms=result)
    if len(result) == 1:
        single = next(iter(result.values()))
        shutil.copyfile(output / single["image"], output / "reference-sea-helm.webp")
        record["helm"] = [dict(file=f["file"], difference=f["difference"]) for f in single["differences"]]
    return record


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("before", "after", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--helm", action="append", type=Path, nargs=2, metavar=("BEFORE", "AFTER"),
                        help="Full-game helm directories. Repeat for a second sea state.")
    parser.add_argument("--motion", type=Path, nargs=2, metavar=("BEFORE", "AFTER"),
                        help="Paired 60 Hz motion directories containing 37 four-frame samples.")
    parser.add_argument("--foam", action="store_true",
                        help="Compare the foam captures, shelf depths and band lifecycle under AFTER.")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    results = {w: compare_weather(args.before, args.after, w) for w in WEATHER}
    for weather in ("breeze", "squall"):
        comparison_sheet(args.before, args.after, weather, args.output)
    record = dict(weather=results, gpu_before=timing(args.before), gpu_after=timing(args.after))
    verify_timing_conditions(record["gpu_before"], record["gpu_after"])
    if args.helm:
        record.update(compare_helms(args.helm, args.output))
    if args.motion:
        record["motion"] = motion_comparison(*args.motion, args.output)
    if args.foam:
        record["foam"] = foam_comparison(args.after, args.output)
    write_json(args.output / "comparison.json", record)


if __name__ == "__main__":
    main()
