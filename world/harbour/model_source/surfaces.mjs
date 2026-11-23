import { writeFileSync } from 'node:fs';
import { deflateSync } from 'node:zlib';

const SIZE = 384;
const TILE_METRES = 2.4;
export const uvScale = 1 / TILE_METRES;

// The second pigment is exposed substrate where the protective coating has failed.
export const surfaces = {
  beam:     ['484e4b','704733','252f31',0.66,0.42,'iron'],
  oxide:    ['764c3b','9c6948','403c35',0.72,0.39,'iron'],
  hardware: ['889294','5b6969','394246',0.52,0.72,'iron'],
  ochre:    ['c39040','655141','625235',0.65,0.43,'paint'],
  red:      ['b7523e','634638','532f2c',0.67,0.44,'paint'],
  teal:     ['658481','785442','394e4d',0.70,0.47,'paint'],
  roof:     ['855c4e','66736e','483934',0.75,0.41,'paint'],
  ivory:    ['c9bdaa','8b745b','817565',0.66,0.28,'paint'],
  tire:     ['292e2e','363c39','262b2b',0.80,0.08,'plain'],
  rope:     ['97896a','625b45','504d40',0.94,0.02,'wood'],
  timber:   ['817765','4e5046','433f35',0.90,0.03,'wood'],
  pile:     ['403d34','5f5648','272d2c',0.60,0.02,'pile'],
  crate:    ['a19069','79765d','685943',0.85,0.02,'wood'],
  masonry:  ['72756e','585d56','4c554e',0.89,0.05,'stone'],
  kelp:     ['515f42','6e7650','39453b',0.58,0.13,'plain'],
  canvas:   ['55645b','657069','3e4b41',0.91,0.05,'plain'],
  raincoat: ['f1b72d','d6a237','b8862b',0.62,0.02,'plain'],
  brass:    ['b89a62','59847c','6c5939',0.45,0.66,'iron'],
  coal:     ['383d3c','464847','242928',0.94,0.03,'stone'],
  glass:    ['a76f3b','a76f3b','946735',0.30,0.16,'plain',[0.40,0.15,0.035]],
  amber:    ['ffc15c','ffc15c','ffc15c',0.20,0.12,'plain',[1,0.53,0.13]],
  marker:   ['72d6af','72d6af','72d6af',0.24,0.1,'plain',[0.18,0.8,0.52]],
  signal:   ['ff5050','ff5050','ff5050',0.28,0.1,'plain',[1,0.04,0.04]],
  salt:     ['cbdcda','aac6c4','94aaa9',0.30,0.20,'stone'],
};
const modulo=(i,p)=>((i%p)+p)%p;
function hash(x,y,seed) {
  let h = Math.imul(x+seed, 374761393) + Math.imul(y, 668265263);
  h = Math.imul(h^(h>>>13),1274126177);
  return ((h^(h>>>16))>>>0)/4294967295;
}
function noise(u,v,nx,ny,seed) {
  const x=u*nx,y=v*ny, ix=Math.floor(x),iy=Math.floor(y);
  const f=(t)=>t*t*(3-2*t);
  const tx=f(x-ix),ty=f(y-iy);
  const h=(dx,dy)=>hash(modulo(ix+dx,nx),modulo(iy+dy,ny),seed);
  return (h(0,0)*(1-tx)+h(1,0)*tx)*(1-ty)+(h(0,1)*(1-tx)+h(1,1)*tx)*ty;
}
const rgb=(hex)=>[0,2,4].map(i=>parseInt(hex.slice(i,i+2),16));
const mix=(a,b,k)=>a.map((v,i)=>v+(b[i]-v)*k);
const clamp=(v)=>Math.max(0,Math.min(1,v));
function pigmentAt(x,y,palette,kind) {
  const u=x/SIZE,v=y/SIZE;
  const coarse=noise(u,v,7,7,3), chips=noise(u,v,44,44,8);
  const grain=hash(x,y,11), runs=noise(u,v,72,4,5), broad=noise(u,v,3,3,16);
  const patina=coarse*0.47+chips*0.22+runs*0.10+broad*0.21;
  const flake=clamp((patina-0.57)*12);
  const pit=clamp((patina-0.66)*18);
  let color=mix(mix(palette[0],palette[1],flake),palette[2],pit);
  let wear=0.93+grain*0.08+coarse*0.06;
  if(kind==='wood') wear *= 0.74+0.28*noise(u,v,5,104,7)+0.14*noise(u,v,2,24,13);
  if(kind==='pile') wear *= 0.61+0.46*noise(u,v,128,6,7)+0.12*noise(u,v,37,3,13);
  if(kind==='stone') wear *= 0.78+0.28*chips+0.18*grain;
  if(kind==='iron'||kind==='paint') wear*=0.88+runs*0.18;
  return color.map(c=>Math.min(255,Math.round(c*wear)));
}
function chunk(type,bytes) {
  const name=Buffer.from(type), body=Buffer.concat([name,bytes]);
  let crc=-1;
  for(const c of body){crc^=c;for(let i=0;i<8;i++)crc=(crc>>>1)^((crc&1)?0xedb88320:0);}
  const frame=Buffer.alloc(body.length+8);
  frame.writeUInt32BE(bytes.length);body.copy(frame,4);frame.writeUInt32BE((crc^-1)>>>0,body.length+4);
  return frame;
}
export function generateSurfaces(output) {
  for(const [name, spec] of Object.entries(surfaces)){
    if(spec[6]) continue;
    const palette=spec.slice(0,3).map(rgb);
    const scan=Buffer.alloc((SIZE*3+1)*SIZE);
    for(let y=0;y<SIZE;y++)for(let x=0;x<SIZE;x++)
      scan.set(pigmentAt(x,y,palette,spec[5]),y*(SIZE*3+1)+1+x*3);
    const header=Buffer.alloc(13);
    header.writeUInt32BE(SIZE,0);header.writeUInt32BE(SIZE,4);header[8]=8;header[9]=2;
    const signature=Buffer.from([137,80,78,71,13,10,26,10]);
    writeFileSync(new URL(name+'.png',output),Buffer.concat([signature,chunk('IHDR',header),chunk('IDAT',deflateSync(scan)),chunk('IEND',Buffer.alloc(0))]));
  }
}
