"""Intersect the authored Y-up rock lofts for review maps and true sections."""

import numpy as np
from PIL import Image, ImageDraw

EPSILON = 1e-7


def cross2(a, b):
    return a[..., 0] * b[..., 1] - a[..., 1] * b[..., 0]


def ear_indices(points):
    area = sum(cross2(a, b) for a, b in zip(points, np.roll(points, -1, axis=0)))
    if abs(area) <= EPSILON:
        raise ValueError("Rock cap has zero area")
    order = list(range(len(points)))
    if area < 0:
        order.reverse()
    while len(order) > 3:
        for i, b in enumerate(order):
            a, c = order[i - 1], order[(i + 1) % len(order)]
            if is_ear(points, order, a, b, c):
                yield (a, b, c)
                order.pop(i)
                break
        else:
            raise ValueError("Rock cap has no valid ear")
    yield tuple(order)


def is_ear(points, order, a, b, c):
    p, q, r = points[[a, b, c]]
    if cross2(q - p, r - q) <= EPSILON:
        return False
    return not any(all(cross2(end - start, points[j] - start) >= -EPSILON
                       for start, end in ((p, q), (q, r), (r, p)))
                   for j in order if j not in (a, b, c))


def mesh(rock):
    rings = np.asarray(rock["rings"], dtype=float)
    faces = []
    for low, high in zip(rings[:-1], rings[1:]):
        for j in range(len(low)):
            k = (j + 1) % len(low)
            faces.extend(((low[j], low[k], high[k]), (low[j], high[k], high[j])))
    for cap in (rings[0], rings[-1]):
        faces.extend(cap[list(indices)] for indices in ear_indices(cap[:, [0, 2]]))
    return np.asarray(faces)


def clipped_slice(faces, origin, axis_h, axis_v):
    normal = np.cross(axis_h, axis_v)
    local = faces - origin
    distance = local @ normal
    crossing = (distance.min(axis=1) < 0) & (distance.max(axis=1) >= 0)
    lines = []
    for triangle, signed in zip(local[crossing], distance[crossing]):
        ends = []
        for i, j in ((0, 1), (1, 2), (2, 0)):
            if (signed[i] < 0) != (signed[j] < 0):
                t = signed[i] / (signed[i] - signed[j])
                point = triangle[i] + (triangle[j] - triangle[i]) * t
                ends.append((point @ axis_h, point @ axis_v))
        if len(ends) != 2:
            raise ValueError("Open intersection in rock mesh")
        lines.append(ends)
    return np.asarray(lines).reshape((-1, 2, 2))


def paint_section(mask, segments, anchor, scale, down):
    if not len(segments):
        return
    edges = segments * [scale, down * scale] + anchor
    x0, y0 = edges[:, 0].T
    x1, y1 = edges[:, 1].T
    scan = ImageDraw.Draw(mask)
    lo = max(0, int(np.floor(min(y0.min(), y1.min()))))
    hi = min(mask.height, int(np.ceil(max(y0.max(), y1.max()))))
    for row in range(lo, hi):
        y = row + 0.5
        hit = (y0 > y) != (y1 > y)
        xs = np.sort(x0[hit] + (x1 - x0)[hit] * ((y - y0[hit]) / (y1 - y0)[hit]))
        if len(xs) % 2:
            raise ValueError(f"Open rock profile at row {row}")
        for left, right in zip(xs[::2], xs[1::2]):
            if right - left >= 0.5:
                scan.line((int(np.ceil(left - .5)), row, int(np.floor(right - .5)), row), fill=255)


def raster_face(heights, triangle, origin, scale):
    points = triangle[:, [0, 2]] * scale + origin
    a, b, c = points
    u, v = b - a, c - a
    area = cross2(u, v)
    if abs(area) < EPSILON:
        return
    x0, y0 = np.maximum(np.floor(points.min(axis=0)).astype(int), 0)
    x1, y1 = np.minimum(np.ceil(points.max(axis=0)).astype(int) + 1, heights.shape[::-1])
    if x1 <= x0 or y1 <= y0:
        return
    x = np.arange(x0, x1)[None, :] + .5 - a[0]
    y = np.arange(y0, y1)[:, None] + .5 - a[1]
    s, t = (x * v[1] - y * v[0]) / area, (y * u[0] - x * u[1]) / area
    elevation = triangle[0, 1] + s * (triangle[1, 1] - triangle[0, 1]) + t * (triangle[2, 1] - triangle[0, 1])
    patch = heights[y0:y1, x0:x1]
    np.maximum(patch, elevation, out=patch, where=(s >= 0) & (t >= 0) & (s + t <= 1))


def topography(meshes, size, origin, scale):
    heights = np.full((size[1], size[0]), -30.0, dtype=np.float32)
    shore = Image.new("L", size)
    for faces in meshes:
        for triangle in faces:
            raster_face(heights, triangle, origin, scale)
        contours = clipped_slice(faces, np.zeros(3), np.array([1, 0, 0]), np.array([0, 0, 1]))
        paint_section(shore, contours, origin, scale, 1)
    return heights, shore
