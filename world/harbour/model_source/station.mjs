import {Asset,Y,Z} from './mesh.mjs';
const WIDTH=6.0, DEPTH=4.25, EAVE=2.75, RIDGE=3.53;
const front=DEPTH/2;
export function dieselShed(){
  const g=new Asset('diesel_station');
  g.group('ConcretePlinth-col');g.block([0,-0.11,0],[6.32,0.70,4.55],'masonry');
  g.group('BrickCourses');g.block([0,0.76,0],[5.96,1.12,4.19],'coal');
  for(const side of [-1,1]){
    brickFace(g,WIDTH,side*front,false);brickFace(g,DEPTH,side*WIDTH/2,true);
    siding(g,side*front,false);siding(g,side*WIDTH/2,true);
  }
  roof(g);door(g);windows(g);exhaust(g);gutters(g);return g;
}
function brickFace(g,width,offset,side){
  for(let row=0;row<3;row++)for(let left=-width/2-(row%2)*0.41;left<width/2;left+=0.82){
    const end=Math.min(left+0.82,width/2),start=Math.max(-width/2,left);
    const center=(start+end)/2,y=0.405+row*0.354,w=end-start-0.015;
    if(w<=0)continue;
    g.block(side?[offset,y,center]:[center,y,offset],side?[0.10,0.335,w]:[w,0.335,0.10],'masonry');
  }
}
function siding(g,offset,side){
  const width=side?DEPTH:WIDTH, count=side?36:50,step=width/count;
  const point=(v,y,bump)=>side?[offset+Math.sign(offset)*bump,y,v]:[v,y,offset+Math.sign(offset)*bump];
  for(let i=0;i<count;i++){
    const v=-width/2+i*step,mid=v+step*0.5,end=v+step;
    for(const [a,b,da,db] of [[v,mid,0.015,0.061],[mid,end,0.061,0.015]]){
      const top=(v)=>side?EAVE:EAVE+RIDGE-EAVE-Math.abs(v)/(WIDTH/2)*(RIDGE-EAVE);
      let p=[point(a,1.24,da),point(b,1.24,db),point(b,top(b),db),point(a,top(a),da)];
      if((side&&offset>0)||(!side&&offset<0))p.reverse();
      g.face(p,'teal');
    }
  }
}
function roof(g){
  g.group('SeamedRoof-col');
  for(const side of [-1,1]){
    const z1=-front-0.3,z2=front+0.3;
    const pos=(x,z,extra)=>[x,RIDGE-Math.abs(x)*(RIDGE-EAVE)/(WIDTH/2)+extra,z];
    const max=WIDTH/2+0.25;
    let p=[pos(0,z1,0.08),pos(side*max,z1,0.08),pos(side*max,z2,0.08),pos(0,z2,0.08)];
    if(side>0)p.reverse();g.face(p,'roof');
    for(let i=0;i<=27;i++){
      const z=z1+(z2-z1)*i/27;
      g.beam(pos(0,z,0.085),pos(side*max,z,0.085),0.042,0.042,'oxide');
    }
    for(const z of [z1,z2])g.beam(pos(0,z,0.05),pos(side*max,z,0.05),0.12,0.10,'roof');
  }
  g.pipe([0,RIDGE+0.09,-front-0.33],[0,RIDGE+0.09,front+0.33],0.073,'oxide');
}
function door(g){
  g.group('WaterproofDoor-col');
  const cx=-0.82,z=front+0.105;
  g.block([cx,1.38,z],[1.54,2.42,0.15],'beam');
  g.block([cx,1.39,z+0.11],[1.36,2.22,0.10],'oxide');
  for(const x of [-0.48,0.48])for(const y of [0.75,1.61])g.block([cx+x*0.66,y,z+0.18],[0.52,0.59,0.04],'roof');
  for(const y of [0.54,1.20,2.06])g.block([cx-0.64,y,z+0.21],[0.24,0.075,0.045],'hardware');
  g.pipe([cx+0.53,1.03,z+0.25],[cx+0.53,1.38,z+0.25],0.026,'brass');
  g.block([cx,0.15,z+0.32],[1.77,0.17,0.73],'masonry');
  g.beam([cx-1.0,2.73,z+0.2],[cx+1.0,2.73,z+0.2],0.35,0.08,'oxide');
}
function windows(g){
  g.group('WorkbenchWindows-col');
  const z=front+0.12;
  g.block([1.46,1.85,z],[1.84,0.91,0.16],'beam');
  for(let i=0;i<3;i++)for(let j=0;j<2;j++)
    g.block([0.89+i*0.57,1.65+j*0.38,z+0.09],[0.50,0.30,0.025],'glass');
  for(const x of [0.78,1.35,1.91])g.block([x,1.55,z+0.13],[0.14,0.13,0.02],'brass');
  g.block([1.49,1.49,z+0.15],[1.68,0.06,0.03],'beam');
  g.block([1.46,1.34,z+0.08],[2.0,0.085,0.35],'masonry');
  g.block([-2.30,1.80,z],[0.85,0.86,0.16],'beam');
  for(let j=0;j<7;j++)g.block([-2.30,1.48+j*0.10,z+0.10],[0.74,0.057,0.075],'hardware');
  g.block([1.46,2.56,z],[1.82,0.34,0.16],'teal');
  g.block([-1.94,2.57,z],[0.34,0.18,0.18],'amber');
}
function exhaust(g){
  g.group('DieselExhaust');
  g.block([1.54,3.21,-0.87],[0.74,0.16,0.72],'beam');
  g.pipe([1.54,3.25,-0.87],[1.54,4.64,-0.87],0.17,'beam',18);
  g.pipe([1.54,4.64,-0.87],[1.28,4.90,-0.87],0.17,'beam',18);
  g.pipe([1.28,4.90,-0.87],[0.91,4.90,-0.87],0.17,'beam',18);
  g.pipe([0.90,4.90,-0.87],[0.888,4.90,-0.87],0.13,'coal',18);
  for(const y of [3.56,4.04,4.60])g.pipe([1.54,y,-0.87],[1.54,y+0.048,-0.87],0.193,'oxide',18);
  for(const z of [-1.70,0.10])g.pipe([1.54,4.18,-0.87],[2.29,3.08,z],0.021,'hardware');
}
function gutters(g){
  g.group('Services');
  for(const x of [-3.19,3.19]){
    g.pipe([x,2.65,-front-0.29],[x,2.65,front+0.29],0.077,'beam');
    g.cable([[x,2.65,1.73],[x,0.45,1.73],[x+Math.sign(x)*0.17,0.28,1.73]],0.068,'oxide');
  }
  g.block([3.11,1.43,0.72],[0.28,0.81,0.71],'teal');
  for(const z of [0.49,0.65,0.81])g.cable([[3.12,1.10,z],[3.21,0.42,z],[3.19,0.13,z+0.09]],0.035,'tire');
}
export function oilBarrel(){
  const g=new Asset('fuel_drum');
  g.pipe([0,0,0],[0,0.90,0],0.315,'oxide',28);
  for(const y of [0.05,0.28,0.67,0.86])g.ring([0,y,0],Y,0.316,0.024,'beam',28,5);
  g.pipe([0,0.37,0],[0,0.49,0],0.324,'ivory',28);
  g.pipe([0.15,0.90,0.08],[0.15,0.927,0.08],0.053,'brass',8);
  g.pipe([-0.16,0.90,-0.07],[-0.16,0.922,-0.07],0.034,'hardware',8);
  return g;
}
export function crate(){
  const g=new Asset('freight_case');
  g.block([0,0.35,0],[1.12,0.68,0.78],'timber');
  for(const z of [-0.405,0.405]){
    for(let i=0;i<6;i++)g.block([-0.468+i*0.187,0.35,z],[0.177,0.64,0.035],'crate');
    for(const y of [0.07,0.62])g.block([0,y,z*1.08],[1.17,0.11,0.06],'timber');
    g.beam([-0.47,0.13,z*1.1],[0.47,0.57,z*1.1],0.075,0.045,'timber');
  }
  for(const x of [-0.36,0.36]){
    g.block([x,0.70,0],[0.045,0.032,0.88],'beam');
    for(const z of [-0.44,0.44])g.block([x,0.35,z],[0.045,0.72,0.031],'beam');
  }
  return g;
}
function clothTube(g,rows,mat){
  const slices=12;
  const rings=rows.map(([x,y,z,r,s])=>Array.from({length:slices},(_,i)=>{
    const theta=i*2*Math.PI/slices,fold=1+0.1*Math.sin(3*theta+x*4);
    return [x,y+Math.cos(theta)*r*fold,z+Math.sin(theta)*s*fold];
  }));
  for(let j=1;j<rings.length;j++)for(let i=0;i<slices;i++){
    const next=(i+1)%slices;
    g.face([rings[j-1][i],rings[j-1][next],rings[j][next],rings[j][i]],mat);
  }
  g.face(rings.at(-1).slice().reverse(),'ochre');
}
export function souwester(){
  const g=new Asset('oilskin');
  g.group('StormCoat');
  clothTube(g,[[0.06,-0.02,0,0.15,0.10],[0.26,-0.15,0,0.29,0.20],[0.62,-0.24,0,0.30,0.19],[1.02,-0.33,-0.05,0.28,0.23],[1.34,-0.40,-0.08,0.32,0.28]],'raincoat');
  for(const side of [-1,1])clothTube(g,[[0.23,-0.11,side*0.17,0.14,0.15],[0.54,-0.17,side*0.36,0.13,0.12],[0.88,-0.13,side*0.45,0.105,0.10],[1.04,-0.13,side*0.45,0.085,0.085]],'raincoat');
  clothTube(g,[[-0.10,0.04,0,0.11,0.10],[0,0.11,0,0.16,0.15],[0.14,0.07,0,0.13,0.15]],'ochre');
  const ridge=[[0.20,0,0.16],[0.50,-0.08,0.19],[0.95,-0.15,0.13],[1.31,-0.19,0.13]];
  g.cable(ridge,0.018,'ochre');
  for(const x of [-0.10,0.09])g.block([x,0.088,0],[0.039,0.15,0.047],'crate');
  return g;
}
function storageFoundations(g){
  g.group('FuelContainmentPad-col');
  g.block([3.91,-0.19,0.075],[1.75,0.38,2.45],'masonry');
  for(const x of [3.07,4.75])
    g.block([x,0.044,0.075],[0.09,0.088,2.45],'masonry');
  g.group('CargoSleepers-col');
  for(const z of [2.42,2.99])
    g.block([1.86,-0.16,z],[2.70,0.32,0.19],'timber');
  for(const x of [3.02,3.67])
    g.block([x,-0.17,1.90],[0.14,0.34,0.84],'timber');
}
export function yard(){
  const g=new Asset('service_yard');
  storageFoundations(g);
  g.group('ClothesPost-col');
  g.pipe([-6.3,-1.45,1.3],[-6.3,2.84,1.3],0.068,'oxide');
  g.group('Clothesline');
  g.cable([[-6.3,2.76,1.3],[-5.14,2.62,1.62],[-4.30,2.59,1.84],[-3.05,2.78,2.18]],0.014,'hardware');
  g.group('Tarpaulin-col');
  clothTube(g,[[-4.57,0.35,-0.60,0.28,0.48],[-4.31,0.44,-0.60,0.40,0.56],[-3.55,0.41,-0.60,0.34,0.58],[-3.18,0.28,-0.60,0.22,0.49]],'canvas');
  for(const x of [-4.24,-3.59])g.cable([[x,0.13,-1.10],[x,0.68,-0.92],[x,0.82,-0.6],[x,0.67,-0.25],[x,0.08,-0.06]],0.027,'rope');
  for(const [x,h,z] of [[-4.17,0.74,-0.83],[-4.02,0.79,-0.49],[-3.52,0.67,-0.76]])
    clothTube(g,[[x-0.33,h,z,0.06,0.11],[x-0.24,h,z,0.11,0.17],[x+0.19,h,z,0.105,0.15],[x+0.29,h,z,0.06,0.09]],'rope');
  g.group('YardDunnage-col');
  for(const z of [-0.89,-0.32])g.block([-3.87,-0.08,z],[1.36,0.38,0.19],'timber');
  g.block([-2.42,-0.07,2.82],[0.73,0.39,0.62],'timber');
  g.group('BucketAndSpade-col');
  g.pipe([-2.43,0.13,2.76],[-2.43,0.61,2.76],0.21,'beam',18,0.29);
  g.pipe([-2.43,0.605,2.76],[-2.43,0.62,2.76],0.265,'teal',18);
  g.ring([-2.43,0.62,2.76],Y,0.28,0.021,'hardware',20,5);
  g.beam([-2.22,0.34,2.91],[-2.13,1.32,2.54],0.044,0.047,'timber');
  g.block([-2.24,0.22,2.96],[0.24,0.34,0.055],'beam');
  g.ring([-2.13,1.38,2.52],Z,0.081,0.023,'oxide',16,5);
  return g;
}
