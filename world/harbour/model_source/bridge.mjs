import {Asset,Y,Z,add} from './mesh.mjs';

const LENGTH=12,HALF_WIDTH=1.18,PANELS=6;
export function bridge(){
  const g=new Asset('cantilever');
  bridgeBearings(g);
  g.group('Anchorage-col');
  for(const z of [-1,1]){
    g.block([-0.25,-0.37,z],[1.65,0.80,0.49],'masonry');
    g.block([-0.35,0.06,z],[1.45,0.12,0.44],'beam');
    for(const x of [-0.86,0.15])for(const dz of [-0.16,0.16])g.pipe([x,0.12,z+dz],[x,0.18,z+dz],0.068,'hardware',6);
  }
  for(const side of [-1,1])truss(g,side*HALF_WIDTH);
  grating(g);g.group('CrossFrames');
  for(let i=0;i<=PANELS;i++){
    const x=-i*LENGTH/PANELS;
    g.block([x,-0.18,0],[0.16,0.26,2.54],'beam');
    if(i<PANELS)g.beam([x,-0.36,-1.12],[x-2,-0.36,1.12],0.09,0.07,'oxide');
  }
  overhead(g);return g;
}
function bridgeBearings(g){
  g.group('CliffBearings-col');
  for(const z of [-1,1]){
    g.block([0.49,-1.56,z],[1.33,2.48,0.62],'masonry');
    g.block([0.03,-2.54,z],[0.77,0.38,0.76],'masonry');
    g.block([-0.27,-2.51,z],[0.13,0.34,0.53],'oxide');
    for(const dz of [-0.17,0.17])
      g.pipe([-0.35,-2.51,z+dz],[-0.25,-2.51,z+dz],0.058,'hardware',6);
  }
  const run=0.94,rise=0.16,slope=Math.atan2(rise,run);
  const axes=[[Math.cos(slope),Math.sin(slope),0],[-Math.sin(slope),Math.cos(slope),0],Z];
  g.block([0.17,0.061,0],[Math.hypot(run,rise),0.067,1.75],'beam',axes);
  for(const x of [-0.18,0.04,0.26,0.48]){
    const y=0.10+(x-0.17)*rise/run;
    g.block([x,y,0],[0.027,0.014,1.55],'hardware',axes);
  }
}
function truss(g,z){
  g.group(z<0?'NorthRivetedTruss-col':'SouthRivetedTruss-col');
  const depth=(i)=>-2.65+2.08*i/PANELS;
  g.block([-6,-0.12,z],[12.45,0.25,0.2],'oxide');
  g.beam([0,depth(0),z],[-12,depth(6),z],0.20,0.22,'beam');
  for(let i=0;i<=PANELS;i++){
    const x=-i*2;
    g.beam([x,-0.15,z],[x,depth(i),z],0.15,0.17,'oxide');
    if(i<PANELS)g.beam([x,depth(i),z],[x-2,-0.13,z],0.13,0.15,'oxide');
    g.block([x,-0.21,z],[0.43,0.42,0.25],'beam');
    for(const dx of [-0.12,0.12])for(const dy of [-0.10,0.10]){
      const pos=[x+dx,-0.20+dy,z+Math.sign(z)*0.12];
      g.pipe(pos,add(pos,[0,0,Math.sign(z)*0.034]),0.042,'hardware',8);
    }
  }
  railing(g,z);
}
function railing(g,z){
  for(let i=0;i<=PANELS;i++){
    const x=-2*i;
    g.pipe([x,0,z],[x,1.13,z],0.047,'beam');
    g.pipe([x,0.02,z],[x,0.12,z],0.091,'oxide');
    if(i===PANELS)continue;
    g.pipe([x,1.08,z],[x-2,1.08,z],0.044,'beam');
    g.cable(Array.from({length:7},(_,j)=>[x-j/3,0.61-0.12*Math.sin(j*Math.PI/6),z]),0.016,'hardware',5);
  }
}
function grating(g){
  g.group('OpenGrating');
  for(let i=0;i<120;i++)g.block([-0.05-i*0.1,-0.028,0],[0.029,0.075,2.32],'hardware');
  for(let i=0;i<9;i++)g.block([-6,-0.059,-1.04+i*0.26],[12,0.064,0.021],'beam');
  for(const x of [-1,-3,-5,-7,-9,-11]){
    g.block([x,0.02,-1.08],[0.29,0.02,0.12],'ochre');
    g.block([x,0.02,1.08],[0.29,0.02,0.12],'ochre');
  }
}
function overhead(g){
  g.group('SheaveGantry-col');
  for(const z of [-0.91,0.91]){
    g.beam([-10.3,0.12,z],[-11.72,3.45,z*0.45],0.14,0.15,'ochre');
    g.beam([-12.04,0.12,z],[-11.72,3.45,z*0.45],0.14,0.15,'beam');
    g.block([-11.85,0.05,z],[0.61,0.09,0.49],'oxide');
    g.beam([-11.5,2.72,z*0.53],[-12.89,2.37,z*0.32],0.11,0.12,'beam');
    g.beam([-11.72,3.45,z*0.45],[-12.89,2.37,z*0.32],0.11,0.12,'ochre');
  }
  g.block([-11.72,3.47,0],[0.2,0.18,1.26],'ochre');
  g.pipe([-12.86,2.39,-0.4],[-12.86,2.39,0.4],0.079,'hardware');
  g.ring([-12.86,2.39,0],Z,0.27,0.055,'brass');
  g.pipe([-12.86,2.39,-0.08],[-12.86,2.39,0.08],0.265,'beam',24);
  g.group('SoundingLine');
  g.cable([[-10.14,1.32,0],[-12.84,2.68,0],[-13.12,2.41,0],[-13.12,-21,0]],0.028,'tire');
}
export function winch(){
  const g=new Asset('hydrophone_winch');
  g.group('BoltedFeet-col');g.block([0,0.10,0],[2.32,0.18,1.77],'beam');
  for(const x of [-0.97,0.97])for(const z of [-0.69,0.69]){
    g.block([x,0.22,z],[0.32,0.16,0.30],'ochre');
    g.pipe([x,0.28,z],[x,0.36,z],0.084,'hardware',6);
  }
  for(const z of [-0.65,0.65]){
    g.beam([-0.65,0.24,z],[0.05,0.96,z],0.22,0.21,'ochre');
    g.beam([0.72,0.24,z],[0.05,0.96,z],0.22,0.21,'ochre');
    g.pipe([0.05,0.92,z-0.1],[0.05,0.92,z+0.1],0.23,'ochre',16);
  }
  reel(g);motor(g);return g;
}
function reel(g){
  g.group('ArmouredLineReel');
  g.pipe([0.05,0.92,-0.55],[0.05,0.92,0.55],0.40,'tire',30);
  for(let i=0;i<18;i++)g.ring([0.05,0.92,-0.51+i*0.06],Z,0.405,0.029,'beam',32,6);
  for(const z of [-0.54,0.54]){
    g.pipe([0.05,0.92,z-0.035],[0.05,0.92,z+0.035],0.54,'ochre',32);
    g.ring([0.05,0.92,z],Z,0.52,0.034,'oxide');
  }
  g.group('BrakeWheel-col');
  g.ring([0.05,0.92,0.89],Z,0.32,0.037,'red',28);
  for(let i=0;i<5;i++)g.pipe([0.05,0.92,0.89],[0.05+0.30*Math.cos(i*1.257),0.92+0.30*Math.sin(i*1.257),0.89],0.023,'beam');
}
function motor(g){
  g.group('BrakeAndMotor');
  g.pipe([0.78,0.55,-0.53],[0.78,0.55,0.51],0.28,'teal',16);
  for(let z=-0.45;z<0.5;z+=0.095)g.pipe([0.78,0.55,z],[0.78,0.55,z+0.042],0.304,'beam',16);
  g.block([0.79,0.88,-0.09],[0.37,0.18,0.31],'teal');
  g.block([-0.76,0.53,0.74],[0.44,0.58,0.21],'teal');
  for(const x of [-0.88,-0.67])g.pipe([x,0.60,0.84],[x,0.60,0.88],0.052,'red',10);
  g.pipe([-0.79,0.78,0.75],[-0.87,1.04,0.75],0.024,'hardware');
  g.pipe([-0.89,1.035,0.75],[-0.88,1.12,0.75],0.054,'tire');
}
export function workLight(){
  const g=new Asset('work_lantern');
  g.cable([[0,0,0],[0,-0.24,0],[0,-0.42,0]],0.026,'tire');
  g.pipe([0,-0.43,0],[0,-0.53,0],0.10,'oxide',16,0.24);
  g.pipe([0,-0.54,0],[0,-0.85,0],0.125,'amber',20,0.12);
  for(const y of [-0.54,-0.72,-0.85])g.ring([0,y,0],Y,0.166,0.014,'beam',22,5);
  for(let i=0;i<8;i++){const a=i*Math.PI/4;g.pipe([0.16*Math.cos(a),-0.54,0.16*Math.sin(a)],[0.16*Math.cos(a),-0.85,0.16*Math.sin(a)],0.013,'beam',5);}
  return g;
}
export function buoy() {
  const g=new Asset('warning_buoy');
  g.group('CounterweightedHull');
  g.pipe([0,-1.05,0],[0,-0.08,0],0.42,'beam',24,1.02);
  g.pipe([0,-0.08,0],[0,0.38,0],1.02,'red',24,0.99);
  g.pipe([0,0.38,0],[0,0.65,0],0.99,'red',24,0.63);
  g.ring([0,0.28,0],Y,1.002,0.042,'tire');
  g.group('BellTower');
  for(let i=0;i<3;i++){
    const a=i*2*Math.PI/3,point=(r,y,shift=0)=>[r*Math.cos(a+shift),y,r*Math.sin(a+shift)];
    g.pipe(point(0.62,0.61),point(0.27,2.70),0.065,'red');
    g.pipe(point(0.54,1.0),point(0.31,2.28,2*Math.PI/3),0.031,'ivory');
  }
  g.ring([0,2.68,0],Y,0.36,0.055,'red');
  g.pipe([0,1.70,0],[0,1.52,0],0.12,'brass',18,0.27);
  g.pipe([0,2.68,0],[0,2.9,0],0.27,'beam',16);
  return g;
}
