"""Measure the summit and the real lighthouse in the plane of the survey cut."""

import hashlib
import json
from dataclasses import dataclass

import numpy as np

from survey_geometry import EPSILON, clipped_slice, cross2


AXIS_HEIGHT_TOLERANCE = 0.15
CUT_MARGIN_METERS = 8.0
UP = np.array([0.0, 1.0, 0.0])


@dataclass(frozen=True)
class TowerSurvey:
    cut: np.ndarray
    faces: np.ndarray
    walk: np.ndarray
    rock_height: float
    natural_peak: float
    base: np.ndarray
    crown_height: float


def rock_at_axis(faces, base):
    horizontal = faces[:, :, [0, 2]]
    u, v = horizontal[:, 1] - horizontal[:, 0], horizontal[:, 2] - horizontal[:, 0]
    q = base[[0, 2]] - horizontal[:, 0]
    area = cross2(u, v)
    candidates = np.abs(area) > EPSILON
    s = np.divide(cross2(q, v), area, where=candidates, out=np.zeros_like(area))
    t = np.divide(cross2(u, q), area, where=candidates, out=np.zeros_like(area))
    candidates &= (s >= -EPSILON) & (t >= -EPSILON) & (s + t <= 1.0 + EPSILON)
    if not candidates.any():
        raise ValueError(f"No rock surface below the tower axis at {base}")
    y = faces[:, :, 1]
    return (y[:, 0] + s * (y[:, 1] - y[:, 0]) + t * (y[:, 2] - y[:, 0]))[candidates].max()


def axial_cut(faces, base, toward):
    along = np.array((toward[0] - base[0], 0.0, toward[1] - base[2]))
    if np.linalg.norm(along) < EPSILON:
        raise ValueError("Tower axis and section target coincide.")
    along /= np.linalg.norm(along)
    if along[0] < 0:
        along *= -1
    origin = base.copy()
    origin[1] = 0.0
    limits = clipped_slice(faces, origin, along, UP).reshape((-1, 2))[:, 0]
    if not len(limits):
        raise ValueError("Axial cut did not cross any terrain.")
    return np.array([origin + along * (limits.min() - CUT_MARGIN_METERS),
                     origin + along * (limits.max() + CUT_MARGIN_METERS)])


def read_survey(directory, source, layout, meshes, section_target):
    prefix = directory / source.stem
    tower_faces = np.fromfile(prefix.with_suffix(".bin"), dtype="<f4").reshape(-1, 3, 3)
    data = json.loads(prefix.with_suffix(".json").read_text(encoding="utf-8"))
    if data["layout_sha256"] != hashlib.sha256(source.read_bytes()).hexdigest():
        raise ValueError(f"{source.stem}: run export_lighthouse.gd after changing the layout.")
    walk = np.asarray(data["route"])
    summit = np.asarray(layout["summit_route"], dtype=float)
    if len(walk) <= len(summit) or not np.allclose(walk[:len(summit)], summit, atol=0.002):
        raise ValueError(f"{source.stem}: the generated lighthouse route does not include the summit trail.")
    faces = np.concatenate(meshes)
    base = np.asarray(layout["tower"], dtype=float)
    rock_height = rock_at_axis(faces, base)
    natural_peak = faces[:, :, 1].max()
    if max(abs(base[1] - rock_height), natural_peak - rock_height) > AXIS_HEIGHT_TOLERANCE:
        raise ValueError(f"{source.stem}: tower base {base[1]}, supporting rock {rock_height}, peak {natural_peak}")
    cut = axial_cut(faces, base, section_target)
    return TowerSurvey(cut, tower_faces, walk, rock_height, natural_peak, base, tower_faces[:, :, 1].max())
