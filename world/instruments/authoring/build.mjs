import {saltBloom} from './deposits.mjs';
import {saveModel} from './geometry.mjs';
import {writeFinishes} from './surfaces.mjs';
import {mirrorFooting, reflector, bunker} from './north.mjs';
import {mast, armillary, gyroCore, windRotor, discharge} from './east.mjs';

writeFinishes(new URL('../finishes/',import.meta.url));
const assets={salt_bloom:saltBloom,mirror_footing:mirrorFooting,reflector,shelter:bunker,needle_mast:mast,
  gyro_ring:armillary,gyro_core:gyroCore,wind_rotor:windRotor,corona_discharge:discharge};
for(const [name,build] of Object.entries(assets)) {
  saveModel(build(),new URL('../models/'+name+'.glb',import.meta.url));
}
