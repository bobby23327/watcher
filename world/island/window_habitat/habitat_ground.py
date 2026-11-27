"""Find the exposed triangle under each botanical sample in the selected eroded rock mesh."""

import math
from collections import defaultdict

import numpy as np

CELL_METERS = 3
UPWARD_NORMAL = .001
PATH_GAP = 2.65
WALK_HEIGHT = 4.0
# Stretch each catchment along its shore so the vegetation follows soil pockets on individual rock faces.
MEADOWS = ((-71, 29, 22, 8), (-88, -4, 13, 16), (-61, -18, 18, 11), (-15, 31, 15, 7),
           (37, -84, 25, 12), (72, -74, 19, 15), (11, -82, 13, 9), (-17, -21, 13, 8))
# These opaque structures need broad clear ground in addition to the path's ordinary verge.
BUILDING_PADS = ((-42, 52, 18), (44, -53.5, 15), (-12.45, -6.65, 14))
FOUNDATIONS = ((-75,-66,29,38), (-56,-50,41,50), (-101,-90,-16,-8), (31,48,-59,-49))


def cross2(a, b):
    return a[..., 0]*b[..., 1] - a[..., 1]*b[..., 0]


def soil(x, z):
    pockets = np.zeros_like(x, dtype=float)
    for cx, cz, rx, rz in MEADOWS:
        ellipse = ((x-cx)/rx)**2 + ((z-cz)/rz)**2
        pockets = np.maximum(pockets, np.exp(-1.55*ellipse))
    drainage = .15*np.sin(x*.40 + np.sin(z*.22)) + .14*np.cos(z*.69+x*.15)
    seams = .12*np.sin(x*.88-z*.36) + .06*np.sin(x*1.7+z*.98)
    return pockets + drainage + seams


class ExposedRock:
    def __init__(self, rocks):
        all_faces = np.vstack(list(rocks.values())).astype(float)
        cross = np.cross(all_faces[:, 1]-all_faces[:, 0], all_faces[:, 2]-all_faces[:, 0])
        normal = cross / np.linalg.norm(cross, axis=1)[:, None]
        self.faces = all_faces[normal[:, 1] > UPWARD_NORMAL]
        self.normals = normal[normal[:, 1] > UPWARD_NORMAL]
        self.xz = self.faces[:, :, ::2]
        self.b = self.xz[:, 1] - self.xz[:, 0]
        self.c = self.xz[:, 2] - self.xz[:, 0]
        self.det = cross2(self.b, self.c)
        self.near = self.bins()

    def bins(self):
        lo = np.floor(self.xz.min(axis=1)/CELL_METERS).astype(int)
        hi = np.floor(self.xz.max(axis=1)/CELL_METERS).astype(int)
        cells = defaultdict(list)
        for index, ((x0, z0), (x1, z1)) in enumerate(zip(lo, hi)):
            for x in range(x0, x1+1):
                for z in range(z0, z1+1):
                    cells[x, z].append(index)
        return {cell: np.array(indices) for cell, indices in cells.items()}

    def hit(self, x, z):
        indices = self.near.get((math.floor(x/CELL_METERS), math.floor(z/CELL_METERS)))
        if indices is None:
            return None
        d = [x, z] - self.xz[indices, 0]
        u = cross2(d, self.c[indices])/self.det[indices]
        v = cross2(self.b[indices], d)/self.det[indices]
        valid = (u >= 0) & (v >= 0) & (u+v <= 1)
        if not valid.any():
            return None
        f = self.faces[indices, :, 1]
        height = f[:, 0]+u*(f[:, 1]-f[:, 0])+v*(f[:, 2]-f[:, 0])
        best = np.argmax(np.where(valid, height, -np.inf))
        return np.array([x, height[best], z]), self.normals[indices[best]]


class ClearGround:
    def __init__(self, layout):
        paths = [np.array(layout[key], dtype=float) for key in ("route","summit_route","cave_route","boat_route")]
        self.start = np.vstack([path[:-1] for path in paths])
        self.delta = np.vstack([np.diff(path, axis=0) for path in paths])
        self.span = (self.delta[:, ::2]**2).sum(axis=1)

    def allowed(self, p, radius=PATH_GAP):
        if any(math.hypot(p[0]-x, p[2]-z) < r+radius-PATH_GAP for x, z, r in BUILDING_PADS):
            return False
        if any(lo-radius < p[0] < hi+radius and near-radius < p[2] < far+radius
               for lo, hi, near, far in FOUNDATIONS):
            return False
        # Keep the sea arch's bore and both irregular lips clear from the water approach.
        if -70-radius < p[0] < -29+radius and -10-radius < p[2] < 11+radius:
            return False
        t = np.clip(np.sum((p[::2]-self.start[:, ::2])*self.delta[:, ::2], axis=1)/self.span, 0, 1)
        nearest = self.start + t[:, None]*self.delta
        distance = ((p[::2]-nearest[:, ::2])**2).sum(axis=1)
        return not np.any((distance < radius**2) & (np.abs(nearest[:, 1]-p[1]) < WALK_HEIGHT+radius))
