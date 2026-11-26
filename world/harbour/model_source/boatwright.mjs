import {add, cross, mul, sub, unit} from './mesh.mjs';

// A clockwise plan seen in X/Z has its face normal pointing up in glTF.
export function clippedPlan(x, z, width, depth, corner) {
  const w = width / 2, d = depth / 2, c = corner;
  return [[-w,-d+c],[-w,d-c],[-w+c,d],[w-c,d],[w,d-c],[w,-d+c],[w-c,-d],[-w+c,-d]]
    .map(([dx,dz]) => [x + dx, z + dz]);
}

export function loft(g, rings, materials) {
  if (rings.length !== materials.length + 1 || rings.some(r => r.length !== rings[0].length))
    throw new RangeError('Every loft interval needs a finish and matching section vertices.');
  g.face([...rings[0]].reverse(), materials[0]);
  for (let layer = 0; layer < materials.length; layer++) {
    const bottom = rings[layer], top = rings[layer + 1];
    for (let i = 0; i < bottom.length; i++) {
      const next = (i + 1) % bottom.length;
      g.face([bottom[i], bottom[next], top[next], top[i]], materials[layer]);
    }
  }
  g.face(rings.at(-1), materials.at(-1));
}

export function casing(g, x, z, sections, finishes) {
  const rings = sections.map(([y, width, depth, radius, rake = 0]) =>
    clippedPlan(x, z + rake, width, depth, radius).map(([u,v]) => [u,y,v]));
  loft(g, rings, finishes);
}

export function cleat(g, x, y, z, length) {
  const foot = length * 0.23, height = length * 0.33;
  casing(g, x, z, [[y,foot*1.6,length*0.74,0.014],[y+0.025,foot*1.5,length*0.73,0.014]], ['beam']);
  for (const side of [-1, 1]) {
    const root = [x,y+0.022,z+side*length*0.16];
    const crook = [x,y+height,z+side*length*0.25];
    g.pipe(root, crook, foot*0.43, 'beam', 10, foot*0.53);
    g.pipe(crook, [x,y+height+0.025,z+side*length*0.50], foot*0.55,'hardware',10,foot*0.29);
  }
  g.pipe([x,y+height,z-length*0.25],[x,y+height,z+length*0.25],foot*0.51,'hardware');
}

export function coil(g, centre, turns, radius, length, cord) {
  const points = [];
  const samples = 24;
  for (let i = 0; i <= turns * samples; i++) {
    const t = i / samples, angle = t * 2 * Math.PI;
    const growth = t * cord * 1.87;
    points.push(add(centre, [(radius+growth)*Math.cos(angle),cord*0.18*Math.sin(2*angle),
      (length+growth)*Math.sin(angle)+0.012*Math.sin(2*angle)]));
  }
  tube(g, points, cord, 'rope', 7);
  return points.at(-1);
}

// Mitred rings keep bent rails and rope turns continuous without overlapping end caps.
export function tube(g, points, radius, finish, sides = 10) {
  let previousRadial;
  const rings = points.map((point, i) => {
    const tangent = unit(sub(points[Math.min(i+1, points.length-1)], points[Math.max(i-1, 0)]));
    const across = previousRadial ?? (Math.abs(tangent[1]) > 0.96 ? [1,0,0] : [0,1,0]);
    const vertical = unit(cross(tangent, across));
    const radial = unit(cross(vertical, tangent));
    previousRadial = radial;
    return Array.from({length:sides}, (_, k) => {
      const a = 2*Math.PI*k/sides;
      return add(point, add(mul(radial,radius*Math.cos(a)),mul(vertical,radius*Math.sin(a))));
    });
  });
  loft(g, rings, Array(rings.length-1).fill(finish));
}
