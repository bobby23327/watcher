import {TAU, UP, axes, polar, radial, tangent, place, mul, add, face, rod, box, sweep, surface} from './mesh.mjs';

export const WALL_BASE = -0.12, WALL_TOP = 12;
export const WALL_INSIDE = 3.35, GALLERY_OUTSIDE = 4.59, GALLERY_INSIDE = 3.22;
export const ENTRY = {angle:0, halfWidth: Math.PI/16, sill:WALL_BASE, spring:1.77, crown:2.58};
export const STUDY_WINDOW = {angle:-Math.PI/4, halfWidth:Math.PI/16, sill:6.0, spring:7.35, crown:8.02};
export const SERVICE_WINDOWS = [
    {angle:Math.PI*0.59, halfWidth:Math.PI/24,sill:8.0,spring:8.9,crown:9.34},
    {angle:-Math.PI*0.92, halfWidth:Math.PI/25,sill:3.1,spring:3.8,crown:4.25}];
const PORTS = [ENTRY, STUDY_WINDOW, ...SERVICE_WINDOWS];
export const WALL_FACETS = 96, LANTERN_BAYS = 12, GALLERY_POSTS = 32;
export const BAY_ANGLE = TAU / LANTERN_BAYS, GLASS_RADIUS = 3.36;
const ASHLAR_COURSE_HEIGHT = 0.39;
export const wrap = a => Math.atan2(Math.sin(a), Math.cos(a));
export const wallRadius = y => 4.03 - (y / WALL_TOP)*0.45;
const outer = (a,y) => polar(wallRadius(y),y,a);
const inner = (a,y) => polar(WALL_INSIDE,y,a);
const inward = a => mul(radial(a),-1);

function crown(port,a) {
    const f = Math.min(1,Math.abs(wrap(a-port.angle)/port.halfWidth));
    return port.spring + (port.crown-port.spring)*Math.sqrt(1-f*f);
}

function wallPanel(mesh,a,b,baseA,baseB,topA,topB) {
    if (topA<=baseA && topB<=baseB) return;
    const mid = (a+b)/2;
    face(mesh,'wall',[outer(a,baseA),outer(b,baseB),outer(b,topB),outer(a,topA)],radial(mid));
    face(mesh,'wall',[inner(a,baseA),inner(b,baseB),inner(b,topB),inner(a,topA)],inward(mid));
}

function reveal(mesh,a,b,lo,hi,normal) {
    face(mesh,'wall',[outer(a,lo),outer(b,hi),inner(b,hi),inner(a,lo)],normal);
}

function cutWallBay(mesh,a,b,port) {
    const topA = crown(port,a), topB = crown(port,b);
    wallPanel(mesh,a,b,WALL_BASE,WALL_BASE,port.sill,port.sill);
    wallPanel(mesh,a,b,topA,topB,WALL_TOP,WALL_TOP);
    reveal(mesh,a,b,port.sill,port.sill,UP);
    reveal(mesh,a,b,topA,topB,[0,-1,0]);
    for (const [angle,sign] of [[a,-1],[b,1]]) {
        if (Math.abs(Math.abs(wrap(angle-port.angle))-port.halfWidth)>0.00001) continue;
        face(mesh,'wall',[inner(angle,port.sill),outer(angle,port.sill),outer(angle,port.spring),inner(angle,port.spring)],mul(tangent(angle),-sign));
    }
}

export function facade() {
    const mesh=surface();
    const cuts = Array.from({length:WALL_FACETS+1},(_,i)=>-Math.PI + TAU*i/WALL_FACETS);
    for(const port of PORTS) cuts.push(port.angle-port.halfWidth,port.angle+port.halfWidth);
    const angles = [...new Set(cuts.map(n=>Math.round(n*1e7)/1e7))].sort((a,b)=>a-b);
    for(let i=1;i<angles.length;i++) {
        const a=angles[i-1],b=angles[i];
        const port = PORTS.find(p=>Math.abs(wrap((a+b)/2-p.angle))<p.halfWidth);
        if(port) cutWallBay(mesh,a,b,port);
        else wallPanel(mesh,a,b,WALL_BASE,WALL_BASE,WALL_TOP,WALL_TOP);
    }
    return mesh;
}

function cornice(mesh,mat,y,r,reach,depth) {
    const crossSection = [[r-0.05,y],[r+reach,y+depth*0.22],[r+reach,y+depth*0.74],[r+reach*0.66,y+depth],[r-0.05,y+depth]];
    sweep(mesh,mat,crossSection,WALL_FACETS);
}

function blockCourse(mesh,course) {
    const number = 30, step = TAU / number;
    for(let i=0;i<number;i++) {
        const a = step*(i+0.5*(course%2));
        if (Math.abs(wrap(a))<ENTRY.halfWidth+step/2) continue;
        const y = WALL_BASE + ASHLAR_COURSE_HEIGHT*course, r=wallRadius(y)+0.1;
        const rough = 0.78+0.22*(0.5+0.5*Math.sin(i*8.3+course*25.6));
        sweep(mesh,'granite',[[r-0.08,y+0.015],[r,y+0.027],[r,y+0.345],[r-0.07,y+0.38]],3,rough,a-step*0.492,step*0.984);
    }
}

function hoopElevation(nominal,angle) {
    for(const port of SERVICE_WINDOWS){
        if(nominal<port.sill || nominal>port.crown) continue;
        const overrun=Math.abs(wrap(angle-port.angle))-port.halfWidth;
        const t=Math.max(0,Math.min(1,(overrun-0.10)/0.26));
        return port.sill-0.32+(nominal-port.sill+0.32)*t*t*(3-2*t);
    }
    return nominal;
}

function hoopPlate(mesh,nominal) {
    const profile=[[-0.035,0],[0.058,0.026],[0.072,0.045],[0.072,0.135],[0.058,0.17],[-0.035,0.18]];
    const section=(angle,offset)=>polar(wallRadius(hoopElevation(nominal,angle))+offset[0],hoopElevation(nominal,angle)+offset[1],angle);
    for(let i=0;i<WALL_FACETS;i++){
        const a=TAU*i/WALL_FACETS,b=TAU*(i+1)/WALL_FACETS;
        for(let j=1;j<profile.length;j++){
            const lo=profile[j-1],hi=profile[j];
            face(mesh,'iron',[section(a,lo),section(b,lo),section(b,hi),section(a,hi)],add(mul(radial((a+b)/2),hi[1]-lo[1]),[0,lo[0]-hi[0],0]));
        }
    }
}

function ironHoop(mesh,nominal) {
    hoopPlate(mesh,nominal);
    for(let i=0;i<12;i++) {
        const a=i*TAU/12+0.09, frame=axes(a), y=hoopElevation(nominal,a),r=wallRadius(y);
        box(mesh,'iron',polar(r+0.08,y+0.09,a),[0.19,0.27,0.05],frame);
        for(const off of [-0.054,0.055]) {
            const start=place(polar(r+0.10,y+0.09,a),frame,[off,0,0]);
            rod(mesh,'rust',start,add(start,mul(radial(a),0.037)),0.032,0.035,6);
        }
    }
}

function archBlock(mesh,port,mat,points,r,depth,shade) {
    const frame=axes(port.angle), anchor=polar(r,0,port.angle);
    const inside=points.map(([x,y])=>place(anchor,frame,[x,y,0]));
    const outside=points.map(([x,y])=>place(anchor,frame,[x,y,depth]));
    face(mesh,mat,inside,mul(radial(port.angle),-1),shade);
    face(mesh,mat,outside,radial(port.angle),shade);
    for(let i=0;i<points.length;i++) {
        const j=(i+1)%points.length;
        const [dx,dy]=[points[j][0]-points[i][0],points[j][1]-points[i][1]];
        face(mesh,mat,[inside[i],inside[j],outside[j],outside[i]],add(mul(tangent(port.angle),dy),mul(UP,-dx)),shade);
    }
}

function openingMasonry(mesh,port) {
    const r=wallRadius(port.spring)-0.12, entry=port===ENTRY, depth=entry?0.77:0.28;
    const half=r*Math.sin(port.halfWidth), rise=port.crown-port.spring, trim=entry?0.34:0.19;
    const blocks=entry?11:9, mat=entry?'granite':'sandstone';
    const groutDepth=depth-0.022, grout='granite';
    for (const sign of [-1,1]) {
        const center=place(polar(r+groutDepth/2,(port.spring+port.sill)/2,port.angle),axes(port.angle),[sign*(half+trim/2),0,0]);
        box(mesh,grout,center,[trim-0.018,port.spring-port.sill,groutDepth],axes(port.angle),0.47);
    }
    for(let i=0;i<blocks;i++) {
        const a=Math.PI*i/blocks+0.009,b=Math.PI*(i+1)/blocks-0.009;
        const vertex=(t,inset)=>[(half+inset)*Math.cos(t),port.spring+(rise+inset)*Math.sin(t)];
        const start=i*Math.PI/blocks,end=(i+1)*Math.PI/blocks;
        archBlock(mesh,port,grout,[vertex(start,0.006),vertex(start,trim-0.010),vertex(end,trim-0.010),vertex(end,0.006)],r,groutDepth,0.47);
        archBlock(mesh,port,mat,[vertex(a,0),vertex(a,trim),vertex(b,trim),vertex(b,0)],r,depth+(i%3)*0.014,0.8+(i%4)*0.055);
    }
    for(const sign of [-1,1]) {
        const count=Math.ceil((port.spring-port.sill)/0.34),step=(port.spring-port.sill)/count;
        for(let i=0;i<count;i++) {
            const center=polar(r+depth/2,port.sill+(i+0.5)*step,port.angle);
            box(mesh,mat,add(center,mul(tangent(port.angle),sign*(half+trim/2))),[trim,step-0.014,depth],axes(port.angle),0.82+(i%4)*0.06);
        }
    }
    if(!entry) box(mesh,mat,polar(r+depth/2,port.sill,port.angle),[2*(half+trim)+0.15,0.14,depth+0.22],axes(port.angle));
}

export function masonry() {
    const mesh=surface();
    for(let course=0;course<6;course++) blockCourse(mesh,course);
    for(const y of [3.35,8.55,10.8]) ironHoop(mesh,y);
    for(const p of PORTS) openingMasonry(mesh,p);
    for(const [y,r,reach,depth] of [[11.36,3.6,0.17,0.18],[11.61,3.65,0.30,0.28]]) cornice(mesh,'sandstone',y,r,reach,depth);
    return mesh;
}

export function gallery() {
    const mesh=surface();
    const inside=GALLERY_INSIDE,outside=GALLERY_OUTSIDE;
    sweep(mesh,'iron',[[inside,11.86],[outside-0.1,11.86],[outside,11.93],[outside,12.01],
        [3.34,12.01],[3.32,12.022],[inside+0.014,12.022],[inside,12.015],[inside,11.86]],64);
    for(let i=0;i<GALLERY_POSTS;i++) {
        const a=TAU*i/GALLERY_POSTS;
        rod(mesh,'iron',polar(4.49,12.004,a),polar(4.49,12.07,a),0.085,0.065,10);
        rod(mesh,'iron',polar(4.49,12.04,a),polar(4.49,13.04,a),0.043,0.035);
        rod(mesh,'brass',polar(4.49,12.93,a),polar(4.49,13.06,a),0.057,0.043);
        if(i%2===0) {
            rod(mesh,'iron',polar(3.62,11.24,a),polar(4.43,11.88,a),0.075,0.045);
            rod(mesh,'iron',polar(3.65,11.48,a),polar(4.06,11.88,a),0.048,0.03);
        }
    }
    for(const [y,r] of [[12.37,0.023],[12.70,0.025],[13.02,0.042]]) {
        sweep(mesh,'iron',[[4.49-r,y-r],[4.49+r,y-r],[4.49+r,y+r],[4.49-r,y+r],[4.49-r,y-r]],64);
    }
    return mesh;
}

function glassSegment(panes,bay,base,top) {
    const a=bay*BAY_ANGLE,half=BAY_ANGLE/2;
    const pane=[polar(GLASS_RADIUS,base,a-half),polar(GLASS_RADIUS,base,a+half),
        polar(GLASS_RADIUS,top,a+half),polar(GLASS_RADIUS,top,a-half)];
    face(panes,'glass',pane,radial(a));
}

function bearingTicks(mesh,a) {
    const origin=polar(GLASS_RADIUS*Math.cos(BAY_ANGLE/2)-0.012,14.66,a);
    for(let i=-7;i<=7;i++){
        const height=i%5===0?0.097:0.043;
        box(mesh,'etch',place(origin,axes(a),[i*0.106,height/2,0]),[0.009,height,0.006],axes(a));
    }
}

function greasePencilMarks(mesh,a) {
    const pane=polar(GLASS_RADIUS*Math.cos(BAY_ANGLE/2)-0.017,14.12,a);
    const pos=(x,y)=>place(pane,axes(a),[x,y,0]);
    for(const sign of [-1,1]) {
        rod(mesh,'wax',pos(-0.33,sign*0.065),pos(-0.20,-sign*0.065),0.009,0.007,5);
    }
    for(let i=0;i<4;i++) {
        const x=-0.14+i*0.12, y=-0.02-i*0.038;
        rod(mesh,'wax',pos(x,y),pos(x+0.061,y-0.017),0.006,0.005,4);
    }
}

const POST_FOOT_RADIUS = 0.065, POST_HEAD_RADIUS = 0.087;

export const windowPostOptics = {
    bay_count: LANTERN_BAYS, orbit_radius: GLASS_RADIUS, first_bearing: -BAY_ANGLE/2,
    foot_radius: POST_FOOT_RADIUS, head_radius: POST_HEAD_RADIUS
};

export function lanternStructure(uprights) {
    const mesh=surface(),panes=surface(),eave=16.03,base=11.995,glassBase=12.51;
    for(let i=0;i<LANTERN_BAYS;i++) {
        const a=i*BAY_ANGLE,edge=a-BAY_ANGLE/2,foot=polar(GLASS_RADIUS,base,edge);
        rod(uprights ?? mesh,'green',foot,polar(GLASS_RADIUS,eave,edge),POST_FOOT_RADIUS,POST_HEAD_RADIUS,8);
        rod(mesh,'brass',polar(GLASS_RADIUS,base,edge),polar(GLASS_RADIUS,12.71,edge),0.103,0.084,8);
        const header=polar(GLASS_RADIUS*Math.cos(BAY_ANGLE/2),14.96,a);
        box(mesh,'green',header,[1.75,0.055,0.063],axes(a));
        if(i!==0) {
            glassSegment(panes,i,glassBase,eave);
            box(mesh,'green',polar(GLASS_RADIUS*Math.cos(BAY_ANGLE/2),12.256,a),[1.73,0.522,0.12],axes(a));
            box(mesh,'iron',polar(GLASS_RADIUS*Math.cos(BAY_ANGLE/2),12.52,a),[1.73,0.048,0.14],axes(a));
        } else {
            glassSegment(panes,i,14.15,eave);
            box(mesh,'green',polar(GLASS_RADIUS*Math.cos(BAY_ANGLE/2),14.16,a),[1.75,0.09,0.14],axes(a));
        }
    }
    return {mesh,panes};
}

export function markedLantern(structure) {
    for(let i=0;i<LANTERN_BAYS;i++){
        bearingTicks(structure,i*BAY_ANGLE);
        if(i===4||i===8) greasePencilMarks(structure,i*BAY_ANGLE);
    }
    return structure;
}

export function roof() {
    const mesh=surface();
    const crown=[[3.48,15.90],[3.73,16.02],[3.78,16.13],[3.56,16.20],[3.36,16.34],
        [2.90,16.58],[2.12,16.88],[1.12,17.12],[0.35,17.32],[0.08,17.43]];
    sweep(mesh,'copper',crown,LANTERN_BAYS,1,-BAY_ANGLE/2);
    const lining=roofLining();
    sweep(mesh,'green',lining,LANTERN_BAYS,1,-BAY_ANGLE/2);
    rod(mesh,'brass',[0,17.273,0],[0,17.31,0],0.096,0.096,20);
    for(let i=0;i<LANTERN_BAYS;i++) {
        const angle=(i-0.5)*BAY_ANGLE;
        for(let j=1;j<lining.length-2;j++) {
            const [r,y]=lining[j], [nr,ny]=lining[j+1];
            rod(mesh,'seam',polar(r,y-0.02,angle),polar(nr,ny-0.02,angle),0.037,0.043,8);
        }
        for(let j=3;j<crown.length-1;j++) {
            const [r,y]=crown[j], [nr,ny]=crown[j+1];
            rod(mesh,'seam',polar(r,y+0.018,angle),polar(nr,ny+0.018,angle),0.045,0.028,6);
        }
    }
    rod(mesh,'brass',[0,17.24,0],[0,17.55,0],0.25,0.18,16);
    rod(mesh,'copper',[0,17.55,0],[0,17.79,0],0.18,0.12,16);
    rod(mesh,'brass',[0,17.79,0],[0,18.61,0],0.075,0.009,10);
    return mesh;
}

export function roofLining() {
    return [[0.001,17.285],[0.36,17.23],[1.10,17.015],[2.10,16.765],[2.90,16.45],[3.29,16.22],
        [3.29,15.89],[3.53,15.89],[3.53,15.962],[3.48,15.90]];
}
