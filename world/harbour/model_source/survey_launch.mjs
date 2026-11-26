import {Asset, add, blend, cross, mul, sub, unit, Z} from './mesh.mjs';
import {casing, cleat, coil, tube} from './boatwright.mjs';
import {fitWheelhouse, outboard} from './survey_wheelhouse.mjs';

// Loft stations give half breadth, keel height and sheer height from the raked stem aft.
export const stations = [
  [-3.52,.028,.53,.96],[-3.38,.24,.05,.92],[-3.08,.51,-.19,.85],[-2.68,.76,-.34,.79],
  [-2.16,.94,-.43,.745],[-1.48,1.065,-.47,.71],[-.65,1.136,-.48,.69],[.35,1.154,-.47,.68],
  [1.28,1.147,-.45,.68],[2.15,1.116,-.40,.69],[2.77,1.065,-.34,.71],[3.15,.996,-.29,.735]
];
const finishes = ['teal','teal','beam','HullEnamel','HullEnamel','ivory','tire','timber','timber','ivory','teal'];

export function section([z, w, keel, sheer], side) {
  const chine = keel + (sheer-keel)*.32;
  const boot = Math.max(chine+.025, .035);
  const offsets = [[0,keel],[.53,keel+.085],[.84,chine],[.855,chine+.026],[.89,boot+.018],
    [.975,sheer-.195],[.996,sheer-.095],[1.017,sheer-.068],[1.012,sheer-.027],
    [.998,sheer],[.915,sheer-.012],[.845,Math.min(sheer-.03,.35)]];
  return offsets.map(([fraction,y]) => [side*w*fraction,y,z]);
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

function breadth(z) {
  const index = stations.findIndex(s => s[0] >= z);
  if (index < 1) throw new RangeError('Deck ordinate outside the loft.');
  const a = stations[index-1], b = stations[index];
  return blend(a,b,(z-a[0])/(b[0]-a[0]))[1];
}

function paintedMark(g, side, points) {
  const plate = points.map(([u,v]) => {
    const z = -1.14-side*u, y = .312+v;
    const index = stations.findIndex(s => s[0] >= z);
    const a = stations[index-1], b = stations[index];
    const offset = s => {
      const skin = section(s,side);
      return blend(skin[4],skin[5],(y-skin[4][1])/(skin[5][1]-skin[4][1]))[0];
    };
    return [offset(a)+(offset(b)-offset(a))*(z-a[0])/(b[0]-a[0])+side*.004,y,z];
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

function sole(g) {
  const pitch = .148, top = .40;
  for (let i = -7; i <= 7; i++) {
    const x = pitch*i, rows = [-1.81,-1.48,-.65,.35,1.28,2.15,2.77,3.04];
    for (let r = 1; r < rows.length; r++) {
      const edges = z => [-1,1].map(s => Math.max(-breadth(z)*.92, Math.min(breadth(z)*.92, x+s*(pitch-.005)/2)));
      const a = edges(rows[r-1]), b = edges(rows[r]);
      if (a[1] <= a[0] || b[1] <= b[0]) continue;
      const quad = [[a[0],top,rows[r-1]],[b[0],top,rows[r]],[b[1],top,rows[r]],[a[1],top,rows[r-1]]];
      g.face(quad, 'timber', null, quad.map(([u,,v]) => [v*.54+i*.49,u*.8+i*.13]));
    }
  }
  for (const s of [-1,1])
    g.beam([s*.72,.345,-1.70],[s*.72,.345,3.02],.08,.12,'pile');
}

function foredeck(g) {
  const rows = stations.filter(s => s[0] <= -2.16).concat([[-1.81,breadth(-1.81),0,.725]]);
  const deckPoint = (station, fraction) => [fraction*station[1]*.923, station[3]-.031+.025*(1-Math.abs(fraction)),station[0]];
  for (let r = 1; r < rows.length; r++) {
    for (let i = -4; i < 4; i++) {
      const a = i/4+.002, b = (i+1)/4-.002;
      const q = [deckPoint(rows[r-1],a),deckPoint(rows[r],a),deckPoint(rows[r],b),deckPoint(rows[r-1],b)];
      g.face(q,'timber',null,q.map(([x,,z]) => [z*.49+i*.16,x*.7+i*.37]));
    }
  }
  const left = deckPoint(rows.at(-1),-1), right = deckPoint(rows.at(-1),1);
  g.face([[left[0],.38,left[2]],[right[0],.38,right[2]],right,left],'teal');
  casing(g,0,-2.42,[[.756,.74,.68,.075],[.786,.76,.70,.08],[.802,.70,.64,.065]],['beam','ivory']);
  casing(g,0,-1.695,[[.40,1.09,.24,.027],[.535,1.12,.25,.026],[.552,1.10,.235,.020]],['teal','timber']);
  for (const x of [-.22,.22]) g.block([x,.813,-2.70],[.09,.023,.055],'hardware');
  g.pipe([-.065,.818,-2.19],[.065,.818,-2.19],.017,'brass');
  cleat(g,0,.862,-3.08,.35);
}

const railingBases = [[.875,.75,-2.13],[.674,.79,-2.65],[.375,.85,-3.10]];
export const bowRailPath = side => [[side*.94,.735,-1.82],
  ...railingBases.map(([x,y,z]) => [side*x,y+.245,z]), [side*.18,.95,-3.29]];

function bowRails(g) {
  for (const s of [-1,1]) {
    const path = bowRailPath(s);
    railingBases.forEach(([x,y,z],i) => {
      g.pipe([s*x,y-.04,z],path[i+1],.016,'hardware');
      g.pipe([s*x,y-.03,z],[s*x,y+.012,z],.038,'beam');
    });
    tube(g,path,.022,'hardware');
    cleat(g,s*.93,.727,2.78,.29);
  }
}

function rescueRing(g) {
  const centre = [-.64,.89,2.74], radius = .25, cord = .052;
  g.ring(centre,Z,radius,cord,'red',40,10);
  for (let band = 0; band < 4; band++) {
    const angle = band*Math.PI/2+.48;
    const arc = Array.from({length:6},(_,i) => add(centre,[radius*Math.cos(angle+i*.055),radius*Math.sin(angle+i*.055),0]));
    tube(g,arc,cord+.003,'ivory');
  }
  g.ring(centre,Z,radius+.073,.009,'rope',40);
  g.pipe([-.64,.40,2.82],[-.64,1.13,2.82],.024,'hardware');
}

function boardingLadder(g) {
  for (const z of [2.01,2.38])
    tube(g,[[.99,.69,z],[1.04,.80,z],[1.10,.81,z],[1.155,.75,z],[1.155,-.31,z]],.024,'hardware');
  for (const y of [-.25,.00,.25,.50]) {
    g.pipe([1.155,y,2.01],[1.155,y,2.38],.020,'hardware');
    g.pipe([1.155,y,2.07],[1.155,y,2.32],.027,'tire');
  }
}

export function surveyLaunch() {
  const g = new Asset('survey_launch',{HullEnamel:'red',HelmVarnish:'timber'});
  shell(g);
  for (const side of [-1,1]) hullNumber(g,side);
  sole(g);
  foredeck(g);
  bowRails(g);
  fitWheelhouse(g);
  outboard(g);
  rescueRing(g);
  boardingLadder(g);
  const bitterEnd = coil(g,[.64,.418,2.29],3,.07,.145,.013);
  tube(g,[bitterEnd,[.86,.418,2.36],[.88,.46,2.56],[.93,.75,2.74]],.013,'rope');
  return g;
}
