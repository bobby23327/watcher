import fs from 'node:fs';
import { finishes } from './surfaces.mjs';

export const TAU = Math.PI * 2;
export const add = (a,b) => a.map((x,i) => x+b[i]);
export const sub = (a,b) => a.map((x,i) => x-b[i]);
export const mul = (a,n) => a.map(x => x*n);
const dot = (a,b) => a.reduce((v,x,i) => v+x*b[i], 0);
const cross = (a,b) => [a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0]];
const normalize = a => {
  const length = Math.hypot(...a);
  if (length === 0) throw new RangeError('A model axis must have length.');
  return mul(a,1/length);
};
export const polar = (r,a,y) => [r*Math.cos(a),y,r*Math.sin(a)];
const basis = axis => {
  const seed = Math.abs(axis[1]) > .9 ? [0,0,1] : [0,1,0];
  const u = normalize(cross(seed,axis));
  return [u,cross(axis,u)];
};
function uvFor(p,n) {
  const [x,y,z] = p;
  if (Math.abs(n[1]) > .72) return [x/2,z/2];
  return Math.abs(n[0]) > .7 ? [z/2,-y/2] : [x/2,-y/2];
}

export class Model {
  constructor() { this.groups = []; }
  group(name, translation=[0,0,0]) {
    const g = {name,translation,parts:new Map()};
    this.groups.push(g);
    return g;
  }
}
function face(g,finish,points,desiredNormal) {
  const normal = normalize(cross(sub(points[1],points[0]),sub(points[2],points[0])));
  if (dot(normal,desiredNormal) < 0) return face(g,finish,[...points].reverse(),desiredNormal);
  if (!g.parts.has(finish)) g.parts.set(finish,{pos:[],norm:[],uv:[],idx:[],known:new Map()});
  const part = g.parts.get(finish);
  const indices = points.map(p => vertex(part,p,normal,uvFor(p,normal)));
  for (let i=1; i<indices.length-1; i++) part.idx.push(indices[0],indices[i],indices[i+1]);
}
function vertex(part,p,n,uv) {
  const key = [...p,...n,...uv].map(x=>Math.round(x*100000)).join(',');
  if (part.known.has(key)) return part.known.get(key);
  const index = part.pos.length/3;
  part.pos.push(...p); part.norm.push(...n); part.uv.push(...uv); part.known.set(key,index);
  return index;
}
export function panel(g,m,points,normal) { face(g,m,points,normal); }
export function beam(g,m,a,b,width,depth=width) {
  const axis = normalize(sub(b,a));
  const [u,v] = basis(axis);
  const corners = p => [[-1,-1],[1,-1],[1,1],[-1,1]].map(([i,j])=>add(p,add(mul(u,i*width/2),mul(v,j*depth/2))));
  const start=corners(a), end=corners(b);
  face(g,m,start,mul(axis,-1)); face(g,m,end,axis);
  for (let i=0; i<4; i++) {
    const j=(i+1)%4;
    face(g,m,[start[i],start[j],end[j],end[i]],sub(add(start[i],start[j]),mul(a,2)));
  }
}
export function box(g,m,p,s) {
  beam(g,m,add(p,[0,-s[1]/2,0]),add(p,[0,s[1]/2,0]),s[0],s[2]);
}
export function slab(g,m,p,s,bevel) {
  const [x,y,z]=s.map(a=>a/2);
  const radius=Math.min(bevel,x/2,y/2,z/2);
  const corners=(w,h)=>[[-w+radius,-h],[w-radius,-h],[w,-h+radius],[w,h-radius],[w-radius,h],[-w+radius,h],[-w,h-radius],[-w,-h+radius]];
  const ring=(height,inset)=>corners(x-inset,z-inset).map(([i,j])=>add(p,[i,height,j]));
  const rings=[ring(-y,radius),ring(-y+radius,0),ring(y-radius,0),ring(y,radius)];
  face(g,m,rings[0],[0,-1,0]); face(g,m,rings[3],[0,1,0]);
  for (let k=0;k<3;k++) for (let i=0;i<8;i++) {
    const j=(i+1)%8;
    const n=sub(add(rings[k][i],rings[k+1][j]),mul(p,2));
    face(g,m,[rings[k][i],rings[k][j],rings[k+1][j],rings[k+1][i]],n);
  }
}
export function tube(g,m,a,b,r,n=10,endRadius=r) {
  const axis=normalize(sub(b,a)), [u,v]=basis(axis);
  const radial = i=>add(mul(u,Math.cos(i*TAU/n)),mul(v,Math.sin(i*TAU/n)));
  const ring=(p,radius)=>Array.from({length:n},(_,i)=>add(p,mul(radial(i),radius)));
  const lo=ring(a,r), hi=ring(b,endRadius);
  face(g,m,lo,mul(axis,-1)); face(g,m,hi,axis);
  for (let i=0;i<n;i++) {
    const j=(i+1)%n;
    face(g,m,[lo[i],lo[j],hi[j],hi[i]],radial(i+.5));
  }
}
function curvedQuad(g,m,points,normals) {
  if (!g.parts.has(m)) g.parts.set(m,{pos:[],norm:[],uv:[],idx:[],known:new Map()});
  const part=g.parts.get(m);
  const flat=cross(sub(points[1],points[0]),sub(points[2],points[0]));
  const indices=points.map((p,i)=>vertex(part,p,normals[i],uvFor(p,normals[i])));
  if(dot(flat,normals[0])<0) indices.reverse();
  part.idx.push(indices[0],indices[1],indices[2],indices[0],indices[2],indices[3]);
}
export function hoop(g,m,center,axis,r,t,segments=48,flanks=8) {
  const n=normalize(axis), [u,v]=basis(n);
  const radial=i=>add(mul(u,Math.cos(TAU*i/segments)),mul(v,Math.sin(TAU*i/segments)));
  const spine=i=>add(center,mul(radial(i),r));
  const outward=(i,j)=>add(mul(radial(i),Math.cos(TAU*j/flanks)),mul(n,Math.sin(TAU*j/flanks)));
  const corner=(i,j)=>add(spine(i),mul(outward(i,j),t));
  for (let i=0;i<segments;i++) for (let j=0;j<flanks;j++) {
    const points=[[i,j],[i+1,j],[i+1,j+1],[i,j+1]];
    curvedQuad(g,m,points.map(([i,j])=>corner(i,j)),points.map(([i,j])=>outward(i,j)));
  }
}
function extrema(array,stride,reduce) {
  return Array.from({length:stride},(_,i)=>{
    let value=array[i];
    for (let j=i+stride;j<array.length;j+=stride) value=reduce(value,array[j]);
    return value;
  });
}
export function saveModel(model,destination) {
  const gltf={asset:{version:'2.0',generator:'Watcher instrument workshop'},scene:0,scenes:[{nodes:[]}],
    nodes:[],meshes:[],materials:[],textures:[],images:[],bufferViews:[],accessors:[],buffers:[]};
  const pieces=[];
  const indexByFinish=new Map();
  let bytes=0;
  function accessor(values,size,index=false,bounds=false) {
    const typed=index ? new Uint32Array(values) : new Float32Array(values);
    const raw=Buffer.from(typed.buffer);
    const entry={bufferView:gltf.bufferViews.length,componentType:index?5125:5126,count:values.length/size,type:({1:'SCALAR',2:'VEC2',3:'VEC3'})[size]};
    gltf.bufferViews.push({buffer:0,byteOffset:bytes,byteLength:raw.length,target:index?34963:34962});
    pieces.push(raw); bytes+=raw.length;
    if(bounds) Object.assign(entry,{min:extrema(values,size,Math.min),max:extrema(values,size,Math.max)});
    gltf.accessors.push(entry);
    return gltf.accessors.length-1;
  }
  for (const group of model.groups) appendGroup(gltf,group,accessor,indexByFinish);
  gltf.buffers.push({byteLength:bytes});
  writeGlb(destination,gltf,Buffer.concat(pieces));
}
function appendGroup(gltf,group,accessor,indices) {
  const primitives=[];
  for (const [name,p] of group.parts) {
    if (!indices.has(name)) indices.set(name,appendMaterial(gltf,name));
    primitives.push({attributes:{POSITION:accessor(p.pos,3,false,true),NORMAL:accessor(p.norm,3),TEXCOORD_0:accessor(p.uv,2)},
      indices:accessor(p.idx,1,true),material:indices.get(name)});
  }
  gltf.scenes[0].nodes.push(gltf.nodes.length);
  gltf.nodes.push({name:group.name,mesh:gltf.meshes.length,translation:group.translation});
  gltf.meshes.push({name:group.name,primitives});
}
function appendMaterial(gltf,name) {
  const f=finishes[name];
  if(!f) throw new RangeError('Missing finish '+name);
  const pbr={baseColorFactor:f.tint??[1,1,1,1],roughnessFactor:f.rough,metallicFactor:f.metal??0};
  if(f.palette) {
    pbr.baseColorTexture={index:addTexture(gltf,name)};
    pbr.metallicRoughnessTexture={index:addTexture(gltf,name+'_orm')};
    pbr.metallicFactor=1;
    pbr.roughnessFactor=1;
  }
  const material={name,pbrMetallicRoughness:pbr};
  if(name==='ShutterConcrete') material.normalTexture={index:addTexture(gltf,name+'_normal'),scale:.53};
  if(f.emission) material.emissiveFactor=f.emission;
  if(f.tint?.[3]<1) Object.assign(material,{alphaMode:'BLEND',doubleSided:true});
  gltf.materials.push(material);
  return gltf.materials.length-1;
}
function addTexture(gltf,name) {
  gltf.images.push({uri:'../finishes/'+name+'.png'});
  gltf.textures.push({source:gltf.images.length-1});
  return gltf.textures.length-1;
}
function writeGlb(path,document,bin) {
  const json=Buffer.from(JSON.stringify(document)),padding=(4-json.length%4)%4;
  const header=Buffer.alloc(20), chunk=Buffer.alloc(8);
  header.write('glTF'); header.writeUInt32LE(2,4); header.writeUInt32LE(28+json.length+padding+bin.length,8);
  header.writeUInt32LE(json.length+padding,12); header.write('JSON',16);
  chunk.writeUInt32LE(bin.length); chunk.write('BIN\0',4);
  fs.writeFileSync(path,Buffer.concat([header,json,Buffer.alloc(padding,32),chunk,bin]));
}
