import {Model,box,add} from './geometry.mjs';

const COLONY_COUNT=11, CRYSTALS_PER_COLONY=3;
function hopper(g,center,size) {
  for(let layer=0;layer<4;layer++) {
    const width=size*(1-layer*.16), h=size*.105, y=layer*h, t=size*.105;
    for(const side of [-1,1]) {
      box(g,'SaltCrystal',add(center,[side*width/2,y,0]),[t,h,width+t]);
      box(g,'SaltCrystal',add(center,[0,y,side*width/2]),[width-t,h,t]);
    }
  }
}
export function saltBloom() {
  const m=new Model(),g=m.group('SteppedHalite');
  for(let i=0;i<COLONY_COUNT;i++) {
    const angle=.15+i*.263,r=3.53;
    const seat=[r*Math.cos(angle),r*Math.sin(angle),-1.27];
    for(let k=0;k<CRYSTALS_PER_COLONY;k++) {
      const seed=i*12.36+k*6.79;
      hopper(g,add(seat,[Math.sin(seed)*.18,k*.039,Math.cos(seed)*.21]),.17+.13*Math.cos(seed)**2);
    }
  }
  return m;
}
