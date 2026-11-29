import { Asset, Y, add, cross, mul, sub, unit } from '../../../../harbour/model_source/mesh.mjs';

const harbour = 'res://world/harbour/materials/';
const tile = name => `${harbour}${name}.png`;

export const finishes = {
  iron: ['d3dbd5', .55, .66, tile('beam')],
  chippedIron: ['d0b6a6', .44, .76, tile('oxide')],
  zinc: ['d6ddd9', .66, .52, tile('hardware')],
  rust: ['d0a181', .27, .82, tile('oxide')],
  bolt: ['7f8075', .62, .63],
  tar: ['343e3a', .26, .71, tile('hardware')],
  greenWaterline: ['35443a', .15, .92],
  enamel: ['aa4837', .13, .68, 'bell_paint'],
  stripe: ['e5e5d6', .24, .38, 'reflector'],
  bellBronze: ['a9dcc5', .49, .68, tile('teal')],
  bellLip: ['889f82', .56, .57],
  insideBell: ['394541', .58, .78],
  brass: ['e8c18c', .64, .57, tile('brass')],
  mouth: ['39302a', .39, .79],
  scale: ['b5aa86', .28, .65],
  yellow: ['e5b548', .25, .67, 'mast_paint'],
  flag: ['df6c38', .02, .91, 'canvas', true],
  flagHem: ['9e482c', .02, .95, '', true],
  flagFibres: ['b48a61', .0, .94, '', true],
  orange: ['cd7f4f', .12, .73, 'drum_paint'],
  rubber: ['e4ded3', .02, .9, tile('tire')],
  rubberEdge: ['383a33', .04, .81],
  redRing: ['db4e38', .36, .61],
  redRingWear: ['9f4b3a', .42, .78],
  locker: ['b7ad88', .32, .74, tile('beam')],
  rope: ['fbefd6', .02, .94, tile('rope')],
  geometryOnly: ['ffffff', .0, .45],
};

const aliases = Object.fromEntries(Object.keys(finishes).map(finish => [finish, 'beam']));
export const buoy = name => new Asset(name, aliases);
export const turn = 2 * Math.PI;
export const radial = angle => [Math.cos(angle), 0, -Math.sin(angle)];
export const point = (angle, radius, height) => add(mul(radial(angle), radius), [0, height, 0]);
const deckUV = ([x, , z]) => [.75 + x * .18, .5 + z * .39];
const keelUV = ([x, , z]) => [.25 + x * .1, .17 + z * .12];

export function profile(g, rows, sides, { center = [0, 0, 0], uv, planarAbove, capped = true } = {}) {
  const section = ([y, radius]) => Array.from({ length: sides }, (_, i) =>
    add(center, point(turn * i / sides, radius, y)));
  const rings = rows.map(section);
  for (let i = 1; i < rings.length; i++) {
    const [y, radius, finish] = rows[i - 1];
    const [topY, topRadius] = rows[i];
    const slope = [topY - y, radius - topRadius];
    const planar = planarAbove !== undefined && y >= planarAbove;
    const texture = ringUV(uv, y, topY, slope, sides, planar);
    joinRings(g, rings[i - 1], rings[i], slope, finish, texture);
  }
  if (capped) {
    const keel = [...rings[0]].reverse();
    g.face(keel, rows[0][2], null, planarAbove === undefined ? null : keel.map(keelUV));
    const cap = rings.at(-1);
    g.face(cap, rows.at(-2)[2], null, planarAbove === undefined ? null : cap.map(deckUV));
  }
}

function ringUV(uv, bottom, top, slope, sides, planar) {
  if (planar) return (_, points) => points.map(deckUV);
  const [v, topV] = uv ? [uv(bottom), uv(top)] : [0, Math.hypot(...slope) * .42];
  const textureU = uv ? i => .004 + .492 * i / sides : i => i / sides;
  return i => {
    const left = textureU(i), right = textureU(i + 1);
    return [[left, v], [right, v], [right, topV], [left, topV]];
  };
}

function joinRings(g, lower, upper, [run, rise], finish, texture) {
  const sides = lower.length;
  const normal = a => unit(add(mul(radial(a), run), [0, rise, 0]));
  for (let i = 0; i < sides; i++) {
    const next = (i + 1) % sides;
    const a = normal(turn * i / sides), b = normal(turn * next / sides);
    const positions = [lower[i], lower[next], upper[next], upper[i]];
    g.face(positions, finish, [a, b, b, a], texture(i, positions));
  }
}

export function rivet(g, at, direction, radius = .023, finish = 'bolt') {
  const head = add(at, mul(direction, radius * .37));
  g.pipe(at, head, radius, finish, 8, radius * .73);
}

export function eye(g, y, radius, axis = [0, 0, 1], finish = 'iron') {
  g.pipe([0, y + radius * .48, 0], [0, y + radius * 1.8, 0], radius * .69, finish, 10);
  g.ring([0, y, 0], axis, radius, radius * .24, finish, 20, 6);
}

export function chainLink(g, center, across, up, halfLength, halfWidth, wire, finish) {
  const axis = cross(across, up);
  const frame = (u, v) => {
    const horizontal = Math.cos(u), vertical = Math.sin(u);
    const outline = add(mul(across, halfWidth * horizontal), mul(up, halfLength * vertical));
    const outward = unit(add(mul(across, horizontal / halfWidth), mul(up, vertical / halfLength)));
    const normal = add(mul(outward, Math.cos(v)), mul(axis, Math.sin(v)));
    return [add(center, add(outline, mul(normal, wire))), normal];
  };
  const segments = 8, facets = 5;
  for (let i = 0; i < segments; i++) {
    const u = turn * i / segments, nextU = turn * (i + 1) / segments;
    for (let j = 0; j < facets; j++) {
      const v = turn * j / facets, nextV = turn * (j + 1) / facets;
      const quad = [frame(u, v), frame(nextU, v), frame(nextU, nextV), frame(u, nextV)];
      g.face(quad.map(([p]) => p), finish, quad.map(([, n]) => n));
    }
  }
}

export function collars(g, heights, radius, finish) {
  for (const y of heights) g.pipe([0, y - .009, 0], [0, y + .009, 0], radius, finish, 16);
}

export function radialStrip(g, angle, width, bottom, top, radius, finish, twist = 0) {
  const offset = width / 2;
  const positions = [point(angle - offset, radius, bottom), point(angle + offset, radius, bottom),
    point(angle + offset + twist, radius, top), point(angle - offset + twist, radius, top)];
  g.face(positions, finish, null, [[0, 0], [1, 0], [1, 1], [0, 1]]);
}

export function hullPoints(profileRows, sides) {
  return profileRows.flatMap(([y, radius]) =>
    Array.from({ length: sides }, (_, i) => point(turn * i / sides, radius, y)).flat());
}

export function latheBand(g, center, radius, thickness, finish) {
  g.ring(center, Y, radius, thickness, finish, 40, 5);
}

export function plate(g, vertices, thickness, finish) {
  const normal = unit(cross(sub(vertices[1], vertices[0]), sub(vertices[2], vertices[0])));
  const back = vertices.map(p => sub(p, mul(normal, thickness)));
  g.face(vertices, finish);
  g.face([...back].reverse(), finish);
  for (let i = 0; i < vertices.length; i++) {
    const next = (i + 1) % vertices.length;
    g.face([vertices[i], back[i], back[next], vertices[next]], finish);
  }
}
