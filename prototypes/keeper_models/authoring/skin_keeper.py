"""Fit the Keeper gray meshes to the existing -Z gameplay skeleton and bake their skin."""
from collections import defaultdict
from json import loads
from math import cos, sin, sqrt, tau
from pathlib import Path
from re import search
from struct import Struct, unpack_from
import sys

PROTOTYPE = Path(__file__).resolve().parents[1]
ROOT = PROTOTYPE.parents[1]
sys.path.insert(0, str(ROOT / "world/weather/gulls/authoring"))
from gull_mesh import Glb, Mesh, add, cross, dot, mix, pigment, scale, smooth, sub, unit


MODELS = PROTOTYPE / "models"
KEEPER = ROOT / "game/keeper"
BODY_DEPTH_OFFSET = .012
CUFF_TO_ELBOW = .265
CUFF_TO_SHOULDER = .500
ELBOW_BLEND = .130
WELD_GRID = 1_000_000
FRONT = (0, 0, -1)
MATERIALS = [{"name": "KeeperUniform"}, {"name": "KeeperGlove"}]
BOOT_RIM_HEIGHT = .302
BOOT_TREAD_HEIGHT = .049
FINISH_BLEND = .006
CUFF_TRIM_START = -.065
HARDWARE_MAX_SPAN = .025
COLLAR_FACING_HALF_WIDTH = .158
COLLAR_FACING_BOTTOM = 1.408
COLLAR_FACING_TOP = 1.411
COLLAR_FACING_SPANS = 22
CAPE_FACE_INSET = .0002
JACKET_FACING_OVERLAP = .006
COLLAR_LINING_HEIGHT = 1.4806
COLLAR_LINING_CROWN = .004
COLLAR_LINING_DEPTH = .012
COLLAR_LINING_SEGMENTS = 48
COLLAR_LINING_BEVEL = .72


def finish(hex_color, roughness, metal=0):
    return (*pigment(hex_color), metal, roughness)


OILSKIN = finish("58634b", .48)
YOKE = finish("445344", .46)
TROUSER_TWILL = finish("3d5059", .78)
BOOT_RUBBER = finish("303b3a", .65)
BOOT_TREAD = finish("273a3d", .75)
BRASS = finish("b08b4e", .35, .72)
GLOVE_LEATHER = finish("645047", .62)
COLLAR_LINING = finish("45524b", .78)
GLOVE_WRIST_BASE = -.028
GLOVE_WRIST_EXTENSION = .044
GLOVE_EXTENSION_AT_CUFF = -.009
GLOVE_BURIED_RADIUS_SCALE = .72
GLOVE_PALM_FIT_START = -.020
GLOVE_PALM_FIT_END = .025
GLOVE_FINGER_BLEND_START = .008

# Section centres from the knuckle to the pad, ordered index through little finger, then thumb.
DIGITS_MM = (
    ((-32, 89, 6), (-36.4, 126, 1.55), (-39.5, 154, -6), (-41.3, 174, -15.8)),
    ((-10.5, 94, 4.6), (-11.5, 134, -4.2), (-12, 162, -15), (-12.4, 185, -28)),
    ((10.5, 91, 3.5), (11.82, 126, -4.4), (12.85, 157, -20.5), (13.25, 172, -30.7)),
    ((31.3, 78, 2.2), (34.6, 114, -5.8), (36.9, 132, -18.7), (38, 142, -26)),
    ((-21, 16, -3), (-49.5, 49, -12), (-62.75, 69, -19), (-69, 85, -22)),
)
# Keep some hand influence at the proximal phalanx and some middle-joint
# influence at the pad so the palmar wall clears the equipment when curled.
PROXIMAL_HAND = (.36, .39, .36, .94, 0)
DISTAL_MIDDLE = (0, 0, .05, .48, .29)
LITTLE_FINGER = 3


class SourceGlb:
    def __init__(self, path):
        data = path.read_bytes()
        magic, version, length, json_size, chunk = unpack_from("<4sIII4s", data)
        if (magic, version, length, chunk) != (b"glTF", 2, len(data), b"JSON"):
            raise ValueError(f"Expected GLB 2.0 with one buffer: {path}")
        end = 20 + json_size
        self.doc = loads(data[20:end].decode("utf-8"))
        size, chunk = unpack_from("<I4s", data, end)
        if chunk != b"BIN\0" or end + 8 + size != len(data):
            raise ValueError(f"Expected one binary chunk: {path}")
        self.data = data[end+8:]

    def stream(self, index):
        accessor = self.doc["accessors"][index]
        view = self.doc["bufferViews"][accessor["bufferView"]]
        if view["buffer"] != 0 or "sparse" in accessor or accessor.get("normalized"):
            raise ValueError("Expected a dense, unnormalized stream in the primary buffer")
        shape = {"SCALAR": 1, "VEC3": 3, "MAT4": 16}[accessor["type"]]
        kind = {5123: "H", 5125: "I", 5126: "f"}[accessor["componentType"]]
        record = Struct("<" + kind * shape)
        offset = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
        stride = view.get("byteStride", record.size)
        return [record.unpack_from(self.data, offset + stride * i) for i in range(accessor["count"])]

    def geometry(self):
        node, = self.doc["nodes"]
        if set(node) & {"translation", "rotation", "scale", "matrix", "skin"}:
            raise ValueError("Expected a gray mesh with its transforms baked in")
        mesh, = self.doc["meshes"]
        surface, = mesh["primitives"]
        if surface.get("mode", 4) != 4:
            raise ValueError("The gray mesh must be indexed triangles")
        attrs = surface["attributes"]
        return self.stream(attrs["POSITION"]), self.stream(attrs["NORMAL"]), self.stream(surface["indices"])


class KeeperSkin(Glb):
    def __init__(self, rig):
        super().__init__()
        self.skin, = rig.doc["skins"]
        joint_ids = self.skin["joints"]
        if joint_ids != list(range(57)):
            raise ValueError("Expected the existing 57-bone Keeper hierarchy")
        self.nodes = [rig.doc["nodes"][i] for i in joint_ids]
        self.roots = [self.skin["skeleton"]]
        self.meshes = []
        self.joints = {bone["name"]: i for i, bone in enumerate(self.nodes)}
        inverse_binds = rig.stream(self.skin["inverseBindMatrices"])
        for bone, matrix in zip(self.nodes, inverse_binds, strict=True):
            if matrix[:12] != (1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0) or set(bone) - {"name", "children", "translation"}:
                raise ValueError("The fit expects translation-only Keeper rest joints")
        self.pivots = {bone["name"]: scale(matrix[12:15], -1)
                       for bone, matrix in zip(self.nodes, inverse_binds)}
        self.skin["inverseBindMatrices"] = self.stream(inverse_binds, "f", 5126, "MAT4")

    def mesh(self, name, positions, normals, indices, skin, material, canvas, paint):
        joints, weights = zip(*(self.influences(row) for row in skin))
        attrs = {"POSITION": self.stream(positions, "f", 5126, "VEC3", bounds=True),
                 "NORMAL": self.stream(normals, "f", 5126, "VEC3"),
                 "JOINTS_0": self.stream(joints, "B", 5121, "VEC4"),
                 "WEIGHTS_0": self.stream(weights, "f", 5126, "VEC4")}
        attrs["COLOR_0"] = self.stream([layer[:4] for layer in paint], "f", 5126, "VEC4")
        attrs["TEXCOORD_0"] = self.stream([(x, y) for x, y, _ in canvas], "f", 5126, "VEC2")
        attrs["TEXCOORD_1"] = self.stream([(z, layer[4]) for (_, _, z), layer in zip(canvas, paint, strict=True)],
                                          "f", 5126, "VEC2")
        faces = self.stream(indices, "I", 5125, "SCALAR")
        self.roots.append(len(self.nodes))
        self.nodes.append({"name": name, "mesh": len(self.meshes), "skin": 0})
        self.meshes.append({"name": name,
                            "primitives": [{"attributes": attrs, "indices": faces, "material": material}]})

    def influences(self, skin):
        joints = [(self.joints[name], w) for name, w in skin.items() if w > 1e-7]
        if not 1 <= len(joints) <= 4 or abs(sum(w for _, w in joints) - 1) > 1e-5:
            raise ValueError(f"Invalid vertex weights: {skin}")
        return tuple(zip(*(joints + [(0, 0)] * (4-len(joints)))))

    def scene(self, _):
        return {"asset": {"version": "2.0", "generator": "Watcher Keeper skin"}, "scene": 0,
                "scenes": [{"nodes": self.roots}], "nodes": self.nodes, "skins": [self.skin],
                "meshes": self.meshes, "materials": MATERIALS}


def face_forward(point, offset=0):
    return (-point[0], point[1], offset-point[2])


def cuff_frame(name):
    scene = (PROTOTYPE / "keeper_static.tscn").read_text(encoding="utf-8")
    match = search(r'\[node name="' + name + r'"[^\n]+\]\s+transform = Transform3D\(([^)]+)\)', scene)
    if match is None:
        raise ValueError(f"Can't read cuff placement for {name}")
    values = tuple(map(float, match[1].split(",")))
    return face_forward(values[9:], BODY_DEPTH_OFFSET), tuple(face_forward(values[i:9:3]) for i in range(3))


def frame_point(frame, point):
    a, b, c = (scale(axis, v) for axis, v in zip(frame, point))
    return add(add(a, b), c)


def transport(point, forward, aim):
    axis = cross(forward, aim)
    turn = cross(axis, point)
    return add(add(point, turn), scale(cross(axis, turn), 1 / (1 + dot(forward, aim))))


def length(vector):
    return sqrt(dot(vector, vector))


def local_groups(points, indices):
    parents = {}
    keys = [tuple(round(axis*WELD_GRID) for axis in p) for p in points]
    def root(key):
        while key in parents:
            if parents[key] in parents:
                parents[key] = parents[parents[key]]
            key = parents[key]
        return key
    for i in range(0, len(indices), 3):
        a, b, c = (root(keys[j]) for j, in indices[i:i+3])
        for p in (b, c):
            if p != a:
                parents[p] = a
    groups = defaultdict(list)
    for i, key in enumerate(keys):
        groups[root(key)].append(i)
    return list(groups.values())


def warped_normal(fit, point, normal, mirrored=False):
    step = .0001
    f = fit(point)
    columns = [sub(fit(add(point, tuple(step if i == j else 0 for i in range(3)))), f) for j in range(3)]
    x, y, z = columns
    cofactor = (cross(y, z), cross(z, x), cross(x, y))
    result = unit(frame_point(cofactor, normal))
    return scale(result, -1) if mirrored else result


class Arm:
    def __init__(self, pivots, side, glove_name):
        self.side = side
        self.wrist, self.source_frame = cuff_frame(glove_name)
        self.shoulder, self.elbow, self.hand = (pivots[name + side] for name in ("Arm", "Forearm", "Hand"))
        self.upper = sub(self.elbow, self.shoulder)
        self.lower = sub(self.hand, self.elbow)
        self.fore_axis = unit(self.lower)
        self.left = side == "L"
        self.palm_frame = ((0, -1, 0), FRONT, (-1, 0, 0)) if self.left else ((1, 0, 0), FRONT, (0, 1, 0))
        self.fore_frame = [transport(axis, FRONT, self.fore_axis) for axis in self.palm_frame]

    def source_local(self, point):
        relative = sub(point, self.wrist)
        return tuple(dot(axis, relative) for axis in self.source_frame)

    def sleeve_center(self, station):
        above = (station + CUFF_TO_ELBOW) / (CUFF_TO_SHOULDER - CUFF_TO_ELBOW)
        below = (station + CUFF_TO_ELBOW) / CUFF_TO_ELBOW
        if station <= -CUFF_TO_ELBOW - ELBOW_BLEND:
            return add(self.elbow, scale(self.upper, above)), unit(self.upper)
        if station >= -CUFF_TO_ELBOW + ELBOW_BLEND:
            return add(self.elbow, scale(self.lower, below)), self.fore_axis
        a = add(self.elbow, scale(self.upper, -ELBOW_BLEND / (CUFF_TO_SHOULDER - CUFF_TO_ELBOW)))
        b = add(self.elbow, scale(self.lower, ELBOW_BLEND / CUFF_TO_ELBOW))
        t = (station + CUFF_TO_ELBOW + ELBOW_BLEND) / (2 * ELBOW_BLEND)
        incoming, outgoing = mix(a, self.elbow, t), mix(self.elbow, b, t)
        return mix(incoming, outgoing, t), unit(sub(outgoing, incoming))

    def sleeve_point(self, local):
        x, station, z = local
        center, axis = self.sleeve_center(station)
        # The source shoulder centre drifts away from the measured cuff axis.
        shoulder = smooth(-.245, -.49, station)
        radius = add(scale(self.fore_frame[0], x-.0104*shoulder), scale(self.fore_frame[2], z-.0346*shoulder))
        return add(center, transport(radius, self.fore_axis, axis))

    def sleeve_skin(self, station, amount):
        bend = smooth(-.381, -.149, station)
        roll = smooth(-.171, -.055, station)
        # Keep the wrist opening rigid while spreading flex into the distal sleeve.
        cuff = smooth(-.112, -.038, station)
        return {"Chest": 1-amount, "Arm"+self.side: amount*(1-bend),
                "Forearm"+self.side: amount*bend*(1-roll)*(1-cuff),
                "ForearmTwist"+self.side: amount*bend*roll*(1-cuff), "Hand"+self.side: amount*bend*cuff}


def component_fit(group, points, arms):
    xs, ys, _ = zip(*(points[i] for i in group))
    low, high = min(ys), max(ys)
    if low < .34:
        return "legs", None
    if .90 < low < 1.05 and (min(xs) > .12 or max(xs) < -.12):
        return "sleeve", arms["L" if max(xs) < 0 else "R"]
    if low > 1.24 and high < 1.466 and max(map(abs, xs)) > .1:
        return "cape", None
    return "torso", None


def leg_skin(point):
    x, y, _ = point
    pelvis = smooth(.747, .924, y)
    thigh = smooth(.377, .551, y) * (1-pelvis)
    shin = smooth(.139, .272, y) * (1-pelvis-thigh)
    if y > .65:
        side = 1 if x >= 0 else 0
        right = side + (smooth(-.051, .051, x)-side) * smooth(.65, .78, y)
        return {"Pelvis": pelvis, "ThighL": thigh*(1-right), "ThighR": thigh*right}
    side = "L" if x < 0 else "R"
    return {"Pelvis": pelvis, "Thigh"+side: thigh, "Shin"+side: shin, "Boot"+side: 1-pelvis-thigh-shin}


def shoulder_fit(point, arm):
    local = arm.source_local(point)
    # Use the same field on both layers where the cape overlaps the upper arm.
    amount = smooth(-.542, -.371, local[1]) * smooth(.135, .264, abs(point[0]))
    return local, amount


def fit_uniform_vertex(point, normal, kind, arm):
    if kind in ("cape", "sleeve"):
        def shape(p):
            local, amount = shoulder_fit(p, arm)
            return mix(p, arm.sleeve_point(local), amount)
        local, amount = shoulder_fit(point, arm)
        return shape(point), warped_normal(shape, point, normal), arm.sleeve_skin(local[1], amount)
    if kind == "legs":
        return point, normal, leg_skin(point)
    chest = smooth(.948, 1.195, point[1])
    return point, normal, {"Chest": chest, "Pelvis": 1-chest}


def uniform_finish(point, kind, cuff, hardware):
    height = point[1]
    if kind == "legs":
        tread = smooth(BOOT_TREAD_HEIGHT - FINISH_BLEND, BOOT_TREAD_HEIGHT, height)
        boot = mix(BOOT_TREAD, BOOT_RUBBER, tread)
        rim = smooth(BOOT_RIM_HEIGHT - FINISH_BLEND, BOOT_RIM_HEIGHT + FINISH_BLEND, height)
        return mix(boot, TROUSER_TWILL, rim)
    if hardware:
        return BRASS
    if kind == "cape" or cuff or height > 1.453:
        return YOKE
    return OILSKIN


def is_hardware(group, points):
    coordinates = zip(*(points[i] for i in group))
    return max(max(axis) - min(axis) for axis in coordinates) < HARDWARE_MAX_SPAN


def component_triangles(points, indices, group):
    members = set(group)
    return [(points[a], points[b], points[c]) for (a,), (b,), (c,) in zip(indices[::3], indices[1::3], indices[2::3])
            if a in members]


def front_cloth_depth(triangles, x, y):
    depths = []
    for a, b, c in triangles:
        if x < min(a[0], b[0], c[0]) or x > max(a[0], b[0], c[0]):
            continue
        if y < min(a[1], b[1], c[1]) or y > max(a[1], b[1], c[1]):
            continue
        u, v = sub(b, a), sub(c, a)
        determinant = u[0]*v[1] - u[1]*v[0]
        if abs(determinant) < 1e-10:
            continue
        dx, dy = x-a[0], y-a[1]
        s = (dx*v[1] - dy*v[0]) / determinant
        t = (u[0]*dy - u[1]*dx) / determinant
        if s >= 0 and t >= 0 and s+t <= 1:
            depths.append(a[2] + s*u[2] + t*v[2])
    if not depths:
        raise ValueError(f"Collar facing misses the garment at x={x:.4f}, y={y:.4f}")
    return min(depths)


def collar_facing_ring(mesh, x, cape, jacket):
    bottom, top = COLLAR_FACING_BOTTOM, COLLAR_FACING_TOP
    stations = ((bottom, cape, CAPE_FACE_INSET), (bottom, jacket, JACKET_FACING_OVERLAP),
                (top, jacket, JACKET_FACING_OVERLAP), (top, cape, CAPE_FACE_INSET))
    points = [(x, height, front_cloth_depth(shell, x, height) + inset) for height, shell, inset in stations]
    if points[0][2] >= points[1][2] or points[3][2] >= points[2][2]:
        raise ValueError(f"Collar facing has no depth at x={x:.4f}")
    return [mesh.vertex(point, YOKE[:3], {"Chest": 1}) for point in points]


def collar_facing(rig, points, indices, groups):
    cape = component_triangles(points, indices, groups["cape"])
    jacket = component_triangles(points, indices, groups["torso"])
    mesh = Mesh([("Chest", None, rig.pivots["Chest"])])
    # The cape and jacket both follow the chest around the collar. A facing under their visible edges keeps them overlapped.
    previous = collar_facing_ring(mesh, -COLLAR_FACING_HALF_WIDTH, cape, jacket)
    mesh.quad(*previous, (-1, 0, 0))
    for span in range(1, COLLAR_FACING_SPANS + 1):
        x = COLLAR_FACING_HALF_WIDTH * (2 * span / COLLAR_FACING_SPANS - 1)
        ring = collar_facing_ring(mesh, x, cape, jacket)
        mesh.bridge(previous, ring)
        previous = ring
    mesh.quad(*previous, (1, 0, 0))
    return mesh


def horizontal_section(triangles, height):
    for triangle in triangles:
        intersections = [mix(a, b, (height - a[1]) / (b[1] - a[1]))
                         for a, b in zip(triangle, (*triangle[1:], triangle[0]))
                         if min(a[1], b[1]) <= height < max(a[1], b[1])]
        if intersections:
            a, b = intersections
            yield a, b


def collar_wall_midpoint(section, center, direction):
    tangent = cross(direction, (0, 1, 0))
    depths = []
    for a, b in section:
        side_a, side_b = dot(sub(a, center), tangent), dot(sub(b, center), tangent)
        if min(side_a, side_b) <= 0 < max(side_a, side_b):
            point = mix(a, b, side_a / (side_a - side_b))
            depth = dot(sub(point, center), direction)
            if depth > 0:
                depths.append(depth)
    if len(depths) != 2:
        raise ValueError(f"Expected an inner and outer collar wall in direction {direction}, found {depths}")
    return add(center, scale(direction, sum(depths) / 2))


def collar_lining(rig, points, indices, collar):
    chest = {"Chest": 1}
    mesh = Mesh([("Chest", None, rig.pivots["Chest"])])
    section = list(horizontal_section(component_triangles(points, indices, collar), COLLAR_LINING_HEIGHT))
    x, _, z = rig.pivots["Head"]
    center = (x, COLLAR_LINING_HEIGHT, z)
    crown = add(center, (0, COLLAR_LINING_CROWN, 0))
    rgb = COLLAR_LINING[:3]
    rim, bevel = [], []
    # The head is culled in first person. The lining meets the collar wall and follows the same bone.
    for i in range(COLLAR_LINING_SEGMENTS):
        angle = tau * i / COLLAR_LINING_SEGMENTS
        point = collar_wall_midpoint(section, center, (cos(angle), 0, sin(angle)))
        rim.append(mesh.vertex(point, rgb, chest))
        bevel.append(mesh.vertex(mix(crown, point, COLLAR_LINING_BEVEL), rgb, chest))
    top = mesh.vertex(crown, rgb, chest)
    underside = mesh.vertex(sub(center, (0, COLLAR_LINING_DEPTH, 0)), rgb, chest)
    for i in range(COLLAR_LINING_SEGMENTS):
        following = (i + 1) % COLLAR_LINING_SEGMENTS
        mesh.tri(top, bevel[i], bevel[following], (0, 1, 0))
        mesh.quad(bevel[i], rim[i], rim[following], bevel[following], (0, 1, 0))
        mesh.tri(underside, rim[i], rim[following], (0, -1, 0))
    return mesh


def uniform_fit(rig, arms):
    points, normals, indices = SourceGlb(MODELS / "batch/keeper_uniform.glb").geometry()
    points = [face_forward(point, BODY_DEPTH_OFFSET) for point in points]
    normals = [face_forward(normal) for normal in normals]
    result, skin, paint = list(points), [None] * len(points), [None] * len(points)
    groups = sorted(local_groups(points, indices), key=len, reverse=True)
    largest_components = {}
    for group in groups:
        kind, sleeve = component_fit(group, points, arms)
        largest_components.setdefault(kind, group)
        hardware = kind == "torso" and is_hardware(group, points)
        for i in group:
            p = points[i]
            arm = sleeve or arms["L" if p[0] < 0 else "R"]
            result[i], normals[i], skin[i] = fit_uniform_vertex(p, normals[i], kind, arm)
            cuff = sleeve is not None and sleeve.source_local(p)[1] > CUFF_TRIM_START
            paint[i] = uniform_finish(p, kind, cuff, hardware)
    collar = max(groups, key=lambda group: max(points[i][1] for i in group))
    facing = collar_facing(rig, result, indices, largest_components)
    lining = collar_lining(rig, result, indices, collar)
    for mesh, finish_color in ((facing, YOKE), (lining, COLLAR_LINING)):
        first_vertex = len(result)
        result.extend(mesh.positions)
        normals.extend(mesh.normals(mesh.positions))
        indices.extend((first_vertex + i,) for i in mesh.indices)
        skin.extend([{"Chest": 1}] * len(mesh.positions))
        points.extend(mesh.positions)
        paint.extend([finish_color] * len(mesh.positions))
    rig.mesh("Uniform", result, normals, indices, skin, 0, points, paint)


class Digit:
    def __init__(self, arm, pivots, index):
        self.index = index
        self.names = [f"{name}{index}{arm.side}" for name in ("Digit", "Middle", "Tip", "Pad")]
        self.path = [scale(p, .001) for p in DIGITS_MM[index]]
        self.axes = [sub(b, a) for a, b in zip(self.path, self.path[1:])]
        self.corrections = [sub(pivots[name], add(arm.hand, frame_point(arm.palm_frame, p)))
                            for name, p in zip(self.names, self.path)]

    def closest(self, point):
        options = []
        for i, (p, axis) in enumerate(zip(self.path, self.axes)):
            projection = dot(sub(point, p), axis) / dot(axis, axis)
            t = max(0, min(1, projection))
            delta = sub(point, add(p, scale(axis, t)))
            options.append((dot(delta, delta), i, t, projection))
        return min(options)

    def skin(self, segment, t, projection):
        station = segment + t
        root = smooth(-.48, .21, projection) if segment == 0 else 1
        first = smooth(.76, 1.24, station)
        second = smooth(1.73, 2.25, station)
        return root, (root*(1-first), root*first*(1-second), root*second)

    def contact_weights(self, station, weights):
        start, end = (.02, 1.17) if self.index == LITTLE_FINGER else (.09, .87)
        hand = PROXIMAL_HAND[self.index] * smooth(start, .49, station) * (1-smooth(end, end+.69, station))
        distal = DISTAL_MIDDLE[self.index] * smooth(1.985, 2.69, station)
        base, middle, tip = scale(weights, 1-hand)
        return base, middle+tip*distal, tip*(1-distal)


def extend_glove_wrist(point):
    x, station, z = point
    covered = smooth(GLOVE_EXTENSION_AT_CUFF, GLOVE_WRIST_BASE, station)
    radius = 1 - (1 - GLOVE_BURIED_RADIUS_SCALE) * covered
    return x * radius, station - GLOVE_WRIST_EXTENSION * covered, z * radius


def glove_vertex(point, arm, digits):
    wrist = extend_glove_wrist(point)
    # Keep the fitted palm shape, but bend the overlap with the sleeve so it cannot swing out of the cuff.
    joined = smooth(GLOVE_PALM_FIT_START, GLOVE_PALM_FIT_END, point[1])
    palm = add(arm.hand, frame_point(arm.palm_frame, point))
    shape = mix(arm.sleeve_point(wrist), palm, joined)
    if point[1] < GLOVE_FINGER_BLEND_START:
        return shape, arm.sleeve_skin(wrist[1], 1)
    digit, (distance, segment, t, projection) = min(
        ((digit, digit.closest(point)) for digit in digits), key=lambda match: match[1][0])
    root, weights = digit.skin(segment, t, projection)
    pad = smooth(.022, .012, sqrt(distance))
    alpha = root*pad
    fit = add(shape, scale(mix(digit.corrections[segment], digit.corrections[segment+1], t), alpha))
    weights = digit.contact_weights(segment+t, weights)
    skin = {name: w*pad for name, w in zip(digit.names, weights)}
    skin["Hand"+arm.side] = 1-sum(skin.values())
    return fit, skin


def glove_fit(rig, arm, name, geometry):
    points, normals, indices = geometry
    digits = [Digit(arm, rig.pivots, i) for i in range(len(DIGITS_MM))]
    fitted, skin = zip(*(glove_vertex(p, arm, digits) for p in points))
    def shape(p):
        return glove_vertex(p, arm, digits)[0]
    corrected = [warped_normal(shape, p, n, arm.left) for p, n in zip(points, normals)]
    if arm.left:
        indices = [indices[i+j] for i in range(0, len(indices), 3) for j in (0, 2, 1)]
    grain = [(x, z, y) for x, y, z in map(extend_glove_wrist, points)]
    rig.mesh(name, fitted, corrected, indices, skin, 1, grain, [GLOVE_LEATHER] * len(points))


def main():
    rig = KeeperSkin(SourceGlb(KEEPER / "keeper.glb"))
    parts = {"L": "LeftGlove", "R": "RightGlove"}
    arms = {side: Arm(rig.pivots, side, name) for side, name in parts.items()}
    uniform_fit(rig, arms)
    glove = SourceGlb(MODELS / "right_glove.glb").geometry()
    for side, name in parts.items():
        glove_fit(rig, arms[side], name, glove)
    rig.write(None, KEEPER / "keeper_skin.glb")


if __name__ == "__main__":
    main()
