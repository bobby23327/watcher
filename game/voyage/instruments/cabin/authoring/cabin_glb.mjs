import {writeFileSync} from 'node:fs';

function writeAccessor(scene, buffers, data, components, index = false, position = false) {
  const block = Buffer.from((index ? new Uint32Array(data) : new Float32Array(data)).buffer);
  const byteOffset = buffers.reduce((total, buffer) => total + buffer.length, 0);
  buffers.push(block);
  const bufferView = scene.bufferViews.push({
    buffer:0, byteOffset, byteLength:block.length, target:index ? 34963 : 34962,
  }) - 1;
  const accessor = {
    bufferView, componentType:index ? 5125 : 5126, count:data.length/components,
    type:['','SCALAR','VEC2','VEC3'][components],
  };
  if (position) {
    accessor.min = [Infinity,Infinity,Infinity];
    accessor.max = [-Infinity,-Infinity,-Infinity];
    for (let i=0; i<data.length; i++) {
      const axis = i % 3;
      accessor.min[axis] = Math.min(accessor.min[axis],data[i]);
      accessor.max[axis] = Math.max(accessor.max[axis],data[i]);
    }
  }
  return scene.accessors.push(accessor) - 1;
}

function addMesh(scene, buffers, name, geometry) {
  const {p, n, uv, motion, i} = geometry;
  const attributes = {
    POSITION:writeAccessor(scene,buffers,p,3,false,true),
    NORMAL:writeAccessor(scene,buffers,n,3),
    TEXCOORD_0:writeAccessor(scene,buffers,uv,2),
    TEXCOORD_1:writeAccessor(scene,buffers,motion,2),
  };
  const indices = writeAccessor(scene,buffers,i,1,true);
  return scene.meshes.push({name,primitives:[{attributes,indices}]}) - 1;
}

function chunk(data, type, pad) {
  const padded = Buffer.concat([data,Buffer.alloc((4 - data.length % 4) % 4,pad)]);
  const header = Buffer.alloc(8);
  header.writeUInt32LE(padded.length);
  header.writeUInt32LE(type,4);
  return Buffer.concat([header,padded]);
}

export function saveCabin(parts, mounts) {
  const scene = {
    asset:{version:'2.0',generator:'Watcher instrument shop'},
    scene:0, scenes:[{nodes:[]}], nodes:[], meshes:[], accessors:[], bufferViews:[],
  };
  const buffers = [];
  for (const [name, geometry] of parts) scene.nodes.push({name,mesh:addMesh(scene,buffers,name,geometry)});
  scene.nodes.push(...mounts);
  scene.scenes[0].nodes = scene.nodes.map((_,i) => i);
  const binary = Buffer.concat(buffers);
  scene.buffers = [{byteLength:binary.length}];
  const json = chunk(Buffer.from(JSON.stringify(scene)),0x4e4f534a,0x20);
  const bin = chunk(binary,0x004e4942,0);
  const header = Buffer.alloc(12);
  header.write('glTF');
  header.writeUInt32LE(2,4);
  header.writeUInt32LE(header.length+json.length+bin.length,8);
  writeFileSync(new URL('../cabin_geometry.glb',import.meta.url),Buffer.concat([header,json,bin]));
}

export function bakeStop() {
  const rate=22050, duration=.14, count=Math.ceil(rate*duration), header=Buffer.alloc(44);
  header.write('RIFF');
  header.writeUInt32LE(36+count*2,4);
  header.write('WAVEfmt ',8);
  header.writeUInt32LE(16,16);
  header.writeUInt16LE(1,20);
  header.writeUInt16LE(1,22);
  header.writeUInt32LE(rate,24);
  header.writeUInt32LE(rate*2,28);
  header.writeUInt16LE(2,32);
  header.writeUInt16LE(16,34);
  header.write('data',36);
  header.writeUInt32LE(count*2,40);
  const data=Buffer.alloc(count*2);
  for (let i=0; i<count; i++) {
    const t=i/rate;
    const resonances=Math.sin(2*Math.PI*147*t)*.64 + Math.sin(2*Math.PI*263*t)*.22;
    const envelope=(1-Math.exp(-1300*t))*Math.exp(-t*61)*(1-t/duration);
    data.writeInt16LE(Math.round(32767*resonances*envelope),i*2);
  }
  writeFileSync(new URL('../pendulum_stop.wav',import.meta.url),Buffer.concat([header,data]));
}
