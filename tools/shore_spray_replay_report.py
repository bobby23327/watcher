"""Join same-frame GPU queries and measured spray coverage for the storm replay."""

import argparse
import csv
from collections import defaultdict
from math import ceil
from pathlib import Path


def read_csv(path):
    with path.open(encoding="utf-8-sig", newline="") as data:
        return list(csv.DictReader(data))


def numbered(path):
    records = read_csv(path)
    by_frame = {int(row["sample"]): row for row in records}
    if len(by_frame) != len(records) or set(by_frame) != set(range(len(records))):
        raise ValueError(f"Missing or duplicate source frame in {path}")
    return by_frame


def join_capture(folder, run):
    source = numbered(folder / "inputs.csv")
    coverage = numbered(folder / "coverage.csv")
    if source.keys() != coverage.keys():
        raise ValueError(f"Coverage does not span this storm in {folder}")
    rows = read_csv(folder / "timing.csv")
    actual = {(int(r["source_frame"]), r["scene"], r["mode"]) for r in rows}
    expected = {(f, s, m) for f in source for s in ("island", "close") for m in ("Full", "Half")}
    if actual != expected or len(rows) != len(expected) or len({r["rd_frame"] for r in rows}) != len(rows):
        raise ValueError(f"Incomplete or duplicated GPU query in {folder}")
    for row in rows:
        f = int(row["source_frame"])
        if abs(float(coverage[f]["wave_seconds"]) - float(source[f]["wave_seconds"])) > 0.00001:
            raise ValueError(f"Camera and event clocks differ at {folder}:{f}")
        yield dict(run=run, **row, wave_seconds=source[f]["wave_seconds"], events_sha256=source[f]["events_sha256"],
                   close_changed_pixels=coverage[f]["changed"], close_coverage=coverage[f]["fraction"],
                   close_full_screen=coverage[f]["full_screen"])


def write_evidence(path, rows):
    with path.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=rows[0], lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


def verify_same_replay(rows):
    clocks = {}
    for row in rows:
        source = row["source_frame"]
        fingerprint = (row["wave_seconds"], row["events_sha256"])
        if clocks.setdefault(source, fingerprint) != fingerprint:
            raise ValueError(f"Different storm inputs for source frame {source}")
        if row["mode"] == "Half" and float(row["resolve_ms"]) <= 0:
            raise ValueError(f"Missing half-resolution upsample on source frame {source}")


def summarize(rows):
    groups = defaultdict(list)
    for row in rows:
        groups[row["scene"], row["mode"], "all"].append(row)
        if row["close_full_screen"] == "1":
            groups[row["scene"], row["mode"], "matched_full_screen"].append(row)
    for key, samples in sorted(groups.items()):
        ordered = sorted(samples, key=lambda row: float(row["total_ms"]))
        p95, worst = ordered[ceil(0.95 * len(ordered)) - 1], ordered[-1]
        print(*key, f"n={len(ordered)} p95={p95['total_ms']} max={worst['total_ms']} ms",
              f"max_draw={worst['draw_ms']} max_resolve={worst['resolve_ms']}",
              f"run={worst['run']} frame={worst['source_frame']}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("captures", type=Path, nargs="+")
    parser.add_argument("--csv", type=Path, required=True)
    args = parser.parse_args()
    rows = [row for index, folder in enumerate(args.captures, 1) for row in join_capture(folder, index)]
    verify_same_replay(rows)
    if not any(row["close_full_screen"] == "1" for row in rows):
        raise ValueError("No measured frame met the full-screen coverage criterion.")
    write_evidence(args.csv, rows)
    summarize(rows)


if __name__ == "__main__":
    main()
