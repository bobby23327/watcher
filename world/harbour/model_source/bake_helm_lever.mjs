import {pathToFileURL} from 'node:url';
import {Asset, save} from './mesh.mjs';
import {loft} from './boatwright.mjs';

// Stations run up from the mechanical pivot. The four finger lanes share the nearly cylindrical middle.
const profile = [
  [0,      .043,  .043,  'tire'],
  [.009,   .043,  .043,  'tire'],
  [.021,   .032,  .032,  'tire'],
  [.043,   .020,  .020,  'tire'],
  [.055,   .017,  .017,  'tire'],
  [.055,   .0125, .0125, 'hardware'],
  [.185,   .0115, .0115, 'hardware'],
  [.189,   .016,  .016,  'hardware'],
  [.195,   .016,  .016,  'tire'],
  [.201,   .019,  .0195, 'tire'],
  [.221,   .022,  .0225, 'tire'],
  [.281,   .023,  .0235, 'tire'],
  [.303,   .024,  .0245, 'tire'],
  [.314,   .0235, .024,  'tire'],
  [.322,   .0185, .0195, 'tire'],
  [.325,   .012,  .013,  'tire'],
];

export function bakeHelmLever() {
  const lever = new Asset('helm_lever');
  lever.group('MouldedLever');
  const rings = profile.map(([height, width, depth]) => Array.from({length: 24}, (_, i) => {
    const angle = -2 * Math.PI * i / 24;
    return [width * Math.cos(angle), height, depth * Math.sin(angle)];
  }));
  loft(lever, rings, profile.slice(0, -1).map(station => station[3]));
  save(lever, new URL('../models/', import.meta.url));
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) bakeHelmLever();
