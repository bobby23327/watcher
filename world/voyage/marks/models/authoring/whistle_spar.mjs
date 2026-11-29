import { Y, add, mul } from '../../../../harbour/model_source/mesh.mjs';
import { tube } from '../../../../harbour/model_source/boatwright.mjs';
import { buoy, collars, eye, hullPoints, latheBand, plate, point, profile, radial, rivet, turn } from './geometry.mjs';

const floatSections = [
  [-.647, .126, 'tar'], [-.49, .208, 'tar'], [-.229, .311, 'yellow'],
  [-.041, .326, 'yellow'], [.11, .293, 'yellow'], [.193, .16, 'iron'], [.205, .12],
];

export function whistleSpar() {
  const g = buoy('whistle_spar');
  g.group('spar_float');
  floatBody(g);
  pressureTube(g);
  g.group('spar_mast');
  ironMast(g);
  whistle(g);
  g.group('spar_vane');
  vane(g);
  g.group('spar_flag');
  signalFlag(g);
  const hull = [[-4.05, .137], [-3.87, .161], [-3.60, .108], ...floatSections];
  return { g, collisions: { spar_displacement: hullPoints(hull, 12) } };
}

function floatBody(g) {
  profile(g, floatSections, 36);
  latheBand(g, [0, -.044, 0], .321, .019, 'iron');
  latheBand(g, [0, .125, 0], .266, .015, 'rust');
  for (let i = 0; i < 14; i++) {
    const a = turn * i / 14;
    rivet(g, point(a, .325, -.074), radial(a), .019, 'chippedIron');
  }
  collars(g, [-.583, -.448], .157, 'zinc');
}

function pressureTube(g) {
  profile(g, [[-3.81, .117, 'tar'], [-3.57, .113, 'iron'], [-2.02, .111, 'tar'],
    [-.62, .121, 'iron'], [-.49, .126]], 24);
  for (const y of [-3.5, -3.0, -2.5, -2.0, -1.5, -1.0]) {
    collars(g, [y], .119, 'scale');
    collars(g, [y - .054], .118, 'iron');
  }
  profile(g, [[-4.051, .098, 'brass'], [-4.048, .158, 'brass'], [-4.011, .172, 'brass'],
    [-3.973, .157, 'brass'], [-3.832, .124, 'brass'], [-3.8, .142, 'brass'],
    [-3.756, .141, 'brass'], [-3.748, .097, 'mouth'], [-4.051, .098]], 32, { capped: false });
  g.pipe([0, -3.977, 0], [0, -3.971, 0], .099, 'mouth', 28);
  for (let i = 0; i < 6; i++) {
    const a = turn * i / 6;
    rivet(g, point(a, .126, -3.78), radial(a), .018, 'zinc');
  }
  eye(g, -4.096, .062, [1, 0, 0], 'iron');
}

function ironMast(g) {
  profile(g, [[.11, .143, 'iron'], [.193, .144, 'iron'], [.223, .128, 'yellow'],
    [.649, .112, 'yellow'], [.704, .101, 'tar'], [1.11, .088, 'tar'],
    [1.134, .087, 'yellow'], [1.766, .073, 'yellow'], [1.795, .071, 'tar'],
    [2.41, .059, 'tar'], [2.473, .051, 'yellow'], [2.806, .042, 'iron'],
    [2.862, .061, 'iron'], [2.892, .044]], 28);
  for (const [y, r] of [[.245, .138], [.705, .112], [1.151, .097], [1.785, .087], [2.451, .067]])
    collars(g, [y], r, 'zinc');
  for (const [y, r] of [[.754, .101], [1.194, .087], [1.876, .071]])
    rivet(g, [0, y, -r], [0, 0, -1], .02);
}

function whistle(g) {
  const x = .18, z = .062;
  const center = [x, 0, z];
  tube(g, [[.084, .368, z], [.162, .387, z], [x, .413, z], [x, .52, z]], .039, 'brass', 11);
  profile(g, [[.474, .053, 'brass'], [.507, .078, 'brass'], [.551, .077, 'brass'],
    [.618, .058, 'brass'], [.655, .069, 'brass'], [.74, .075, 'brass'],
    [.772, .09, 'brass'], [.804, .09, 'mouth'], [.804, .064, 'mouth'],
    [.743, .053, 'mouth'], [.719, .038]], 30, { center, capped: false });
  g.pipe(add(center, [0, .719, 0]), add(center, [0, .725, 0]), .048, 'mouth', 18);
  latheBand(g, add(center, [0, .765, 0]), .079, .008, 'brass');
  g.beam([.09, .628, z], [.15, .625, z], .05, .05, 'iron');
}

function vane(g) {
  const sheet = [[-.045, .058, -.215], [.045, .058, -.215],
    [.145, .02, -.505], [-.145, .02, -.505]];
  plate(g, sheet, .051, 'iron');
  plate(g, [[-.086, .04, -.393], [.086, .04, -.393], [.115, .029, -.476],
    [-.115, .029, -.476]], .007, 'yellow');
  plate(g, [[0, .058, -.375], [0, .075, -.502], [0, -.078, -.515],
    [0, -.037, -.311]], .018, 'chippedIron');
  g.beam([0, .005, -.04], [0, .009, -.418], .058, .069, 'iron');
  g.pipe([0, -.064, 0], [0, .067, 0], .14, 'iron', 20);
  for (const x of [-.061, .066]) rivet(g, [x, .057, -.385], Y, .014, 'zinc');
}

function signalFlag(g) {
  // The outer corner was torn off and the bottom seam has started to unravel.
  const ends = [
    [.021, .013, -.01, -.378], [.038, .021, -.139, -.389], [.065, -.009, -.283, -.384],
    [.063, -.033, -.402, -.42], [.028, -.051, -.551, -.373], [-.003, -.043, -.643, -.354],
    [-.042, -.065, -.721, -.284],
  ];
  const top = ends.map(([x, y, z]) => [x, y, z]);
  const foot = ends.map(([x, , z, y], i) => [x - i * .008, y, z + i * .012]);
  const mid = top.map((p, i) => mul(add(p, foot[i]), .5));
  mid[5] = [.024, -.249, -.569];
  mid[6] = [-.019, -.19, -.667];
  flagPanels(g, [top, mid, foot]);
  for (const [i, length] of [[3, .047], [4, .034], [6, .059]]) {
    const a = foot[i], b = add(a, [-.002, .004, .023]);
    g.face([a, b, add(a, [.014, -length, .029])], 'flagFibres');
  }
  for (const y of [-.035, -.351]) {
    g.ring([0, y, 0], Y, .051, .01, 'iron', 14, 5);
    g.ring([.026, y, -.041], [1, 0, 0], .016, .004, 'brass', 12, 5);
  }
}

function flagPanels(g, rows) {
  const length = rows[0].length - 1;
  for (let j = 0; j < rows.length - 1; j++) {
    const [upper, lower] = [rows[j], rows[j + 1]];
    for (let i = 0; i < length; i++) {
      const uv = [[i / length, j / 2], [(i + 1) / length, j / 2],
        [(i + 1) / length, (j + 1) / 2], [i / length, (j + 1) / 2]];
      g.face([upper[i], upper[i + 1], lower[i + 1], lower[i]], 'flag', null, uv);
    }
  }
  const [upper, , lower] = rows;
  tube(g, upper.slice(0, -1), .007, 'flagHem', 5);
  tube(g, lower.slice(0, 4), .006, 'flagHem', 5);
}
