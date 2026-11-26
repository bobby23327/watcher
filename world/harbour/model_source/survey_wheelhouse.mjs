import {add, mul, Z} from './mesh.mjs';
import {casing, tube} from './boatwright.mjs';

const helmX = -.25;
const chairZ = .65;
const helmRise = .28;
const outboardSetback = .35;
const wheelHub = [helmX,1.12+helmRise,.055];
const shaftRake = -Math.PI/7;
const raised = ([x,y,z]) => [x,y+helmRise,z];
const raisedRows = rows => rows.map(([y,...section]) => [y+helmRise,...section]);

const windshieldRake = .2254;
const windshieldHalfHeight = .3825;
const windshieldHalfBeam = .88;
const quarterBeam = .12;
const quarterRun = .37;
const roofRows = [[-1.28,.70,2.57],[-1.18,.89,2.625],[-.89,.98,2.665],
  [-.58,1.02,2.67],[.68,1.035,2.64],[1.15,1.005,2.62],[1.27,.90,2.57]];
const roofThickness = .072;

function glassCorner(side, upper, quarter = false) {
  const edge = upper * windshieldHalfHeight;
  const run = quarter ? quarterRun : 0;
  return [side*(windshieldHalfBeam+(quarter ? quarterBeam : 0)),
    1.545+helmRise+edge*Math.cos(windshieldRake)-run*Math.tan(windshieldRake),
    -.819+edge*Math.sin(windshieldRake)+run];
}

export const canopyPosts = [-1,1].flatMap(side => [
  [[side*.93,.40,-.94],glassCorner(side,-1),glassCorner(side,1),[side*.97,2.60,-.64]],
  [[side*1.03,.40,1.37],[side*1.025,1.49,1.35],[side*.975,2.58,1.02]],
]);

function roofPoint([z, halfBeam, edge], fraction, drop = 0) {
  return [halfBeam*fraction, edge+.10*(1-fraction*fraction)-drop, z];
}

function hardtop(g) {
  for (let row = 1; row < roofRows.length; row++) {
    const fore = roofRows[row-1], aft = roofRows[row];
    for (let j = -5; j < 5; j++) {
      const a = j/5, b = (j+1)/5;
      const skin = [roofPoint(fore,a),roofPoint(aft,a),roofPoint(aft,b),roofPoint(fore,b)];
      g.face(skin,'ivory');
      g.face(skin.toReversed().map(p => add(p,[0,-roofThickness,0])),'canvas');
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
    g.pipe([side*.94,2.38,.74],aft.at(-1),.021,'hardware');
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
    tube(g,[bottom,top,[side*.99,2.60,-.31]],.024,'hardware');
  }
  g.pipe(glassCorner(0,-1),glassCorner(0,1),.015,'beam');
  const blade = [[-.60,1.77,-.864],[-.25,2.03,-.801]];
  g.pipe([-.78,1.48,-.924],blade[0],.009,'hardware');
  tube(g,blade,.014,'tire');
}

function runningLights(g) {
  for (const [x,glass] of [[-.93,'signal'],[.93,'marker']]) {
    g.block([x,2.691,-.56],[.145,.045,.17],'beam');
    g.pipe([x,2.71,-.56],[x,2.76,-.56],.043,glass,12);
    g.pipe([x,2.76,-.56],[x,2.777,-.56],.053,'beam',12);
  }
  g.pipe([0,2.76,-.14],[0,3.06,-.06],.041,'hardware',12,.023);
  g.pipe([0,3.04,-.06],[0,3.11,-.06],.046,'amber',14);
  g.pipe([0,3.11,-.06],[0,3.129,-.06],.049,'beam',14);
  g.pipe([.55,2.70,.72],[.59,3.27,.84],.013,'hardware',8,.004);
  casing(g,0,.43,[[2.73,.24,.25,.04],[2.80,.27,.27,.054],[2.852,.23,.23,.05]],['beam','ivory']);
  g.pipe([0,2.84,.43],[0,2.90,.43],.055,'hardware');
  g.beam([-.32,2.914,.43],[.32,2.914,.43],.065,.096,'ivory');
}

function gauge(g, x, y, radius, heading) {
  const z = -.097;
  g.pipe([x,y,z-.046],[x,y,z+.007],radius,'brass',24);
  g.pipe([x,y,z+.008],[x,y,z+.011],radius*.84,'coal',24);
  for (let i=0; i<=14; i++) {
    const a = -2.35+i*4.7/14, ray = [Math.sin(a),Math.cos(a),0], c = [x,y,z+.014];
    const major = i%2 === 0;
    g.beam(add(c,mul(ray,radius*(major ? .56 : .68))),add(c,mul(ray,radius*.77)),
      major ? .0035 : .002,.0028,i>11 ? 'ochre' : 'ivory');
  }
  g.beam([x,y,z+.016],[x+Math.sin(heading)*radius*.69,y+Math.cos(heading)*radius*.69,z+.016],.005,.003,'ochre');
  g.pipe([x,y,z+.017],[x,y,z+.019],.006,'brass',12);
}

function faceplateFasteners(g) {
  for (const x of [-.526,.026]) for (const y of [1.123,1.239]) {
    g.pipe(raised([x,y,-.089]),raised([x,y,-.084]),.008,'hardware',12);
    g.beam(raised([x-.004,y-.001,-.0838]),raised([x+.004,y+.001,-.0838]),.0016,.0018,'coal');
  }
}

function dashboard(g) {
  const upper = raisedRows([[.46,.58,.56,.065],[.99,.59,.55,.065],[1.06,.84,.70,.077],
    [1.285,.82,.70,.075],[1.306,.77,.66,.064]]);
  casing(g,helmX,-.47,[[.40,.60,.57,.055],[.46,.64,.59,.065],...upper],
    ['beam','teal','teal','ivory','ivory','timber']);
  g.block(raised([helmX,1.18,-.106]),[.59,.15,.034],'beam');
  faceplateFasteners(g);
  gauge(g,-.43,1.19+helmRise,.057,-.72);
  gauge(g,-.30,1.19+helmRise,.043,.91);
  for (const x of [-.17,-.10,-.03]) {
    g.pipe(raised([x,1.18,-.098]),raised([x,1.18,-.077]),.016,'hardware');
    g.pipe(raised([x,1.18,-.079]),raised([x,1.201,-.061]),.007,'beam');
  }
  g.pipe(raised([.116,1.15,-.34]),raised([.18,1.33,-.28]),.015,'hardware');
  g.pipe(raised([.16,1.335,-.28]),raised([.203,1.335,-.28]),.035,'tire');
  g.pipe(raised([helmX,1.017,-.16]),wheelHub,.049,'beam');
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
  g.pipe([helmX,.402,chairZ],[helmX,.435,chairZ],.15,'beam');
  g.pipe([helmX,.435,chairZ],[helmX,.715,chairZ],.084,'beam',12,.075);
  g.pipe([helmX,.695,chairZ],raised([helmX,.673,chairZ]),.065,'hardware');
  g.pipe([helmX,.713,chairZ],[helmX,.743,chairZ],.09,'hardware',12);
  casing(g,helmX,chairZ,raisedRows([[.65,.47,.44,.07],[.67,.54,.50,.085],
    [.735,.54,.50,.085],[.757,.48,.445,.07]]),['teal','canvas','canvas']);
  for (const dx of [-.17,.17])
    tube(g,[[helmX+dx,.68,chairZ+.05],[helmX+dx,.70,chairZ+.24],[helmX+dx,.97,chairZ+.30]].map(raised),.017,'hardware');
  casing(g,helmX,chairZ+.27,raisedRows([[.81,.45,.105,.03],[.83,.52,.13,.038],
    [1.03,.52,.13,.038,.035],[1.052,.46,.105,.03,.038]]),['canvas','canvas','canvas']);
}

export function fitWheelhouse(g) {
  frames(g);
  hardtop(g);
  runningLights(g);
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
