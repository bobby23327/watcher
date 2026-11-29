import { mkdirSync, writeFileSync } from 'node:fs';
import { bellLight } from './bell_light.mjs';
import { writeFinishes } from './finishes.mjs';
import { finishes } from './geometry.mjs';
import { mooringDrum } from './mooring_drum.mjs';
import { whistleSpar } from './whistle_spar.mjs';

const scratch = new URL('../../../../../.godot/buoy-bake/', import.meta.url);
mkdirSync(scratch, { recursive: true });

const meshes = {}, collisions = {};
for (const { g, collisions: shapes } of [bellLight(), whistleSpar(), mooringDrum()]) {
  for (const [name, surfaces] of g.parts) {
    if (surfaces.size) meshes[name] = Object.fromEntries(surfaces);
  }
  Object.assign(collisions, shapes);
}

const catalogue = { finishes, textures: writeFinishes(scratch), meshes, collisions };
writeFileSync(new URL('catalogue.json', scratch), JSON.stringify(catalogue));
