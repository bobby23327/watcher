"""Survey the selected island for grass roots, coastal scrub, pine seats and gull ledges."""

import argparse
import json
import sys
from pathlib import Path

import numpy as np

from habitat_ground import ClearGround, ExposedRock, MEADOWS, soil

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "prototypes/twin_review/erosion"))
from mesh_io import read_triangles

SEED = 79139
GRASS_DRAWS_PER_SQUARE_METER = 3.9
SOIL_CUTOFF = .59
PINE_SITES = {"LeePine": (-85, 22), "HeadlandPine": (64, -80), "CleftPine": (22, -86)}
MIN_TREE_SPACING = 8.0
MIN_PERCH_SPACING = 4.2
GULL_FOOT_WIDTH = .45
TURF_LIFT = .025


def nums(values):
    return np.asarray(values).round(4).tolist()


def pick_species(growth, slope, draw):
    if growth > .65 and draw < .068:
        return "heather" if draw < .038 else "scrub"
    if draw < .24:
        return "sea_thrift" if growth > .65 else "marram"
    if slope < .85 or growth < .65:
        return "swept_fescue"
    return "red_fescue" if draw < .8 else "bank_straw"


def plant_communities(rock, clear, rng):
    from collections import defaultdict
    batches = defaultdict(list)
    for x, z, rx, rz in MEADOWS:
        samples = rng.uniform(-1, 1, (int(np.pi*rx*rz*GRASS_DRAWS_PER_SQUARE_METER), 2))
        for dx, dz in samples:
            if dx*dx+dz*dz > 1:
                continue
            px, pz = x+rx*dx, z+rz*dz
            growth = soil(px, pz)
            if growth < .37 or rng.random() > np.clip(growth-.13, .15, 1):
                continue
            hit = rock.hit(px, pz)
            if hit is None:
                continue
            p, normal = hit
            if not 3.3 < p[1] < 54 or normal[1] < .69 or not clear.allowed(p):
                continue
            kind = pick_species(growth, normal[1], rng.random())
            scale = rng.uniform(.62, 1.25)*np.clip(growth+.36, .65, 1.15)
            pitch = rng.uniform(-2.7, 2.7)
            p[1] += TURF_LIFT-.01 if growth > SOIL_CUTOFF and normal[1] > .78 else -.025
            batches[int(px//20), int(pz//20), kind].append(nums([*p, pitch, scale]))
    return [{"cell":[x, z],"species":s,"roots":roots} for (x,z,s),roots in sorted(batches.items())]


def bedrock(r, x, z, rise, slope, radius):
    hit = r.hit(x, z)
    if hit is None:
        return None
    p, n = hit
    if not rise[0] < p[1] < rise[1] or n[1] < slope:
        return None
    for a in np.arange(6)*np.pi/3:
        edge = r.hit(x+radius*np.cos(a), z+radius*np.sin(a))
        if edge is None or abs(edge[0][1]-p[1]) > .28:
            return None
    return p


def tree_seats(rock, clear):
    trees = []
    for name, (x, z) in PINE_SITES.items():
        candidates = sorted((dx*dx+dz*dz, dx, dz) for dx in range(-13,14) for dz in range(-13,14))
        for _, dx, dz in candidates:
            p = bedrock(rock, x+dx, z+dz, (4.5,36), .88, .72)
            if p is not None and clear.allowed(p, MIN_TREE_SPACING):
                trees.append({"name":name, "at":nums(p-[0,.10,0])})
                break
        else:
            raise ValueError(f"No supported seat for {name}")
    return trees


def gull_ledges(rock, clear):
    mid = rock.faces.mean(axis=1)
    candidates = np.flatnonzero((rock.normals[:, 1] > .97) & (mid[:, 1] > 7) & (mid[:, 1] < 50))
    perches = {"Mainland":[], "Observation":[]}
    seats = {name:[] for name in perches}
    for i in candidates[np.random.default_rng(SEED+1).permutation(len(candidates))]:
        p = mid[i]
        key = "Mainland" if p[0] < -34 else "Observation"
        if key == "Observation" and p[2] > -50:
            continue
        if len(seats[key]) >= 22 or any(np.linalg.norm(p-q) < MIN_PERCH_SPACING for q in seats[key]):
            continue
        support = bedrock(rock, p[0], p[2], (7, 50), .96, GULL_FOOT_WIDTH)
        if support is None or abs(p[1]-support[1]) > .035 or not clear.allowed(p, 4):
            continue
        perches[key].extend(nums(rock.faces[i, ::-1]))
        seats[key].append(p)
    if min(len(group) for group in perches.values()) < 12:
        raise ValueError("Both islands require exposed gull ledges.")
    return perches


def clip_turf(face):
    # Cut the root mat at sub-triangle soil boundaries so bare seams continue across adjacent rock faces.
    weights = soil(face[:, 0],face[:, 2])
    result = []
    for i in range(3):
        prev = (i-1)%3
        if (weights[i] >= SOIL_CUTOFF) != (weights[prev] >= SOIL_CUTOFF):
            t = (SOIL_CUTOFF-weights[prev])/(weights[i]-weights[prev])
            result.append(face[prev]+t*(face[i]-face[prev]))
        if weights[i] >= SOIL_CUTOFF:
            result.append(face[i])
    return result


def sod(rock, clear):
    mid = rock.faces.mean(axis=1)
    valid = (mid[:, 1]>3.5)&(mid[:, 1]<50)&(rock.normals[:, 1]>.78)&(soil(mid[:, 0],mid[:, 2])>.32)
    vertices = []
    for i in np.flatnonzero(valid):
        center = mid[i]
        hit = rock.hit(center[0],center[2])
        if hit is None or abs(center[1]-hit[0][1])>.024 or not clear.allowed(center, 3.0):
            continue
        poly = clip_turf(rock.faces[i])
        for j in range(2,len(poly)):
            for p in (poly[0],poly[j],poly[j-1]):
                vertices.append(nums([*(p+[0,TURF_LIFT,0]),*rock.normals[i]]))
    if not vertices:
        raise ValueError("No grass rooting surface.")
    return vertices


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--layout", type=Path, default=ROOT / "prototypes/twin_review/layouts/window.json")
    p.add_argument("--geometry", type=Path, default=ROOT / "prototypes/twin_review/erosion/window.glb")
    p.add_argument("--output", type=Path, default=ROOT / ".godot/window-habitat/survey.json")
    args = p.parse_args()
    layout = json.loads(args.layout.read_text(encoding="utf-8-sig"))
    rock = ExposedRock(read_triangles(args.geometry, layout=layout))
    clear = ClearGround(layout)
    survey = {"stands":plant_communities(rock,clear,np.random.default_rng(SEED)),
              "trees":tree_seats(rock,clear), "perches":gull_ledges(rock,clear), "turf":sod(rock,clear)}
    args.output.parent.mkdir(parents=True,exist_ok=True)
    args.output.write_text(json.dumps(survey,separators=(",",":")),encoding="utf-8")
    print(f"{sum(len(s['roots']) for s in survey['stands'])} plants; {len(survey['turf'])//3} turf faces; {survey['trees']}")


if __name__ == "__main__":
    main()
