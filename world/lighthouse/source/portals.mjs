import {axes,polar,radial,place,mul,add,face,rod,box,surface} from './mesh.mjs';
import {wallRadius} from './architecture.mjs';

function glazedOpening(port) {
    const frame=axes(port.angle), radius=wallRadius(port.sill)-0.25;
    const pos=(x,y,z)=>place(polar(radius,port.sill,port.angle),frame,[x,y,z]);
    const spring=port.spring-port.sill, rise=port.crown-port.spring;
    const half=radius*Math.tan(port.halfWidth);
    return {frame,pos,spring,rise,half};
}

function glazedArch(opening,sideClearance,crownClearance,z) {
    const {pos,spring,rise,half}=opening;
    const points=[];
    for(let i=0;i<=20;i++) {
        const a=i*Math.PI/20;
        points.push(pos((half-sideClearance)*Math.cos(a),spring+(rise-crownClearance)*Math.sin(a),z));
    }
    return points;
}

export function installSash(mesh,port) {
    const opening=glazedOpening(port), {frame,pos,half,spring,rise}=opening;
    const glass=glazedArch(opening,0.003,0.003,-0.024);
    face(mesh,'old_glass',[pos(-half+0.003,0.014,-0.024),pos(half-0.003,0.014,-0.024),...glass],radial(port.angle));
    for(const sign of [-1,1]){
        box(mesh,'timber',pos(sign*(half-0.017),spring/2,0),[0.125,spring+0.02,0.115],frame);
        if (half>0.55) {
            const x=half*0.39,h=spring+rise*Math.sqrt(1-(x/half)**2)-0.035;
            box(mesh,'iron',pos(sign*x,h/2,0),[0.036,h,0.048],frame);
        }
    }
    const back=glazedArch(opening,-0.07,-0.065,0.0), inner=glazedArch(opening,0.069,0.070,0.0);
    for(let i=0;i<inner.length-1;i++) {
        const section=[inner[i],back[i],back[i+1],inner[i+1]];
        extrusion(mesh,'timber',section,radial(port.angle),0.105);
    }
    for(const y of [0.049,spring*0.54,spring]){
        box(mesh,'green',pos(0,y,0.008),[2*half+0.014,y===0.049?0.102:0.049,0.088],frame);
    }
}

function extrusion(mesh,material,polygon,normal,depth) {
    const outer=polygon.map(v=>add(v,mul(normal,depth*0.5)));
    const inner=polygon.map(v=>add(v,mul(normal,-depth*0.5)));
    face(mesh,material,outer,normal);
    face(mesh,material,inner,mul(normal,-1));
    const center=mul(polygon.reduce(add),1/polygon.length);
    for(let i=0;i<polygon.length;i++){
        const j=(i+1)%polygon.length;
        const mid=mul(add(polygon[i],polygon[j]),0.5);
        face(mesh,material,[outer[i],outer[j],inner[j],inner[i]],add(mid,mul(center,-1)));
    }
}

export function windowAssembly(ports) {
    const mesh=surface();
    for(const port of ports) installSash(mesh,port);
    return mesh;
}

export function doorThreshold(mesh) {
    const flank=0.66;
    const section=[[3.21,-0.038],[4.69,-0.038],[4.69,-0.005],[4.57,0.028],[3.39,0.028],[3.21,-0.005]];
    const side=section.map(([z,y])=>[0,y,z]);
    extrusion(mesh,'granite',side,[1,0,0],2*flank);
    for(const sign of [-1,1]) {
        box(mesh,'iron',[sign*(flank-0.042),0.03,3.98],[0.067,0.008,1.05]);
        for(const z of [3.55,4.40]) rod(mesh,'brass',[sign*0.62,0.031,z],[sign*0.62,0.039,z],0.021,0.017,6);
    }
}
