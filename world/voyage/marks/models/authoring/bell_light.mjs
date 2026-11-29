import { Y, add, mul } from '../../../../harbour/model_source/mesh.mjs';
import { tube } from '../../../../harbour/model_source/boatwright.mjs';
import { buoy, eye, hullPoints, latheBand, point, profile, radial, radialStrip, rivet, turn } from './geometry.mjs';

const plating = [
  [-1.11, .40, 'enamel'], [-1.06, .61, 'enamel'], [-.67, .93, 'enamel'],
  [-.38, 1.023, 'enamel'], [-.11, 1.086, 'enamel'], [.09, 1.103, 'enamel'],
  [.43, 1.095, 'enamel'], [.47, 1.076, 'enamel'], [.61, .89, 'enamel'],
  [.638, .75, 'enamel'], [.644, .14],
];

export function bellLight() {
  const g = buoy('bell_light');
  g.group('bell_hull');
  profile(g, plating, 48, { uv: y => (y + 1.11) / 1.754, planarAbove: .61 });
  g.group('bell_reflectors');
  reflectors(g);
  g.group('bell_fittings');
  drumFittings(g);
  ladder(g);
  bellCasting(g);
  lanternCase(g);
  g.group('bell_tower_leg');
  towerLeg(g);
  g.group('bell_tower_braces');
  towerBraces(g);
  g.group('bell_clapper');
  clapper(g);
  g.group('bell_glass');
  fresnelSleeve(g);
  g.group('bell_lamp');
  profile(g, [[-.122, .093, 'geometryOnly'], [-.075, .13, 'geometryOnly'],
    [.078, .123, 'geometryOnly'], [.116, .092]], 28);
  return { g, collisions: { bell_displacement: hullPoints(plating.slice(0, -1), 16) } };
}

function reflectors(g) {
  for (const angle of [.12, 1.71, 3.28, 4.82]) {
    radialStrip(g, angle - .073, .081, .177, .392, 1.111, 'stripe', .012);
    radialStrip(g, angle + .054, .072, .192, .39, 1.11, 'stripe', -.006);
  }
}

function drumFittings(g) {
  latheBand(g, [0, -.122, 0], 1.077, .024, 'greenWaterline');
  latheBand(g, [0, .423, 0], 1.09, .023, 'chippedIron');
  latheBand(g, [0, .451, 0], 1.083, .014, 'rust');
  latheBand(g, [0, .619, 0], .843, .018, 'iron');
  for (let i = 0; i < 40; i++) {
    const a = turn * i / 40;
    rivet(g, point(a, 1.099, .405), radial(a));
    rivet(g, point(a + .033, 1.088, -.095), radial(a), .018, 'chippedIron');
  }
  for (const a of [.67, 2.69, 4.31, 5.64]) {
    radialStrip(g, a, .044, -.106, .407, 1.105, 'chippedIron', .007);
    for (const y of [-.043, .047, .137, .227, .319])
      rivet(g, point(a + .017, 1.105, y), radial(a), .019);
  }
  profile(g, [[.638, .385, 'iron'], [.656, .382, 'iron'], [.675, .33]], 24);
  for (let i = 0; i < 8; i++) rivet(g, point(turn * i / 8, .34, .662), Y, .024, 'zinc');
  eye(g, -1.222, .11);
}

function ladder(g) {
  for (const x of [-.192, .192]) {
    tube(g, [[x, -.46, -1.074], [x, -.35, -1.138], [x, .55, -1.147],
      [x, .81, -1.08], [x, 1.014, -.92], [x, 1.035, -.822], [x, .88, -.765],
      [x, .648, -.742]], .026, 'iron', 9);
    g.beam([x, -.27, -.999], [x, -.26, -1.139], .073, .057, 'chippedIron');
    g.beam([x, .445, -1.04], [x, .445, -1.144], .077, .06, 'chippedIron');
    g.block([x, .642, -.742], [.113, .045, .11], 'iron');
  }
  for (const y of [-.295, -.103, .094, .291, .493]) {
    g.pipe([-.191, y, -1.146], [.191, y, -1.146], .025, 'zinc', 9);
    g.block([.006, y + .019, -1.15], [.283, .015, .053], 'iron');
  }
}

function bellCasting(g) {
  profile(g, [[1.486, .388, 'bellLip'], [1.512, .399, 'bellLip'],
    [1.551, .375, 'bellBronze'], [1.601, .327, 'bellBronze'], [1.689, .285, 'bellBronze'],
    [1.818, .244, 'bellBronze'], [1.916, .225, 'bellBronze'], [1.981, .171, 'bellBronze'],
    [2.004, .09, 'bellBronze'], [2.006, .038, 'insideBell'],
    [1.995, .077, 'insideBell'], [1.938, .144, 'insideBell'],
    [1.829, .198, 'insideBell'], [1.702, .241, 'insideBell'], [1.601, .283, 'insideBell'],
    [1.551, .326, 'insideBell'], [1.486, .344, 'bellLip'], [1.486, .388]], 40, { capped: false });
  latheBand(g, [0, 1.572, 0], .359, .017, 'bellLip');
  latheBand(g, [0, 1.916, 0], .224, .008, 'bellLip');
  g.pipe([0, 1.989, 0], [0, 2.115, 0], .068, 'brass', 14, .044);
  g.block([0, 2.113, 0], [.22, .089, .107], 'iron');
  g.pipe([-.145, 2.102, 0], [.145, 2.102, 0], .026, 'zinc', 10);
}

function towerLeg(g) {
  const foot = [.753, .656, 0], crown = [.281, 2.821, 0];
  g.beam(foot, crown, .081, .058, 'iron');
  g.beam(add(foot, [.027, 0, .036]), add(crown, [.027, 0, .036]), .025, .084, 'chippedIron');
  g.block([.753, .647, 0], [.243, .068, .192], 'iron');
  for (const z of [-.063, .063]) rivet(g, [.818, .681, z], Y, .025, 'zinc');
  for (const y of [.757, 1.09, 1.37, 2.05, 2.56, 2.74]) {
    const r = .753 + (.281 - .753) * (y - .656) / (2.821 - .656);
    rivet(g, [r + .04, y, .012], [1, 0, 0], .025);
  }
}

function towerBraces(g) {
  for (let i = 0; i < 3; i++) {
    const a = turn * i / 3, b = turn * (i + 1) / 3;
    g.beam(point(a, .707, .87), point(b, .593, 1.427), .037, .052, 'iron');
    g.beam(point(b, .433, 2.134), point(a, .33, 2.59), .04, .043, 'chippedIron');
    g.beam(point(a, .698, .914), point(b, .698, .914), .054, .071, 'iron');
    g.beam(point(a, .397, 2.287), point(b, .397, 2.287), .057, .077, 'iron');
    g.beam(point(a, .438, 2.102), [0, 2.102, 0], .066, .08, 'iron');
  }
}

function clapper(g) {
  g.ring([0, -.035, 0], [1, 0, 0], .034, .009, 'iron', 16, 6);
  g.pipe([0, -.058, 0], [0, -.485, 0], .016, 'iron', 9);
  profile(g, [[-.582, .025, 'iron'], [-.563, .056, 'iron'], [-.519, .077, 'bolt'],
    [-.466, .066, 'iron'], [-.44, .025]], 16);
}

function lanternCase(g) {
  profile(g, [[2.755, .273, 'chippedIron'], [2.775, .362, 'iron'], [2.804, .37, 'iron'],
    [2.844, .338, 'chippedIron'], [2.875, .265, 'iron'], [2.898, .238]], 40);
  profile(g, [[3.155, .242, 'iron'], [3.177, .291, 'iron'], [3.22, .295, 'chippedIron'],
    [3.274, .248, 'iron'], [3.323, .169, 'iron'], [3.346, .084]], 40);
  g.ring([0, 3.376, 0], [0, 0, 1], .047, .012, 'iron', 20, 6);
  for (let i = 0; i < 5; i++) {
    const a = .2 + turn * i / 5;
    g.pipe(point(a, .247, 2.889), point(a, .247, 3.176), .018, 'iron', 8);
    rivet(g, point(a, .296, 2.862), Y, .022, 'zinc');
  }
  for (let i = 0; i < 12; i++) {
    const a = turn * i / 12;
    g.beam(point(a, .285, 3.232), point(a, .238, 3.269), .033, .018, 'rust');
  }
}

function fresnelSleeve(g) {
  const rows = [[-.148, .204, 'geometryOnly'], [-.148, .237, 'geometryOnly']];
  for (let i = 0; i < 7; i++) {
    const y = -.145 + i * .041;
    const radius = .225 + .016 * (1 - Math.abs(i - 3) / 3);
    rows.push([y + .031, radius, 'geometryOnly'], [y + .039, radius - .016, 'geometryOnly']);
  }
  rows.push([.143, .218, 'geometryOnly'], [.143, .199, 'geometryOnly'], [-.148, .204]);
  profile(g, rows, 48, { capped: false });
}
