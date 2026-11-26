import {writeFileSync} from 'node:fs';
import { surfaces, uvScale } from './surfaces.mjs';
export const X=[1,0,0],Y=[0,1,0],Z=[0,0,1];
export const add=(a,b)=>a.map((v,i)=>v+b[i]), sub=(a,b)=>a.map((v,i)=>v-b[i]);
export const mul=(a,k)=>a.map(v=>v*k),len=(a)=>Math.hypot(...a),dot=(a,b)=>a.reduce((s,v,i)=>s+v*b[i],0);
export const cross=(a,b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
export const unit=a=>{const length=len(a);if(length<1e-7)throw new RangeError('Degenerate mesh axis');return mul(a,1/length)};
export const blend=(a,b,t)=>add(a,mul(sub(b,a),t));
const polar=(u,v,angle)=>add(mul(u,Math.cos(angle)),mul(v,Math.sin(angle)));
function perpendicular(axis) {
  const side=unit(cross(axis,Math.abs(dot(axis,Y))<0.975?Y:Z));
  return [side,cross(axis,side)];
}
export class Asset {
  constructor(name, finishAliases = {}) {
    this.name=name;
    this.finishAliases=finishAliases;
    this.parts=new Map();
    this.nodeTransforms=new Map();
    this.group(name);
  }
  group(name, transform) {
    if(!this.parts.has(name))this.parts.set(name,new Map());
    if(transform)this.nodeTransforms.set(name,transform);
    this.active=this.parts.get(name);return this;
  }
  surface(name) {
    if(!surfaces[this.finishAliases[name] ?? name])throw new Error('Unknown surface '+name);
    if(!this.active.has(name))this.active.set(name,{p:[],n:[],uv:[],i:[]});
    return this.active.get(name);
  }
  face(points,mat,normals=null,uv=null) {
    const geom=this.surface(mat),base=geom.p.length/3;
    const normal=unit(cross(sub(points[1],points[0]),sub(points[2],points[0])));
    const tangent=unit(sub(points[1],points[0])),bitangent=cross(normal,tangent);
    for(let i=0;i<points.length;i++){
      geom.p.push(...points[i]);geom.n.push(...(normals?.[i]??normal));
      geom.uv.push(...(uv?.[i]??[dot(points[i],tangent)*uvScale,dot(points[i],bitangent)*uvScale]));
    }
    for(let i=1;i<points.length-1;i++)geom.i.push(base,base+i,base+i+1);
  }
  block(center,size,mat,axes=[X,Y,Z]) {
    const d=axes.map((v,i)=>mul(v,size[i]*0.5));
    for(const [a,b,c] of [[0,1,2],[1,2,0],[2,0,1]])for(const sign of [-1,1]){
      const middle=add(center,mul(d[a],sign)),b1=mul(d[b],sign),c1=d[c];
      this.face([sub(sub(middle,b1),c1),sub(add(middle,b1),c1),add(add(middle,b1),c1),add(sub(middle,b1),c1)],mat);
    }
  }
  beam(a,b,width,depth,mat) {
    const axis=unit(sub(b,a)),[s,t]=perpendicular(axis);
    this.block(blend(a,b,0.5),[width,depth,len(sub(b,a))],mat,[s,t,axis]);
  }
  pipe(a,b,r,mat,segments=10,top=r) {
    const axis=unit(sub(b,a)),[s,t]=perpendicular(axis), ring=[];
    const length=len(sub(b,a)),slope=(r-top)/length;
    for(let i=0;i<=segments;i++){
      const angle=i*Math.PI*2/segments,radial=polar(s,t,angle);
      ring.push([add(a,mul(radial,r)),add(b,mul(radial,top)),unit(add(radial,mul(axis,slope)))]);
    }
    for(let i=0;i<segments;i++){
      const [p,q,n]=ring[i],[p2,q2,n2]=ring[i+1];
      const u=i*2*Math.PI*r/segments*uvScale,u2=(i+1)*2*Math.PI*r/segments*uvScale,h=length*uvScale;
      this.face([p,p2,q2,q],mat,[n,n2,n2,n],[[u,0],[u2,0],[u2,h],[u,h]]);
    }
    this.face(ring.slice(0,-1).map(row=>row[0]).reverse(),mat);
    this.face(ring.slice(0,-1).map(row=>row[1]),mat);
  }
  ring(center,axis,major,minor,mat,n=32,k=7) {
    const [s,t]=perpendicular(unit(axis)),tube=(i,j)=>{
      const radial=polar(s,t,2*Math.PI*i/n),a=2*Math.PI*j/k;
      const normal=add(mul(radial,Math.cos(a)),mul(axis,Math.sin(a)));
      return [add(add(center,mul(radial,major)),mul(normal,minor)),normal];
    };
    for(let i=0;i<n;i++)for(let j=0;j<k;j++){
      const rows=[tube(i,j),tube(i+1,j),tube(i+1,j+1),tube(i,j+1)];
      const u=major*2*Math.PI/n*uvScale,v=minor*2*Math.PI/k*uvScale;
      this.face(rows.map(r=>r[0]),mat,rows.map(r=>r[1]),[[i*u,j*v],[(i+1)*u,j*v],[(i+1)*u,(j+1)*v],[i*u,(j+1)*v]]);
    }
  }
  cable(points,r,mat,segments=7) {
    for(let i=1;i<points.length;i++)this.pipe(points[i-1],points[i],r,mat,segments);
  }
}
function accessor(doc,buffers,data,kind,target) {
  const integer=kind==='INDEX',width={INDEX:1,VEC2:2,VEC3:3}[kind];
  const bytes=Buffer.from(integer?new Uint32Array(data).buffer:new Float32Array(data).buffer);
  const byteOffset=buffers.reduce((s,b)=>s+b.length,0);
  const bufferView=doc.bufferViews.push({buffer:0,byteOffset,byteLength:bytes.length,target})-1;
  buffers.push(bytes);
  const record={bufferView,componentType:integer?5125:5126,count:data.length/width,type:integer?'SCALAR':kind};
  if(kind==='VEC3'){
    record.min=Array(width).fill(Infinity);record.max=Array(width).fill(-Infinity);
    data.forEach((v,i)=>{const j=i%width;record.min[j]=Math.min(record.min[j],v);record.max[j]=Math.max(record.max[j],v);});
  }
  return doc.accessors.push(record)-1;
}
function material(doc,name,pigment) {
  const found=doc.materials.findIndex(m=>m.name===name);
  if(found!==-1)return found;
  const [hex,,,roughnessFactor,metallicFactor,,emissiveFactor]=surfaces[pigment];
  const pbr={roughnessFactor,metallicFactor},mat={name,pbrMetallicRoughness:pbr};
  if(emissiveFactor){
    pbr.baseColorFactor=[0,2,4].map(i=>parseInt(hex.slice(i,i+2),16)/255).concat(1);
    mat.emissiveFactor=emissiveFactor;
  }else{
    const source=doc.images.push({uri:'../materials/'+pigment+'.png',name:pigment})-1;
    pbr.baseColorTexture={index:doc.textures.push({source})-1};
  }
  return doc.materials.push(mat)-1;
}
export function save(asset,dir) {
  const doc={asset:{version:'2.0',generator:'Watcher dockyard'},scene:0,scenes:[{nodes:[]}],nodes:[],meshes:[],materials:[],images:[],textures:[],buffers:[],bufferViews:[],accessors:[]};
  const buffers=[];
  for(const [name,materials] of asset.parts){
    if(!materials.size)continue;
    const primitives=[];
    for(const [surface,g] of materials){
      const attributes={POSITION:accessor(doc,buffers,g.p,'VEC3',34962),NORMAL:accessor(doc,buffers,g.n,'VEC3',34962),TEXCOORD_0:accessor(doc,buffers,g.uv,'VEC2',34962)};
      const pigment=asset.finishAliases[surface] ?? surface;
      primitives.push({attributes,indices:accessor(doc,buffers,g.i,'INDEX',34963),material:material(doc,surface,pigment)});
    }
    const mesh=doc.meshes.push({name,primitives})-1;
    doc.scenes[0].nodes.push(doc.nodes.push({name,mesh,...asset.nodeTransforms.get(name)})-1);
  }
  const data=Buffer.concat(buffers),uri=asset.name+'.bin';
  doc.buffers.push({byteLength:data.length,uri});writeFileSync(new URL(uri,dir),data);
  writeFileSync(new URL(asset.name+'.gltf',dir),JSON.stringify(doc));
}
