import { writeFileSync } from 'node:fs';

const atlasWidth = 1024, atlasHeight = 256;
const texture = (size, pixel) => {
  const bytes = Buffer.alloc(size[0] * size[1] * 3);
  for (let y = 0; y < size[1]; y++) {
    for (let x = 0; x < size[0]; x++) {
      const rgb = pixel(x / size[0], y / size[1], random(x, y, 81));
      bytes.set(rgb.map(channel => Math.round(Math.min(255, Math.max(0, channel)))),
        (y * size[0] + x) * 3);
    }
  }
  return bytes;
};

function random(x, y, seed) {
  let bits = Math.imul(x + seed, 374761393) + Math.imul(y - seed, 668265263);
  bits = Math.imul(bits ^ (bits >>> 13), 1274126177);
  return ((bits ^ (bits >>> 16)) >>> 0) / 4294967295;
}

const mix = (a, b, blend) => a + (b - a) * blend;
const smooth = (value, low, high) => {
  const t = Math.min(1, Math.max(0, (value - low) / (high - low)));
  return t * t * (3 - 2 * t);
};

function noise(u, v, columns, rows, seed) {
  const x = u * columns, y = v * rows;
  const ix = Math.floor(x), iy = Math.floor(y);
  const tx = smooth(x - ix, 0, 1), ty = smooth(y - iy, 0, 1);
  const sample = (dx, dy) => random((ix + dx) % columns, iy + dy, seed);
  return mix(mix(sample(0, 0), sample(1, 0), tx), mix(sample(0, 1), sample(1, 1), tx), ty);
}

function paintedSteel(u, v, grain, waterline, seed, oxidized) {
  const broad = noise(u, v, 9, 8, seed), patches = noise(u, v, 38, 22, seed + 1);
  const chips = noise(u, v, 150, 65, seed + 2), runs = noise(u, v, 104, 6, seed + 3);
  const tide = waterline + (broad - .5) * .045 + (patches - .5) * .018;
  const wet = 1 - smooth(v, tide - .11, tide + .025);
  const boundary = 1 - smooth(Math.abs(v - tide), .01, .07);
  const coating = (broad * .36 + patches * .40 + chips * .24) + boundary * .10;
  const flake = smooth(coating, .64, .76);
  const runoff = smooth(runs, .60, .93) * smooth(v, tide - .05, .84) * (1 - smooth(v, .89, 1));
  const pigment = 229 + 17 * broad + grain * 8 - wet * 38 - runoff * 37;
  return oxidized.map((primer, i) => mix(pigment - wet * (i === 0 ? 13 : 0), primer, flake));
}

function hullFinish(u, v, grain, waterline, seed, primer) {
  if (u < .5) return paintedSteel(u * 2, v, grain, waterline, seed, primer);
  const across = (u - .5) * 2;
  const fade = noise(across, v, 9, 9, seed + 51);
  const scale = noise(across, v, 87, 66, seed + 134);
  const abrasion = noise(across, v, 21, 27, seed + 159);
  const flake = smooth(.40 * fade + .35 * abrasion + .25 * scale, .65, .87);
  const shade = 218 + fade * 23 + scale * 9 + grain * 6;
  return primer.map(tone => mix(shade, tone, flake));
}

function reflector(u, v, grain) {
  const grid = Math.max(Math.sin(u * 114 * Math.PI), Math.sin((v + u / 3) * 174 * Math.PI));
  const corner = 1 - smooth(Math.min(u, v, 1 - u, 1 - v), 0, .10);
  const damage = noise(u, v, 38, 66, 25) * (.58 + .52 * corner);
  const shade = 244 + grain * 10 - grid * 8 - smooth(damage, .58, .83) * 85;
  return [shade, shade - 3, shade - 11];
}

function canvas(u, v, grain) {
  const warp = .55 * Math.sin(u * 175 * Math.PI) + .45 * Math.sin(v * 126 * Math.PI);
  const fade = noise(u, v, 7, 8, 410) * .7 + noise(u, v, 29, 27, 182) * .3;
  const grime = smooth(u, .62, 1) * smooth(v, .5, .96);
  const shade = 180 + 69 * fade + 9 * warp + grain * 7 - grime * 51;
  return [shade + 6, shade - 1, shade - 14];
}

export function writeFinishes(dir) {
  const samples = {
    bell_paint: [atlasWidth, atlasHeight, (u, v, grain) => hullFinish(u, v, grain, .633, 7, [144, 112, 100])],
    drum_paint: [atlasWidth, atlasHeight, (u, v, grain) => hullFinish(u, v, grain, .53, 285, [133, 87, 62])],
    mast_paint: [256, 128, (u, v, grain) => paintedSteel(u, v, grain, -.3, 57, [147, 112, 94])],
    reflector: [128, 256, reflector],
    canvas: [256, 128, canvas],
  };
  return Object.fromEntries(Object.entries(samples).map(([name, [x, y, pixel]]) => {
    writeFileSync(new URL(`${name}.rgb`, dir), texture([x, y], pixel));
    return [name, [x, y]];
  }));
}
