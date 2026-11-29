import { X, Y, add, dot, mul, sub, unit } from '../../../../harbour/model_source/mesh.mjs';
import { coil, tube } from '../../../../harbour/model_source/boatwright.mjs';
import { buoy, chainLink, eye, hullPoints, latheBand, point, profile, radial, radialStrip, rivet, turn } from './geometry.mjs';

const shell = [
  [-.718, .99, 'orange'], [-.66, 1.151, 'orange'], [-.46, 1.272, 'orange'],
  [-.235, 1.328, 'orange'], [.095, 1.345, 'orange'], [.44, 1.338, 'orange'],
  [.5, 1.318, 'orange'], [.561, 1.276, 'orange'], [.597, 1.20, 'orange'],
  [.62, .98, 'orange'], [.635, .16],
];

export function mooringDrum() {
  const g = buoy('mooring_drum');
  g.group('mooring_body');
  profile(g, shell, 64, { uv: y => (y + .718) / 1.353, planarAbove: .597 });
  g.group('mooring_hardware');
  hullFittings(g);
  dockingRing(g);
  lockerBase(g);
  for (let i = 0; i < 4; i++) chainStrap(g, turn * i / 4, i);
  g.group('mooring_tire');
  tire(g);
  g.group('mooring_lid');
  lockerLid(g);
  g.group('mooring_rope');
  rope(g);
  return { g, collisions: {
    mooring_displacement: hullPoints(shell.slice(0, -1), 20),
    mooring_ring_sector: ringSector(),
  } };
}

function hullFittings(g) {
  latheBand(g, [0, -.245, 0], 1.325, .018, 'greenWaterline');
  latheBand(g, [0, .435, 0], 1.333, .028, 'chippedIron');
  latheBand(g, [0, .508, 0], 1.305, .022, 'rust');
  latheBand(g, [0, .6, 0], 1.17, .016, 'iron');
  for (let i = 0; i < 44; i++) {
    const a = turn * i / 44;
    rivet(g, point(a, 1.324, .516), radial(a), .019, 'bolt');
    rivet(g, point(a + .034, 1.198, .605), Y, .016, 'chippedIron');
  }
  for (const a of [.48, 1.94, 3.41, 4.98]) {
    radialStrip(g, a, .026, -.17, .426, 1.352, 'chippedIron', -.004);
    for (const y of [-.13, -.036, .067, .177, .28, .385])
      rivet(g, point(a - .015, 1.348, y), radial(a), .023, 'rust');
  }
  eye(g, -.825, .11, [0, 0, 1]);
  g.pipe([-.775, .62, -.425], [-.775, .675, -.425], .094, 'iron', 14, .08);
  g.pipe([-.775, .661, -.425], [-.775, .689, -.425], .059, 'zinc', 8);
}

const ringRadius = .275, ringSection = .049;

function dockingRing(g) {
  profile(g, [[.626, .39, 'iron'], [.649, .382, 'chippedIron'], [.688, .298]], 32);
  for (const x of [-.255, .255]) {
    g.block([x, .694, 0], [.191, .059, .18], 'iron');
    g.beam([x, .71, 0], [x, 1.015, 0], .104, .16, 'redRingWear');
    g.pipe([x, .95, .085], [x, .95, -.085], .036, 'zinc', 12);
    for (const z of [-.069, .069]) rivet(g, [x, .726, z], Y, .024);
  }
  g.ring([0, 1.04, 0], Y, ringRadius, ringSection, 'redRing', 40, 9);
}

function ringSector() {
  const result = [];
  const segments = 4, circle = 8;
  for (let i = 0; i <= segments; i++) {
    const a = (i / segments - .5) * turn / 8;
    for (let j = 0; j < circle; j++) {
      const section = turn * j / circle;
      result.push(...point(a, ringRadius + ringSection * Math.cos(section), ringSection * Math.sin(section)));
    }
  }
  return result;
}

function chainStrap(g, angle, tireIndex) {
  const forward = radial(angle), across = radial(angle + Math.PI / 2);
  const stops = [[1.077, .674], [1.143, .648], [1.231, .603], [1.314, .554],
    [1.4, .504], [1.451, .443], [1.464, .36], [1.464, .269], [1.46, .168],
    [1.457, .076], [1.452, -.02], [1.446, -.116], [1.426, -.197]];
  for (let i = 0; i < stops.length; i++) {
    const [r, y] = stops[i], [nextR, nextY] = stops[Math.min(i + 1, stops.length - 1)];
    const [lastR, lastY] = stops[Math.max(0, i - 1)];
    const up = unit(sub(point(angle, lastR, lastY), point(angle, nextR, nextY)));
    const face = i % 2 === 0 ? across : unit(sub(forward, mul(up, dot(forward, up))));
    const offset = (tireIndex - 1.5) * .018 + .007 * Math.sin(i);
    chainLink(g, add(point(angle, r, y), mul(across, offset)), face, up, .055, .026,
      .009, (i + tireIndex) % 5 === 0 ? 'zinc' : 'chippedIron');
  }
  const root = point(angle, 1.078, .64);
  g.block(root, [.108, .04, .162], 'iron', [forward, Y, across]);
  g.ring(add(root, [0, .043, 0]), across, .05, .013, 'iron', 16, 6);
}

function tire(g) {
  g.ring([0, 0, 0], X, .29, .089, 'rubber', 32, 10);
  for (const x of [-.057, .059]) g.ring([x, 0, 0], X, .253, .02, 'rubberEdge', 24, 5);
  for (let i = 0; i < 20; i++) {
    const angle = turn * i / 20;
    const y = Math.cos(angle), z = Math.sin(angle);
    const outward = [0, y, z], along = [0, -z, y];
    g.block([-.034, y * .373, z * .373], [.046, .019, .043], 'rubber', [X, outward, along]);
    g.block([.034, y * .372 - z * .024, z * .372 + y * .024],
      [.05, .018, .037], 'rubberEdge', [X, outward, along]);
  }
}

function lockerBase(g) {
  g.block([.662, .638, .218], [.46, .041, .386], 'rust');
  g.block([.662, .706, .224], [.388, .148, .305], 'locker');
  g.block([.662, .777, .224], [.413, .029, .329], 'chippedIron');
  for (const x of [.553, .772]) {
    g.pipe([x - .053, .79, .393], [x + .053, .79, .393], .027, 'iron', 10);
    rivet(g, [x, .662, .394], Y, .023, 'zinc');
  }
  g.block([.679, .731, .063], [.049, .064, .031], 'iron');
}

function lockerLid(g) {
  g.block([0, .01, -.172], [.419, .038, .354], 'locker');
  g.block([0, .031, -.178], [.38, .019, .304], 'iron');
  g.block([.021, -.022, -.34], [.051, .048, .025], 'chippedIron');
  for (const x of [-.147, .142]) rivet(g, [x, .037, -.282], Y, .019);
  tube(g, [[-.075, .041, -.279], [-.068, .08, -.279], [.064, .081, -.277],
    [.077, .039, -.276]], .012, 'iron', 8);
}

function rope(g) {
  const last = coil(g, [0, .019, 0], 2.5, .11, .074, .016);
  tube(g, [last, add(last, [-.074, -.004, -.063]), [-.3, .015, -.127],
    [-.375, .023, -.056], [-.452, .018, .002]], .0145, 'rope', 8);
  for (const z of [-.008, .002, .012])
    g.pipe([-.443, .019, .002], [-.484, .016, z], .0038, 'rope', 5);
}
