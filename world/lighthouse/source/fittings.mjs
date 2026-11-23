import {TAU,UP,axes,polar,radial,tangent,place,mul,add,face,rod,box,sweep,surface} from './mesh.mjs';
import {STUDY_WINDOW,wallRadius} from './architecture.mjs';

const LENS_SIDES=48, PRISM_COUNT=19, GEAR_TEETH=36;
export const OPTIC_AXIS=14.27;

function doorLeaf(mesh) {
    const angle=-1.35,frame=axes(angle),hinge=[-0.73,0,4.12];
    const pos=(x,y,z)=>place(hinge,frame,[x,y,z]);
    const plate=[[-0.01,0.08],[1.40,0.08],[1.40,1.84],[1.29,2.12],[1.12,2.28],[0.78,2.38],[0.57,2.38],[0.27,2.27],[0.07,2.07],[-0.01,1.90]];
    for(const sign of [-1,1]) face(mesh,'green',plate.map(([x,y])=>pos(x,y,sign*0.065)),mul(radial(angle),sign));
    for(let i=0;i<plate.length;i++) {
        const [x,y]=plate[i], [nx,ny]=plate[(i+1)%plate.length];
        face(mesh,'iron',[pos(x,y,-0.065),pos(nx,ny,-0.065),pos(nx,ny,0.065),pos(x,y,0.065)],add(mul(tangent(angle),ny-y),mul(UP,x-nx)));
    }
    for(const x of [0.07,1.32]) for(let i=0;i<7;i++) rod(mesh,'rust',pos(x,0.22+i*0.264,0.064),pos(x,0.22+i*0.264,0.098),0.032,0.027,6);
    for(const y of [0.39,1.76]) box(mesh,'iron',pos(0.36,y,0.105),[0.78,0.1,0.07],frame);
    for(let i=0;i<18;i++) {
        const theta=TAU*i/18,next=TAU*(i+1)/18;
        const wheel=(a)=>pos(0.92+0.24*Math.cos(a),1.11+0.24*Math.sin(a),0.22);
        rod(mesh,'brass',wheel(theta),wheel(next),0.027);
        if(i%3===0) rod(mesh,'iron',pos(0.92,1.11,0.23),wheel(theta),0.021);
    }
    rod(mesh,'brass',pos(0.92,1.11,0.07),pos(0.92,1.11,0.26),0.063);
}

function porchLamp(mesh) {
    const x=0;
    rod(mesh,'iron',[x,3.13,3.88],[x,3.13,4.52],0.06);
    rod(mesh,'iron',[x,3.13,4.49],[x,2.95,4.49],0.046);
    rod(mesh,'brass',[x,2.92,4.49],[x,3.01,4.49],0.18,0.11,16);
    rod(mesh,'filament',[x,2.67,4.49],[x,2.94,4.49],0.101,0.12,16);
    rod(mesh,'iron',[x,2.64,4.49],[x,2.68,4.49],0.13,0.14,12);
    for(let i=0;i<8;i++){
        const a=TAU*i/8,post=add([x,2.68,4.49],mul(radial(a),0.132));
        rod(mesh,'iron',post,add(post,[0,0.25,0]),0.011);
    }
}

function chair(mesh) {
    const origin=[1.84,0,3.90],frame=axes(0.27);
    const pos=(x,y,z)=>place(origin,frame,[x,y,z]);
    for(const side of [-1,1]) {
        rod(mesh,'timber',pos(side*0.29,0.02,0.31),pos(side*0.25,0.55,0.26),0.037,0.035,4);
        rod(mesh,'timber',pos(side*0.27,0.02,-0.3),pos(side*0.28,1.03,-0.36),0.038,0.035,4);
        rod(mesh,'timber',pos(side*0.28,0.55,0.29),pos(side*0.28,0.57,-0.29),0.052,0.052,4);
    }
    for(let i=0;i<5;i++) box(mesh,'timber',pos(0,0.43,-0.26+i*0.121),[0.60,0.035,0.105],frame,0.78+0.05*(i%3));
    for(let i=0;i<3;i++) box(mesh,'timber',pos(0,0.70+i*0.12,-0.32-i*0.012),[0.63,0.082,0.035],frame,0.86);
}

export function porch() {
    const mesh=surface();
    doorLeaf(mesh);
    porchLamp(mesh);
    chair(mesh);
    const plaque=polar(4.02,1.65,0.355);
    box(mesh,'iron',plaque,[0.95,0.59,0.052],axes(0.355));
    box(mesh,'enamel',add(plaque,mul(radial(0.355),0.032)),[0.90,0.54,0.023],axes(0.355));
    for(const x of [-0.40,0.40]) for(const y of [-0.22,0.22]) {
        const head=place(plaque,axes(0.355),[x,y,0.045]);
        rod(mesh,'brass',head,add(head,mul(radial(0.355),0.015)),0.020,0.017,6);
    }
    return mesh;
}

export function studyWindow() {
    const mesh=surface(),p=STUDY_WINDOW,frame=axes(p.angle);
    const origin=polar(wallRadius(p.sill)-0.25,p.sill,p.angle);
    const pos=(x,y,z)=>place(origin,frame,[x,y,z]);
    for(const sign of [-1,1]) {
        box(mesh,'timber',pos(sign*0.63,0.65,0),[0.066,1.36,0.092],frame);
        box(mesh,'iron',pos(sign*0.25,0.93,0),[0.037,1.82,0.064],frame);
    }
    for(const y of [0.06,0.77,1.40]) box(mesh,'green',pos(0,y,0),[1.28,0.046,0.09],frame);
    for(let i=0;i<10;i++) {
        const a=Math.PI*i/10,b=Math.PI*(i+1)/10;
        rod(mesh,'green',pos(0.65*Math.cos(a),1.36+0.62*Math.sin(a),0),pos(0.65*Math.cos(b),1.36+0.62*Math.sin(b),0),0.037);
    }
    const glazed=[pos(-0.63,0.04,-0.03),pos(0.63,0.04,-0.03)];
    for(let i=0;i<=12;i++){
        const a=Math.PI*i/12;
        glazed.push(pos(0.63*Math.cos(a),1.35+0.60*Math.sin(a),-0.03));
    }
    face(mesh,'old_glass',glazed,radial(p.angle));
    return mesh;
}

function gear(mesh,y,r,teeth) {
    rod(mesh,'gear',[0,y-0.064,0],[0,y+0.065,0],r,r,48);
    for(let i=0;i<teeth;i++) {
        const a=TAU*i/teeth;
        box(mesh,'brass',polar(r+0.032,y,a),[r*TAU/teeth*0.44,0.137,0.115],axes(a));
    }
}

export function mount() {
    const mesh=surface();
    sweep(mesh,'green',[[0.04,12.02],[0.91,12.02],[1.00,12.11],[0.93,12.24],[0.65,12.28],[0.49,12.61],[0.50,12.72],
        [0.74,12.76],[0.79,12.88],[0.65,12.93],[0.51,13.08]],48);
    gear(mesh,12.95,0.72,GEAR_TEETH);
    sweep(mesh,'brass',[[0.42,13.02],[0.63,13.06],[0.68,13.16],[0.72,13.20],[0.68,13.26],[0.52,13.26]],48);
    for(let i=0;i<12;i++){
        const a=TAU*i/12;
        rod(mesh,'brass',polar(0.86,12.14,a),polar(0.86,12.22,a),0.054,0.049,6);
    }
    return mesh;
}

function fresnelGlass(mesh) {
    const height=1.86,step=height/PRISM_COUNT;
    for(let i=0;i<PRISM_COUNT;i++) {
        const y=-height/2+i*step,n=(y+step/2)/(height/2);
        const r=0.43+0.27*Math.sqrt(Math.max(0,1-n*n));
        sweep(mesh,'crystal',[[r-0.105,y],[r+0.014,y+0.055],[r-0.017,y+step*0.86],[r-0.105,y+step]],LENS_SIDES);
    }
    rod(mesh,'filament',[0,-0.63,0],[0,0.63,0],0.18,0.18,24);
    for(let i=0;i<4;i++){
        const a=TAU*(i+0.5)/4;
        rod(mesh,'brass',polar(0.8,-0.99,a),polar(0.8,1.0,a),0.03);
    }
}

function bullseyeLens(mesh) {
    const origin=[0,0,-0.65], frame=axes(Math.PI);
    for(let i=0;i<7;i++){
        const r0=0.073+i*0.062,r1=r0+0.055;
        for(let j=0;j<32;j++){
            const at=(r,a,z)=>place(origin,frame,[r*Math.cos(a),r*Math.sin(a),z]);
            const a=TAU*j/32,b=TAU*(j+1)/32,depth=0.11*(1-i/8);
            face(mesh,'crystal',[at(r0,a,depth),at(r0,b,depth),at(r1,b,depth+0.065),at(r1,a,depth+0.065)],[0,0,-1]);
        }
    }
    rod(mesh,'filament',[0,0,-0.67],[0,0,-0.85],0.106,0.096,24);
}

export function optic() {
    const mesh=surface();
    fresnelGlass(mesh);
    bullseyeLens(mesh);
    for(const sign of [-1,1]) {
        const y=sign*0.98;
        sweep(mesh,'brass',[[0.37,y-0.055],[0.82,y-0.04],[0.84,y+0.03],[0.75,y+0.065],[0.4,y+0.065]],48);
    }
    return mesh;
}

export function filterRack() {
    const mesh=surface(),radius=0.89;
    const colors=['amber_filter','cobalt_filter','ruby_filter'];
    for(let i=0;i<colors.length;i++) {
        const a=Math.PI+(i-1)*0.43, frame=axes(a), center=polar(radius,14.26,a);
        box(mesh,colors[i],center,[0.32,1.76,0.029],frame);
        for(const sign of [-1,1]){
            box(mesh,'green',place(center,frame,[sign*0.181,0,0]),[0.034,1.98,0.065],frame);
            box(mesh,'brass',place(center,frame,[0,sign*0.898,0]),[0.38,0.045,0.055],frame);
        }
        box(mesh,'brass',place(center,frame,[0,-0.971,0.06]),[0.20,0.04,0.11],frame);
    }
    sweep(mesh,'iron',[[0.84,13.21],[0.955,13.21],[0.955,13.29],[0.865,13.29]],24,1,Math.PI-0.73,1.46);
    return mesh;
}
