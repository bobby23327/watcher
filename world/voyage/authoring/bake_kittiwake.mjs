import { mkdirSync, writeFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { chartBounds, destinationCenter, destinationBerth, homeBerth, homeOutline,
  skerryOutline, lookout, profile, shore, terrainColor, terrainHeight } from "./kittiwake_layout.mjs";

const assets = new URL("../island/", import.meta.url);
mkdirSync(assets, { recursive: true });
const precision = 5;
const godotNumbers = (items) => items.flat(Infinity).map((n) => Number(n.toFixed(precision))).join(", ");
const vector = (items) => `Vector${items.length}(${godotNumbers(items)})`;
const packed2 = (items) => `PackedVector2Array(${godotNumbers(items)})`;

function buildTerrain(sideStep, ringSelection) {
  const sides = shore.map((_, i) => i).filter((index) => index % sideStep === 0);
  const rings = profile.filter((_, i) => ringSelection.includes(i));
  const points = [[0, profile[0][1], 0]];
  const colors = [terrainColor(0, profile[0][1], 0, 0)];
  const indices = [];
  for (const [radius, height] of rings) {
    for (const azimuth of sides) {
      const [x, z] = shore[azimuth].map((meters) => meters * radius);
      const y = terrainHeight(azimuth, radius, height);
      points.push([x, y, z]);
      colors.push(terrainColor(x, y, z, radius));
    }
  }
  for (let side = 0; side < sides.length; side++) indices.push(0, 1 + side, 1 + (side + 1) % sides.length);
  for (let ring = 1; ring < rings.length; ring++) {
    const last = 1 + (ring - 1) * sides.length;
    const current = last + sides.length;
    for (let side = 0; side < sides.length; side++) {
      const next = (side + 1) % sides.length;
      indices.push(last + side, current + side, current + next, last + side, current + next, last + next);
    }
  }
  for (let face = 0; face < indices.length; face += 3)
    [indices[face + 1], indices[face + 2]] = [indices[face + 2], indices[face + 1]];
  return { points, colors, indices };
}

const subtract = (a, b) => a.map((n, i) => n - b[i]);
const cross = (a, b) => [a[1] * b[2] - b[1] * a[2], a[2] * b[0] - b[2] * a[0], a[0] * b[1] - b[0] * a[1]];
const normalized = (a) => a.map((n) => n / Math.hypot(...a));

function terrainNormals(mesh) {
  const result = mesh.points.map(() => [0, 0, 0]);
  for (let i = 0; i < mesh.indices.length; i += 3) {
    const corners = mesh.indices.slice(i, i + 3);
    const [a, b, c] = corners.map((index) => mesh.points[index]);
    const up = cross(subtract(b, a), subtract(c, a));
    for (const corner of corners) result[corner] = result[corner].map((n, axis) => n + up[axis]);
  }
  return result.map(normalized);
}

function writeMesh(name, mesh) {
  const chunks = [
    Buffer.from(Float32Array.from(mesh.points.flat()).buffer),
    Buffer.from(Float32Array.from(terrainNormals(mesh).flat()).buffer),
    Buffer.from(Float32Array.from(mesh.colors.flat()).buffer),
    Buffer.from(Uint16Array.from(mesh.indices).buffer),
  ];
  const binary = pad(Buffer.concat(chunks), 0);
  const views = chunkViews(chunks);
  const json = pad(Buffer.from(JSON.stringify(meshDocument(name, mesh, views, binary.length))), 0x20);
  const file = Buffer.concat([header(12 + 8 + json.length + 8 + binary.length),
    chunkHeader(json.length, "JSON"), json, chunkHeader(binary.length, "BIN\0"), binary]);
  writeFileSync(new URL(`${name}.glb`, assets), file);
}

function pad(buffer, fill) {
  const remainder = buffer.length % 4;
  return remainder ? Buffer.concat([buffer, Buffer.alloc(4 - remainder, fill)]) : buffer;
}

function header(length) {
  const data = Buffer.alloc(12);
  data.write("glTF", 0);
  data.writeUInt32LE(2, 4);
  data.writeUInt32LE(length, 8);
  return data;
}

function chunkHeader(length, kind) {
  const data = Buffer.alloc(8);
  data.writeUInt32LE(length, 0);
  data.write(kind, 4);
  return data;
}

function chunkViews(chunks) {
  let offset = 0;
  return chunks.map((chunk, index) => {
    const view = { buffer: 0, byteOffset: offset, byteLength: chunk.length, target: index === 3 ? 34963 : 34962 };
    offset += chunk.length;
    return view;
  });
}

function meshDocument(name, mesh, bufferViews, bytes) {
  const attributes = { POSITION: 0, NORMAL: 1, COLOR_0: 2 };
  const count = mesh.points.length;
  const coords = [0, 1, 2].map((axis) => mesh.points.map((v) => v[axis]));
  const accessors = [0, 1, 2].map((bufferView) => ({ bufferView, componentType: 5126, count, type: "VEC3" }));
  accessors[0].min = coords.map((v) => Math.min(...v));
  accessors[0].max = coords.map((v) => Math.max(...v));
  accessors.push({ bufferView: 3, componentType: 5123, count: mesh.indices.length, type: "SCALAR" });
  return {
    asset: { version: "2.0", generator: "Watcher Kittiwake coast bake" },
    scenes: [{ nodes: [0] }], scene: 0, nodes: [{ name, mesh: 0 }],
    meshes: [{ name, primitives: [{ attributes, indices: 3, material: 0 }] }],
    materials: [{ name: "Coastal shingle and windbitten turf", pbrMetallicRoughness: { metallicFactor: 0, roughnessFactor: 0.87 } }],
    accessors, bufferViews, buffers: [{ byteLength: bytes }],
  };
}

function writeCollision(mesh) {
  const faces = mesh.indices.map((index) => mesh.points[index]);
  writeFileSync(new URL("kittiwake_collision.tres", assets),
    `[gd_resource type="ConcavePolygonShape3D" format=3]\n\n[resource]\nbackface_collision = true\ndata = PackedVector3Array(${godotNumbers(faces)})\n`);
}

function coastDefinition(id, center, area, shoreline, secondary, berth, scene, facilities, proxy, depth) {
  const resourcePath = (file) => `res://world/voyage/island/${file}.tscn`;
  const fields = [
    `Id = "${id}"`, `BeaconCallsign = "${berth.callsign}"`, `Center = ${vector(center)}`, `CoastalBounds = Rect2(${godotNumbers(area)})`,
    `Shoreline = ${packed2(shoreline)}`, `SecondaryShoreline = ${packed2(secondary)}`,
    `Landing = ${vector(berth.land)}`, `Mooring = ${vector(berth.boat)}`, `Heading = ${godotNumbers([berth.yaw])}`,
    `CollisionAndTerrain = "${resourcePath(scene)}"`,
  ];
  if (depth) fields.push(`DepthProfile = ${packed2(depth.map(([radius, elevation]) => [radius, -elevation]))}`);
  if (facilities) fields.push(`Facilities = "${resourcePath(facilities)}"`);
  if (proxy) fields.push(`Proxy = "${resourcePath(proxy)}"`);
  return `[sub_resource type="Resource" id="${id}"]\nscript = ExtResource("coast")\n${fields.join("\n")}\n`;
}

function writeChart() {
  const paths = `[ext_resource type="Script" path="res://world/voyage/VoyageChartDefinition.cs" id="chart"]
[ext_resource type="Script" path="res://world/voyage/VoyageCoastDefinition.cs" id="coast"]`;
  const home = coastDefinition("watch_station", [0, 0], [-170, -170, 340, 340], homeOutline,
    skerryOutline, homeBerth, "station_landing");
  const destination = coastDefinition("kittiwake", destinationCenter, [-239, 1421, 478, 478], shore, [],
    destinationBerth, "kittiwake_coast", "kittiwake_lookout", "kittiwake_proxy", profile);
  const chart = `[resource]
script = ExtResource("chart")
Bounds = Rect2(${godotNumbers(chartBounds)})
Coasts = Array[ExtResource("coast")]([SubResource("watch_station"), SubResource("kittiwake")])
HomeId = "watch_station"
DestinationId = "kittiwake"`;
  writeFileSync(new URL("../north_reach.tres", import.meta.url),
    `[gd_resource type="Resource" script_class="VoyageChartDefinition" format=3]\n\n${paths}\n\n${home}\n${destination}\n${chart}\n`);
}

const terrain = buildTerrain(1, profile.map((_, i) => i));
writeMesh("kittiwake_near", terrain);
writeCollision(terrain);
writeMesh("kittiwake_far", buildTerrain(2, [0, 2, 4, 6, 8, 10, 13, 16]));
writeChart();
console.log(`Baked North Reach chart, ${terrain.indices.length / 3} detailed triangles, silhouette and collision at ${fileURLToPath(assets)}.`);
