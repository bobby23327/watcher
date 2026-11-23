import { writeFileSync } from 'node:fs';

export const TAU = Math.PI * 2;
export const UP = [0, 1, 0];
export const add = (a, b) => a.map((v, i) => v + b[i]);
export const sub = (a, b) => a.map((v, i) => v - b[i]);
export const mul = (v, s) => v.map(n => n * s);
export const dot = (a, b) => a.reduce((v, n, i) => v + n * b[i], 0);
export const cross = (a,b) => [a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0]];
export const unit = v => mul(v, 1 / Math.hypot(...v));
export const radial = a => [Math.sin(a), 0, Math.cos(a)];
export const tangent = a => [Math.cos(a), 0, -Math.sin(a)];
export const polar = (r, y, a) => [r*Math.sin(a), y, r*Math.cos(a)];
export const axes = a => [tangent(a), UP, radial(a)];
export const place = (origin, frame, p) => frame.reduce((v, axis, i) => add(v, mul(axis, p[i])), origin);
const linear = n => n <= 0.04045 ? n / 12.92 : ((n + 0.055) / 1.055) ** 2.4;

export function metal(name, hex, metallic = 0, rough = 0.75, emissive = 0) {
    const rgb = [0, 2, 4].map(i => linear(parseInt(hex.slice(i, i + 2), 16) / 255));
    return {name, pbrMetallicRoughness:{baseColorFactor:[...rgb,1], metallicFactor:metallic, roughnessFactor:rough},
        emissiveFactor:rgb.map(v => v * emissive)};
}

export function surface() {
    return new Map();
}

export function face(mesh, mat, points, normalHint, shade = 1) {
    let normal = cross(sub(points[1], points[0]), sub(points[2], points[0]));
    if (Math.hypot(...normal) < 0.000001) return;
    if (dot(normal, normalHint) < 0) {
        points = [...points].reverse();
        normal = mul(normal, -1);
    }
    normal = unit(normal);
    if (!mesh.has(mat)) mesh.set(mat, {positions:[], normals:[], colors:[]});
    const target = mesh.get(mat);
    for (let i = 1; i < points.length - 1; i++) {
        for (const p of [points[0], points[i], points[i + 1]]) {
            target.positions.push(...p);
            target.normals.push(...normal);
            target.colors.push(shade, shade, shade, 1);
        }
    }
}

export function box(mesh, mat, origin, size, frame = axes(0), shade = 1) {
    const corners = Array.from({length:8}, (_, i) => place(origin, frame,
        size.map((s,j) => s * ((i >> j & 1) - 0.5))));
    for (const [idx, sign] of [[0,-1], [0,1], [1,-1], [1,1], [2,-1], [2,1]]) {
        const a = (idx + 1) % 3, b = (idx + 2) % 3, side = (sign > 0 ? 1 : 0) << idx;
        face(mesh, mat, [side,side|1<<a,side|1<<a|1<<b,side|1<<b].map(i=>corners[i]),mul(frame[idx],sign),shade);
    }
}

export function rod(mesh, mat, from, to, radiusA, radiusB = radiusA, sides = 8, shade = 1) {
    const axis = unit(sub(to, from));
    const side = unit(cross(axis, Math.abs(axis[1]) > 0.94 ? [0,0,1] : UP));
    const other = cross(axis, side);
    const spokes = Array.from({length:sides}, (_, i) => add(mul(side, Math.cos(i*TAU/sides)), mul(other, Math.sin(i*TAU/sides))));
    const ends = [from, to].map((p,k) => spokes.map(v => add(p, mul(v, k ? radiusB : radiusA))));
    for(let i = 0; i < sides; i++) {
        const j = (i+1)%sides;
        face(mesh, mat, [ends[0][i],ends[0][j],ends[1][j],ends[1][i]], spokes[i], shade);
    }
    face(mesh, mat, ends[0], mul(axis,-1), shade);
    face(mesh, mat, ends[1], axis, shade);
}

export function sweep(mesh, mat, profile, sides = 64, shade = 1, from = 0, arc = TAU) {
    for(let i = 0; i < sides; i++) {
        const a = from + i * arc / sides, b = from + (i+1) * arc / sides;
        for(let j = 0; j < profile.length - 1; j++) {
            const [r0,y0] = profile[j], [r1,y1] = profile[j+1];
            const normal = add(mul(radial((a+b)/2),y1-y0),[0,r0-r1,0]);
            face(mesh,mat,[polar(r0,y0,a),polar(r0,y0,b),polar(r1,y1,b),polar(r1,y1,a)],normal,shade);
        }
    }
}

export function writeObj(path, geometry) {
    const lines = ['o Architecture'];
    let next = 1;
    for(const {positions,normals} of geometry.values()) {
        for(let i=0;i<positions.length;i+=3) lines.push('v ' + positions.slice(i,i+3).map(v=>v.toFixed(5)).join(' '));
        for(let i=0;i<normals.length;i+=3) lines.push('vn ' + normals.slice(i,i+3).map(v=>v.toFixed(5)).join(' '));
        for(let i=0;i<positions.length/3;i+=3) {
            const indices = [next++,next++,next++];
            lines.push('f ' + indices.map(n=>n+'//'+n).join(' '));
        }
    }
    writeFileSync(path,lines.join('\n')+'\n');
}

function accessor(gltf, chunks, values, width, bounds) {
    const offset = chunks.reduce((sum, b) => sum + b.length, 0);
    const bytes = Buffer.from(new Float32Array(values).buffer);
    const view = gltf.bufferViews.push({buffer:0, byteOffset:offset, byteLength:bytes.length,target:34962})-1;
    const record = {bufferView:view,componentType:5126,count:values.length/width,type:'VEC'+width};
    if (bounds) {
        record.min = Array(width).fill(Infinity);
        record.max = Array(width).fill(-Infinity);
        values.forEach((v,i) => {const k=i%width; record.min[k]=Math.min(record.min[k],v); record.max[k]=Math.max(record.max[k],v);});
    }
    chunks.push(bytes);
    return gltf.accessors.push(record)-1;
}

function chunkHeader(length, type) {
    const header = Buffer.alloc(8);
    header.writeUInt32LE(length);
    header.write(type,4,4,'ascii');
    return header;
}

function indexedPrimitive(gltf, chunks, mat, data) {
    const slots = new Map(), positions = [], normals = [], colors = [], indices = [];
    for (let i = 0; i < data.positions.length / 3; i++) {
        const p = data.positions.slice(i*3,i*3+3), n = data.normals.slice(i*3,i*3+3);
        const c = data.colors.slice(i*4,i*4+4);
        const key = [...p,...n,...c].map(v => Math.round(v*100000)).join(',');
        if (!slots.has(key)) {
            slots.set(key, slots.size);
            positions.push(...p); normals.push(...n); colors.push(...c);
        }
        indices.push(slots.get(key));
    }
    const attributes = {POSITION:accessor(gltf,chunks,positions,3,true),NORMAL:accessor(gltf,chunks,normals,3,false),
        COLOR_0:accessor(gltf,chunks,colors,4,false)};
    const byteOffset=chunks.reduce((sum,b)=>sum+b.length,0), bytes=Buffer.from(new Uint32Array(indices).buffer);
    const bufferView=gltf.bufferViews.push({buffer:0,byteOffset,byteLength:bytes.length,target:34963})-1;
    chunks.push(bytes);
    return {material:mat,attributes,indices:gltf.accessors.push({bufferView,componentType:5125,count:indices.length,type:'SCALAR'})-1};
}

export function writeGlb(path, groups, palette, nodeExtras = {}) {
    const gltf = {asset:{version:'2.0',generator:'Watcher lighthouse workshop'},scene:0,scenes:[{nodes:[]}],
        nodes:[],meshes:[],materials:Object.values(palette),buffers:[],bufferViews:[],accessors:[]};
    const chunks = [];
    for (const [name, geometry] of Object.entries(groups)) {
        const primitives = Array.from(geometry, ([mat, data]) => indexedPrimitive(gltf,chunks,Object.keys(palette).indexOf(mat),data));
        gltf.scenes[0].nodes.push(gltf.nodes.length);
        gltf.nodes.push({name,mesh:gltf.meshes.push({name,primitives})-1,extras:nodeExtras[name]});
    }
    const bin = Buffer.concat(chunks);
    gltf.buffers.push({byteLength:bin.length});
    const json = Buffer.from(JSON.stringify(gltf));
    const body = Buffer.concat([json,Buffer.alloc((4-json.length%4)%4,0x20)]);
    const header = Buffer.alloc(12);
    header.write('glTF'); header.writeUInt32LE(2,4); header.writeUInt32LE(28+body.length+bin.length,8);
    writeFileSync(path,Buffer.concat([header,chunkHeader(body.length,'JSON'),body,chunkHeader(bin.length,'BIN\0'),bin]));
}
