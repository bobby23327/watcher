"""Draw WATCH's two mean-tide outlines and berthing frame from the production cliff mesh."""

import argparse
from collections import defaultdict
import json
from pathlib import Path
import sys

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[3]
PIXELS_PER_METER = 4
SIMPLIFICATION_METERS = 0.70
DOCK_LANDING_INSET_METERS = 0.35


def shoreline_mask(rocks, geometry):
    vertices = np.concatenate(rocks).reshape(-1, 3)[:, [0, 2]]
    low = np.floor(vertices.min(axis=0)) - 1
    size = np.ceil((vertices.max(axis=0) - low + 1) * PIXELS_PER_METER).astype(int)
    mask = Image.new("L", tuple(size))
    for rock in rocks:
        edges = geometry.clipped_slice(rock, np.zeros(3), np.array([1, 0, 0]), np.array([0, 0, 1]))
        geometry.paint_section(mask, edges, -low * PIXELS_PER_METER, PIXELS_PER_METER, 1)
    return np.asarray(mask) > 0, low


def border_edges(mask):
    outgoing = defaultdict(set)
    corners = [((0, 0), (1, 0)), ((1, 0), (1, 1)), ((1, 1), (0, 1)), ((0, 1), (0, 0))]
    for shift, (a, b) in zip(((1, 0), (0, -1), (-1, 0), (0, 1)), corners):
        y, x = np.nonzero(mask & ~np.roll(mask, shift, axis=(0, 1)))
        for start, end in zip(np.column_stack((x, y)) + a, np.column_stack((x, y)) + b):
            outgoing[tuple(start)].add(tuple(end))
    return outgoing


def border_loops(outgoing):
    while outgoing:
        first = min(outgoing)
        point, direction, loop = first, (1, 0), []
        while True:
            loop.append(point)
            dx, dy = direction
            # Diagonal cells meeting at a single corner retain separate coastlines.
            turns = [(-dy, dx), direction, (dy, -dx), (-dx, -dy)]
            for dx, dy in turns:
                next_point = (point[0] + dx, point[1] + dy)
                if next_point in outgoing[point]:
                    break
            else:
                raise ValueError(f"Open chart shoreline at raster cell {point}")
            outgoing[point].remove(next_point)
            if not outgoing[point]:
                del outgoing[point]
            point, direction = next_point, (dx, dy)
            if point == first:
                break
        yield np.array(loop)


def simplify(points):
    chord = points[-1] - points[0]
    length_sq = chord @ chord
    if length_sq == 0:
        raise ValueError("A shoreline arc requires separate endpoints")
    relative = points - points[0]
    along = np.clip((relative @ chord) / length_sq, 0, 1)
    error = np.linalg.norm(relative - along[:, None] * chord, axis=1)
    at = np.argmax(error)
    if error[at] <= SIMPLIFICATION_METERS:
        return points[[0, -1]]
    return np.concatenate((simplify(points[:at + 1])[:-1], simplify(points[at:])))


def contains(contour, point):
    x, z = contour.T
    next_x, next_z = np.roll(contour, -1, axis=0).T
    crosses = (z > point[1]) != (next_z > point[1])
    x_at = x[crosses] + (point[1] - z[crosses]) * (next_x - x)[crosses] / (next_z - z)[crosses]
    return np.count_nonzero(x_at > point[0]) % 2 == 1


def outlines(terrain, layout, geometry):
    mask, low = shoreline_mask(terrain, geometry)
    polygons = [low + loop / PIXELS_PER_METER for loop in border_loops(border_edges(mask))]
    results = []
    for landmark in ("tower", "needle"):
        enclosed = [ring for ring in polygons if contains(ring, np.array(layout[landmark])[[0, 2]])]
        if len(enclosed) != 1:
            raise ValueError(f"The {landmark} must identify one island coastline: found {len(enclosed)}.")
        ring, = enclosed
        opposite = np.argmax(np.linalg.norm(ring - ring[0], axis=1))
        other_arc = np.vstack((ring[opposite:], ring[0]))
        results.append(np.vstack((simplify(ring[:opposite + 1])[:-1], simplify(other_arc)[:-1])))
        polygons = [poly for poly in polygons if poly is not ring]
    return results


def numbers(points):
    return ", ".join(f"{v:.6f}".rstrip("0").rstrip(".") for v in np.ravel(points))


def chart_fields(layout, contours):
    boat = np.array(layout["berth"])
    heading = np.array(layout["boat_route"][1]) - boat
    quay, shore = np.array(layout["route"][:2], dtype=float)
    approach = shore - quay
    if not np.linalg.norm(heading[[0, 2]]) or not np.linalg.norm(approach[[0, 2]]):
        raise ValueError("Both the harbour departure and shore approach must have length.")
    land = quay + approach * (DOCK_LANDING_INSET_METERS / np.linalg.norm(approach[[0, 2]]))
    return "\n".join((f"Shoreline = PackedVector2Array({numbers(contours[0])})",
                      f"SecondaryShoreline = PackedVector2Array({numbers(contours[1])})",
                      f"Landing = Vector3({numbers(land)})", f"Mooring = Vector3({numbers(boat)})",
                      f"Heading = {np.arctan2(-heading[0], -heading[2]):.9f}"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", type=Path, default=ROOT)
    parser.add_argument("--output", type=Path, default=ROOT / "world/voyage/island/watch_chart.tres")
    args = parser.parse_args()
    review = args.project / "prototypes/twin_review"
    sys.path[:0] = [str(review), str(review / "drawings")]
    from erosion.mesh_io import read_triangles
    import survey_geometry
    layout = json.loads((review / "layouts/window.json").read_text(encoding="utf-8"))
    rocks = read_triangles(args.project / layout["erosion_mesh"].removeprefix("res://"), layout=layout)
    contours = outlines(list(rocks.values()), layout, survey_geometry)
    fields = chart_fields(layout, contours)
    args.output.write_text(CHART_TEMPLATE.format(fields=fields), encoding="utf-8", newline="\n")
    print(f"WATCH mean sea level chart: {', '.join(str(len(ring)) for ring in contours)} shoreline stations")


CHART_TEMPLATE = """[gd_resource type="Resource" script_class="VoyageCoastDefinition" format=3]

[ext_resource type="Script" path="res://world/voyage/VoyageCoastDefinition.cs" id="coast"]
[ext_resource type="Resource" path="res://world/voyage/island_hlod/watch_station_profile.tres" id="hlod"]

[resource]
script = ExtResource("coast")
Id = "watch_station"
DisplayName = "守望主岛"
BeaconCallsign = "WATCH"
Center = Vector2(0, 0)
CoastalBounds = Rect2(-160, -160, 320, 320)
{fields}
CollisionAndTerrain = "res://world/voyage/island/watch_berth.tscn"
Proxy = "res://world/voyage/island_hlod/watch_station_far.scn"
VisualLod = ExtResource("hlod")
"""


if __name__ == "__main__":
    main()
