import {add, cross, sub, unit, Z} from './mesh.mjs';
import {casing, loft, tube} from './boatwright.mjs';

const helmX = -.25;
const chairZ = .65;
const helmRise = .28;
const chairRise = helmRise + .18;
const steeringWheelRise = .08;
const outboardSetback = .35;
const wheelHub = [helmX,1.12+helmRise+steeringWheelRise,.055];
const shaftRake = -Math.PI/7;
const raised = ([x,y,z]) => [x,y+helmRise,z];
const liftRows = (rows, rise) => rows.map(([y,...section]) => [y+rise,...section]);

const hardtopRise = .32;
const roofMounted = ([x,y,z]) => [x,y+hardtopRise,z];
const windshieldRake = .2254;
const windshieldSill = -.3825;
const windshieldHeader = 1.1325 + hardtopRise/Math.cos(windshieldRake);
const windshieldEdges = {port: -1.06, starboard: .56};
const quarterBeam = .12;
const quarterRun = .37;
const roofRows = [[-1.28,.88,2.89],[-1.18,1.07,2.945],[-.89,1.16,2.985],
  [-.58,1.20,2.99],[.68,1.215,2.96],[1.15,1.185,2.94],[1.27,1.08,2.89]];
const roofThickness = .072;

const frameX = (side, offset = 0) =>
  (side < 0 ? windshieldEdges.port : windshieldEdges.starboard) + side*offset;

function glassCorner(side, upper, quarter = false) {
  const edge = upper > 0 ? windshieldHeader : windshieldSill;
  const run = quarter ? quarterRun : 0;
  return [frameX(side,quarter ? quarterBeam : 0),
    1.545+helmRise+edge*Math.cos(windshieldRake)-run*Math.tan(windshieldRake),
    -.819+edge*Math.sin(windshieldRake)+run];
}

export const canopyPosts = [-1,1].flatMap(side => [
  [[frameX(side,.05),.40,-.94],glassCorner(side,-1),glassCorner(side,1),roofMounted([frameX(side,.09),2.92,-.64])],
  [[side*1.21,.40,1.37],[side*1.205,1.65,1.35],roofMounted([side*1.155,2.90,1.02])],
]);

function roofPoint([z, halfBeam, edge], fraction, drop = 0) {
  return roofMounted([halfBeam*fraction, edge+.10*(1-fraction*fraction)-drop, z]);
}

function roofNormal(row, fraction) {
  const fore = roofRows[Math.max(0,row-1)], aft = roofRows[Math.min(row+1,roofRows.length-1)];
  const along = sub(roofPoint(aft,fraction),roofPoint(fore,fraction));
  return unit(cross(along,[roofRows[row][1],-.20*fraction,0]));
}

export function canopyHull() {
  return roofRows.flatMap(row => [roofPoint(row,-1,roofThickness),roofPoint(row,1,roofThickness),roofPoint(row,0)]);
}

function hardtop(g) {
  for (let row = 1; row < roofRows.length; row++) {
    const fore = roofRows[row-1], aft = roofRows[row];
    for (let j = -5; j < 5; j++) {
      const a = j/5, b = (j+1)/5;
      const skin = [roofPoint(fore,a),roofPoint(aft,a),roofPoint(aft,b),roofPoint(fore,b)];
      const uv = skin.map(([x,,z]) => [x/2.4,z/2.4]);
      const normals = [roofNormal(row-1,a),roofNormal(row,a),roofNormal(row,b),roofNormal(row-1,b)];
      g.face(skin,'CabinEnamel',normals,uv);
      g.face(skin.toReversed().map(p => add(p,[0,-roofThickness,0])),'canvas',null,uv.toReversed());
    }
    for (const side of [-1,1]) {
      const edge = [roofPoint(fore,side),roofPoint(aft,side),
        roofPoint(aft,side,roofThickness),roofPoint(fore,side,roofThickness)];
      g.face(side < 0 ? edge.toReversed() : edge,'teal');
    }
  }
  roofEnd(g,roofRows[0],false);
  roofEnd(g,roofRows.at(-1),true);
  for (const side of [-1,1]) tube(g,roofRows.map(row => roofPoint(row,side,roofThickness)),.014,'tire');
}

function roofEnd(g, row, aft) {
  for (let j = -5; j < 5; j++) {
    const a = j/5, b = (j+1)/5;
    const edge = [roofPoint(row,a),roofPoint(row,b),roofPoint(row,b,roofThickness),roofPoint(row,a,roofThickness)];
    g.face(aft ? edge.toReversed() : edge,'teal');
  }
}

function frames(g) {
  for (const [i,side] of [-1,1].entries()) {
    const fore = canopyPosts[2*i], aft = canopyPosts[2*i+1];
    tube(g,fore,.035,'hardware');
    tube(g,aft,.036,'hardware');
    for (const [x,,z] of [fore[0],aft[0]])
      casing(g,x,z,[[.40,.21,.20,.03],[.445,.19,.18,.03]],['beam']);
    g.pipe(fore.at(-1),aft.at(-1),.023,'teal');
    g.pipe(roofMounted([side*1.168,2.61,1.10]),roofMounted([side*1.149,2.91,.74]),.021,'hardware');
  }
  g.pipe(canopyPosts[0].at(-1),canopyPosts[2].at(-1),.026,'beam');
  g.pipe(canopyPosts[1].at(-1),canopyPosts[3].at(-1),.026,'beam');
  windscreenFrame(g);
}

function windscreenFrame(g) {
  for (const edge of [-1,1]) {
    const frame = [glassCorner(-1,edge,true),glassCorner(-1,edge),
      glassCorner(1,edge),glassCorner(1,edge,true)];
    tube(g,frame,.027,'beam');
  }
  for (const side of [-1,1]) {
    const bottom = glassCorner(side,-1,true), top = glassCorner(side,1,true);
    tube(g,[bottom,top,roofMounted([frameX(side,.11),2.92,-.31])],.024,'hardware');
  }
}

function runningLights(g) {
  for (const [x,glass] of [[-1.11,'signal'],[1.11,'marker']]) {
    casing(g,x,-.56,liftRows([[3.00,.145,.17,.035],[3.035,.14,.16,.035],
      [3.057,.12,.14,.033],[3.065,.115,.135,.031]],hardtopRise),['beam',glass,'hardware']);
  }
  g.pipe(roofMounted([0,3.08,-.14]),roofMounted([0,3.38,-.06]),.041,'hardware',12,.023);
  g.pipe(roofMounted([0,3.36,-.06]),roofMounted([0,3.43,-.06]),.046,'amber',14);
  g.pipe(roofMounted([0,3.43,-.06]),roofMounted([0,3.449,-.06]),.049,'beam',14);
  g.pipe(roofMounted([.55,3.02,.72]),roofMounted([.59,3.59,.84]),.013,'hardware',8,.004);
  casing(g,0,.43,liftRows([[3.05,.24,.25,.04],[3.12,.27,.27,.054],[3.172,.23,.23,.05]],hardtopRise),['beam','ivory']);
  g.pipe(roofMounted([0,3.16,.43]),roofMounted([0,3.22,.43]),.055,'hardware');
  g.beam(roofMounted([-.32,3.234,.43]),roofMounted([.32,3.234,.43]),.065,.096,'ivory');
  g.pipe(roofMounted([0,3.025,1.15]),roofMounted([0,3.075,1.15]),.058,'beam',16,.050);
}

function deckLights(g) {
  casing(g,0,-1.03,liftRows([[3.035,.34,.26,.045],[3.09,.30,.23,.045]],hardtopRise),['beam']);
  for (const x of [-.13,.13])
    g.beam(roofMounted([x,3.08,-1.03]),roofMounted([x,3.24,-1.03]),.038,.048,'hardware');
  const pitch = .10;
  const barrel = [[0,.086],[.025,.098],[.19,.132],[.20,.144],[.26,.144],[.27,.132],[.27,.119],[.25,.116]];
  const rings = barrel.map(([length,radius]) => Array.from({length:32}, (_,i) => {
    const a = i*Math.PI/16, down = radius*Math.sin(a);
    return roofMounted([radius*Math.cos(a),3.25-length*Math.sin(pitch)-down*Math.cos(pitch),
      -.90-length*Math.cos(pitch)+down*Math.sin(pitch)]);
  }));
  loft(g,rings,['teal','teal','beam','beam','hardware','hardware','salt']);
  g.pipe([.86,.85,3.46],[.86,1.04,3.46],.030,'hardware',12);
  g.pipe([.86,1.04,3.46],[.86,1.07,3.46],.063,'beam',16);
  g.pipe([.86,1.14,3.46],[.86,1.155,3.46],.055,'beam',16);
}

function faceplateFasteners(g) {
  for (const x of [-.526,.026]) for (const y of [1.123,1.239]) {
    g.pipe(raised([x,y,-.089]),raised([x,y,-.084]),.008,'hardware',12);
    g.beam(raised([x-.004,y-.001,-.0838]),raised([x+.004,y+.001,-.0838]),.0016,.0018,'coal');
  }
}

function dashboard(g) {
  const upper = liftRows([[.46,.58,.56,.065],[.99,.59,.55,.065],[1.06,.84,.70,.077],
    [1.285,.82,.70,.075],[1.306,.77,.66,.064]],helmRise);
  casing(g,helmX,-.47,[[.40,.60,.57,.055],[.46,.64,.59,.065],...upper],
    ['beam','teal','teal','CabinEnamel','CabinEnamel','timber']);
  g.block(raised([helmX,1.18,-.106]),[.59,.15,.034],'beam');
  faceplateFasteners(g);
  for (const x of [-.17,-.10,-.03]) {
    g.pipe(raised([x,1.18,-.098]),raised([x,1.18,-.077]),.016,'hardware');
    g.pipe(raised([x,1.18,-.079]),raised([x,1.201,-.061]),.007,'beam');
  }
  g.pipe(raised([helmX,1.017+steeringWheelRise,-.16]),wheelHub,.049,'beam');
}

function steeringWheel(g) {
  const hub = [0,0,0], rimRadius = .183;
  const rimPoint = (angle, radius) => [Math.cos(angle)*radius,Math.sin(angle)*radius,0];
  const rotation = [Math.sin(shaftRake/2),0,0,Math.cos(shaftRake/2)];
  g.group('SteeringWheel',{translation:wheelHub,rotation});
  g.ring(hub,Z,rimRadius,.019,'HelmVarnish',48,10);
  for (const angle of [.43, Math.PI-.43, -Math.PI/2]) {
    const elbow = add(rimPoint(angle,.13),[0,0,-.007]);
    g.pipe([0,0,.013],elbow,.014,'hardware',10,.009);
    g.pipe(elbow,rimPoint(angle,rimRadius),.009,'hardware',10,.013);
  }
  g.pipe([0,0,-.018],[0,0,.024],.045,'brass',24,.039);
  g.pipe([0,0,.024],[0,0,.029],.021,'beam',18);
  const indexArc = [-.085,0,.085].map(a => rimPoint(Math.PI/2+a,rimRadius));
  tube(g,indexArc,.0205,'ivory',12);
  g.group(g.name);
}

function chair(g) {
  const liftChair = ([x,y,z]) => [x,y+chairRise,z];
  g.pipe([helmX,.402,chairZ],[helmX,.435,chairZ],.15,'beam');
  g.pipe([helmX,.435,chairZ],[helmX,.715,chairZ],.084,'beam',12,.075);
  g.pipe([helmX,.695,chairZ],liftChair([helmX,.673,chairZ]),.065,'hardware');
  g.pipe([helmX,.713,chairZ],[helmX,.743,chairZ],.09,'hardware',12);
  casing(g,helmX,chairZ,liftRows([[.65,.47,.44,.07],[.67,.54,.50,.085],
    [.735,.54,.50,.085],[.757,.48,.445,.07]],chairRise),['teal','canvas','canvas']);
  for (const dx of [-.17,.17])
    tube(g,[[helmX+dx,.68,chairZ+.05],[helmX+dx,.70,chairZ+.24],[helmX+dx,.97,chairZ+.30]].map(liftChair),.017,'hardware');
  casing(g,helmX,chairZ+.27,liftRows([[.81,.45,.105,.03],[.83,.52,.13,.038],
    [1.03,.52,.13,.038,.035],[1.052,.46,.105,.03,.038]],chairRise),['canvas','canvas','canvas']);
}

export function fitWheelhouse(g) {
  frames(g);
  hardtop(g);
  runningLights(g);
  deckLights(g);
  dashboard(g);
  steeringWheel(g);
  chair(g);
}

export function outboard(g) {
  g.group('Outboard',{translation:[0,0,outboardSetback]});
  for (const x of [-.15,.15]) g.beam([x,.71,3.04],[x,.36,3.38],.076,.08,'hardware');
  casing(g,0,3.37,[[-.47,.08,.36,.03,.04],[-.28,.16,.49,.045,.06],[.27,.19,.33,.06],
    [.39,.35,.49,.09]],['beam','beam','teal']);
  casing(g,0,3.35,[[.36,.38,.52,.082],[.43,.51,.66,.12],[.65,.54,.70,.14],
    [.69,.54,.70,.14],[.82,.48,.63,.14,-.035],[.862,.39,.51,.12,-.053]],['tire','teal','ivory','teal','teal']);
  for (const side of [-1,1]) for (let j=0;j<5;j++)
    g.beam([side*.267,.565,3.24+j*.052],[side*.267,.615,3.264+j*.052],.012,.014,'tire');
  g.pipe([0,-.285,3.52],[0,-.285,3.73],.07,'hardware',12,.046);
  for (let i=0;i<3;i++) {
    const point = (r,a,z) => [r*Math.cos(a),-.285+r*Math.sin(a),z];
    const a = i*2*Math.PI/3;
    const blade = [point(.045,a,3.67),point(.168,a+.28,3.62),point(.187,a+.81,3.65),point(.08,a+.86,3.69)];
    g.face(blade,'brass');
    g.face(blade.toReversed(),'brass');
  }
  g.group(g.name);
}
