import {Model,TAU,add,beam,box,panel,polar,slab,tube,hoop} from './geometry.mjs';

const IRON='WeatheredSteel', OXIDE='OxidePrimer', BRASS='AgedBrass', BLACK='BlackEnamel';
const LEVELS=[.56,2.8,5.05,7.30,9.55,11.80,14.02];
const HALF_WIDTH=[1.74,1.54,1.33,1.13,.95,.77,.62];
const SIGNS=[[-1,-1],[1,-1],[1,1],[-1,1]];
const corner=(i,k)=>[SIGNS[i][0]*HALF_WIDTH[k],LEVELS[k],SIGNS[i][1]*HALF_WIDTH[k]];
function latticeBay(g,k) {
  for(let i=0;i<4;i++) {
    const j=(i+1)%4, lo=corner(i,k),hi=corner(i,k+1),far=corner(j,k+1);
    beam(g,OXIDE,lo,hi,.136,.159);
    beam(g,OXIDE,hi,far,.102,.096);
    beam(g,IRON,lo,far,.079,.060);
    beam(g,OXIDE,corner(j,k),hi,.058,.060);
    const plate=[hi[0],hi[1]-.02,hi[2]];
    box(g,IRON,plate,[.225,.285,.225]);
  }
}
function instrumentLadder(g) {
  const z=.22;
  for(const x of [-.24,.24]) tube(g,IRON,[x,.29,z],[x,14.55,z],.031,8);
  for(let i=0;i<49;i++) tube(g,IRON,[-.26,.53+i*.286,z],[.26,.53+i*.286,z],.024,7);
  for(const y of [4.3,7,9.7,12.3]) {
    hoop(g,IRON,[0,y,.37],[0,1,0],.40,.022,18,5);
    beam(g,IRON,[0,y,-.97],[0,y,.15],.061);
  }
}
function lowerFittings(g) {
  for(const [sx,sz] of SIGNS) {
    const x=sx*HALF_WIDTH[0],z=sz*HALF_WIDTH[0];
    slab(g,'ShutterConcrete',[x,.19,z],[.86,.54,.86],.08);
    box(g,IRON,[x,.48,z],[.59,.10,.59]);
    for(const dx of [-.21,.21]) for(const dz of [-.21,.21])
      tube(g,'Gunmetal',[x+dx,.52,z+dz],[x+dx,.59,z+dz],.045,6);
  }
  for(const z of [-.96,.96]) beam(g,IRON,[-1.52,.7,z],[1.52,.7,z],.13);
}
function inspectionDeck(g,y,width) {
  box(g,IRON,[0,y,0],[width,.16,width]);
  for(const x of [-1,1]) for(const z of [-1,1])
    tube(g,OXIDE,[x*width/2,y,z*width/2],[x*width/2,y+.76,z*width/2],.037,8);
  for(let i=0;i<4;i++) {
    const h=y+.74, p=SIGNS[i],q=SIGNS[(i+1)%4];
    tube(g,OXIDE,[p[0]*width/2,h,p[1]*width/2],[q[0]*width/2,h,q[1]*width/2],.036,8);
  }
}
function anchorGuy(g,side) {
  const start=[.72*side[0],12.3,.72*side[1]], end=[4.85*side[0],.24,4.45*side[1]];
  const turnbuckle=[end[0]*.91,1.62,end[2]*.91],fork=[turnbuckle[0]*.98,1.91,turnbuckle[2]*.98];
  tube(g,'Gunmetal',start,fork,.028,7);tube(g,BRASS,fork,turnbuckle,.069,8);
  tube(g,IRON,turnbuckle,end,.042,8);
  slab(g,'ShutterConcrete',[end[0],.10,end[2]],[.75,.35,.74],.065);
  hoop(g,IRON,end,[0,0,1],.127,.048,16);
}
function buildYoke(g) {
  for(const x of [-1.59,1.59]) {
    beam(g,OXIDE,[x*.36,14.12,0],[x,15.15,0],.19,.22);
    beam(g,'EnamelCream',[x,15.13,0],[x,16.14,0],.16,.20);
    tube(g,BRASS,[x-.17,16.10,0],[x+.17,16.10,0],.20,18);
  }
}
function barometer(g) {
  const x=-.97,z=-.78, y=10.46;
  beam(g,OXIDE,[x,9.41,z],[x,9.41,.88],.13);
  for(const dy of [-1,1]) tube(g,BRASS,[x,y+dy*.89,z],[x,y+dy*.89+.15,z],.245,20);
  tube(g,'Glass',[x,y-.74,z],[x,y+.84,z],.194,24);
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
export function mast() {
  const m=new Model(), g=m.group('RivetedLattice'), deck=m.group('InspectionHardware');
  for(let k=0;k<LEVELS.length-1;k++) latticeBay(g,k);
  lowerFittings(g); instrumentLadder(deck); inspectionDeck(deck,8.98,2.66); inspectionDeck(deck,14.05,2.1);
  buildYoke(deck);barometer(deck);
  beam(deck,OXIDE,[0,12.72,0],[2.09,12.72,0],.13);
  beam(deck,IRON,[.46,11.88,0],[2.03,12.72,0],.085);
  tube(deck,BRASS,[2.01,12.67,0],[2.01,13.31,0],.085,12);
  beam(deck,IRON,[-1.65,13.3,.18],[.6,13.3,.18],.10);
  for(const x of [-1.53,-1.13]) insulator(deck,x);
  const cable=m.group('StormAnchors');
  for(const side of SIGNS) anchorGuy(cable,side);
  cabinets(m.group('DistributionPanels'));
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
  }
  return m;
}
export function gyroCore() {
  const m=new Model(),g=m.group('MagneticPlummet');
  tube(g,BRASS,[0,-.68,0],[0,.68,0],.047,12);
  tube(g,'Porcelain',[0,-.47,0],[0,-.11,0],.03,20,.26);
  tube(g,BRASS,[0,-.11,0],[0,.19,0],.26,20,.19);
  tube(g,'Porcelain',[0,.19,0],[0,.48,0],.19,20,.025);
  hoop(g,BRASS,[0,0,0],[0,1,0],.54,.034);
  return m;
}
function windCup(g,a) {
  const arm=polar(.48,a,0), axis=[-Math.sin(a),0,Math.cos(a)];
  const r=.205;
  const at=(lat,lon)=>add(arm,add(polar(Math.sin(lat)*r*Math.cos(lon),a,Math.sin(lat)*r*Math.sin(lon)),axis.map(t=>t*Math.cos(lat)*r)));
  for(let i=0;i<5;i++) for(let j=0;j<16;j++) {
    const u=i*Math.PI/10,v=(i+1)*Math.PI/10,p=TAU*j/16,q=TAU*(j+1)/16;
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
  for(let i=0;i<3;i++) windCup(g,TAU*i/3);
  tube(g,BRASS,[0,-.16,0],[0,.15,0],.09,12,.05);
  return m;
}
export function discharge() {
  const m=new Model(),g=m.group('IonizedAir');
  const points=[[-1.53,13.90,.18],[-1.44,14.08,.20],[-1.41,14.01,.18],[-1.32,14.09,.21],[-1.29,13.99,.19],[-1.13,13.89,.18]];
  for(let i=1;i<points.length;i++) tube(g,'ArcBlue',points[i-1],points[i],.015,5);
  return m;
}
