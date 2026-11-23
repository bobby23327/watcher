import {Model,TAU,add,beam,box,panel,polar,slab,tube,hoop} from './geometry.mjs';

const IRON='WeatheredSteel', OXIDE='OxidePrimer', BRASS='AgedBrass', BLACK='BlackEnamel';
const LEVELS=[.56,2.8,5.05,7.30,9.55,11.80,14.02];
const HALF_WIDTH=[1.74,1.54,1.33,1.13,.95,.77,.62];
const SIGNS=[[-1,-1],[1,-1],[1,1],[-1,1]];
const corner=(i,k)=>[SIGNS[i][0]*HALF_WIDTH[k],LEVELS[k],SIGNS[i][1]*HALF_WIDTH[k]];
const SERVICE_FACE=3;
const GLASS_X=-1.52, GLASS_Y=10.46, GLASS_Z=-.48;
const ANCHORS=[[-2.97,-3.015],[4.13,-1.58],[2.80,3.35],[-3.03,3.05]];
const LEG_CAP = .46, WEST_LEG_TOE = -1.05, EAST_LEG_TOE = -.55;
const CABINET_STANDOFF = [0,0,.64];
function bearing(g,x,z,width,depth,toe,cap,bevel) {
  slab(g,'ShutterConcrete',[x,(cap+toe)/2,z],[width,cap-toe,depth],bevel);
}
function halfWidthAt(y) {
  const k=LEVELS.findIndex(top=>top>=y);
  if(k<=0) throw new RangeError('Mast attachment outside a lattice bay.');
  const fraction=(y-LEVELS[k-1])/(LEVELS[k]-LEVELS[k-1]);
  return HALF_WIDTH[k-1]+(HALF_WIDTH[k]-HALF_WIDTH[k-1])*fraction;
}
function serviceKnees(g) {
  for (const sign of [-1,1]) {
    const radius=halfWidthAt(1.65);
    beam(g,OXIDE,[-radius,1.65,sign*radius],[-HALF_WIDTH[1],LEVELS[1],sign*.62],.096,.087);
  }
}
function latticeBay(g,k) {
  for(let i=0;i<4;i++) {
    const j=(i+1)%4, lo=corner(i,k),hi=corner(i,k+1),far=corner(j,k+1);
    beam(g,OXIDE,lo,hi,.136,.159);
    beam(g,OXIDE,hi,far,.102,.096);
    if(i===SERVICE_FACE && k===0) {
      serviceKnees(g);
    } else {
      beam(g,IRON,lo,far,.079,.060);
      beam(g,OXIDE,corner(j,k),hi,.058,.060);
    }
    const plate=[hi[0],hi[1]-.02,hi[2]];
    box(g,IRON,plate,[.225,.285,.225]);
  }
}
function instrumentLadder(g) {
  const z=.22;
  for(const x of [-.24,.24]) {
    tube(g,IRON,[x,.085,z],[x,14.55,z],.031,8);
    box(g,IRON,[x,.075,z],[.17,.048,.19]);
  }
  for(let i=0;i<49;i++) tube(g,IRON,[-.26,.53+i*.286,z],[.26,.53+i*.286,z],.024,7);
  for(const y of [4.3,7,9.7,12.3]) {
    hoop(g,IRON,[0,y,.37],[0,1,0],.40,.022,18,5);
    const width=halfWidthAt(y);
    for(const sign of [-1,1]) beam(g,IRON,[sign*width,y,-width],[sign*.24,y,.22],.063);
  }
}
function lowerFittings(g) {
  bearing(g,0,.22,.83,.34,-1.08,-.040,.05);
  for(const [sx,sz] of SIGNS) {
    const x=sx*HALF_WIDTH[0],z=sz*HALF_WIDTH[0];
    bearing(g,x,z,.86,.86,sx<0 ? WEST_LEG_TOE : EAST_LEG_TOE,LEG_CAP,.08);
    box(g,IRON,[x,.48,z],[.59,.10,.59]);
    box(g,OXIDE,[x,.565,z],[.263,.125,.263]);
    for(const dx of [-.21,.21]) for(const dz of [-.21,.21])
      tube(g,'Gunmetal',[x+dx,.52,z+dz],[x+dx,.59,z+dz],.045,6);
  }
  for(const sign of [-1,1]) {
    const width=halfWidthAt(.70);
    beam(g,IRON,[-width,.70,sign*width],[width,.70,sign*width],.13);
  }
}
function inspectionDeck(g,y,width) {
  const sideWidth=width/2-.50;
  for(const sign of [-1,1]) box(g,IRON,[sign*(.5+sideWidth/2),y,0],[sideWidth,.16,width]);
  const backWidth=width/2-.28,frontWidth=width/2-.76;
  box(g,IRON,[0,y,-.28-backWidth/2],[1,.16,backWidth]);
  box(g,IRON,[0,y,.76+frontWidth/2],[1,.16,frontWidth]);
  for(const x of [-1,1]) for(const z of [-1,1])
    tube(g,OXIDE,[x*width/2,y,z*width/2],[x*width/2,y+.76,z*width/2],.037,8);
  for(let i=0;i<4;i++) {
    const h=y+.74, p=SIGNS[i],q=SIGNS[(i+1)%4];
    tube(g,OXIDE,[p[0]*width/2,h,p[1]*width/2],[q[0]*width/2,h,q[1]*width/2],.036,8);
  }
}
function guyAxis(endXZ,side) {
  const [x,z]=endXZ;
  const end=[x,.38,z], radius=halfWidthAt(12.30);
  const start=[radius*side[0],12.30,radius*side[1]];
  return t=>end.map((v,i)=>v+(start[i]-v)*t);
}
function lowerGuy(g,along) {
  tube(g,IRON,along(0),along(.09),.045,9);
  tube(g,BRASS,along(.09),along(.137),.071,10);
  tube(g,'HazardOchre',along(.142),along(.168),.068,10);
  tube(g,IRON,along(.153),along(.158),.070,10);
}
function anchorGuy(g,endXZ,side) {
  const [x,z]=endXZ;
  const along=guyAxis(endXZ,side), start=along(1);
  tube(g,'Gunmetal',start,along(.137),.029,9);
  lowerGuy(g,along);
  slab(g,'ShutterConcrete',[x,-.11,z],[.75,.77,.74],.065);
  box(g,IRON,[x,.277,z],[.49,.075,.48]);
  const lug=[x,.40,z];
  for(const dx of [-.082,.082]) box(g,IRON,add(lug,[dx,0,0]),[.064,.20,.19]);
  tube(g,BRASS,add(lug,[-.15,0,0]),add(lug,[.15,0,0]),.061,12);
  for(const dx of [-.172,.172]) for(const dz of [-.172,.172]) {
    const p=[x+dx,.305,z+dz];
    tube(g,'Gunmetal',p,add(p,[0,.046,0]),.043,6);
  }
  tube(g,IRON,along(.955),start,.067,12);
}
function buildYoke(g) {
  for(const x of [-1.59,1.59]) {
    beam(g,OXIDE,[x*.46,14.12,0],[x,15.15,0],.19,.22);
    beam(g,'EnamelCream',[x,15.13,0],[x,16.14,0],.16,.20);
    tube(g,BRASS,[x-.17,16.10,0],[x+.17,16.10,0],.20,18);
  }
}
function barometer(g) {
  const x=GLASS_X,z=GLASS_Z, y=GLASS_Y;
  for(const height of [9.58,11.40]) {
    const width=halfWidthAt(height);
    for(const side of [-1,1]) beam(g,OXIDE,[-width,height,side*width],[x,height,z],.088);
  }
  for(const dy of [-1,1]) tube(g,BRASS,[x,y+dy*.89,z],[x,y+dy*.89+.15,z],.245,20);
  tube(g,'Glass',[x,y-.75,z],[x,y+.90,z],.194,24);
  tube(g,'Copper',[x,y-.76,z],[x,y+.22,z],.055,16);
  for(let i=0;i<6;i++) {
    const p=polar(.233,i*TAU/6,0);
    tube(g,IRON,add([x,y-.90,z],p),add([x,y+.98,z],p),.021,7);
  }
  for(let i=0;i<12;i++) box(g,'Porcelain',[x+.048,y-.58+i*.108,z+.13],[.11,.009,.023]);
}
function insulator(g,x) {
  tube(g,'Gunmetal',[x,13.18,.18],[x,13.93,.18],.027,8);
  for(let i=0;i<5;i++) {
    tube(g,'Porcelain',[x,13.36+i*.107,.18],[x,13.40+i*.107,.18],.125,14,.055);
  }
}
function cabinets(g) {
  for(const x of [-.74,.53]) {
    bearing(g,x,1.53,1.19,.75,-1.04,.145,.054);
    slab(g,'Switchgear',[x,.95,1.53],[1.12,1.66,.67],.043);
    box(g,IRON,[x,1.00,1.886],[1.005,1.45,.046]);
    box(g,'Switchgear',[x,1.00,1.924],[.945,1.385,.035]);
    box(g,BLACK,[x+.32,1.02,1.964],[.051,.21,.05]);
    box(g,'EnamelCream',[x,1.34,1.951],[.63,.23,.016]);
    for(let i=0;i<4;i++) box(g,BLACK,[x,.48+i*.055,1.952],[.53,.022,.018]);
    for(const dx of [-.29,0,.29]) {
      tube(g,IRON,[x+dx,.20,1.34],[x+dx,-.07,1.34],.059,8);
    }
  }
}
// The outer edge matches the end of the rotated east stone sill; the ladder shoe carries the inner edge.
const SILL_EDGE = [[-1.106,-.239,.621],[-.901,-.239,-.275]];
const DECK_LIP = [[-.404,.077,.781],[-.199,.077,-.115]];
const LADDER_EDGE = [[.47,.077,.781],[.47,.077,-.115]];

function plateSection(g,outer,inner) {
  const top=[outer[0],outer[1],inner[1],inner[0]];
  const bottom=top.map(p=>add(p,[0,-.067,0]));
  panel(g,IRON,top,[0,1,0]);
  panel(g,IRON,bottom,[0,-1,0]);
  for(let i=0;i<4;i++) {
    const j=(i+1)%4, dx=top[j][0]-top[i][0], dz=top[j][2]-top[i][2];
    panel(g,IRON,[top[i],bottom[i],bottom[j],top[j]],[dz,0,-dx]);
  }
}
function serviceDeck(g) {
  plateSection(g,SILL_EDGE,DECK_LIP);
  plateSection(g,DECK_LIP,LADDER_EDGE);
}
function serviceDeckHardware(g) {
  for(const ratio of [.17,.39,.61,.83]) {
    const row=SILL_EDGE.map((p,i)=>p.map((v,j)=>v+(DECK_LIP[i][j]-v)*ratio));
    beam(g,'HazardOchre',add(row[0],[0,.002,0]),add(row[1],[0,.002,0]),.026,.011);
  }
  for(const x of [-.14,.31]) {
    beam(g,IRON,[x,-.028,-.11],[x,-.028,.78],.082,.11);
    for(const z of [-.05,.71]) tube(g,'Gunmetal',[x,.074,z],[x,.086,z],.034,6);
  }
}
function captureMastContact(m) {
  const frame=m.group('LatticeContact-colonly');
  for(let bay=0;bay<LEVELS.length-1;bay++) latticeBay(frame,bay);
  lowerFittings(frame);
  serviceDeck(frame);
  inspectionDeck(frame,8.98,2.66); inspectionDeck(frame,14.05,2.1);
  buildYoke(frame);
  const bottom=[GLASS_X,GLASS_Y-.89,GLASS_Z],top=[GLASS_X,GLASS_Y+1.04,GLASS_Z];
  tube(frame,BRASS,bottom,top,.215,14);
  for(let i=0;i<ANCHORS.length;i++) {
    const [x,z]=ANCHORS[i], along=guyAxis(ANCHORS[i],SIGNS[i]);
    lowerGuy(frame,along);
    tube(frame,IRON,along(.137),along(1),.029,8);
    slab(frame,'ShutterConcrete',[x,-.11,z],[.75,.77,.74],.065);
    box(frame,IRON,[x,.33,z],[.29,.20,.21]);
  }
  const cabinets=m.group('CabinetContact-colonly',CABINET_STANDOFF);
  for(const x of [-.74,.53]) {
    bearing(cabinets,x,1.53,1.19,.75,-1.04,.145,.054);
    slab(cabinets,'Switchgear',[x,.95,1.53],[1.12,1.66,.67],.043);
    box(cabinets,'Switchgear',[x,1,1.904],[1,1.45,.08]);
  }
}
export function mast() {
  const m=new Model(), g=m.group('RivetedLattice'), deck=m.group('InspectionHardware');
  for(let k=0;k<LEVELS.length-1;k++) latticeBay(g,k);
  lowerFittings(g); instrumentLadder(deck); inspectionDeck(deck,8.98,2.66); inspectionDeck(deck,14.05,2.1);
  serviceDeck(deck); serviceDeckHardware(deck);
  buildYoke(deck);barometer(deck);
  for(const z of [-1,1]) {
    const outer=halfWidthAt(12.72),lower=halfWidthAt(11.88);
    beam(deck,OXIDE,[outer,12.72,z*outer],[2.01,12.72,0],.11);
    beam(deck,IRON,[lower,11.88,z*lower],[2.01,12.72,0],.079);
  }
  tube(deck,BRASS,[2.01,12.67,0],[2.01,13.31,0],.085,12);
  beam(deck,IRON,[-1.65,13.3,.18],[.6,13.3,.18],.10);
  for(const x of [-1.53,-1.13]) insulator(deck,x);
  const cable=m.group('StormAnchors');
  for(let i=0;i<SIGNS.length;i++) anchorGuy(cable,ANCHORS[i],SIGNS[i]);
  captureMastContact(m);
  cabinets(m.group('DistributionPanels',CABINET_STANDOFF));
  return m;
}
export function armillary() {
  const m=new Model(), g=m.group('GraduatedBrassMeridian');
  hoop(g,BRASS,[0,0,0],[0,0,1],1.31,.067,80,8);
  hoop(g,'Copper',[0,0,.049],[0,0,1],1.29,.019,80,5);
  for(let i=0;i<48;i++) {
    const a=TAU*i/48, point=r=>[Math.cos(a)*r,Math.sin(a)*r,.041];
    tube(g,i%4===0?'EnamelCream':BLACK,point(1.264),point(i%4===0?1.366:1.333),.010,5);
  }
  for(const sign of [-1,1]) {
    tube(g,BRASS,[sign*1.27,0,0],[sign*1.48,0,0],.093,16);
    tube(g,'Gunmetal',[sign*1.34,0,0],[sign*1.43,0,0],.123,12);
    tube(g,BRASS,[0,sign*1.075,0],[0,sign*1.34,0],.089,16);
    tube(g,'Gunmetal',[0,sign*1.12,0],[0,sign*1.18,0],.114,14);
  }
  const contact=m.group('MovingRimContact-colonly');
  hoop(contact,BRASS,[0,0,0],[0,0,1],1.31,.064,36,5);
  return m;
}
export function gyroCore() {
  const m=new Model(),g=m.group('MagneticPlummet');
  tube(g,BRASS,[0,-.84,0],[0,.84,0],.047,12);
  for(const side of [-1,1]) tube(g,IRON,[0,side*.77,0],[0,side*.865,0],.087,12);
  tube(g,'Porcelain',[0,-.47,0],[0,-.11,0],.03,20,.26);
  tube(g,BRASS,[0,-.11,0],[0,.19,0],.26,20,.19);
  tube(g,'Porcelain',[0,.19,0],[0,.48,0],.19,20,.025);
  hoop(g,BRASS,[0,0,0],[0,1,0],.54,.034);
  return m;
}
function windCup(g,a,bands=5,sectors=16) {
  const arm=polar(.48,a,0), axis=[-Math.sin(a),0,Math.cos(a)];
  const r=.205;
  const at=(lat,lon)=>add(arm,add(polar(Math.sin(lat)*r*Math.cos(lon),a,Math.sin(lat)*r*Math.sin(lon)),axis.map(t=>t*Math.cos(lat)*r)));
  for(let i=0;i<bands;i++) for(let j=0;j<sectors;j++) {
    const u=i*Math.PI/(2*bands),v=(i+1)*Math.PI/(2*bands),p=TAU*j/sectors,q=TAU*(j+1)/sectors;
    const points=[at(u,p),at(v,p),at(v,q)];
    if(i>0) points.push(at(u,q));
    const outside=points[1].map((val,k)=>val-arm[k]);
    panel(g,BRASS,points,outside);
    panel(g,IRON,points.map(p=>add(arm,p.map((v,k)=>(v-arm[k])*.972))),outside.map(v=>-v));
  }
  hoop(g,IRON,arm,axis,r,.013,24,5);
  tube(g,'Gunmetal',[0,0,0],arm,.027,8);
}
export function windRotor() {
  const m=new Model(),g=m.group('CupAnemometer');
  const contact=m.group('CupContact-colonly');
  for(let i=0;i<3;i++) {
    windCup(g,TAU*i/3);
    windCup(contact,TAU*i/3,3,8);
  }
  tube(g,BRASS,[0,-.16,0],[0,.15,0],.09,12,.05);
  return m;
}
export function discharge() {
  const m=new Model(),g=m.group('IonizedAir');
  const points=[[-1.53,13.90,.18],[-1.44,14.08,.20],[-1.41,14.01,.18],[-1.32,14.09,.21],[-1.29,13.99,.19],[-1.13,13.89,.18]];
  for(let i=1;i<points.length;i++) tube(g,'ArcBlue',points[i-1],points[i],.015,5);
  return m;
}
