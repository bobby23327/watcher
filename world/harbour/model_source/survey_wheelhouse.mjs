import {add, mul, Z} from './mesh.mjs';
import {casing, tube} from './boatwright.mjs';

const helmX = -.25;
const chairZ = .65;
const wheelHub = [helmX,1.12,.055];
const shaftRake = -Math.PI/7;
const forwardPosts = [-.84,.79];
export const canopyPosts = forwardPosts.flatMap(x => [
  [[x,.40,-.90],[x,1.15,-.92],[x,2.33,-.65]],
  [[x,.40,1.37],[x,1.24,1.34],[x,2.32,.89]],
]);
const roofStations = [[-1.10,.69,2.31],[-1.03,.87,2.34],[-.84,.92,2.365],
  [.62,.94,2.355],[1.02,.90,2.325],[1.12,.76,2.30]];

function canopyPoint([z,w,h], fraction, drop = 0) {
  return [w*fraction, h+.115*(1-fraction*fraction)-drop, z];
}

function canvasTop(g) {
  for (let row = 1; row < roofStations.length; row++) {
    const fore = roofStations[row-1], aft = roofStations[row];
    for (let j = -4; j < 4; j++) {
      const a = j/4, b = (j+1)/4;
      const skin = [canopyPoint(fore,a),canopyPoint(aft,a),canopyPoint(aft,b),canopyPoint(fore,b)];
      g.face(skin,'canvas');
      g.face(skin.toReversed().map(p => add(p,[0,-.034,0])),'canvas');
    }
    for (const side of [-1,1]) {
      const a = canopyPoint(fore,side), b = canopyPoint(aft,side);
      const hem = [a,b,add(b,[0,-.081,0]),add(a,[0,-.081,0])];
      g.face(side < 0 ? hem.toReversed() : hem,'canvas');
      g.face(side < 0 ? hem : hem.toReversed(),'canvas');
      tube(g,[add(a,[0,-.074,0]),add(b,[0,-.074,0])],.008,'rope');
    }
  }
  for (const end of [roofStations[0],roofStations.at(-1)]) {
    const arc = Array.from({length:9}, (_,i) => canopyPoint(end,i/4-1,.023));
    tube(g,arc,.030,'timber');
  }
}

function frames(g) {
  for (const [i,x] of forwardPosts.entries()) {
    tube(g,canopyPosts[2*i],.031,'hardware');
    tube(g,canopyPosts[2*i+1],.032,'hardware');
    tube(g,[[x,1.80,1.07],[x,2.31,.46]],.018,'hardware');
    for (const z of [-.90,1.37]) casing(g,x,z,[[.40,.16,.17,.025],[.43,.15,.16,.022]],['beam']);
    g.pipe([x,2.32,-.70],[x,2.32,.93],.026,'timber');
  }
  for (const [y,z] of [[1.17,-.905],[1.92,-.733],[2.31,-.65],[2.31,.89]])
    g.pipe([forwardPosts[0],y,z],[forwardPosts[1],y,z],.025,'hardware');
  g.pipe([-.013,1.17,-.905],[-.013,1.92,-.733],.012,'beam');
  g.pipe([-.66,1.19,-.932],[-.30,1.61,-.834],.007,'beam');
  g.pipe([-.42,1.49,-.86],[-.19,1.77,-.797],.012,'tire');
}

function rolledSideCurtain(g) {
  const x = -.877, y = 2.222;
  const stations = [[-.56,.046],[-.49,.067],[-.21,.073],[-.18,.057],[.17,.073],
    [.46,.070],[.49,.055],[.76,.069],[.81,.051]];
  for (let i=1; i<stations.length; i++) {
    const [za,ra] = stations[i-1], [zb,rb] = stations[i];
    g.pipe([x,y,za],[x,y,zb],ra,'canvas',16,rb);
  }
  for (const z of [-.19,.49]) {
    g.pipe([x,y,z-.018],[x,y,z+.018],.069,'rope',16);
    g.beam([x-.035,y+.04,z],[x-.035,2.33,z],.025,.009,'rope');
  }
  for (const fraction of [-.48,.48]) {
    const seam = roofStations.map(s => canopyPoint(s,fraction,-.002));
    tube(g,seam,.003,'canvas',6);
  }
}

function runningLights(g) {
  for (const [x,glass] of [[-.89,'signal'],[.89,'marker']]) {
    g.block([x,2.37,-.56],[.075,.075,.16],'beam');
    g.pipe([x,2.39,-.56],[x,2.447,-.56],.039,glass,12);
    g.pipe([x,2.445,-.56],[x,2.455,-.56],.042,'beam',12);
  }
  g.pipe([0,2.44,-.43],[0,2.72,-.40],.026,'ivory',12,.018);
  g.pipe([0,2.71,-.40],[0,2.774,-.40],.039,'amber',14);
  g.pipe([0,2.774,-.40],[0,2.79,-.40],.043,'beam');
  g.pipe([.56,2.39,.84],[.60,2.96,.96],.009,'hardware',7,.003);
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
  g.pipe([x,y,z+.015],[x,y,z+.019],.006,'brass',12);
}

function faceplateFasteners(g) {
  for (const x of [-.526,.026]) for (const y of [1.123,1.239]) {
    g.pipe([x,y,-.089],[x,y,-.084],.008,'hardware',12);
    g.beam([x-.004,y-.001,-.0838],[x+.004,y+.001,-.0838],.0016,.0018,'coal');
  }
}

function dashboard(g) {
  casing(g,helmX,-.47,[[.40,.54,.53,.055],[.46,.58,.56,.065],[.99,.59,.55,.065],
    [1.06,.79,.70,.075],[1.285,.77,.70,.075],[1.306,.72,.66,.064]],['beam','teal','ivory','ivory','timber']);
  g.block([helmX,1.18,-.106],[.59,.15,.034],'beam');
  faceplateFasteners(g);
  gauge(g,-.43,1.19,.057,-.72);
  gauge(g,-.30,1.19,.043,.91);
  for (const x of [-.17,-.10,-.03]) {
    g.pipe([x,1.18,-.098],[x,1.18,-.077],.016,'hardware');
    g.pipe([x,1.18,-.079],[x,1.201,-.061],.007,'beam');
  }
  g.pipe([.116,1.15,-.34],[.18,1.33,-.28],.015,'hardware');
  g.pipe([.16,1.335,-.28],[.203,1.335,-.28],.035,'tire');
  g.pipe([helmX,1.017,-.16],wheelHub,.049,'beam');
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
  g.pipe([helmX,.435,chairZ],[helmX,.673,chairZ],.065,'hardware');
  casing(g,helmX,chairZ,[[.65,.47,.44,.07],[.67,.54,.50,.085],[.735,.54,.50,.085],
    [.757,.48,.445,.07]],['teal','canvas','canvas']);
  for (const dx of [-.17,.17]) tube(g,[[helmX+dx,.68,chairZ+.05],[helmX+dx,.70,chairZ+.24],[helmX+dx,.97,chairZ+.30]],.017,'hardware');
  casing(g,helmX,chairZ+.27,[[.81,.45,.105,.03],[.83,.52,.13,.038],[1.03,.52,.13,.038,.035],
    [1.052,.46,.105,.03,.038]],['canvas','canvas','canvas']);
}

export function fitWheelhouse(g) {
  frames(g);
  canvasTop(g);
  rolledSideCurtain(g);
  runningLights(g);
  dashboard(g);
  steeringWheel(g);
  chair(g);
}

export function outboard(g) {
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
}
