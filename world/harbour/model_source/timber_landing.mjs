import {Asset, add, mul, Y} from './mesh.mjs';
import {casing, cleat, coil, tube} from './boatwright.mjs';

const deckHeight = 1.45;
const plankPitch = .215;
const halfBeam = 1.20;
const groove = .008;
const pileOffset = .86;
const hash = seed => ((Math.imul(seed ^ 0x57ed, 1597334677) >>> 0) / 4294967296);
const sites = {
  station: {length:9, ramp:5.1, rampCentre:-6.94, rampHeight:1.18, slope:-.091, ladder:.61, bents:[-3.5,0,3.5]},
  kittiwake: {length:16.5, ramp:7.5, rampCentre:11.91, rampHeight:1.21, slope:.046, ladder:-.61, bents:[-7.25,-3.62,0,3.62,7.25]},
};

function boardPlan(left, right, centre, width, id) {
  const near = centre-width/2, far = centre+width/2;
  const cut = .012+.046*hash(id*7), worn = .01+.014*hash(id*3);
  return [[left,near+cut],[left,far-worn],[left+worn,far],[right-cut,far],
    [right,far-cut],[right,near+worn],[right-worn,near],[left+cut,near]];
}

function board(g, left, right, z, width, id, height) {
  const plan = boardPlan(left,right,z,width,id);
  const crown = .0025*hash(id*19), chamfer = .006+.005*hash(id);
  const ring = (inset,dy) => plan.map(([x,v]) => {
    const u = x + Math.sign((left+right)*.5-x)*inset;
    const w = v + Math.sign(z-v)*inset;
    return [u,height(w)+dy+crown*Math.cos(u*2),w];
  });
  const bottom = ring(0,-.118), edge = ring(0,-chamfer), top = ring(chamfer,0);
  const skin = face => g.face(face,'timber',null,face.map(([u,,v]) => [u, id+(v-z)/width*.76+.5]));
  skin(top);
  for (let i = 0; i < plan.length; i++) {
    const j = (i+1)%plan.length;
    skin([edge[i],edge[j],top[j],top[i]]);
    skin([bottom[i],bottom[j],edge[j],edge[i]]);
  }
  skin(bottom.reverse());
}

function spike(g,x,y,z,radius) {
  g.pipe([x,y-.008,z],[x,y+.001,z],radius,'beam',7);
}

function layBoards(g, centre, length, halfWidth, height, firstId) {
  const count = Math.round(length/plankPitch), spacing = length/count;
  for (let i = 0; i < count; i++) {
    const id = firstId+i, z = centre-length/2+(i+.5)*spacing;
    const left = -halfWidth+.026*(hash(id*3)-.45), right = halfWidth+.025*(hash(id*8)-.45);
    const top = at => height(at)+.008*(hash(id*11)-.5);
    if (i%19 === 8) {
      const joint = i%2 ? -.82 : .82;
      board(g,left,joint-.003,z,spacing-groove,id,top);
      board(g,joint+.003,right,z,spacing-groove,id+193,top);
    } else board(g,left,right,z,spacing-groove,id,top);
    for (const x of [-.82,.82]) {
      spike(g,x,top(z)+.002,z-spacing*.22,.013);
      spike(g,x+.012,top(z)+.002,z+spacing*.22,.012);
    }
  }
}

function substructure(g, site) {
  const last = site.length/2;
  for (const x of [-.82,0,.82]) {
    g.block([x,1.23,0],[.16,.20,site.length],'pile');
    const a = site.rampCentre-site.ramp*.49, b = site.rampCentre+site.ramp*.49;
    g.beam([x,rampTop(site,a)-.18,a],[x,rampTop(site,b)-.18,b],.15,.22,'pile');
  }
  for (const side of [-1,1])
    g.block([side*1.088,1.215,0],[.13,.23,last*2-.07],'pile');
  for (const [index,z] of site.bents.entries()) {
    g.block([0,1.045,z],[2.38,.23,.24],'pile');
    for (const side of [-1,1]) piling(g,side*pileOffset,z,index);
    if (index === 0) continue;
    const prev = site.bents[index-1];
    for (const x of [-.86,.86])
      g.beam([x,.97,prev],[x,-.43,z],.12,.15,'pile');
  }
}

function piling(g,x,z,seed) {
  const height = 1.82+.19*hash(seed*13+(x>0?4:8));
  const point = y => [x+(y-height)*.010,y,z+(y-height)*.012];
  hewnPile(g,point,height,seed+(x>0?7:0));
  for (const y of [height-.19,.96]) {
    g.pipe(point(y),point(y+.054),.164,'oxide',16);
    const [u,,v] = point(y);
    g.pipe([u-.167,y+.025,v],[u+.167,y+.025,v],.021,'hardware',6);
  }
}

function hewnPile(g,centre,height,seed) {
  const sides = 17, face = 'SaltPile';
  const section = (y,radius) => Array.from({length:sides}, (_,i) => {
    const theta = -i*2*Math.PI/sides, r = radius*(.95+.09*hash(seed*17+i));
    return add(centre(y),[r*Math.cos(theta),.014*Math.sin(theta+seed),r*Math.sin(theta)]);
  });
  const rings = [section(-5.84,.19),section(height-.08,.158),section(height-.018,.155),section(height,.14)];
  for (let j=1; j<rings.length; j++) for (let i=0; i<sides; i++) {
    const next = (i+1)%sides, a = rings[j-1], b = rings[j], u = i/sides;
    const uv = [[u,a[i][1]],[(i+1)/sides,a[next][1]],[(i+1)/sides,b[next][1]],[u,b[i][1]]];
    g.face([a[i],a[next],b[next],b[i]],face,null,uv);
  }
  const head = rings.at(-1), c = centre(height);
  g.face(head,face,null,head.map(p => [(p[0]-c[0])/.14,(p[2]-c[2])/.14]));
}

function handrail(g,x,extent) {
  const profile = [[-.056,-.065],[-.067,-.050],[-.067,.038],[-.044,.069],
    [.043,.071],[.068,.037],[.068,-.050],[.052,-.065]];
  const end = z => profile.map(([u,y])=>[x+u,2.36+y,z]);
  const a = end(-extent), b = end(extent);
  for (let i=0;i<a.length;i++) {
    const j = (i+1)%a.length, face = [a[i],b[i],b[j],a[j]];
    g.face(face,'crate',null,face.map(([u,y,z]) => [z*.45,(u+y)*.8]));
  }
  g.face(a,'crate');
  g.face(b.reverse(),'crate');
  for (const z of [-extent+.22,extent-.22]) {
    g.pipe([x-.073,2.344,z],[x+.073,2.344,z],.019,'oxide',8);
    g.pipe([x-.077,2.344,z],[x+.077,2.344,z],.012,'hardware',6);
  }
}

function quayRail(g, site) {
  const extent = site.length*.25, x = -1.05;
  for (const z of [-extent,extent]) {
    casing(g,x,z,[[1.36,.156,.158,.011],[2.34,.146,.146,.012],[2.41,.131,.135,.014]],['pile','crate']);
    g.block([x,1.61,z],[.157,.082,.162],'oxide');
  }
  handrail(g,x,extent+.145);
  tube(g,[[x,2.05,-extent],[x,1.94,-extent*.52],[x,1.90,0],[x,1.94,extent*.52],[x,2.05,extent]],.021,'rope');
}

function fenders(g, site) {
  for (const [index,z] of [site.bents[0]+.23,site.bents.at(-1)-.26].entries()) {
    const center = [1.18,.70,z], lean = index ? -.13 : .14;
    const normal = [Math.cos(lean),Math.sin(lean),0];
    g.ring(center,normal,.265,.083,'tire',32,10);
    for (const face of [-1,1])
      g.ring(add(center,mul(normal,face*.065)),normal,.236,.012,'tire',30,6);
    for (const side of [-1,1]) {
      const delta = side*.14;
      tube(g,[[1.18,.93,z+delta],[1.18,1.10,z+delta*1.32],[1.10,1.35,z+delta*1.30],
        [.98,1.44,z+delta]],.018,'rope');
    }
  }
}

function dockLadder(g,z) {
  const x = 1.25;
  for (const side of [-1,1]) {
    const v = z+side*.25;
    tube(g,[[1.04,1.43,v],[1.04,1.67,v],[1.08,1.73,v],[1.16,1.74,v],
      [1.22,1.70,v],[x,1.61,v],[x,-.53,v]],.022,'hardware');
    for (const y of [.20,1.18]) g.beam([.98,y,v],[x,y,v],.039,.039,'oxide');
  }
  for (let y = -.42; y < 1.35; y += .29) g.pipe([x,y,z-.25],[x,y,z+.25],.021,'hardware');
}

function harbourLight(g,z) {
  const x = -1.0;
  casing(g,x,z,[[1.45,.28,.28,.045],[1.51,.26,.26,.04],[1.57,.16,.16,.035]],['oxide','beam']);
  g.pipe([x,1.55,z],[x,3.46,z],.058,'teal',12,.039);
  for (const y of [2.88,3.02]) g.pipe([x,y,z],[x,y+.062,z],.049,'ivory',12);
  g.pipe([x,3.43,z],[x,3.51,z],.059,'brass',16,.145);
  g.pipe([x,3.51,z],[x,3.71,z],.084,'amber',20);
  for (const y of [3.54,3.61,3.69]) g.ring([x,y,z],Y,.098,.009,'brass',20);
  for (const angle of [0,Math.PI*.5,Math.PI,Math.PI*1.5]) {
    const offset = [.102*Math.cos(angle),0,.102*Math.sin(angle)];
    g.pipe(add([x,3.50,z],offset),add([x,3.72,z],offset),.009,'beam',7);
  }
  g.pipe([x,3.71,z],[x,3.77,z],.152,'teal',20,.106);
  g.pipe([x,3.77,z],[x,3.81,z],.106,'beam',20,.031);
}

function rampTop(site,z) {
  return site.rampHeight+.07/Math.cos(site.slope)-(z-site.rampCentre)*Math.tan(site.slope);
}

export function timberLanding(name) {
  const site = sites[name];
  if (!site) throw new RangeError('Unknown voyage landing: '+name);
  const g = new Asset(name+'_jetty',{SaltPile:'pile'});
  layBoards(g,0,site.length,halfBeam,() => deckHeight,1);
  const shore = site.rampCentre+Math.sign(site.rampCentre)*site.ramp*.5*Math.cos(site.slope);
  const joint = Math.sign(shore)*site.length*.5;
  layBoards(g,(joint+shore)*.5,Math.abs(shore-joint),1.10,z => rampTop(site,z),100);
  substructure(g,site);
  quayRail(g,site);
  fenders(g,site);
  dockLadder(g,site.ladder);
  harbourLight(g,site.bents[0]);
  const z = site.bents.at(-1);
  cleat(g,.53,deckHeight,z-.5,.41);
  const end = coil(g,[-.73,deckHeight+.019,z-.66],4,.082,.175,.019);
  tube(g,[end,[-.64,1.47,z-.34],[-.76,1.49,z-.18],[-.92,1.54,z-.12]],.019,'rope');
  for (let i=0;i<3;i++) g.ring([-.86,1.54+i*.036,z],Y,.165,.019,'rope',22);
  return g;
}
