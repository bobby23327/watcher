import {Asset,X,Y,add,mul,unit,cross} from './mesh.mjs';

function stone(g,x,y,z,w,h,d,seed){
  const ring=[[-0.43,-0.5],[0.40,-0.5],[0.5,-0.38],[0.5,0.43],[0.39,0.5],[-0.42,0.5],[-0.5,0.39],[-0.5,-0.37]];
  const point=(i,dy,k)=>[x+w*ring[i][0]*k,y+dy+0.019*Math.sin(seed+i),z+d*ring[i][1]*k];
  for(let i=0;i<8;i++){
    const j=(i+1)%8;
    g.face([point(j,-h,1),point(i,-h,1),point(i,-0.08,1),point(j,-0.08,1)],'masonry');
    g.face([point(j,-0.08,1),point(i,-0.08,1),point(i,0,0.945),point(j,0,0.945)],'masonry');
  }
  g.face(ring.map((_,i)=>point(i,0,0.945)).reverse(),'masonry');
}
function buildQuay(g){
  g.group('RivenQuay');
  for(let row=0;row<6;row++)for(let i=0;i<3;i++){
    if(row===5&&i!==0||row===4&&i===2)continue;
    const y=row*0.016;
    stone(g,(i-1)*1.10,-y,row*1.01,1.10,0.90,1.02,7*row+i);
    if(row<4)stone(g,(i-1)*1.11,-0.91-y,row*1.01,1.12,1.9,1.02,2*row-i);
  }
}
function buildPiles(g){
  g.group('SplinteredPiles');
  for(const [x,z,h] of [[-1.22,4.67,0.65],[1.30,4.82,0.43],[-1.37,6.21,-0.20],[1.16,6.74,-0.45],[-0.92,8.32,-0.73]]){
    const a=[x,-3.22,z],b=[x+0.14,h,z+0.11];
    g.pipe(a,b,0.16,'timber',9,0.145);
    g.pipe(add(b,[0,-0.23,0]),add(b,[0,-0.13,0]),0.16,'oxide',10);
    for(let i=0;i<4;i++){
      const theta=i*1.71,dx=0.09*Math.cos(theta),dz=0.09*Math.sin(theta);
      g.pipe(add(b,[dx,-0.01,dz]),add(b,[dx*1.32,0.08+0.08*i,dz*1.27]),0.055,'timber',5,0.009);
    }
  }
}
function buildMoorings(g){
  g.group('OldMoorings');
  for(const [x,z] of [[-1.29,1.65],[1.22,3.12]]){
    g.block([x,0.06,z],[0.45,0.13,0.44],'oxide');
    g.pipe([x,0.11,z],[x,0.47,z],0.105,'beam');
    g.pipe([x-0.29,0.43,z],[x+0.29,0.43,z],0.084,'beam');
    for(let i=0;i<3;i++)g.ring([x,0.15+0.043*i,z],Y,0.127,0.022,'rope',18);
  }
  g.ring([1.69,-0.35,2.06],X,0.38,0.097,'red',28);
  for(let i=0;i<4;i++){
    const v=[0,Math.cos(i*Math.PI/2),Math.sin(i*Math.PI/2)];
    g.pipe(add([1.69,-0.35,2.06],mul(v,0.295)),add([1.69,-0.35,2.06],mul(v,0.47)),0.075,'ivory',10);
  }
}
export function jetty(){
  const g = new Asset('broken_jetty');
  buildQuay(g);
  buildPiles(g);
  buildMoorings(g);
  return g;
}
function barnacle(g,c,n,size){
  const tip=add(c,mul(n,size*0.71));
  g.pipe(c,tip,size,'ivory',6,size*0.47);
  g.pipe(tip,add(tip,mul(n,0.011)),size*0.32,'coal',6);
}
export function chainEye(){
  const g=new Asset('leviathan_mooring'),normal=unit([0.22,0.46,0.86]);
  const u=unit(cross(normal,Y)),v=unit(cross(normal,u)),radius=5.46;
  const radial=a=>add(mul(u,Math.cos(a)),mul(v,Math.sin(a)));
  g.group('CastIronEye');g.ring([0,0,0],normal,radius,0.63,'oxide',80,12);
  g.group('CastCollars');
  for(const a of [0.54,3.9]){
    const r=radial(a),t=radial(a+Math.PI/2),p=mul(r,radius);
    g.pipe(add(p,mul(t,-0.22)),add(p,mul(t,0.22)),0.70,'beam',20);
  }
  g.group('BalanidColonies');
  for(let i=0;i<88;i++){
    const theta=0.78*Math.sin(i*2.1)+Math.floor(i/16)*1.26,phi=i*2.39996;
    const r=radial(theta),n=add(mul(r,Math.cos(phi)),mul(normal,Math.sin(phi)));
    barnacle(g,add(mul(r,radius),mul(n,0.607)),n,0.07+0.086*(Math.sin(i*5)+1)/2);
  }
  g.group('KelpFronds');
  for(let i=0;i<23;i++){
    const r=radial(i*2.40),p=add(mul(r,radius),mul(normal,0.46)),len=0.55+(i%5)*0.28;
    const a=add(p,[0.04,-len*0.43,0.12]),b=add(p,[-0.22,-len,0.31]);
    const delta=[0.08+0.03*(i%4),0,-0.03];
    const q=[p,add(a,delta),b,add(a,mul(delta,-1))];g.face(q,'kelp');g.face(q.slice().reverse(),'kelp');
  }
  return g;
}
export function crystals(){
  const g=new Asset('halite');
  for(let i=0;i<10;i++){
    const x=-i*0.51-0.43,z=(i%3===0?-1:1)*1.17,h=1.05;
    const size=0.10+0.105*(Math.sin(i*2.13)+1)*0.5;
    for(let j=0;j<3;j++)g.block([x+j*0.041,h+j*0.077,z],[size*(1-j*0.13),size*0.57,size*(1-j*0.16)],'salt');
  }
  return g;
}
