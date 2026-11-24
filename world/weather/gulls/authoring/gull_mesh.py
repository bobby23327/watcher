"""Indexed, smoothly skinned mesh and a minimal glTF 2.0 binary writer."""
from array import array
from math import sqrt
import json
import struct


def add(a, b):
    return tuple(x + y for x, y in zip(a, b))


def sub(a, b):
    return tuple(x - y for x, y in zip(a, b))


def scale(v, s):
    return tuple(x * s for x in v)


def mix(a, b, t):
    return add(scale(a, 1 - t), scale(b, t))


def cross(a, b):
    return (a[1]*b[2] - a[2]*b[1], a[2]*b[0] - a[0]*b[2], a[0]*b[1] - a[1]*b[0])


def dot(a, b):
    return sum(x*y for x, y in zip(a, b))


def unit(v):
    return scale(v, 1 / sqrt(dot(v, v)))


def smooth(a, b, x):
    t = max(0, min(1, (x-a)/(b-a)))
    return t*t*(3-2*t)


def pigment(hex_string):
    srgb = bytes.fromhex(hex_string)
    return tuple(((v / 255 + 0.055) / 1.055)**2.4 if v > 10 else v/3294.6 for v in srgb)


class Mesh:
    def __init__(self, bones):
        self.bones = bones
        self.ids = {name: i for i, (name, _, _) in enumerate(bones)}
        self.folded = {}
        self.positions, self.colors, self.weights, self.joints, self.indices = [], [], [], [], []

    def vertex(self, p, color, weights):
        ordered = [(self.ids[name], w) for name, w in weights.items() if w > 0]
        if len(ordered) > 4 or abs(sum(w for _, w in ordered) - 1) > 1e-5:
            raise ValueError(f"Invalid weights {weights}")
        ordered += [(0, 0)] * (4-len(ordered))
        self.positions.append(tuple(p))
        self.colors.append(tuple(round(min(1,max(0,v))*255) for v in color) + (255,))
        self.weights.append(tuple(w for _, w in ordered))
        self.joints.append(tuple(i for i, _ in ordered))
        return len(self.positions)-1

    def tri(self, a, b, c, outward):
        p, q, r = (self.positions[i] for i in (a, b, c))
        n = cross(sub(q, p), sub(r, p))
        if dot(n,n) < 1e-22:
            return
        self.indices.extend((a, b, c) if dot(n,outward) >= 0 else (a, c, b))

    def quad(self, a, b, c, d, outward):
        self.tri(a,b,c,outward)
        self.tri(a,c,d,outward)

    def bridge(self, ring, next_ring):
        center = tuple(sum(self.positions[i][j] for i in ring)/len(ring) for j in range(3))
        for k, v in enumerate(ring):
            n = (k+1) % len(ring)
            outward = sub(mix(self.positions[ring[n]], self.positions[v], 0.5),center)
            self.quad(v,ring[n],next_ring[n],next_ring[k],outward)

    def normals(self, positions):
        normals = [[0.,0.,0.] for _ in self.positions]
        for start in range(0, len(self.indices), 3):
            a, b, c = self.indices[start:start+3]
            normal = cross(sub(positions[b],positions[a]), sub(positions[c],positions[a]))
            for i in (a,b,c):
                for j in range(3):
                    normals[i][j] += normal[j]
        return [unit(n) if dot(n,n) else (0,1,0) for n in normals]


class Glb:
    def __init__(self):
        self.data, self.views, self.accessors = bytearray(), [], []

    def stream(self, values, char, component, shape, bounds=False, normalized=False):
        while len(self.data) % 4:
            self.data.append(0)
        raw = array(char, (v for item in values for v in item)).tobytes()
        self.views.append(dict(buffer=0, byteOffset=len(self.data), byteLength=len(raw)))
        self.data.extend(raw)
        entry = dict(bufferView=len(self.views)-1, componentType=component, count=len(values), type=shape)
        if bounds:
            entry.update(min=list(map(min,zip(*values))), max=list(map(max,zip(*values))))
        if normalized:
            entry["normalized"] = True
        self.accessors.append(entry)
        return len(self.accessors)-1

    def scene(self, mesh):
        bones = mesh.bones
        nodes = [{"name":"SilverGull","mesh":0,"skin":0}]
        matrices = []
        for name, parent, p in bones:
            q = (0,0,0) if parent is None else bones[mesh.ids[parent]][2]
            nodes.append(dict(name=name, translation=list(sub(p,q))))
            if parent is not None:
                nodes[1+mesh.ids[parent]].setdefault("children",[]).append(len(nodes)-1)
            matrices.append((1,0,0,0, 0,1,0,0, 0,0,1,0, -p[0],-p[1],-p[2],1))
        inverse = self.stream(matrices,"f",5126,"MAT4")
        attributes = {"POSITION":self.stream(mesh.positions,"f",5126,"VEC3",bounds=True),
                      "NORMAL":self.stream(mesh.normals(mesh.positions),"f",5126,"VEC3"),
                      "COLOR_0":self.stream(mesh.colors,"B",5121,"VEC4",normalized=True),
                      "JOINTS_0":self.stream(mesh.joints,"B",5121,"VEC4"),
                      "WEIGHTS_0":self.stream(mesh.weights,"f",5126,"VEC4")}
        indices = self.stream([(i,) for i in mesh.indices],"H",5123,"SCALAR")
        closed = [mesh.folded.get(i,p) for i,p in enumerate(mesh.positions)]
        delta = [sub(q,p) for p,q in zip(mesh.positions,closed)]
        normal_delta = [sub(q,p) for p,q in zip(mesh.normals(mesh.positions),mesh.normals(closed))]
        target = {"POSITION":self.stream(delta,"f",5126,"VEC3",bounds=True),
                  "NORMAL":self.stream(normal_delta,"f",5126,"VEC3")}
        surface = dict(attributes=attributes,indices=indices,material=0,targets=[target])
        mat = {"name":"Plumage","doubleSided":True,"pbrMetallicRoughness":{"metallicFactor":0,"roughnessFactor":0.82}}
        return dict(asset={"version":"2.0","generator":"watcher silver gull authoring"},scene=0,scenes=[{"nodes":[0,1]}],
                    nodes=nodes,meshes=[{"name":"AdultGull","primitives":[surface],"weights":[0],"extras":{"targetNames":["FoldedWing"]}}],materials=[mat],
                    skins=[dict(name="GullRig",skeleton=1,joints=list(range(1,len(nodes))),inverseBindMatrices=inverse)])

    def write(self, mesh, path):
        doc = self.scene(mesh)
        doc.update(bufferViews=self.views,accessors=self.accessors,buffers=[dict(byteLength=len(self.data))])
        metadata = json.dumps(doc,separators=(",",":")).encode("utf8")
        metadata += b" " * (-len(metadata)%4)
        self.data.extend(b"\0" * (-len(self.data)%4))
        chunks = struct.pack("<I4s",len(metadata),b"JSON")+metadata+struct.pack("<I4s",len(self.data),b"BIN\0")+self.data
        path.write_bytes(struct.pack("<4sII",b"glTF",2,len(chunks)+12)+chunks)

