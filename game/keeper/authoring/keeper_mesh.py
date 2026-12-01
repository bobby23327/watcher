"""Loft, sweep and skin the keeper's tailored panels and equipment in glTF metres."""
from collections import defaultdict
from math import cos, sin, tau, dist
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "world/weather/gulls/authoring"))
from gull_mesh import Glb, Mesh, add, cross, dot, mix, pigment, scale, smooth, sub, unit


class Surface(Mesh):
    def __init__(self, bones):
        super().__init__(bones)
        self.uv, self.finish = [], []

    def point(self, p, paint, skin, uv, shade):
        color, rough, metal = paint(p) if callable(paint) else paint
        x,y,z = p
        if metal > .4:
            tarnish = max(0, sin(52*x+31*y)*cos(41*z-19*y) + .31*sin(84*z+110*x)-.18)
            color = mix(color,(.05,.068,.054),min(.72,tarnish))
        self.uv.append(uv)
        self.finish.append((rough, metal))
        weights = skin(p) if callable(skin) else {skin: 1}
        return self.vertex(p, scale(color, shade), weights)


def finish(hex_color, roughness, metal=0):
    return pigment(hex_color), roughness, metal


def at_height(profile, y):
    """Interpolate measured cross sections in metres."""
    for lower, upper in zip(profile, profile[1:]):
        if lower[0] <= y <= upper[0]:
            return mix(lower[1:], upper[1:], (y - lower[0]) / (upper[0] - lower[0]))
    raise ValueError(f"Height {y} outside profile {profile[0][0]}..{profile[-1][0]}")


def surface_row(mesh, points, paint, skin, v):
    u, indices = 0, []
    for i, p in enumerate(points):
        if i:
            u += dist(points[i-1], p)
        indices.append(mesh.point(p, paint, skin, (u, v), 1))
    return indices


def shaped_loft(mesh, outlines, paint, skin):
    centers, rings, v = [], [], 0
    for row in outlines:
        center = tuple(sum(axis) / len(row) for axis in zip(*row))
        if centers:
            v += dist(centers[-1], center)
        rings.append(surface_row(mesh, row, paint, skin, v))
        centers.append(center)
    close_loft(mesh, rings, centers[0], centers[-1])


def panel(mesh, rows, paint, skin, outward):
    previous, v = None, 0
    for i, points in enumerate(rows):
        if i:
            mid = len(points) // 2
            v += dist(rows[i-1][mid], points[mid])
        row = surface_row(mesh, points, paint, skin, v)
        if previous:
            for k in range(len(row) - 1):
                mesh.quad(previous[k], previous[k+1], row[k+1], row[k], outward)
        previous = row


def circle_loft(mesh, rows, paint, skin, sides=32, softness=1, folds=0):
    """Horizontal sections (centre x,y,z, half-width, half-depth), with eased corners."""
    rings, v = [], 0
    for i, (x, y, z, w, d) in enumerate(rows):
        if i:
            v += dist(rows[i-1][:3], (x, y, z))
        ring = []
        for k in range(sides):
            a = tau*k/sides
            warp = 1 + folds*(.52*cos(7*a + 11*y) + .48*sin(11*a - 17*y))
            dx, dz = (abs(t)**softness * (1 if t >= 0 else -1) for t in (cos(a), sin(a)))
            p = (x + w*dx*warp, y, z + d*dz*warp)
            ring.append(mesh.point(p, paint, skin, (k/sides*tau*(w+d)*.5, v), 1+.40*(warp-1)))
        rings.append(ring)
    close_loft(mesh, rings, rows[0][:3], rows[-1][:3])


def close_loft(mesh, rings, start, end):
    for a, b in zip(rings, rings[1:]):
        mesh.bridge(a, b)
    for ring, direction in ((rings[0], sub(start, end)), (rings[-1], sub(end, start))):
        for k in range(1, len(ring)-1):
            mesh.tri(ring[0], ring[k], ring[k+1], direction)


def soften(rows):
    result = []
    for i,(a,b) in enumerate(zip(rows,rows[1:])):
        before,after = rows[max(0,i-1)],rows[min(len(rows)-1,i+2)]
        result.extend([a,tuple((p+q)/2+(p+q-r-s)/16 for p,q,r,s in zip(a,b,before,after))])
    return result+[rows[-1]]


def tailored_sweep(mesh, points, radii, paint, skin, axis, sides):
    rows = soften([(*p,*r) for p,r in zip(points,radii)])
    sweep(mesh,[r[:3] for r in rows],[r[3:] for r in rows],paint,skin,axis,sides,True)


def sweep(mesh, points, radii, paint, skin, axis=None, sides=12, seam=False):
    """Sweep an elliptical section, keeping its broad axis across the panel."""
    rings, v = [], 0
    reference = axis
    if reference is None:
        main = unit(sub(points[-1], points[0]))
        reference = min(((1,0,0),(0,1,0),(0,0,1)), key=lambda a: abs(dot(a,main)))
    for i, p in enumerate(points):
        along = unit(sub(points[min(i+1,len(points)-1)], points[max(i-1,0)]))
        width = unit(sub(reference, scale(along, dot(reference, along))))
        depth = unit(cross(along, width))
        w, d = radii[i]
        if i:
            v += dist(points[i-1], p)
        ring = []
        for k in range(sides):
            a = tau*k/sides
            crown = 1 + (.055*cos(4*a) if seam else 0)
            pos = add(p, add(scale(width, w*cos(a)*crown), scale(depth, d*sin(a)*crown)))
            shade = 1 + (.14*max(0,cos(2*a))**18 if seam else 0)
            ring.append(mesh.point(pos, paint, skin, (k/sides*tau*(w+d)*.5,v), shade))
        rings.append(ring)
    close_loft(mesh, rings, points[0], points[-1])


def cord(mesh, path, radius, paint, skin, sides=8, axis=None):
    sweep(mesh, path, [(radius,radius)]*len(path), paint, skin, axis, sides)


def stitch(mesh, path, pitch, radius, paint, skin):
    remaining = 0
    for a,b in zip(path,path[1:]):
        length = dist(a,b)
        while remaining < length:
            start, end = remaining/length, min(1,(remaining+pitch*.49)/length)
            if end-start > .01:
                cord(mesh,[mix(a,b,start),mix(a,b,end)],radius,paint,skin,5)
            remaining += pitch
        remaining -= length


def stud(mesh, center, radii, paint, skin, sides=20):
    x,y,z = center
    w,h,d = radii
    angles = [-1.54,-1.12,-.68,-.28,0,.28,.68,1.12,1.54]
    circle_loft(mesh, [(x,y+h*sin(a),z,w*cos(a),d*cos(a)) for a in angles],paint,skin,sides)


def case(mesh, center, size, radius, paint, skin):
    x,y,z = center
    w,h,d = (n/2 for n in size)
    profile = [(-h,.84),(-h+radius*.35,.94),(-h+radius,1),(h-radius,1),(h-radius*.35,.94),(h,.84)]
    circle_loft(mesh, [(x,y+dy,z,w*s,d*s) for dy,s in profile],paint,skin,32,.25)


class KeeperFile(Glb):
    def __init__(self, bones):
        super().__init__()
        self.bones = bones
        self.parts = defaultdict(lambda: defaultdict(lambda: Surface(bones)))

    def primitive(self, mesh, mat):
        attrs = {"POSITION":self.stream(mesh.positions,"f",5126,"VEC3",bounds=True),
                 "NORMAL":self.stream(mesh.normals(mesh.positions),"f",5126,"VEC3"),
                 "COLOR_0":self.stream(mesh.colors,"B",5121,"VEC4",normalized=True),
                 "TEXCOORD_0":self.stream(mesh.uv,"f",5126,"VEC2"),
                 "TEXCOORD_1":self.stream(mesh.finish,"f",5126,"VEC2"),
                 "JOINTS_0":self.stream(mesh.joints,"B",5121,"VEC4"),
                 "WEIGHTS_0":self.stream(mesh.weights,"f",5126,"VEC4")}
        indices = self.stream([(i,) for i in mesh.indices],"I",5125,"SCALAR")
        return dict(attributes=attrs,indices=indices,material=mat)

    def armature(self):
        nodes, matrices, indices = [], [], {}
        for name, parent, p in self.bones:
            idx = len(nodes)
            offset = sub(p,self.bones[indices[parent]][2]) if parent else p
            nodes.append(dict(name=name,translation=offset))
            if parent:
                nodes[indices[parent]].setdefault("children",[]).append(idx)
            indices[name] = idx
            matrices.append((1,0,0,0,0,1,0,0,0,0,1,0,-p[0],-p[1],-p[2],1))
        skin = dict(joints=list(range(len(nodes))),skeleton=0,inverseBindMatrices=self.stream(matrices,"f",5126,"MAT4"))
        return nodes, skin

    def scene(self, materials):
        nodes, skin = self.armature()
        roots, meshes = [0], []
        for name, surfaces in self.parts.items():
            roots.append(len(nodes))
            nodes.append(dict(name=name,mesh=len(meshes),skin=0))
            meshes.append(dict(name=name, primitives=[self.primitive(m,i) for i,m in surfaces.items()]))
        return dict(asset={"version":"2.0","generator":"Watcher keeper workshop"},scene=0,
                    scenes=[{"nodes":roots}],nodes=nodes,meshes=meshes,materials=materials,skins=[skin])
