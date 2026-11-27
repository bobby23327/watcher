import {Asset, add, blend, cross, mul, sub, unit, Z} from './mesh.mjs';
import {casing, cleat, clippedPlan, coil, tube} from './boatwright.mjs';
import {fitWheelhouse, outboard} from './survey_wheelhouse.mjs';

// Loft stations give half breadth, keel height and sheer height from the raked stem aft.
const topsideFlare = 1.18;
export const stations = [
  [-4.10,.036,.52,1.17],[-3.93,.215,.055,1.12],[-3.57,.485,-.21,1.045],[-3.15,.755,-.365,.975],
  [-2.56,1.012,-.46,.905],[-1.72,1.181,-.505,.855],[-.76,1.267,-.515,.825],[.34,1.307,-.505,.815],
  [1.38,1.312,-.485,.815],[2.37,1.275,-.425,.825],[3.06,1.213,-.365,.85],[3.50,1.145,-.31,.875]
].map(([z, beam, keel, sheer]) => [z, beam*topsideFlare, keel, sheer]);
export const foredeckEnd = -1.81;
export const cockpitSole = .40;
export const foredeckEdgeDepth = .031;
const rampToeZ = -.99;
const finishes = ['teal','teal','beam','HullEnamel','HullEnamel','ivory','tire','timber','timber','ivory','teal'];

export function section([z, w, keel, sheer], side) {
  const chine = keel + (sheer-keel)*.29;
  const boot = Math.max(chine+.025, .035);
  const offsets = [[0,keel],[.53,keel+.085],[.84,chine],[.855,chine+.026],[.89,boot+.018],
    [.977,sheer-.232],[.990,sheer-.121],[1.017,sheer-.077],[1.012,sheer-.028],
    [.998,sheer],[.915,sheer-.012],[.845,Math.min(sheer-.03,.35)]];
  // Keep the original immersed sections and flare the plating above the boot stripe.
  return offsets.map(([fraction,y], strake) => [side*w*fraction/(strake < 5 ? topsideFlare : 1),y,z]);
}

function plateNormal(frames, station, strake, side) {
  const here = frames[station], from = frames[Math.max(0,station-1)], to = frames[Math.min(station+1,frames.length-1)];
  const along = sub(blend(to[strake],to[strake+1],.5),blend(from[strake],from[strake+1],.5));
  return mul(unit(cross(sub(here[strake+1],here[strake]),along)),side);
}

function panel(g, frames, station, strake, side) {
  const a = frames[station-1], b = frames[station], j = strake;
  const na = plateNormal(frames,station-1,j,side), nb = plateNormal(frames,station,j,side);
  const points = [a[j],a[j+1],b[j+1],b[j]], normals = [na,na,nb,nb];
  if (side < 0) { points.reverse(); normals.reverse(); }
  g.face(points,finishes[j],normals,points.map(([x,y,z]) => [(z+x*.27)/2.4,y/2.4]));
}

function shell(g) {
  for (const side of [-1,1]) {
    const frames = stations.map(s => section(s, side));
    for (let i = 1; i < frames.length; i++) {
      for (let j = 0; j < finishes.length; j++)
        panel(g,frames,i,j,side);
    }
  }
  endPlate(g, stations[0], true);
  endPlate(g, stations.at(-1), false);
}

function endPlate(g, station, bow) {
  const port = section(station,-1), starboard = section(station,1);
  // The first strake terminates at a single keel vertex.
  g.face((bow ? [port[0],port[1],starboard[1]] : [port[0],starboard[1],port[1]]), 'teal');
  for (let j = 1; j < 9; j++) {
    const face = [port[j],starboard[j],starboard[j+1],port[j+1]];
    g.face(bow ? face.reverse() : face,finishes[j]);
  }
  if (!bow) {
    const inner = (p) => [p[0]*.932,p[1],p[2]-.105];
    const lip = [port[9],starboard[9],inner(starboard[9]),inner(port[9])];
    g.face(lip,'timber');
    g.face([inner(port[9]),inner(starboard[9]),inner(starboard[4]),inner(port[4])],'teal');
  }
}

export function stationAt(z) {
  const index = stations.findIndex(s => s[0] >= z);
  if (z === stations[0][0]) return stations[0];
  if (index < 1) throw new RangeError('Deck ordinate outside the loft.');
  const a = stations[index-1], b = stations[index];
  return blend(a,b,(z-a[0])/(b[0]-a[0]));
}

function paintedMark(g, side, points) {
  const plate = points.map(([u,v]) => {
    const z = -1.94-side*u*1.24, y = .31+v*1.32;
    const index = stations.findIndex(s => s[0] >= z);
    const a = stations[index-1], b = stations[index];
    const fraction = (z-a[0])/(b[0]-a[0]);
    const [lowA,highA] = section(a,side).slice(4,6);
    const [lowB,highB] = section(b,side).slice(4,6);
    const low = blend(lowA,lowB,fraction), high = blend(highA,highB,fraction);
    const diagonal = side > 0 ? blend(lowA,highB,fraction) : blend(highA,lowB,fraction);
    const [start,end] = y < diagonal[1] ? [low,diagonal] : [diagonal,high];
    return [blend(start,end,(y-start[1])/(end[1]-start[1]))[0]+side*.006,y,z];
  });
  g.face(plate,'ivory');
}

function hullNumber(g, side) {
  const strokes = [
    [[0,.16],[.035,0],[.068,0],[.037,.16]], [[.035,0],[.068,0],[.105,.13],[.078,.13]],
    [[.077,.13],[.108,0],[.139,0],[.106,.13]], [[.108,0],[.139,0],[.179,.16],[.146,.16]],
    [[.23,.068],[.29,.068],[.29,.088],[.23,.088]],
    [[.35,.014],[.378,.014],[.378,.148],[.35,.148]], [[.386,.134],[.445,.134],[.445,.16],[.386,.16]],
    [[.45,.015],[.478,.015],[.478,.146],[.45,.146]], [[.38,0],[.444,0],[.444,.025],[.38,.025]],
    [[.52,.133],[.638,.133],[.638,.16],[.52,.16]], [[.543,0],[.577,0],[.635,.127],[.600,.127]],
  ];
  for (const stroke of strokes) paintedMark(g,side,stroke);
}

export function deckHalfBeam(station, height) {
  const [cap, lining] = section(station,1).slice(-2);
  return blend(cap,lining,(cap[1]-height)/(cap[1]-lining[1]))[0];
}

function sole(g) {
  const top = cockpitSole;
  const stern = stations.at(-1)[0]-.105;
  const rows = [foredeckEnd,...stations.map(([z]) => z).filter(z => z > foredeckEnd && z < stern),stern];
  const planksPerSide = 9;
  for (let i = -planksPerSide; i < planksPerSide; i++) {
    for (let r = 1; r < rows.length; r++) {
      const edges = z => {
        const width = deckHalfBeam(stationAt(z),top);
        return [width*i/planksPerSide,width*(i+1)/planksPerSide];
      };
      const a = edges(rows[r-1]), b = edges(rows[r]);
      const quad = [[a[0],top,rows[r-1]],[b[0],top,rows[r]],[b[1],top,rows[r]],[a[1],top,rows[r-1]]];
      g.face(quad, 'timber', null, quad.map(([u,,v]) => [v*.54+i*.49,u*.8+i*.13]));
    }
  }
  for (const s of [-1,1])
    g.beam([s*.84,top-.055,foredeckEnd+.08],[s*.84,top-.055,stern-.02],.08,.12,'pile');
}

function deckPoint(station, fraction) {
  const edgeY = station[3]-foredeckEdgeDepth;
  return [fraction*deckHalfBeam(station,edgeY),edgeY+.025*(1-Math.abs(fraction)),station[0]];
}

export function foredeckRamp() {
  const bulkhead = stationAt(foredeckEnd);
  const top = deckPoint(bulkhead,.68)[1];
  return [
    [[.65,cockpitSole,rampToeZ],[deckHalfBeam(stationAt(rampToeZ),cockpitSole),cockpitSole,rampToeZ]],
    [[.47,top,foredeckEnd],[deckHalfBeam(bulkhead,top),top,foredeckEnd]],
  ];
}

function ramp(g) {
  const [aft,fore] = foredeckRamp();
  const point = (side, t) => blend(aft[side],fore[side],t);
  const planks = 5;
  for (let i = 0; i < planks; i++) {
    const a = i/planks, b = (i+1)/planks;
    const face = [point(0,b),point(0,a),point(1,a),point(1,b)];
    g.face(face,'timber',null,face.map(([x,,z]) => [x*.8+i*.37,z*.54+i*.49]));
  }
  g.face([aft[0],fore[0],[fore[0][0],cockpitSole,foredeckEnd]],'teal');
}

function foredeck(g) {
  const rows = [...stations.filter(s => s[0] < foredeckEnd),stationAt(foredeckEnd)];
  for (let r = 1; r < rows.length; r++) {
    for (let i = -4; i < 4; i++) {
      const a = i/4, b = (i+1)/4;
      const q = [deckPoint(rows[r-1],a),deckPoint(rows[r],a),deckPoint(rows[r],b),deckPoint(rows[r-1],b)];
      g.face(q,'timber',null,q.map(([x,,z]) => [z*.49+i*.16,x*.7+i*.37]));
    }
  }
  const stern = rows.at(-1), soleBeam = deckHalfBeam(stern,cockpitSole);
  for (const side of [-1,1]) {
    const face = [[0,cockpitSole,foredeckEnd],[side*soleBeam,cockpitSole,foredeckEnd],
      deckPoint(stern,side),deckPoint(stern,0)];
    g.face(side > 0 ? face : face.toReversed(),'teal');
  }
  const hatchZ = -2.73, hatchTop = stationAt(hatchZ)[3]+.036;
  casing(g,0,hatchZ,[[hatchTop-.07,.91,.72,.095],[hatchTop-.018,.93,.74,.10],[hatchTop,.86,.67,.085]],['beam','ivory']);
  for (const x of [-.28,.28]) g.block([x,hatchTop+.011,hatchZ-.255],[.11,.023,.068],'hardware');
  g.pipe([-.09,hatchTop+.026,hatchZ+.27],[.09,hatchTop+.026,hatchZ+.27],.019,'brass');
  const cleatZ = -3.53;
  cleat(g,0,stationAt(cleatZ)[3]-.015,cleatZ,.39);
  const fairleadZ = -3.27, [,width,,sheer] = stationAt(fairleadZ);
  for (const side of [-1,1]) cleat(g, side*width*.70, sheer-.018,fairleadZ,.21);
}

function railingBase(z, fraction) {
  const [,width,,sheer] = stationAt(z);
  return [width*fraction,sheer-.012,z];
}

function railingBases(side) {
  const bow = [-1.86,-2.37,-2.91,-3.43,-3.82].map(z => railingBase(z,.88));
  return side > 0 ? [railingBase(-.29,.98),railingBase(-1.05,.98),...bow] : bow;
}

export const bowRailPath = side => railingBases(side).map(([x,y,z]) => [side*x,y+.30,z]);

function bowRails(g) {
  for (const s of [-1,1]) {
    const path = bowRailPath(s);
    railingBases(s).forEach(([x,y,z],i) => {
      g.pipe([s*x,y-.038,z],path[i],.021,'hardware');
      g.pipe([s*x,y-.022,z],[s*x,y+.013,z],.043,'beam');
    });
    tube(g,path,.024,'hardware');
    const studZ = 3.09, [,width,,sheer] = stationAt(studZ);
    cleat(g,s*width*.86,sheer-.021,studZ,.34);
  }
}

function rescueRing(g) {
  const centre = [-.81,1.02,3.12], radius = .27, cord = .055;
  g.ring(centre,Z,radius,cord,'red',40,10);
  for (let band = 0; band < 4; band++) {
    const angle = band*Math.PI/2+.48;
    const arc = Array.from({length:6},(_,i) => add(centre,[radius*Math.cos(angle+i*.055),radius*Math.sin(angle+i*.055),0]));
    tube(g,arc,cord+.003,'ivory');
  }
  g.ring(centre,Z,radius+.073,.009,'rope',40);
  g.pipe([centre[0],cockpitSole,centre[2]+.068],[centre[0],centre[1]+.27,centre[2]+.068],.025,'hardware');
}

function boardingLadder(g, side) {
  const x = side*1.62, fore = 2.31, aft = 2.73;
  for (const z of [fore,aft]) {
    const [,width,,sheer] = stationAt(z);
    tube(g,[[side*width*.91,sheer-.022,z],[side*width*.96,sheer+.095,z],
      [x-side*.035,sheer+.08,z],[x,sheer-.036,z],[x,-.42,z]],.025,'hardware');
  }
  for (const y of [-.34,-.08,.18,.44,.70]) {
    g.pipe([x,y,fore],[x,y,aft],.022,'hardware');
    g.pipe([x,y,fore+.067],[x,y,aft-.067],.029,'tire');
  }
}

const lockerX = -.84, lockerZ = 1.32;
const lockerRows = [[cockpitSole,.58,1.42,.055],[.46,.60,1.44,.055],
  [.74,.60,1.44,.055],[.755,.64,1.48,.055],[.80,.64,1.48,.055]];

export function lockerHull() {
  return lockerRows.flatMap(([y,width,depth,corner]) =>
    clippedPlan(lockerX,lockerZ,width,depth,corner).map(([x,z]) => [x,y,z]));
}

function deckLocker(g) {
  casing(g,lockerX,lockerZ,lockerRows,['beam','teal','beam','timber']);
  for (const z of [lockerZ-.49,lockerZ+.49]) {
    g.block([lockerX+.305,.694,z],[.018,.085,.10],'beam');
    g.pipe([lockerX+.324,.697,z-.033],[lockerX+.324,.697,z+.033],.012,'brass');
  }
}

export function surveyLaunch() {
  const g = new Asset('survey_launch',{HullEnamel:'red',CabinEnamel:'ivory',HelmVarnish:'timber'});
  shell(g);
  for (const side of [-1,1]) hullNumber(g,side);
  sole(g);
  foredeck(g);
  ramp(g);
  bowRails(g);
  fitWheelhouse(g);
  outboard(g);
  rescueRing(g);
  for (const side of [-1,1]) boardingLadder(g,side);
  deckLocker(g);
  const bitterEnd = coil(g,[.78,.418,2.67],3,.07,.156,.014);
  const [,sternBeam,,sternSheer] = stationAt(3.09);
  tube(g,[bitterEnd,[.99,.418,2.77],[1.05,.46,2.92],[sternBeam*.86,sternSheer+.01,3.09]],.014,'rope');
  return g;
}
