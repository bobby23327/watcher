"""Write the Y-up, untransformed glTF triangle meshes used for both Godot and survey slices."""

import hashlib
import json
import struct
from pathlib import Path

import numpy as np

GLB_MAGIC, JSON_CHUNK, BIN_CHUNK = b"glTF", b"JSON", b"BIN\x00"
HEADER = struct.Struct("<4sII")
CHUNK = struct.Struct("<I4s")
FLOAT, UNSIGNED_SHORT, UNSIGNED_INT = 5126, 5123, 5125
COMPONENTS = {FLOAT: "<f4", UNSIGNED_SHORT: "<u2", UNSIGNED_INT: "<u4"}


def layout_digest(layout):
    keys = ("rocks", "route", "summit_route", "cave_route", "boat_route", "bridge_index",
            "needle", "berth", "tower", "sea_eye")
    canonical = json.dumps({key: layout[key] for key in keys}, separators=(",", ":"), sort_keys=True)
    return hashlib.sha256(canonical.encode("utf-8")).hexdigest()


def padded(data, fill=b"\0"):
    return data + fill * (-len(data) % 4)


def accessor(doc, binary, values, component, shape):
    values = np.ascontiguousarray(values, dtype=COMPONENTS[component])
    raw = values.tobytes()
    view = {"buffer": 0, "byteOffset": len(binary), "byteLength": len(raw)}
    binary.extend(padded(raw))
    entry = {"bufferView": len(doc["bufferViews"]), "componentType": component,
             "count": len(values), "type": shape}
    if shape == "VEC3":
        entry.update(min=values.min(axis=0).tolist(), max=values.max(axis=0).tolist())
    doc["bufferViews"].append(view)
    doc["accessors"].append(entry)
    return len(doc["accessors"]) - 1


def add_mesh(doc, binary, name, positions, normals, faces):
    vertex = accessor(doc, binary, positions, FLOAT, "VEC3")
    normal = accessor(doc, binary, normals, FLOAT, "VEC3")
    index_type = UNSIGNED_SHORT if len(positions) <= 65535 else UNSIGNED_INT
    indices = accessor(doc, binary, faces.reshape(-1), index_type, "SCALAR")
    primitive = {"attributes": {"POSITION": vertex, "NORMAL": normal}, "indices": indices, "mode": 4}
    doc["nodes"][0]["children"].append(len(doc["nodes"]))
    doc["nodes"].append({"name": name, "mesh": len(doc["meshes"])})
    doc["meshes"].append({"name": name, "primitives": [primitive]})


def encode(meshes, fingerprint):
    doc = {"asset": {"version": "2.0", "generator": "Watcher coast erosion bake",
                     "extras": {"layoutDigest": fingerprint}}, "scene": 0,
           "scenes": [{"nodes": [0]}], "nodes": [{"name": "ErodedCliffs", "children": []}],
           "meshes": [], "bufferViews": [], "accessors": []}
    binary = bytearray()
    for name, points, normals, faces in meshes:
        add_mesh(doc, binary, name, points, normals, faces)
    doc["buffers"] = [{"byteLength": len(binary)}]
    header = padded(json.dumps(doc, separators=(",", ":"), allow_nan=False).encode("utf-8"), b" ")
    length = HEADER.size + CHUNK.size * 2 + len(header) + len(binary)
    return b"".join((HEADER.pack(GLB_MAGIC, 2, length), CHUNK.pack(len(header), JSON_CHUNK),
                     header, CHUNK.pack(len(binary), BIN_CHUNK), binary))


def decode(path):
    raw = Path(path).read_bytes()
    if HEADER.unpack_from(raw) != (GLB_MAGIC, 2, len(raw)):
        raise ValueError(f"Invalid GLB header: {path}")
    json_size, kind = CHUNK.unpack_from(raw, HEADER.size)
    if kind != JSON_CHUNK:
        raise ValueError(f"Missing GLB scene dictionary: {path}")
    start = HEADER.size + CHUNK.size
    doc = json.loads(raw[start:start + json_size])
    size, kind = CHUNK.unpack_from(raw, start + json_size)
    data = memoryview(raw)[start + json_size + CHUNK.size:]
    if kind != BIN_CHUNK or len(data) != size:
        raise ValueError(f"Invalid GLB geometry chunk: {path}")
    return doc, data


def attribute(doc, data, index):
    entry = doc["accessors"][index]
    view = doc["bufferViews"][entry["bufferView"]]
    components = {"VEC3": 3, "SCALAR": 1}[entry["type"]]
    dtype = np.dtype(COMPONENTS[entry["componentType"]])
    count = components * entry["count"]
    if count * dtype.itemsize != view["byteLength"]:
        raise ValueError("Expected tightly packed single-buffer rock geometry")
    values = np.frombuffer(data, dtype, count=count, offset=view["byteOffset"])
    return values.reshape(-1, components) if components > 1 else values


def read_triangles(path: Path, *, layout=None) -> dict[str, np.ndarray]:
    doc, data = decode(path)
    if layout is not None and doc["asset"]["extras"]["layoutDigest"] != layout_digest(layout):
        raise ValueError("The eroded coast GLB was generated from another layout revision")
    result = {}
    for node in doc["nodes"]:
        if "mesh" not in node:
            continue
        if set(node) != {"mesh", "name"} or node["name"] in result:
            raise ValueError("Expected unique named rock meshes in untransformed coastal coordinates")
        primitive, = doc["meshes"][node["mesh"]]["primitives"]
        if primitive["mode"] != 4:
            raise ValueError("Rock surfaces must consist of triangles")
        points = attribute(doc, data, primitive["attributes"]["POSITION"])
        faces = attribute(doc, data, primitive["indices"]).reshape(-1, 3)
        result[node["name"]] = points[faces]
    return result
