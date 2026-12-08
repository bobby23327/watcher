import {fileURLToPath} from 'node:url';
import {mkdirSync,writeFileSync} from 'node:fs';
import {metal,writeGlb,writeObj,surface,face,polar,TAU,sweep,rod} from './mesh.mjs';
import {facade,masonry,gallery,lanternStructure,markedLantern,roof,roofLining,STUDY_WINDOW,
    SERVICE_WINDOWS,LANTERN_BAYS,BAY_ANGLE,GLASS_RADIUS,windowPostOptics} from './architecture.mjs';
import {porch,porchDoor,porchFittingsContact,mount,optic,rotorContact,filterRack} from './fittings.mjs';
import {windowAssembly} from './portals.mjs';

const directory = fileURLToPath(new URL('../models/',import.meta.url));
mkdirSync(directory,{recursive:true});
const material = {
    iron:metal('Tarred cast iron','394147',0.55,0.47), rust:metal('Oxidised fasteners','8a6048',0.50,0.65),
    brass:metal('Worn brass','b69358',0.67,0.29), granite:metal('Dressed granite','666661',0.03,0.83),
    sandstone:metal('Salted sandstone','aaada5',0.02,0.84), green:metal('Verdigris enamel','334b46',0.55,0.42),
    copper:metal('Weathered copper','53716b',0.58,0.51), seam:metal('Folded copper seams','6e8982',0.54,0.42),
    enamel:metal('Enamel notice','222f31',0.42,0.32), timber:metal('Salt bleached oak','938571',0,0.88),
    filament:metal('Beacon filament','ffcf79',0.05,0.18,1), crystal:metal('Prismatic flint glass','b5ded9',0.39,0.12,0.34),
    gear:metal('Oiled bronze','765e3d',0.62,0.42), etch:metal('Painted bearings','c6d3be',0.12,0.74,0.12),
    old_glass:metal('Keeper window glass','f1be83',0.15,0.26,0.83),
    wax:metal('Red survey wax','b94432',0.03,0.82),
    amber_filter:metal('Stored amber glass','cd9743',0.17,0.15),
    cobalt_filter:metal('Stored cobalt glass','483b99',0.17,0.15),
    ruby_filter:metal('Stored ruby glass','913132',0.17,0.15)
};
material.crystal.alphaMode='BLEND';
material.crystal.doubleSided=true;
material.crystal.pbrMetallicRoughness.baseColorFactor[3]=0.72;
for(const key of ['old_glass','amber_filter','cobalt_filter','ruby_filter']){
    material[key].alphaMode='BLEND';
    material[key].doubleSided=true;
    material[key].pbrMetallicRoughness.baseColorFactor[3]=key==='old_glass'?0.23:0.72;
}
const room=lanternStructure();
const glazed=facade();
collider('GlassCollision',room.panes,room.mesh);
const assets={Masonry:masonry(),Porch:porch(),PorchDoor:porchDoor(),StudyWindow:windowAssembly([STUDY_WINDOW]),ServiceWindows:windowAssembly(SERVICE_WINDOWS),Gallery:gallery(),
    CopperRoof:roof(),Clockwork:mount(),FresnelRotor:optic(),FilterRack:filterRack()};
for (const [name,geometry] of Object.entries(assets)) writeGlb(directory+name+'.glb',{[name]:geometry},material);
const uprights=surface();
const windowFrame=markedLantern(lanternStructure(uprights).mesh);
writeGlb(directory+'LanternFrame.glb',{LanternFrame:windowFrame,WindowUprights:uprights},material,
    {WindowUprights:windowPostOptics});
writeObj(directory+'Shaft.obj',glazed);
writeObj(directory+'LanternGlass.obj',room.panes);

function collider(name, ...parts) {
    const verts=[];
    for (const mesh of parts) for (const {positions} of mesh.values()) {
        for (let i=0;i<positions.length;i+=9) verts.push(...positions.slice(i,i+3),...positions.slice(i+6,i+9),...positions.slice(i+3,i+6));
    }
    writeFileSync(directory+name+'.tres','[gd_resource type="ConcavePolygonShape3D" format=3]\n\n[resource]\nbackface_collision = true\ndata = PackedVector3Array('+verts.map(v=>Number(v.toFixed(5))).join(', ')+')\n');
}

collider('ShaftCollision',glazed);
collider('GalleryCollision',assets.Gallery);
collider('PorchCollision',porchFittingsContact());
collider('MasonryCollision',assets.Masonry);
collider('StudyWindowCollision',assets.StudyWindow);
collider('ServiceWindowCollision',assets.ServiceWindows);
collider('ClockworkCollision',assets.Clockwork);
collider('FilterRackCollision',assets.FilterRack);
collider('RotorCollision',rotorContact());
const soffit=surface();
sweep(soffit,'liner',roofLining(),LANTERN_BAYS,1,-BAY_ANGLE/2);
rod(soffit,'liner',[0,17.273,0],[0,17.31,0],0.096,0.096,20);
collider('SoffitCollision',soffit);

function beamEnvelope() {
    const mesh=surface(), stations=[[0.72,0.34],[2,0.385],[22,0.995],[100,3.37],[320,10.12],[1250,38.58]];
    for(let j=1;j<stations.length;j++){
        const [z0,r0]=stations[j-1],[z1,r1]=stations[j];
        for(let i=0;i<48;i++) {
            const a=i*TAU/48,b=(i+1)*TAU/48;
            const p=(ang,r,z)=>[r*Math.cos(ang),r*Math.sin(ang),-z];
            face(mesh,'light',[p(a,r0,z0),p(b,r0,z0),p(b,r1,z1),p(a,r1,z1)],[Math.cos(a),Math.sin(a),0]);
        }
    }
    return mesh;
}
writeObj(directory+'BeamEnvelope.obj',beamEnvelope());

function bearingScene() {
    const lines=[
        '[gd_scene format=3]',
        '',
        '[ext_resource type="FontFile" path="res://game/ui/skin/fonts/DINish-Bold.ttf" id="bearing_font"]',
        '',
        '[node name="CompassRose" type="Node3D"]'
    ];
    const radius=GLASS_RADIUS*Math.cos(BAY_ANGLE/2)-0.025;
    const cardinals={0:'N  ',90:'E  ',180:'S  ',270:'W  '};
    for(let i=0;i<LANTERN_BAYS;i++) {
        const a=i*BAY_ANGLE,deg=(180-i*360/LANTERN_BAYS+360)%360;
        const label=(cardinals[deg]||'')+String(deg).padStart(3,'0')+'°';
        const xyz=polar(radius,14.86,a).map(v=>Number(v.toFixed(5))).join(', ');
        lines.push('','[node name="Bearing'+deg+'" type="Label3D" parent="."]','position = Vector3('+xyz+')',
            'rotation = Vector3(0, '+(a+Math.PI).toFixed(6)+', 0)','text = "'+label+'"',
            'font = ExtResource("bearing_font")','font_size = 36',
            'pixel_size = 0.0029','outline_size = 0','modulate = Color(0.70, 0.75, 0.68, 0.83)','double_sided = false');
    }
    writeFileSync(directory+'CompassBearings.tscn',lines.join('\n')+'\n');
}
bearingScene();
