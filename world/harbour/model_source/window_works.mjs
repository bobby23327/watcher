import {Asset, save} from './mesh.mjs';
import {casing, cleat, coil} from './boatwright.mjs';

const models = new URL('../models/', import.meta.url);
const slabDepth = 0.32;

function terrace(g, x, z, width, depth, cut = 0.28) {
  casing(g, x, z, [[-slabDepth,width,depth,cut],[0,width,depth,cut]], ['masonry']);
}

function pier(g, x, z, toe, width = 0.54) {
  g.block([x,(toe-slabDepth)/2,z], [width,-toe-slabDepth,width], 'masonry');
  g.block([x,-0.42,z], [width+0.30,0.28,width+0.30], 'oxide');
}

function sill(g, a, b) {
  g.beam(a, b, 0.20, 0.34, 'beam');
}

function rail(g, points) {
  for (const [x,z] of points) g.pipe([x,0,z],[x,1,z],0.042,'oxide');
  for (const h of [0.50,0.96]) g.cable(points.map(([x,z])=>[x,h,z]),0.031,'beam');
}

// Trail joints follow the crossfall of the crossing rock path at their outer corners.
function trailJoint(g, top, finish) {
  const bottom = top.map(([x,y,z]) => [x,y-slabDepth,z]);
  g.face(top.slice(0,3),finish);
  g.face([top[0],top[2],top[3]],finish);
  g.face(bottom.toReversed(),finish);
  for(let i=0;i<4;i++){
    const j=(i+1)%4;
    g.face([bottom[i],bottom[j],top[j],top[i]],finish);
  }
}

function dieselWorks() {
  const g = new Asset('window_diesel');
  g.group('GeneratorApron-col');
  terrace(g, 0, 0, 6.6, 5.4);
  terrace(g, -1.96, 3.68, 2.62, 2.54);
  g.group('RockSockets');
  for (const [x,z,toe] of [[-2.6,-2,-8],[2.6,-2,-6],[-2.6,2,-9],[2.6,2,-5],[-2.5,4.4,-3]])
    pier(g, x, z, toe);
  for (const x of [-2.6,2.6]) sill(g,[x,-0.52,-2.3],[x,-0.52,2.5]);
  for (const z of [-2,2]) sill(g,[-3.1,-0.52,z],[3.1,-0.52,z]);
  g.group('WindbreakAndRoof-col');
  g.block([0,1.26,-2.12],[5.95,2.52,0.15],'teal');
  for (const x of [-2.88,2.88]) {
    g.block([x,1.28,-0.7],[0.13,2.56,2.95],'teal');
    g.block([x,1.52,1.88],[0.14,3.04,0.14],'oxide');
    g.beam([x,2.39,-2.22],[x,3.08,2.12],0.15,0.15,'beam');
  }
  roof(g,6.30,4.66,2.82,0.15,'roof');
  engine(g);
  return g;
}

function roof(g,width,depth,height,slope,finish) {
  const c=1/Math.hypot(1,slope), s=slope*c;
  const axes=[[1,0,0],[0,c,-s],[0,s,c]];
  g.block([0,height,0],[width,0.15,depth/c],finish,axes);
  for(let x=-width/2+0.13;x<width/2;x+=0.42)
    g.beam([x,height+0.09-slope*depth/2,-depth/2],[x,height+0.09+slope*depth/2,depth/2],0.035,0.032,'hardware');
}

function engine(g) {
  g.group('DieselBlock-col');
  casing(g,0,-0.55,[[0,3.40,1.61,0.18],[0.26,3.40,1.61,0.18],[0.35,3.18,1.44,0.16]],['beam','oxide']);
  g.block([-0.22,0.73,-0.52],[2.30,0.78,1.06],'teal');
  g.pipe([0.87,0.77,-0.51],[1.55,0.77,-0.51],0.50,'beam',22);
  for(const x of [-1.04,-0.59,-0.14,0.31]) {
    g.pipe([x,0.97,-0.52],[x,1.35,-0.52],0.21,'oxide',12);
    g.block([x,1.35,-0.52],[0.38,0.13,0.55],'teal');
    g.cable([[x,1.36,-0.55],[x,1.52,-0.56],[x,1.52,-0.87]],0.033,'hardware');
  }
  g.cable([[-1.14,1.51,-0.87],[0.75,1.51,-0.87],[0.88,1.68,-0.87],[0.88,4.62,-0.87]],0.115,'beam',14);
  g.pipe([0.88,4.58,-0.87],[0.88,4.70,-0.87],0.19,'oxide',16);
  g.block([-1.44,1.07,0.16],[0.62,0.62,0.22],'ochre');
  g.pipe([-1.44,1.2,0.27],[-1.44,1.2,0.31],0.12,'ivory',18);
  g.block([-1.44,1.20,0.32],[0.03,0.12,0.015],'red');
  g.block([-1.33,0.92,0.31],[0.11,0.11,0.055],'marker');
  g.block([-2.70,2.38,1.88],[0.34,0.12,0.18],'amber');
  g.pipe([-2.85,2.45,-1.80],[-2.85,2.45,1.80],0.025,'hardware');
}

function landing() {
  const g = new Asset('window_sounding');
  g.group('SoundingGrillage-col');
  trailJoint(g,[[-0.95,0.06,0.62],[-0.95,0,2.1],[0.95,0,2.1],[0.95,-0.26,0.62]],'timber');
  g.block([0,-0.12,2.93],[2.2,0.24,1.70],'timber');
  g.block([0,-0.12,5.79],[4.20,0.24,4.10],'timber');
  g.group('RockAnchoredBrackets');
  for(const side of [-1,1]) {
    const x=side*0.91;
    pier(g,x,2.5,side<0?-8:-3);
    sill(g,[x,-0.38,0.6],[x,-0.38,7.76]);
    sill(g,[x,-3.05,2.5],[x,-0.38,7.34]);
    sill(g,[x,-1.7,2.5],[side*1.88,-0.38,5.2]);
  }
  g.group('SoundingDerrick-col');
  for(const x of [-1.82,1.82]){
    g.beam([x,0.06,7.46],[x*0.6,3.25,8.30],0.18,0.18,'ochre');
    g.beam([x,0.06,4.1],[x*0.6,3.25,8.30],0.14,0.11,'beam');
    g.block([x,0.08,7.46],[0.41,0.16,0.46],'oxide');
  }
  g.beam([-1.32,3.25,8.30],[1.32,3.25,8.30],0.18,0.20,'ochre');
  g.pipe([-0.14,3.07,8.32],[0.14,3.07,8.32],0.26,'hardware',24);
  g.group('ArmouredLead');
  g.cable([[0,1.32,6.22],[0,3.30,8.21],[0,3.31,8.37],[0,3.09,8.57]],0.03,'tire');
  rail(g,[[-1.95,4.05],[-1.95,5.6],[-1.95,7.37]]);
  rail(g,[[1.95,4.05],[1.95,5.6],[1.95,7.37]]);
  return g;
}

function quayBollard() {
  const g=new Asset('window_bollard');
  g.group('TowingPost-col');
  casing(g,0,0,[[-0.10,0.52,0.60,0.07],[0.07,0.52,0.60,0.07]],['oxide']);
  g.pipe([0,0.07,0],[0,0.65,0],0.14,'beam',16);
  g.pipe([0,0.55,0],[0,0.72,0],0.19,'ochre',16);
  g.group('SpringLine');
  cleat(g,-0.04,0.02,0.57,0.52);
  coil(g,[-0.03,0.04,-0.59],3,0.08,0.12,0.017);
  return g;
}

function acousticLedge() {
  const g = new Asset('window_acoustic_ledge');
  g.group('ListenPlatform-col');
  terrace(g,0,0,6.0,6.3);
  trailJoint(g,[[2.91,0,-0.9],[2.91,0,0.9],[5.15,-0.20,0.90],[5.15,0.04,-0.90]],'masonry');
  g.group('SeaRail-col');
  rail(g,[[-1.2,-2.99],[-2.79,-2.99],[-2.83,0],[-2.79,2.99],[-1.2,2.99]]);
  g.group('AnchoredTruss');
  for(const z of [-2.48,2.48]){
    sill(g,[-2.85,-0.48,z],[2.8,-0.48,z]);
    sill(g,[-2.6,-0.53,z],[3.5,-4.2,z]);
    sill(g,[0.85,-0.52,z],[3.5,-4.2,z]);
    pier(g,3.5,z,z<0?-10:-5,0.74);
    g.block([3.5,-4.19,z],[0.9,0.48,0.9],'oxide');
  }
  return g;
}

function observationRoom() {
  const g=new Asset('window_observatory');
  g.group('RelayTerrace-col');
  terrace(g,0,0,7.25,6.65);
  terrace(g,5.16,2.76,3.20,1.76,0.12);
  terrace(g,9,2.44,5.15,5.80,0.22);
  terrace(g,11.84,0.96,1.86,1.38,0.12);
  trailJoint(g,[[8.16,0,5.17],[8.16,-0.09,5.75],[9.84,-0.22,5.75],[9.84,0,5.17]],'masonry');
  trailJoint(g,[[3.92,0,3.48],[3.92,-0.34,5.60],[5.72,-0.25,5.68],[5.72,0,3.48]],'masonry');
  g.group('ScarpFootings');
  for(const [x,z,toe] of [[-2.8,-2,-9],[-2.8,2.5,-11],[2.8,-2,-11],[2.8,2.5,-11],[6.9,2.5,-9],[10.5,0,-5],[10.5,4.9,-3]])
    pier(g,x,z,toe);
  for(const z of [-2,2.5]) sill(g,[-3.28,-0.50,z],[3.3,-0.50,z]);
  sill(g,[2.8,-0.50,2.7],[11.25,-0.50,2.7]);
  roomShell(g);
  return g;
}

function roomShell(g) {
  g.group('WindRecorderShell-col');
  g.block([0,1.28,-2.25],[6.08,2.56,0.18],'ivory');
  g.block([-2.96,1.3,0],[0.18,2.6,4.72],'teal');
  g.block([2.96,1.30,-0.93],[0.16,2.6,2.64],'teal');
  g.block([0,0.45,2.21],[5.95,0.90,0.13],'teal');
  g.block([0,2.24,2.21],[5.95,0.72,0.13],'ivory');
  for(const x of [-2.9,-1.45,0,1.45,2.88]) g.block([x,1.48,2.21],[0.09,1.26,0.14],'beam');
  roof(g,6.52,4.95,2.78,-0.09,'teal');
  g.group('RecorderDesk-col');
  g.block([0,0.55,-1.66],[2.65,1.10,0.85],'beam');
  g.block([0,1.31,-1.84],[2.54,0.52,0.41],'teal');
  g.block([0.3,1.33,-1.60],[0.74,0.32,0.035],'marker');
  for(const x of [-0.88,-0.60,-0.32,0.86])g.pipe([x,1.35,-1.65],[x,1.35,-1.59],0.085,'brass',16);
}

for(const works of [dieselWorks,landing,quayBollard,acousticLedge,observationRoom]) save(works(),models);
