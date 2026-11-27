"""Refine a closed rock shell while sharing each inserted edge vertex between faces."""

import numpy as np

MAX_EDGE_M = 3.8
SURF_VERTICAL_STEP_M = 1.3
SURF_WINDOW_M = (-4.0, 5.0)
MAX_REFINEMENTS = 12

# Local indices 3–5 refer to the midpoints of edges 01, 12 and 20.
SPLITS = (
    ((0, 1, 2),), ((0, 3, 2), (3, 1, 2)), ((1, 4, 0), (4, 2, 0)),
    ((1, 4, 3), (3, 4, 2), (3, 2, 0)), ((2, 5, 1), (5, 0, 1)),
    ((0, 3, 5), (5, 3, 1), (5, 1, 2)), ((2, 5, 4), (4, 5, 0), (4, 0, 1)),
    ((0, 3, 5), (3, 1, 4), (5, 4, 2), (3, 4, 5)),
)


def normalize(vectors):
    lengths = np.linalg.norm(vectors, axis=1, keepdims=True)
    if np.any(lengths < 1e-10):
        raise ValueError("A rock shell contains an undefined normal")
    return vectors / lengths


def face_normals(points, faces):
    a, b, c = points[faces].transpose(1, 0, 2)
    return np.cross(b - a, c - a)


def angle_weighted_normals(points, faces):
    corner_normals = normalize(face_normals(points, faces))
    accum = np.zeros_like(points)
    for i in range(3):
        pi = points[faces[:, i]]
        a = normalize(points[faces[:, (i + 1) % 3]] - pi)
        b = normalize(points[faces[:, (i + 2) % 3]] - pi)
        angles = np.arccos(np.clip((a * b).sum(axis=1), -1, 1))
        np.add.at(accum, faces[:, i], corner_normals * angles[:, None])
    return normalize(accum)


def shell_edges(faces):
    directed = np.stack((faces[:, [0, 1]], faces[:, [1, 2]], faces[:, [2, 0]]), axis=1)
    unique, inverse, counts = np.unique(np.sort(directed.reshape(-1, 2), axis=1),
                                        return_inverse=True, return_counts=True, axis=0)
    if np.any(counts != 2):
        raise ValueError("Every rock edge must be shared by two triangle faces")
    return unique, inverse.reshape(-1, 3)


def edges_to_split(points, edges):
    a, b = points[edges].transpose(1, 0, 2)
    crosses_surf = (np.maximum(a[:, 1], b[:, 1]) >= SURF_WINDOW_M[0]) & (
        np.minimum(a[:, 1], b[:, 1]) <= SURF_WINDOW_M[1])
    return (np.linalg.norm(a - b, axis=1) > MAX_EDGE_M) | (
        crosses_surf & (np.abs(a[:, 1] - b[:, 1]) > SURF_VERTICAL_STEP_M))


def split_faces(points, faces, edges, inverse, split):
    midpoint_ids = np.full(len(edges), -1, dtype=np.int32)
    midpoint_ids[split] = np.arange(split.sum()) + len(points)
    midpoint_per_face = midpoint_ids[inverse]
    masks = (midpoint_per_face >= 0) @ [1, 2, 4]
    local = np.column_stack((faces, midpoint_per_face))
    groups = [local[masks == mask][:, pattern].reshape(-1, 3) for mask, pattern in enumerate(SPLITS)]
    return np.vstack((points, points[edges[split]].mean(axis=1))), np.vstack(groups)


def refine(points, faces):
    for _ in range(MAX_REFINEMENTS):
        edges, inverse = shell_edges(faces)
        split = edges_to_split(points, edges)
        if not split.any():
            return points, faces
        points, faces = split_faces(points, faces, edges, inverse, split)
    raise ValueError("Rock tessellation exceeds the physical edge-length subdivision budget")


def shell(rock, cap_ear_indices):
    rings = np.asarray(rock["rings"], dtype=np.float64)
    if rings.ndim != 3 or rings.shape[2] != 3 or not np.isfinite(rings).all():
        raise ValueError(f"Invalid rock ring coordinates for {rock['name']}")
    levels, corners, _ = rings.shape
    polygon = rings[0, :, [0, 2]].T
    other = np.roll(polygon, -1, axis=0)
    positive = np.sum(polygon[:, 0] * other[:, 1] - polygon[:, 1] * other[:, 0]) > 0
    faces = []
    for ring in range(levels - 1):
        for j in range(corners):
            a = ring * corners + j
            b = ring * corners + (j + 1) % corners
            faces.extend(((a, b, b + corners), (a, b + corners, a + corners)))
    sides = np.asarray(faces)[:, ::-1] if positive else np.asarray(faces)
    bottom = np.asarray(list(cap_ear_indices(rings[0][:, [0, 2]])))
    top = np.asarray(list(cap_ear_indices(rings[-1][:, [0, 2]])))[:, ::-1] + (levels - 1) * corners
    return refine(rings.reshape(-1, 3), np.vstack((sides, bottom, top)).astype(np.int32))
