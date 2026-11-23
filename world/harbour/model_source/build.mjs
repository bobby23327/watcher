import {generateSurfaces} from './surfaces.mjs';
import {save} from './mesh.mjs';
import {bridge,winch,workLight,buoy} from './bridge.mjs';
import {dieselShed,oilBarrel,crate,souwester,yard} from './station.mjs';
import {jetty,chainEye,crystals} from './foreshore.mjs';

const materials=new URL('../materials/',import.meta.url);
const models=new URL('../models/',import.meta.url);
generateSurfaces(materials);
for(const model of [bridge,winch,workLight,buoy,dieselShed,oilBarrel,crate,souwester,yard,jetty,chainEye,crystals])
  save(model(),models);
