"""Meter-scale retreat fields and surveyed clearances for the exposed rock shells."""

from collections import defaultdict

import numpy as np

from subdivision import angle_weighted_normals, face_normals

PATROL_RADIUS_M = (2.5, 4.8)
BOAT_RADIUS_M = (4.0, 7.0)
FOUNDATION_RADIUS_M = (9.0, 12.0)
SEA_LEVEL_M = 0.0
WEATHERING_LIMIT_M = 3.35
MIN_PROJECTED_AREA_RATIO = 0.12
MAX_LIMITING_PASSES = 18


def ramp(value, start, end):
    t = np.clip((value - start) / (end - start), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def seam_segments(rocks):
    owners = defaultdict(set)
    for rock in rocks:
        rings = [[tuple(p) for p in ring] for ring in rock["rings"]]
        for level, ring in enumerate(rings):
            for i, p in enumerate(ring):
                neighbors = [ring[(i + 1) % len(ring)]]
                if level:
                    neighbors.append(rings[level - 1][i])
                for q in neighbors:
                    owners[tuple(sorted((p, q)))].add(rock["name"])
    by_rock = defaultdict(list)
    for edge, names in owners.items():
        if len(names) >= 2:
            for name in names:
                by_rock[name].append(edge)
    return by_rock


def keep_away(points, weights, paths, inner, outer):
    for segment in paths:
        for a, b in zip(segment[:-1], segment[1:]):
            lo, hi = np.minimum(a, b) - outer, np.maximum(a, b) + outer
            candidates = np.all((points >= lo) & (points <= hi), axis=1)
            if not candidates.any():
                continue
            delta = b - a
            squared = np.dot(delta, delta)
            if squared < 1e-12:
                raise ValueError(f"Protection segment has no length at {a}")
            offset = points[candidates] - a
            t = np.clip((offset @ delta) / squared, 0, 1)
            distance = np.linalg.norm(offset - t[:, None] * delta, axis=1)
            weights[candidates] = np.minimum(weights[candidates], ramp(distance, inner, outer))


def clearance_weight(points, rock, layout, shared):
    weights = np.ones(len(points))
    tower = np.asarray(layout["tower"])
    near_base = np.abs(points[:, 1] - tower[1]) < 7
    radius = np.linalg.norm(points[:, [0, 2]] - tower[[0, 2]], axis=1)
    weights[near_base] = ramp(radius[near_base], *FOUNDATION_RADIUS_M)
    weights[np.isclose(points[:, 1], tower[1], rtol=0.0, atol=0.005)] = 0.0
    keep_away(points, weights, [np.asarray(layout[key]) for key in ("route", "summit_route", "cave_route")],
              *PATROL_RADIUS_M)
    keep_away(points, weights, [np.asarray(layout["boat_route"])], *BOAT_RADIUS_M)
    for key, protected_radius in (("needle", 3.5), ("berth", BOAT_RADIUS_M[0])):
        distance = np.linalg.norm(points - np.asarray(layout[key]), axis=1)
        weights = np.minimum(weights, ramp(distance, protected_radius, protected_radius + 2.0))
    keep_away(points, weights, [np.asarray(edge) for edge in shared[rock["name"]]], 0.30, 1.80)
    route = np.asarray(layout["route"])
    i = layout["bridge_index"]
    eyes = (np.asarray(layout["sea_eye"]), route[0] + [0, 1.62, 0], (route[i] + route[i + 1]) / 2 + [0, 1.62, 0])
    keep_away(points, weights, [np.array([eye, tower + [0, 25.5, 0]]) for eye in eyes], 2.5, 4.2)
    return weights


def groove_distance(phase, period):
    return np.abs((phase + period * 0.5) % period - period * 0.5)


def retreat(points, normals):
    x, y, z = points.T
    u, v = 0.82 * x + 0.57 * z, -0.57 * x + 0.82 * z
    steepness = np.sqrt(np.clip(1 - normals[:, 1] ** 2, 0, 1))
    exposed = 0.48 + 0.52 * np.clip(normals @ [0.40, 0.20, 0.89], 0, 1)
    joint = u + 0.105 * y + 1.85 * np.sin(v / 18 + y / 27) + 1.1 * np.sin(v / 8.4)
    watercourse = 1 - ramp(groove_distance(joint, 12.6), 0.48, 3.75)
    catchment = 0.55 + 0.45 * ramp(np.sin(v / 15 + y / 41), -0.7, 0.8)
    runoff = 2.55 * watercourse * catchment * (0.28 + 0.72 * steepness)
    bed = 0.25 * x + 0.92 * y - 0.29 * z + 1.4 * np.sin(u / 29)
    weak_layer = 1 - ramp(groove_distance(bed, 8.7), 0.40, 2.40)
    abrasion = (0.30 + 1.45 * weak_layer) * exposed * (0.4 + 0.6 * steepness)
    high_joint = 1 - ramp(groove_distance(v - 0.19 * y + 1.3 * np.sin(u / 12), 16.5), 0.5, 3.2)
    crest = ramp(y, 21.0, 68.0) * (0.48 + 0.95 * high_joint)
    tide_band = np.exp(-((y - SEA_LEVEL_M - 0.25) / 1.85) ** 2)
    wave_notch = tide_band * steepness * (1.35 + 1.15 * exposed)
    return np.minimum(WEATHERING_LIMIT_M, runoff + abrasion + crest + wave_notch)


def apply_retreat(points, faces, displacement):
    original = face_normals(points, faces)
    original_squared = (original * original).sum(axis=1)
    gain = np.ones(len(points))
    for attempt in range(MAX_LIMITING_PASSES):
        worn = points + displacement * gain[:, None]
        projected = (face_normals(worn, faces) * original).sum(axis=1)
        folded = projected < MIN_PROJECTED_AREA_RATIO * original_squared
        if not folded.any():
            return worn
        gain[np.unique(faces[folded])] *= 0.5 if attempt < MAX_LIMITING_PASSES // 2 else 0.0
    raise ValueError("Unable to maintain rock face orientation under the erosion envelope")


def weather_rock(rock, points, faces, layout, shared):
    normals = angle_weighted_normals(points, faces)
    depth = retreat(points, normals)
    # Thin splinters cannot support the scar depth of a whole cliff.
    shape_limit = np.ptp(points, axis=0).min() * 0.12
    retreat_m = np.minimum(depth, shape_limit) * clearance_weight(points, rock, layout, shared)
    rising = normals[:, 1] < -0.001
    headroom = np.maximum(0.0, layout["tower"][1] - points[rising, 1])
    retreat_m[rising] = np.minimum(retreat_m[rising], headroom / -normals[rising, 1])
    worn = apply_retreat(points, faces, -normals * retreat_m[:, None])
    return worn, angle_weighted_normals(worn, faces)
