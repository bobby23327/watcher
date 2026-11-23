import {Model,TAU,add,box,beam,slab,tube,hoop,panel} from './geometry.mjs';

const CONCRETE='ShutterConcrete', IRON='WeatheredSteel', BLACK='BlackEnamel', BRASS='AgedBrass';
const BOWL_RADIUS=3.57, SECTORS=72, PROFILE_BANDS=18;
const section=(r,a,z)=>[r*Math.cos(a),r*Math.sin(a),z];
const depth=r=>-1.39*(r/BOWL_RADIUS)**2;

function parabolicFace(g,back) {
  const surface=(i,j)=>{const r=BOWL_RADIUS*i/PROFILE_BANDS;return section(r,TAU*j/SECTORS,depth(r)+(back?.51:0));};
  for(let i=0;i<PROFILE_BANDS;i++) for(let j=0;j<SECTORS;j++) {
    const ring=[surface(i,j),surface(i+1,j),surface(i+1,j+1)];
    if(i>0) ring.push(surface(i,j+1));
    panel(g,CONCRETE,ring,[0,0,back?1:-1]);
  }
}
function castLip(g) {
  const profile=[[3.57,-1.39],[3.62,-1.32],[3.65,-1.12],[3.61,-.81],[3.57,-.88]];
  for(let j=0;j<SECTORS;j++) for(let i=0;i<profile.length-1;i++) {
    const [r,z]=profile[i],[s,w]=profile[i+1], a=TAU*j/SECTORS,b=TAU*(j+1)/SECTORS;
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
export function reflector() {
  const m=new Model(), shell=m.group('ParabolicCasting');
  parabolicFace(shell,false); parabolicFace(shell,true); castLip(shell); castingDetails(shell);
  buildReceiver(m.group('CeramicPickup'));
  return m;
}
function pier(g,x) {
  slab(g,CONCRETE,[x,.28,.79],[1.5,.64,4.05],.12);
  const outline=[[-.78,.5],[2.48,.5],[1.13,4.48],[.45,4.67],[-.07,3.37]];
  const side=dx=>outline.map(([z,y])=>[x+dx,y,z]);
  panel(g,CONCRETE,side(-.48),[-1,0,0]);panel(g,CONCRETE,side(.48),[1,0,0]);
  for(let i=0;i<outline.length;i++) {
    const j=(i+1)%outline.length, [z,y]=outline[i],[w,h]=outline[j];
    panel(g,CONCRETE,[[x-.48,y,z],[x+.48,y,z],[x+.48,h,w],[x-.48,h,w]],[0,z-w,h-y]);
  }
  tube(g,IRON,[x-.54,4.13,.54],[x+.54,4.13,.54],.43,24);
  tube(g,BRASS,[x-.59,4.13,.54],[x+.59,4.13,.54],.18,16);
}
export function mirrorFooting() {
  const m=new Model(), feet=m.group('TwinCounterforts'), fittings=m.group('ElevationDrive');
  slab(feet,CONCRETE,[0,.10,.84],[4.55,.3,3.95],.13);
  for(const x of [-1.05,1.05]) pier(feet,x);
  tube(fittings,IRON,[-1.79,4.13,.54],[1.79,4.13,.54],.13,16);
  beam(fittings,IRON,[0,.43,2.28],[0,3.87,.67],.21);
  tube(fittings,BRASS,[0,1.55,1.67],[0,2.94,1.05],.16,14);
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
export function bunker() {
  const m=new Model(), casting=m.group('ShelterCasting'), hardware=m.group('WatertightHatch');
  slab(casting,CONCRETE,[0,.13,.13],[6.22,.35,4.45],.14);
  slab(casting,CONCRETE,[0,1.36,-.30],[5.8,2.53,3.28],.16);
  slab(casting,CONCRETE,[-1.02,1.34,1.53],[3.54,2.43,.57],.09);
  slab(casting,CONCRETE,[2.55,1.38,1.48],[.52,2.42,.62],.07);
  slab(casting,CONCRETE,[1.57,.74,1.47],[1.62,1.37,.68],.065);
  slab(casting,CONCRETE,[1.57,2.27,1.49],[1.68,.70,.67],.065);
  slab(casting,CONCRETE,[0,2.80,.01],[6.18,.56,4.08],.16);
  buildBulkhead(hardware); buildScope(m.group('ObservationSlit'));
  const roof=m.group('IntakeAndDrain');
  buildRoofVent(roof,1.72,-.83,3.83);buildRoofVent(roof,2.18,-.68,3.6);
  for(const x of [-2.73,2.73]) tube(roof,IRON,[x,.29,-1.62],[x,2.92,-1.62],.074,12);
  for(let i=0;i<3;i++) slab(casting,CONCRETE,[-.72,.07+i*.082,2.35-i*.25],[2.38,.18,.42],.036);
  box(hardware,BLACK,[1.58,2.24,1.837],[1.38,.42,.044]);
  return m;
}
