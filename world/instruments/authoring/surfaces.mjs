import fs from 'node:fs';
import zlib from 'node:zlib';

export const finishes = {
  ShutterConcrete:{palette:[[74,83,79],[169,169,148]],rough:.94},
  WeatheredSteel:{palette:[[37,41,38],[108,69,46]],rough:.66,metal:.40},
  OxidePrimer:{palette:[[74,46,39],[156,83,54]],rough:.68,metal:.35},
  EnamelCream:{palette:[[96,80,60],[203,192,151]],rough:.59,metal:.28},
  AgedBrass:{palette:[[62,84,75],[196,153,74]],rough:.40,metal:.70},
  HazardOchre:{palette:[[113,79,45],[214,158,62]],rough:.70,metal:.27},
  Switchgear:{palette:[[54,63,64],[138,147,132]],rough:.74,metal:.31},
  Gunmetal:{tint:[.105,.119,.113,1],rough:.48,metal:.78},
  BlackEnamel:{tint:[.033,.047,.044,1],rough:.50,metal:.49},
  Porcelain:{tint:[.71,.70,.54,1],rough:.29},
  Copper:{tint:[.52,.22,.10,1],rough:.43,metal:.66},
  Glass:{tint:[.43,.72,.69,.28],rough:.12},
  PhosphorGlass:{tint:[.024,.090,.060,1],emission:[.013,.095,.048],rough:.27},
  LuminousTrace:{tint:[.19,.83,.53,1],emission:[.12,.77,.36],rough:.27},
  ArcBlue:{tint:[.36,.79,1,1],emission:[.47,.88,1],rough:.18},
  SaltCrystal:{tint:[.65,.81,.81,1],rough:.26,metal:.18}
};
const TILE = 256;
function hash(x,y,seed) {
  let h=Math.imul(x+seed,374761393)+Math.imul(y,668265263);
  h=Math.imul(h^(h>>>13),1274126177);
  return ((h^(h>>>16))>>>0)/4294967295;
}
function noise(x,y,periodX,periodY,seed) {
  const a=x/TILE*periodX,b=y/TILE*periodY, i=Math.floor(a),j=Math.floor(b);
  const fade=t=>t*t*(3-2*t);
  const fx=fade(a-i),fy=fade(b-j);
  const sample=(u,v)=>hash((i+u)%periodX,(j+v)%periodY,seed);
  return (sample(0,0)*(1-fx)+sample(1,0)*fx)*(1-fy)+(sample(0,1)*(1-fx)+sample(1,1)*fx)*fy;
}
function weathering(name,x,y,seed) {
  const macro=noise(x,y,4,4,seed), medium=noise(x,y,13,12,seed+5);
  const grain=hash(x,y,seed+31);
  const runoff=noise(x,y,48,3,seed+8);
  if(name==='ShutterConcrete') {
    const row=Math.floor(y/22), joint=Math.abs((y+noise(x,y,8,8,5)*1.3)%22-1);
    const pores=grain<.065 ? -.2 : 0;
    return .34+macro*.31+medium*.20+grain*.20-Math.max(0,runoff-.57)*1.32+hash(3,row,6)*.055-(joint<1?.22:0)+pores;
  }
  const corrosion=macro*.4+medium*.35+noise(x,y,58,62,14)*.25;
  const intact=Math.max(0,Math.min(1,(corrosion-.40)*5.6));
  return .10+intact*.59+grain*.19+runoff*.10;
}
function buildPixels(name,finish,seed) {
  const rows=Buffer.alloc((TILE*3+1)*TILE),[low,high]=finish.palette;
  for(let y=0;y<TILE;y++) for(let x=0;x<TILE;x++) {
    const t=Math.max(0,Math.min(1,weathering(name,x,y,seed)));
    for(let k=0;k<3;k++) rows[(TILE*3+1)*y+1+x*3+k]=Math.round(low[k]+(high[k]-low[k])*t);
  }
  return rows;
}
function crc(data) {
  let value=0xffffffff;
  for(const byte of data) {
    value^=byte;
    for(let i=0;i<8;i++) value=(value>>>1)^((value&1)?0xedb88320:0);
  }
  return (value^0xffffffff)>>>0;
}
function chunk(name,payload) {
  const tag=Buffer.from(name),header=Buffer.alloc(4),tail=Buffer.alloc(4);
  header.writeUInt32BE(payload.length); tail.writeUInt32BE(crc(Buffer.concat([tag,payload])));
  return Buffer.concat([header,tag,payload,tail]);
}
function physicalPixels(name,finish,seed,normal) {
  const rows=Buffer.alloc((TILE*3+1)*TILE);
  const pit=(x,y)=>weathering(name,(x+TILE)%TILE,(y+TILE)%TILE,seed);
  for(let y=0;y<TILE;y++) for(let x=0;x<TILE;x++) {
    const weather=Math.max(0,Math.min(1,pit(x,y)));
    const roughness=Math.max(0,Math.min(1,finish.rough+.22*(.65-weather)));
    const metal=(finish.metal??0)*Math.min(1,.25+weather*1.1);
    const channels=normal ? [127+(pit(x-1,y)-pit(x+1,y))*97,127+(pit(x,y+1)-pit(x,y-1))*97,252] : [255,roughness*255,metal*255];
    for(let k=0;k<3;k++) rows[(TILE*3+1)*y+1+x*3+k]=Math.round(channels[k]);
  }
  return rows;
}
function writePng(target,header,pixels) {
  const data=zlib.deflateSync(pixels);
  fs.writeFileSync(target,Buffer.concat([Buffer.from([137,80,78,71,13,10,26,10]),chunk('IHDR',header),chunk('IDAT',data),chunk('IEND',Buffer.alloc(0))]));
}
export function writeFinishes(directory) {
  const header=Buffer.alloc(13);
  header.writeUInt32BE(TILE); header.writeUInt32BE(TILE,4); header[8]=8;header[9]=2;
  let seed=43;
  for(const [name,finish] of Object.entries(finishes)) {
    if(!finish.palette) continue;
    writePng(new URL(name+'.png',directory),header,buildPixels(name,finish,seed));
    writePng(new URL(name+'_orm.png',directory),header,physicalPixels(name,finish,seed,false));
    if(name==='ShutterConcrete') writePng(new URL(name+'_normal.png',directory),header,physicalPixels(name,finish,seed,true));
    seed++;
  }
}
