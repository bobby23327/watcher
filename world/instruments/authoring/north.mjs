import {Model,TAU,add,box,beam,slab,tube,hoop,panel} from './geometry.mjs';

const CONCRETE='ShutterConcrete', IRON='WeatheredSteel', BLACK='BlackEnamel', BRASS='AgedBrass';
const BOWL_RADIUS=3.57, SECTORS=72, PROFILE_BANDS=18;
const section=(r,a,z)=>[r*Math.cos(a),r*Math.sin(a),z];
const depth=r=>-1.39*(r/BOWL_RADIUS)**2;

function parabolicFace(g,back,bands=PROFILE_BANDS,sectors=SECTORS) {
  const surface=(i,j)=>{const r=BOWL_RADIUS*i/bands;return section(r,TAU*j/sectors,depth(r)+(back?.51:0));};
  for(let i=0;i<bands;i++) for(let j=0;j<sectors;j++) {
    const ring=[surface(i,j),surface(i+1,j),surface(i+1,j+1)];
    if(i>0) ring.push(surface(i,j+1));
    panel(g,CONCRETE,ring,[0,0,back?1:-1]);
  }
}
function castLip(g,sectors=SECTORS) {
  const profile=[[3.57,-1.39],[3.62,-1.32],[3.65,-1.12],[3.61,-.81],[3.57,-.88]];
  for(let j=0;j<sectors;j++) for(let i=0;i<profile.length-1;i++) {
    const [r,z]=profile[i],[s,w]=profile[i+1], a=TAU*j/sectors,b=TAU*(j+1)/sectors;
    panel(g,CONCRETE,[section(r,a,z),section(r,b,z),section(s,b,w),section(s,a,w)],section(1,(a+b)/2,0));
  }
}
function castingDetails(g) {
  for(let j=0;j<16;j++) {
    const angle=TAU*j/16;
    for(let i=0;i<5;i++) {
      const r=.78+i*.53,s=r+.53;
      beam(g,CONCRETE,section(r,angle,depth(r)+.55),section(s,angle,depth(s)+.55),.14,.17);
    }
    const tip=section(3.52,angle,-1.38);
    tube(g,IRON,tip,add(tip,[0,0,-.026]),.049,8);
  }
  for(const r of [1.37,2.65]) hoop(g,CONCRETE,[0,0,depth(r)-.004],[0,0,1],r,.016,96,5);
  hoop(g,IRON,[0,0,-1.02],[0,0,1],3.64,.029,96,5);
  hoop(g,CONCRETE,[0,0,.38],[0,0,1],.96,.16,64,6);
}
function buildReceiver(g) {
  tube(g,BRASS,[0,0,.09],[0,0,-.27],.31,24,.17);
  tube(g,'Copper',[0,0,-.18],[0,0,-2.24],.056,18);
  for(let i=0;i<9;i++) {
    const z=-.28-i*.108;
    tube(g,'Porcelain',[0,0,z],[0,0,z-.054],.116,16,.152);
  }
  tube(g,BRASS,[0,0,-1.91],[0,0,-2.20],.16,20,.24);
  tube(g,BLACK,[0,0,-2.205],[0,0,-2.218],.19,20);
  for(let i=0;i<3;i++) {
    const angle=TAU*i/3+Math.PI/2, a=section(2.62,angle,depth(2.62)), b=section(.17,angle,-2.03);
    tube(g,BRASS,a,b,.027,8);
    tube(g,IRON,section(2.67,angle,depth(2.67)),section(2.61,angle,depth(2.61)-.08),.09,8);
  }
  for(let i=-2;i<=2;i++) tube(g,BRASS,[i*.059,-.116,-2.224],[i*.059,.116,-2.224],.008,5);
}
const SHAFT_HEIGHT = 4.72;
const SHAFT_DEPTH = 1.42;
const PIER_AXIS_X = 1.50;
const FACE_OFFSET_Y = .02;
const PIER_SECTION = [[.72,.32],[3.22,.32],[2.10,4.55],[1.66,5.01],[1.24,5.01],[1.07,4.45]];

function movingYoke(g) {
  for (const sign of [-1,1]) {
    const x = sign*.92;
    const axle = [x,-FACE_OFFSET_Y,SHAFT_DEPTH];
    for (const y of [-.49,.51]) {
      const seat = [x,y,depth(Math.hypot(x,y))+.49];
      beam(g,IRON,seat,axle,.14,.18);
      box(g,BRASS,seat,[.25,.23,.10]);
    }
    tube(g,IRON,add(axle,[-.13,0,0]),add(axle,[.13,0,0]),.235,20);
  }
}
export function reflector() {
  const m=new Model(), shell=m.group('ParabolicCasting');
  parabolicFace(shell,false); parabolicFace(shell,true); castLip(shell); castingDetails(shell);
  movingYoke(m.group('TrunnionCarriage'));
  buildReceiver(m.group('CeramicPickup'));
  const physical=m.group('ReflectorContact-colonly');
  parabolicFace(physical,false,8,36); parabolicFace(physical,true,8,36); castLip(physical,36);
  tube(physical,BRASS,[0,0,0],[0,0,-2.20],.083,10);
  tube(physical,BRASS,[0,0,-1.91],[0,0,-2.218],.16,12,.23);
  return m;
}
function pier(g,x) {
  slab(g,CONCRETE,[x,.195,1.95],[1.20,.75,3.11],.11);
  const side=dx=>PIER_SECTION.map(([z,y])=>[x+dx,y,z]);
  const left=side(-.34),right=side(.34);
  panel(g,CONCRETE,left,[-1,0,0]);panel(g,CONCRETE,right,[1,0,0]);
  for(let i=0;i<PIER_SECTION.length;i++) {
    const next=(i+1)%PIER_SECTION.length, [z,y]=PIER_SECTION[i],[w,h]=PIER_SECTION[next];
    panel(g,CONCRETE,[left[i],right[i],right[next],left[next]],[0,z-w,h-y]);
  }
}
function bearingCaps(g,x) {
  const out=Math.sign(x);
  const point=offset=>[x+out*offset,SHAFT_HEIGHT,SHAFT_DEPTH];
  tube(g,IRON,point(-.38),point(.38),.36,28);
  tube(g,BRASS,point(.38),point(.46),.256,28);
  tube(g,'Gunmetal',point(.46),point(.50),.14,20);
  for(let i=0;i<6;i++) {
    const angle=TAU*i/6,delta=[0,.297*Math.cos(angle),.297*Math.sin(angle)];
    tube(g,'Gunmetal',add(point(.375),delta),add(point(.408),delta),.034,6);
  }
}
function fixedFoundations(g) {
  slab(g,CONCRETE,[0,-.12,1.89],[4.55,.62,3.37],.10);
  for(const sign of [-1,1]) pier(g,PIER_AXIS_X*sign);
  tube(g,IRON,[-1.90,SHAFT_HEIGHT,SHAFT_DEPTH],[1.90,SHAFT_HEIGHT,SHAFT_DEPTH],.134,18);
}
export function mirrorFooting() {
  const m=new Model(), feet=m.group('TwinCounterforts'), fittings=m.group('ElevationDrive');
  fixedFoundations(feet);
  fixedFoundations(m.group('FootingContact-colonly'));
  for(const x of [-PIER_AXIS_X,PIER_AXIS_X]) bearingCaps(fittings,x);
  const heel=[0,.40,2.92], crown=[0,SHAFT_HEIGHT,SHAFT_DEPTH];
  slab(fittings,IRON,[0,.24,2.92],[.65,.18,.52],.035);
  tube(fittings,IRON,heel,crown,.098,16);
  tube(fittings,BRASS,[0,.73,2.81],[0,2.49,2.20],.155,16);
  for(const [center,radius] of [[heel,.17],[crown,.22]])
    tube(fittings,IRON,add(center,[-.20,0,0]),add(center,[.20,0,0]),radius,20);
  return m;
}
function chippedHazardRing(g,center) {
  for(let i=0;i<16;i++) {
    const angle=TAU*i/16, skew=.044;
    const arc=(r,a)=>add(center,section(r,a,.172));
    panel(g,BLACK,[arc(.978,angle),arc(1.058,angle+skew),arc(1.058,angle+skew+.168),arc(.978,angle+.168)],[0,0,1]);
  }
}
function buildBulkhead(g) {
  const c=[-.76,1.38,1.81];
  box(g,BLACK,add(c,[0,0,-.05]),[2.46,2.52,.14]);
  tube(g,IRON,c,add(c,[0,0,.13]),1.17,48);
  tube(g,'HazardOchre',add(c,[0,0,.13]),add(c,[0,0,.17]),1.06,48);
  chippedHazardRing(g,c);
  tube(g,'Switchgear',add(c,[0,0,.17]),add(c,[0,0,.28]),.98,48,.91);
  hoop(g,IRON,add(c,[0,0,.28]),[0,0,1],.91,.041);
  for(let i=0;i<20;i++) {
    const a=i*TAU/20, p=add(c,section(1.108,a,.12));
    tube(g,'Gunmetal',p,add(p,[0,0,.038]),.044,6);
  }
  const hub=add(c,[0,0,.44]);
  tube(g,BRASS,add(c,[0,0,.26]),hub,.10,12);
  hoop(g,IRON,hub,[0,0,1],.34,.038,40);
  for(let i=0;i<5;i++) tube(g,IRON,hub,add(hub,section(.33,TAU*i/5,0)),.021,8);
  for(const y of [.80,1.92]) {
    box(g,IRON,[-1.61,y,2.07],[.59,.13,.14]);
    tube(g,'Gunmetal',[-1.89,y-.135,2.09],[-1.89,y+.135,2.09],.082,12);
  }
}
function buildScope(g) {
  box(g,BLACK,[1.54,1.66,1.49],[1.62,.45,.13]);
  box(g,'Gunmetal',[1.54,1.65,1.59],[1.35,.28,.06]);
  box(g,'PhosphorGlass',[1.54,1.65,1.64],[1.16,.172,.012]);
  const trace=i=>[.995+i*.017,1.65+.044*Math.sin(i*.55)*Math.cos(i*.072),1.649];
  for(let i=0;i<64;i++) tube(g,'LuminousTrace',trace(i),trace(i+1),.008,5);
  for(const x of [1.14,1.94]) box(g,BLACK,[x,1.65,1.69],[.025,.175,.04]);
  for(const x of [.77,2.35]) box(g,IRON,[x,1.66,1.69],[.09,.48,.26]);
}
function buildRoofVent(g,x,z,h) {
  tube(g,BLACK,[x,2.95,z],[x,h,z],.15,16);
  for(const y of [3.11,h-.31]) tube(g,IRON,[x,y,z],[x,y+.07,z],.20,14);
  tube(g,IRON,[x,h-.14,z],[x,h,z],.32,18,.13);
}
function shelterCasting(casting) {
  slab(casting,CONCRETE,[0,-.035,-.03],[6.22,.64,4.20],.12);
  slab(casting,CONCRETE,[0,1.36,-.30],[5.8,2.53,3.28],.16);
  slab(casting,CONCRETE,[-1.02,1.34,1.53],[3.54,2.43,.57],.09);
  slab(casting,CONCRETE,[2.55,1.38,1.48],[.52,2.42,.62],.07);
  slab(casting,CONCRETE,[1.57,.74,1.47],[1.62,1.37,.68],.065);
  slab(casting,CONCRETE,[1.57,2.27,1.49],[1.68,.70,.67],.065);
  slab(casting,CONCRETE,[0,2.80,.01],[6.18,.56,4.08],.16);
  const pouredBase=-.40, firstTread=.025, riser=.135;
  for(let i=0;i<3;i++) {
    const top=firstTread+i*riser;
    slab(casting,CONCRETE,[-.76,(top+pouredBase)/2,2.95-i*.34],[2.38,top-pouredBase,.47],.036);
  }
}
export function bunker() {
  const m=new Model(), hardware=m.group('WatertightHatch');
  shelterCasting(m.group('ShelterCasting'));
  const contact=m.group('ShelterContact-colonly');
  shelterCasting(contact);
  tube(contact,IRON,[-.76,1.38,1.81],[-.76,1.38,1.95],1.17,32);
  tube(contact,IRON,[-.76,1.38,1.95],[-.76,1.38,2.096],.98,32,.91);
  hoop(contact,IRON,[-.76,1.38,2.25],[0,0,1],.34,.036,20,5);
  box(contact,BLACK,[1.54,1.65,1.632],[1.35,.28,.035]);
  buildBulkhead(hardware); buildScope(m.group('ObservationSlit'));
  const roof=m.group('IntakeAndDrain');
  for(const part of [roof,contact]) {
    buildRoofVent(part,1.72,-.83,3.83);
    buildRoofVent(part,2.18,-.68,3.6);
  }
  for(const x of [-2.73,2.73]) tube(roof,IRON,[x,.29,-1.62],[x,2.92,-1.62],.074,12);
  box(hardware,BLACK,[1.58,2.24,1.837],[1.38,.42,.044]);
  return m;
}
