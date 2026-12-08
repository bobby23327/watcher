import {Asset, add, mul, unit, Y, Z} from '../../../../../world/harbour/model_source/mesh.mjs';
import {loft, tube} from '../../../../../world/harbour/model_source/boatwright.mjs';
import {bakeAtlas, Tiles as T, tileUV} from './cabin_atlas.mjs';
import {bakeStop, saveCabin} from './cabin_glb.mjs';

const tau = 2*Math.PI;
const flat = [0,0,0];
const gaugeRake = -.88;
const gaugePlate = [-.37,1.628,-.255];
const compassPivot = [-.285,1.678,-.478];
// 24 deg raked back toward the helm seat so the gimbaled dial stays round at the 22 deg helm sightline.
const compassRake = -1.152;
const pendulumPivot = [-.509,1.686,-.483];
const keyPivot = [-.593,1.476,-.056];
const paperMount = [-.011,1.607,-.528];
const paperRake = .154;
const portThermos = [-.147,1.587,-.678];
const g = new class CabinGeometry extends Asset {
  constructor() {
    super('Fittings');
    this.pose();
  }
  pose(origin = flat, rake = 0, movement = 0, flex = () => 0) {
    this.origin = origin;
    this.sine = Math.sin(rake);
    this.cosine = Math.cos(rake);
    this.movement = movement;
    this.flex = flex;
  }
  orient([x,y,z]) {
    return [x,y*this.cosine-z*this.sine,y*this.sine+z*this.cosine];
  }
  place(point) { return add(this.origin,this.orient(point)); }
  face(points, tile, normals = null, uv = null) {
    const mapped = tile <= T.chart || tile === T.key;
    const coords = points.map(([x,y,z],i) => {
      const [u,v] = uv?.[i] ?? [x*2.7+z*.5,y*2.7-z*.9];
      const swatch = c => .12+.76*Math.max(0,Math.min(1,.5+c*.65));
      return tileUV(tile,mapped ? u : swatch(u),mapped ? v : swatch(v));
    });
    super.face(points.map(p => this.place(p)),'coal',normals?.map(n => this.orient(n)),coords);
    const surface = this.surface('coal');
    surface.motion ??= [];
    for (const point of points) surface.motion.push(this.movement,this.flex(point));
  }
}();

const gaugeRows = [
  ['Speed',-.537,.043,T.speed], ['Tachometer',-.438,.043,T.tachometer], ['Volts',-.356,.032,T.volts],
  ['Fuel',-.282,.032,T.fuel], ['Oil',-.208,.032,T.oil],
];
const needleDepth = .0185;
const gaugeFace = .014;
const tiltFace = .004;
const mounts = [];

function makeMount(name, translation, rake = 0, scale = [1,1,1]) {
  mounts.push({
    name, translation, rotation:[Math.sin(rake/2),0,0,Math.cos(rake/2)], scale,
  });
}

function profile(z, width, height, n, centerY = 0) {
  const w = width/2, h = height/2;
  return [[-w+n,-h], [w-n,-h], [w,-h+n], [w,h-n], [w-n,h], [-w+n,h], [-w,h-n], [-w,-h+n]]
    .map(([x,y]) => [x,y+centerY,z]);
}

function dialDisc(radius, z, tile) {
  const points = Array.from({length:72}, (_,i) => [radius*Math.cos(tau*i/72),radius*Math.sin(tau*i/72),z]);
  g.face(points,tile,null,points.map(([x,y]) => [.5+.5*x/radius,.5-.5*y/radius]));
}

function screw(x, y, z, radius, angle, finish = T.brass) {
  g.pipe([x,y,z],[x,y,z+.0016],radius,finish,10,radius*.9);
  const side = [Math.cos(angle)*radius*.63,Math.sin(angle)*radius*.63,0];
  g.beam(add([x,y,z+.00166],mul(side,-1)),add([x,y,z+.00166],side),radius*.32,.00028,T.rubber);
}

function gaugeBank() {
  g.pose(gaugePlate,gaugeRake);
  loft(g,[profile(-.027,.422,.105,.014),profile(-.004,.429,.113,.014),
    profile(.003,.416,.104,.013)],[T.rubber,T.teal]);
  for (const x of [-.199,.200]) for (const y of [-.038,.038])
    screw(x,y,.003,.0039,11*x+8*y,T.steel);
  for (const [name,x,radius,tile] of gaugeRows) {
    g.pose([x,gaugePlate[1],gaugePlate[2]],gaugeRake);
    g.pipe([0,0,.001],[0,0,.010],radius*.96,T.rubber,36,radius);
    g.pipe([0,0,.010],[0,0,.017],radius,T.brass,36,radius*.96);
    g.pipe([0,0,.014],[0,0,.0174],radius*.925,T.rubber,36,radius*.918);
    const faceRadius = radius*.906;
    dialDisc(faceRadius,gaugeFace+.00352,tile);
    makeMount(name,g.place([0,0,needleDepth]),gaugeRake,[faceRadius,faceRadius,1]);
  }
}

function needle() {
  g.group('NeedleTemplate');
  g.pose();
  const body = [[-.063,-.26,0],[.063,-.26,0],[.042,.48,0],[-.042,.48,0]];
  loft(g,[body,body.map(([x,y]) => [x,y,.00055])],[T.ivory]);
  g.face([[-.049,.455,.00057],[.049,.455,.00057],[0,.79,.00057]],T.red);
  g.pipe([0,0,.00058],[0,0,.00155],.117,T.brass,20,.108);
  g.pipe([0,0,.0015],[0,0,.0019],.060,T.rubber,16,.054);
}

function compassBowl() {
  const point = (radius,z,i) => [radius*Math.cos(tau*i/48),radius*Math.sin(tau*i/48),z];
  for (let i=0; i<48; i++) {
    const next = i+1;
    const base = j => point(.067,-.034,j), outside = j => point(.077,.009,j);
    const inside = j => point(.069,.009,j), well = j => point(.066,-.010,j);
    g.face([base(i),base(next),outside(next),outside(i)],T.brass);
    g.face([inside(i),outside(i),outside(next),inside(next)],T.brass);
    g.face([well(next),well(i),inside(i),inside(next)],T.rubber);
  }
}

function compassYoke() {
  // Static aged-brass pedestal and twin-arm gimbal cradle mounted on the console deck.
  g.pose([compassPivot[0],1.588,compassPivot[2]-.006]);
  g.pipe(flat,[0,.012,0],.082,T.rubber,44,.070);
  g.pipe([0,.010,0],[0,.022,0],.074,T.brass,44,.060);
  g.pipe([0,.020,0],[0,.034,0],.048,T.teal,36,.042);
  g.pose(compassPivot,compassRake,0);
  // Curved cradle arms spanning left/right to the outer gimbal pitch trunnions at +/-0.094.
  for (const s of [-1,1]) {
    tube(g,[[s*.026,0,-.066],[s*.068,0,-.054],[s*.090,0,-.030],[s*.096,0,-.006],[s*.096,0,.003]],.0062,T.brass,10);
    g.pipe([s*.089,0,0],[s*.104,0,0],.0082,T.brass,16,.0072);
    g.pipe([s*.103,0,0],[s*.107,0,0],.0052,T.copper,14,.0045);
  }
  // Under-cradle counterweight bar.
  g.pipe([-.032,0,-.066],[.032,0,-.066],.0075,T.brass,14,.0075);
}

function compassGimbalRings() {
  // Part 5: Outer brass pitch gimbal ring pivoting on the yoke's X-axis trunnions.
  g.pose(compassPivot,compassRake,5);
  g.ring([0,0,0],Z,.089,.0052,T.brass,56,8);
  for (const s of [-1,1]) {
    g.pipe([s*.085,0,0],[s*.094,0,0],.0046,T.brass,12,.0046);
    // Fore/aft pivot bosses carrying the inner roll ring along local Y.
    g.pipe([0,s*.081,0],[0,s*.093,0],.0056,T.copper,14,.0048);
  }
  // Part 6: Inner brass roll ring, heavy weighted binnacle bowl, fixed deep-teal dial, lubber mark & hood lamp.
  g.pose(compassPivot,compassRake,6);
  g.ring([0,0,0],Z,.079,.0044,T.brass,52,8);
  for (const s of [-1,1]) g.pipe([0,s*.074,0],[0,s*.082,0],.0042,T.brass,12,.0042);
  g.pipe([0,0,-.042],[0,0,-.034],.052,T.copper,40,.067);
  compassBowl();
  g.ring([0,0,.0105],Z,.074,.0062,T.brass,56,8);
  g.ring([0,0,.0065],Z,.069,.0022,T.rubber,52,6);
  for (const a of [0.65, 2.49, 3.79, 5.63])
    screw(Math.cos(a)*.074, Math.sin(a)*.074, .0125, .0036, a*3);
  // Fixed engraved deep-teal dial face and crimson bow lubber triangle at 12 o'clock (+Y).
  g.pipe([0,0,-.0075],[0,0,-.0045],.065,T.teal,48,.067);
  dialDisc(.067,-.0042,T.compass);
  const lubber = [[-.0056,.069,.0145],[0,.056,.0145],[.0056,.069,.0145]];
  g.face(lubber,T.red);
  // Retro half-hooded brass binnacle warm lamp perched behind the 12 o'clock rim (angled onto the dial).
  g.pipe([0,.077,.008],[0,.077,.034],.010,T.brass,18,.009);
  g.pipe([0,.074,.032],[0,.062,.025],.0125,T.brass,18,.0105);
  g.pipe([0,.066,.027],[0,.061,.024],.0072,T.ivory,14,.0062);
}

function compassNeedle() {
  // Part 1: 3D sculpted dual-color magnetic needle (crimson north spearhead at +Y, brass/ivory south tail at -Y).
  g.pose(compassPivot,compassRake,1);
  const zBase = .0032, zPeak = .0076;
  // Crimson north half (+Y tip) with faceted ridge for crisp impasto contrast.
  const nTip = [0,.056,zBase+.0006], nL = [-.0085,.006,zBase], nR = [.0085,.006,zBase], nC = [0,.010,zPeak];
  g.face([nL,nTip,nC],T.red);
  g.face([nTip,nR,nC],T.red);
  g.face([nR,nL,nC],T.red);
  g.face([nTip,nL,nR],T.red);
  // Ivory/brass south tail (-Y) with notched marine silhouette.
  const sTip = [0,-.047,zBase+.0004], sL = [-.0072,-.006,zBase], sR = [.0072,-.006,zBase], sC = [0,-.010,zPeak-.0006];
  g.face([sR,sTip,sC],T.ivory);
  g.face([sTip,sL,sC],T.ivory);
  g.face([sL,sR,sC],T.ivory);
  g.face([sTip,sR,sL],T.brass);
  // Central brass jewel pivot cap & collar.
  g.pipe([0,0,-.0040],[0,0,zBase+.0015],.0052,T.brass,20,.0052);
  g.pipe([0,0,zBase+.0010],[0,0,zPeak+.0032],.0088,T.brass,24,.0058);
  g.pipe([0,0,zPeak+.0028],[0,0,zPeak+.0046],.0042,T.copper,16,.0026);
}

function compass() {
  compassYoke();
  compassGimbalRings();
  compassNeedle();
  makeMount('CompassPivot',compassPivot,compassRake);
}

function domeRing(elevation, radius, height, rim) {
  return Array.from({length:48}, (_,i) => {
    const a = tau*i/48, x = Math.cos(a)*Math.sin(elevation), y = Math.sin(a)*Math.sin(elevation);
    return [[radius*x,radius*y,rim+height*Math.cos(elevation)],
      unit([x/radius,y/radius,Math.cos(elevation)/height]),[.5+x*.48,.5-y*.48]];
  });
}

function glassDome() {
  g.group('CompassGlass');
  g.pose(compassPivot,compassRake);
  const radius = .0715, height = .038, rim = .0112, rings = 9;
  const center = domeRing(0,radius,height,rim)[0];
  let inner = null;
  const face = rows => g.face(rows.map(row => row[0]),T.compass,rows.map(row => row[1]),rows.map(row => row[2]));
  for (let j=1; j<=rings; j++) {
    const outer = domeRing(j/rings*Math.PI/2,radius,height,rim);
    for (let i=0; i<outer.length; i++) {
      const next = (i+1)%outer.length;
      face(inner ? [inner[i],outer[i],outer[next],inner[next]] : [center,outer[i],outer[next]]);
    }
    inner = outer;
  }
}

function inclinometer() {
  g.pose([pendulumPivot[0],1.584,pendulumPivot[2]-.013]);
  g.block([0,.009,0],[.136,.020,.055],T.copper);
  g.pose(pendulumPivot);
  const face = profile(tiltFace,.150,.124,.014,-.027);
  loft(g,[profile(-.028,.151,.132,.015,-.029),profile(-.008,.164,.138,.017,-.027),face],
    [T.rubber,T.copper]);
  g.face(face.map(([x,y,z]) => [x,y,z+.00025]),T.tilt,null,face.map(([x,y]) => [.5+x/.183,.25-y/.183]));
  for (const x of [-.060,.060]) screw(x,.018,tiltFace,.0043,x*15,T.copper);
  for (const x of [-.0435,.0435])
    g.pipe([x,-.048,tiltFace],[x,-.048,.0108],.0050,T.copper,18,.0041);
  g.pose(pendulumPivot,0,2);
  g.pipe([0,0,.007],[0,0,.013],.0108,T.brass,24,.0091);
  g.block([0,-.026,.0087],[.0068,.049,.0035],T.rubber);
  g.pipe([0,-.056,.0066],[0,-.056,.013],.0105,T.copper,24,.0093);
  g.face([[-.004,-.052,.0131],[0,-.064,.0131],[.004,-.052,.0131]],T.ivory);
  makeMount('PendulumPivot',pendulumPivot);
}

function keys() {
  g.pose([keyPivot[0],1.504,keyPivot[2]]);
  g.pipe([0,0,-.095],[0,0,-.025],.014,T.rubber,20,.017);
  g.pipe([0,0,-.025],[0,0,-.014],.017,T.brass,22,.015);
  g.beam([-.004,0,-.015],[.004,0,-.015],.0018,.002,T.rubber);
  g.block([0,0,-.008],[.006,.005,.018],T.steel);
  g.pipe([0,-.008,0],[0,.004,0],.006,T.steel,16,.0045);
  g.ring([0,-.013,.0008],Z,.0073,.0011,T.steel,24,6);
  g.pose(keyPivot,0,3);
  g.ring([0,-.003,.0018],Z,.0086,.0012,T.steel,28,6);
  const fob = profile(.0037,.037,.043,.0068,-.031);
  loft(g,[profile(0,.035,.041,.0068,-.031),fob],[T.red]);
  g.face(fob.map(([x,y,z]) => [x,y,z+.00014]),T.key,null,fob.map(([x,y]) => [.5+x/.037,.5-(y+.031)/.043]));
  g.ring([0,-.014,.004],Z,.0030,.00068,T.brass,14,5);
  makeMount('KeyPivot',keyPivot);
}

function bottleProfile(y, radius) {
  return Array.from({length:36}, (_,i) => [Math.cos(tau*i/36)*radius,y,-Math.sin(tau*i/36)*radius]);
}

function thermos() {
  g.pose(portThermos);
  g.pipe(flat,[0,.013,0],.041,T.rubber,36,.039);
  g.ring([0,.012,0],Y,.0347,.004,T.brass,36,7);
  const collar = [[.010,.033],[.018,.035],[.095,.035],[.105,.0345],[.112,.0325],[.115,.0305],
    [.121,.031],[.139,.031],[.146,.028]];
  loft(g,collar.map(([y,r]) => bottleProfile(y,r)),
    [T.steel,T.teal,T.teal,T.teal,T.steel,T.rubber,T.steel,T.rubber]);
  for (let i=0; i<24; i++) {
    const angle = tau*i/24;
    const rim = [.0309*Math.cos(angle),.124,.0309*Math.sin(angle)];
    g.pipe(rim,add(rim,[0,.012,0]),.0011,T.rubber,6);
  }
  g.ring([0,.031,0],Y,.0347,.0016,T.ivory,40,6);
  g.ring([0,.022,0],Y,.0347,.0016,T.red,40,6);
  tube(g,[[.032,.113,0],[.044,.113,0],[.049,.105,0],[.049,.080,0],[.044,.071,0],[.034,.071,0]],.0035,T.steel,8);
}

function chartClip() {
  g.pose(paperMount);
  g.block([0,-.003,-.077],[.160,.034,.046],T.teal);
  g.pose(paperMount,paperRake);
  g.block([0,.003,0],[.203,.009,.246],T.teal);
  g.block([0,.008,0],[.188,.003,.234],T.rubber);
  g.block([0,.010,0],[.181,.003,.223],T.ivory);
  g.block([0,.016,-.090],[.079,.010,.024],T.steel);
  g.block([0,.015,-.076],[.072,.004,.010],T.brass);
  g.pipe([-.034,.021,-.096],[.034,.021,-.096],.0035,T.rubber,14);
  for (const x of [-.031,.031]) g.pipe([x,.020,-.094],[x,.024,-.094],.0027,T.brass,12);
}

function chartPage() {
  const width = .180, length = .220, xCount = 8, zCount = 14;
  g.pose(paperMount,paperRake,4,([, ,z]) => Math.max(0,(z+.087)/(.087+length/2)));
  const point = (u,v) => [(u-.5)*width,.0118+.0007*v*v,(v-.5)*length];
  for (let i=0; i<xCount; i++) for (let j=0; j<zCount; j++) {
    const u = i/xCount, nextU = (i+1)/xCount, v=j/zCount, nextV=(j+1)/zCount;
    const uv = [[u,v],[u,nextV],[nextU,nextV],[nextU,v]];
    g.face(uv.map(([a,b]) => point(a,b)),T.chart,null,uv.map(([a,b]) => [.007+a*.986,.007+b*.986]));
  }
}

gaugeBank();
compass();
inclinometer();
keys();
thermos();
chartClip();
chartPage();
needle();
glassDome();
bakeAtlas();
bakeStop();
saveCabin([...g.parts].map(([name,surfaces]) => [name,surfaces.get('coal')]),mounts);
