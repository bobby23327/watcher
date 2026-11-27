"""Rebuild the selected watch island's eroded arch and sheltered summit walk."""

import json
import math
from pathlib import Path

import numpy as np

LAYOUT = Path(__file__).parent / "layouts" / "window.json"
SUMMIT = (-11.0, 100.0, -3.0)
LIGHTHOUSE_BASE = (-12.45, SUMMIT[1], -6.65)
BRIDGE_FRAMING_TARGET = (-34, 68, 1)
FOUNDATION_BENCH_RADIUS = 5.98
FOUNDATION_SCARP_GRADE = 12.0
RINGS = 67
SECTORS = 132
SHORE = -5.0
EARTH_BELOW_DECK = 0.43
BRANCH_START_HEIGHT = 11.5
SUMMIT_LANDING_RUN = 8.0
TIGHT_TURN_COSINE = -0.12
TIGHT_TURN_HALF_LENGTH = 7.5
MAXIMUM_TRAIL_GRADE = 0.50
ROUTE_BED_RADIUS = 1.90
CUT_BANK_WIDTH = 2.1
LEE_ROUTE_CLEARANCE = 1.7
SHORE_ROUTE_CLEARANCE = 3.55
BOAT_CLEARANCE_RADIUS = 4.4
BOAT_CLEARANCE_DEPTH = 4.4
APRON_RINGS, APRON_SECTORS = 42, 112
INNER_APRON_RADIUS_FRACTION = 0.055
ROCK_PROFILE = [(-.96,-.34),(-.66,-.85),(-.16,-1),(.40,-.9),(.83,-.65),(.99,-.12),
                (.85,.42),(.57,.8),(.12,.98),(-.39,.91),(-.76,.68),(-.96,.27)]
RETAINED = {"HighBrokenHorn","HornFracture","SurfRake","FendingSpur",
            "BackOfGrotto","TidalOverhang","TideMouthTooth"}


def rounded(points):
    return [[round(float(x), 2) for x in point] for point in points]


def oblong(name, sections, yaw=0, phase=0):
    angle = math.radians(yaw)
    rings = []
    for level, (x,y,z,width,depth,tilt) in enumerate(sections):
        ring = []
        for i,(u,v) in enumerate(ROCK_PROFILE):
            dent = 1+.067*math.sin(i*2.27+phase)+.035*math.cos(i*1.93+level*.72+phase)
            a,b = width*u*dent,depth*v*dent
            height = y + tilt * (.83*u+.54*v+.27*math.sin(i*1.57+phase))
            ring.append((x+a*math.cos(angle)-b*math.sin(angle),height,z+a*math.sin(angle)+b*math.cos(angle)))
        rings.append(rounded(ring))
    return {"name":name,"rings":rings}


def eroded_arch():
    return [
        oblong("HeadlandFoot",[(-51,-9,2,51,36,1),(-50,-1,2,50,34,2),(-51,2,2,46,31,1.5)],-4,.3),
        oblong("TumbledSill",[(-51,-7,6,33,17,2),(-50,5,8,29,15,3),(-50,11,4,22,10,1.8)],-3,.8),
        oblong("WestAbutment",[(-74,-9,7,18,25,1),(-75,10,6,17,21,3),(-77,24,6,12.7,16.5,4),
                (-79,37,6,10,13,2),(-75,48,6,10,12,3),(-72,55,5,12,12,2),(-70,66,5,12,12,4),
                (-73,72,3,8,9,2),(-75,78,3,3.6,5.6,3)],-11,1.8),
        oblong("OuterJoint",[(-78,-6,13,14,13,1),(-78,10,12,11,12,1),(-78,23,14,8,8,3),
                (-83,32,12,6,7,2),(-82,45,10,5,5,2),(-79,54,9,2,3,3)],21,1.7),
        oblong("WrenSpire",[(-76,21,1,11,14,1),(-79,36,-1,9,10,2),(-79.5,52,-1,6.6,7.8,4),
                (-81,63,-2,5.4,7.2,2),(-80,76,-1,4,5,2),(-82,84,-2,1.5,3.3,1.5)],-4,2.3),
        oblong("CleftTooth",[(-66,35,4,8.6,12,2),(-67,46,5,8,11,3),(-65,55,5,7.4,11,3),
                (-67,64,6,6.8,9,2),(-66,73,5,4.4,5,4),(-69,79,3,2.6,4,2)],-6,1.2),
        oblong("WestArchHaunch",[(-63,49,4,7.8,6.5,4),(-61,55,4,11,9,5),(-59,62,3,12,9,3),
                (-62,69,3,9,8.5,1.8),(-62,73,2,5.5,6,2.2)],7,.3),
        oblong("ArchKey",[(-45,59,1,12,6,1.8),(-46,63,1,15,8,1.4),(-47,68,2,12,7,2),
                (-49,71,1,5.4,5.2,1.5)],-5,.4),
        oblong("EastArchHaunch",[(-30,45,1,7,8,-4),(-31,52,2.5,9,8.6,-5),(-35,61,2.5,12,8.5,-4),
                (-34,66,1.6,10,8.0,-3),(-32,76,0,8,7,2),(-35,80,-2,2.5,4.0,1.8)],5,1.4),
        oblong("SpalledReveal",[(-31,-6,4,9.6,12,1),(-33,12,5,7.4,10,2),(-35,29,3,5.9,7.5,2),
                (-35.4,39,2,5.4,7.6,1.8),(-35.6,47,1,5.4,6,2.3),(-31,53,0,5.3,8,3)],13,1.7),
    ]


def surf_ribs():
    return [
        oblong("BarnacleRib",[(-83,-8,20,10.3,10,1),(-83,4,21,9,9,1.6),(-81,11,16,7,10,2),
                (-83,20,14,4,6,3)],23,1),
        oblong("SwellCutSlab",[(-68,-6,23,13,9,1.5),(-68,5,22,12,9,2),(-71,11,21,9.7,7,3),
                (-74,24,15,6.3,6,3),(-74,31,13,2.6,5,1.8)],12,1.7),
        oblong("TippedEastButtress",[(-23,-7,14,15,17,1),(-23,9,15,13,13,2),(-24,21,15,9,10,3),
                (-25,30,12,8,8,2),(-25,41,10,5,6,5),(-23,48,6,2.5,4,2)],-10,.7),
        oblong("SplitFang",[(0,-6,2,12,14,2),(0,12,4,9.8,12,1),(-2,25,5,7.8,8,2),
                (-4,41,4,5,7,4),(-2,54,2,3.1,4.6,3),(-3,60,1,1.5,2.8,2)],12,1.8),
        oblong("EastBrow",[(-24,30,1,10,13,1),(-24,49,3.6,10,10,4),(-28,61,1,8,8.8,3),
                (-26,73,-1,7,7,2),(-28,79,-2,4.6,6,3),(-25,88,-3,2,3,2)],19,.9),
        oblong("SeawardFin",[(-13,38,7,9,13,2),(-14,56,7,7.7,9,2),(-14,72,7,5.8,7,3.8),
                (-13,83,6,4,5,1.7),(-15,91,4,1.8,3.5,2)],-14,.7),
        oblong("WesternSurgeBench",[(-99,-7,7,12,15,1),(-98,4,10,11,12,2),(-98,10,9,7,9.2,3),
                (-98,15,7,5,8,2)],-6,.6),
        oblong("WestToeStack",[(-101,-9,24,9,8,1),(-102,3,23,8,6.4,2),
                (-101,12,23,5,4.8,2),(-101,17,22,2.6,3.2,2)],-18,1.2)
    ]


def ridge_point(t, angle):
    c,s = np.cos(angle),np.sin(angle)
    skirt = 1+.095*np.cos(3*angle+.4)+.061*np.sin(5*angle-.2)+.043*np.cos(8*angle)
    rx,rz=np.where(c<0,36.,31.),np.where(s<0,30.,33.)
    outer=skirt/np.sqrt((c/rx)**2+(s/rz)**2)
    # The waterward section caps the toe radius. All heights share its ray, so narrow cliff ledges never fold back.
    for bx,bz,nx,nz in ((24,-6,.785,-.619),(9,-25,.620,-.785),(24,-6,1.,0.)):
        projection=c*nx+s*nz
        limit=((bx-SUMMIT[0])*nx+(bz-SUMMIT[2])*nz-4.9)/np.maximum(projection,1.e-6)
        outer=np.where(projection>0,np.minimum(outer,limit),outer)
    crown=8.35*(1+.042*np.sin(4*angle+.4)+.032*np.cos(7*angle-.7))
    radius=crown+(outer-crown)*(1-t)**.90
    return np.array([SUMMIT[0]+radius*c,SUMMIT[2]+radius*s])


def summit_route():
    # A rising traverse turns only in the wider gullies. The upper inner bank keeps the walks behind the crown.
    bends = [(0.10,80),(.19,15),(.285,-155),(.42,-166),(.52,-3),(.655,6),
             (.75,-157),(.84,-170),(.92,-8),(.985,-28),(1,-33)]
    winding = []
    for (low,first),(high,last) in zip(bends,bends[1:]):
        segments = max(1,math.ceil(abs(last-first)/12))
        for i in range(segments):
            f = i/segments
            winding.append(ridge_point(low+(high-low)*f,math.radians(first+(last-first)*f)))
    winding.append(ridge_point(1.,math.radians(bends[-1][1])))
    return grade_traverse(np.array(winding))


def grade_traverse(winding):
    distances = np.r_[0.,np.cumsum(np.linalg.norm(np.diff(winding,axis=0),axis=1))]
    edges = np.diff(winding,axis=0)
    directions=edges/np.linalg.norm(edges,axis=1)[:,None]
    turns=distances[1:-1][np.sum(directions[1:]*directions[:-1],axis=1)<TIGHT_TURN_COSINE]
    if len(turns)==0:
        raise ValueError("The lee-side summit walk requires a turning bench.")
    mid=(distances[1:]+distances[:-1])/2
    distance_to_turn=np.min(abs(mid[:,None]-turns),axis=1)
    rise_budget=.06+.94*np.clip((distance_to_turn-TIGHT_TURN_HALF_LENGTH)/3.5,0,1)
    rise_budget[mid>distances[-1]-SUMMIT_LANDING_RUN]=0
    climb=np.r_[0.,np.cumsum(np.diff(distances)*rise_budget)]
    heights = BRANCH_START_HEIGHT+(SUMMIT[1]-BRANCH_START_HEIGHT)*climb/climb[-1]
    route = np.c_[winding[:,0],heights,winding[:,1]]
    landing = np.array([SUMMIT[0]+6.65,SUMMIT[1],SUMMIT[2]-4.3])
    return np.vstack(([(-42,2.3,45),(-34,4.3,43.3),(-25,6.6,41.6),(-17,8.7,38)], route, landing))


def trail_projections(xz, route):
    src = route[:-1,[0,2]]
    delta = np.diff(route[:,[0,2]],axis=0)
    frac = np.clip(np.sum((xz[:,None,:]-src)*delta,axis=2)/np.sum(delta*delta,axis=1),0.,1.)
    dist = np.linalg.norm(xz[:,None,:]-src-frac[:,:,None]*delta,axis=2)
    return dist,route[:-1,1]+frac*np.diff(route[:,1])


def nearest_trail(xz, route):
    dist,heights = trail_projections(xz,route)
    idx = np.argmin(dist,axis=1)
    row = np.arange(len(xz))
    return dist[row,idx],heights[row,idx]


def carve_surface(xz, nominal, route):
    distance, floor = nearest_trail(xz,route)
    blend = np.clip((distance-ROUTE_BED_RADIUS)/CUT_BANK_WIDTH,0,1)
    blend = blend*blend*(3-2*blend)
    surface = (floor-EARTH_BELOW_DECK)*(1-blend)+nominal*blend
    gaps,levels = trail_projections(xz,route)
    neighbor = np.abs(np.arange(gaps.shape[1])-np.argmin(gaps,axis=1)[:,None]) <= 2
    clearance=np.where(neighbor,np.inf,levels-EARTH_BELOW_DECK+np.maximum(0,gaps-LEE_ROUTE_CLEARANCE)*75)
    return np.minimum(SUMMIT[1],np.minimum(surface,clearance.min(axis=1)))


def east_crown(route):
    angles = np.arange(SECTORS)*math.tau/SECTORS
    rings = []
    for t in np.linspace(0.,1.,RINGS):
        plan = ridge_point(t,angles).T
        erosion = np.sin(t*math.pi)*(3.2*np.cos(3*angles+t*6)+2*np.sin(7*angles-t*8))
        nominal = SHORE+t*(SUMMIT[1]-SHORE)+erosion
        heights = carve_surface(plan,nominal,route)
        # The bridge overlooks the northern shoulder. Its short scarp beds the tower without raising the winding path.
        radius = np.linalg.norm(plan-np.array(LIGHTHOUSE_BASE)[[0,2]],axis=1)
        shoulder = LIGHTHOUSE_BASE[1]-FOUNDATION_SCARP_GRADE*np.maximum(0,radius-FOUNDATION_BENCH_RADIUS)
        heights = np.maximum(heights,shoulder)
        if t == 0:
            heights.fill(-7.)
        if t == 1:
            heights.fill(SUMMIT[1])
        rings.append(rounded(np.c_[plan[:,0], heights, plan[:,1]]))
    return {"name":"ErodedSummitMassif","rings":rings}


def wave_debris():
    return [
        oblong("HarbourTalus",[(-25,-7,28,18,17,1),(-25,-1,28,17,16,.5),
                (-25,1.5,27,14,14,1.1)],18,.6),
        oblong("OuterShingle",[(-11,-6,26,17,12,1),(-12,-1,27,16,12,.5),
                (-11,2.15,28,13,10,1)],-9,2.2),
        oblong("WestBreak",[(-63,-7,25,10,10,1),(-62,1,26,9,9,.6),(-64,8,25,5,6,1.4)],-8,2.3),
        oblong("LooseArchBlock",[(-59,0,17,7,5,1),(-58,6,17,6,4,2),(-57,9,15,4,4,1.2)],-12,.1),
        oblong("GullFoot",[(-38,-4,8,7,7,1),(-38,3,8,5.5,6,.6),(-39,6,7,4.5,5,1.3)],20,1.)
    ]


def authored_rocks(layout, branch):
    kept = [rock for rock in layout["rocks"] if rock["name"] in RETAINED]
    if len(kept)!=len(RETAINED) or {rock["name"] for rock in kept}!=RETAINED:
        raise ValueError("The source layout must contain the seven original outer-island and tidal-cave rocks.")
    return eroded_arch()+surf_ribs()+wave_debris()+seaward_ribs()+littoral_massifs(layout,branch)+[east_crown(branch)]+kept


def wave_scour(angle, inward):
    return (1-inward)**1.6 * (.065*np.sin(3*angle+.3)+.055*np.sin(5*angle-.8)
                              +.032*np.cos(9*angle+1.7)+.018*np.cos(13*angle))


def tidal_terrain(name,center,radii,height,paths,boat):
    angle = np.arange(APRON_SECTORS)*math.tau/APRON_SECTORS
    directions = np.stack([np.cos(angle),np.sin(angle)],axis=1)
    rings=[]
    for inward in np.linspace(0,1-INNER_APRON_RADIUS_FRACTION,APRON_RINGS):
        size=(1-inward)*(1+wave_scour(angle,inward))
        xz=np.array(center)+directions*size[:,None]*radii
        face=np.minimum(1,inward*4.2)
        top=height(xz)
        profile=SHORE*(1-face)+top*face
        for path in paths:
            profile=carve_surface(xz,profile,path)
            gaps,levels=trail_projections(xz,path)
            nearest = np.argmin(gaps,axis=1)
            row = np.arange(len(xz))
            bound=levels[row,nearest]-.48+np.maximum(0,gaps[row,nearest]-SHORE_ROUTE_CLEARANCE)*16
            profile=np.minimum(profile,bound)
        distance,_=nearest_trail(xz,boat)
        ship=np.clip((distance-BOAT_CLEARANCE_RADIUS)/4.2,0,1)
        profile=profile*ship+np.minimum(profile,-BOAT_CLEARANCE_DEPTH)*(1-ship)
        if inward==0:
            profile.fill(-6.6)
        rings.append(rounded(np.c_[xz[:,0],profile,xz[:,1]]))
    return {"name":name,"rings":rings}


def west_apron(xz):
    x,z=xz.T
    bay_ridge=18*np.exp(-((x+78)/26)**2-((z+16)/29)**2)
    abutment=24*np.exp(-((x+63)/23)**2-((z+26)/19)**2)
    wave_cuts=2.9*np.sin(x*.25+z*.14)+1.65*np.cos(z*.31-x*.07)
    return 4+bay_ridge+abutment+wave_cuts


def fan_height(xz):
    x,z=xz.T
    return 5.8+(x+25)*.21+(37-z)*.06+1.1*np.sin(x*.29+z*.38)


def seaward_ribs():
    return [
        oblong("QuarryCape",[(-83,-6,36,12,10,1),(-85,4,35,11,8,2),(-87,10,34,6,5,2)],22,1),
        oblong("FallenFlag",[(-56,-5,37,10,7,1),(-56,1,37,9,6,2),(-56,4,34,6,4,1.4)],-12,1.1),
        oblong("RefugeFoot",[(70,-7,-48,10,13,1),(69,6,-48,8,9,1),(70,12,-51,7.5,7,2),
               (68,19,-57,5,5,2)],15,.3),
        oblong("SpindriftRib",[(32,-7,-47,7,10,1),(32,5,-47,6,8,2),(34,17,-51,5,8,3),
               (32,25,-54,4,4,3)],25,.1),
        oblong("SouthTwinStumps",[(53,-7,-43,13,8,1),(52,2,-43,12,8,1.8),(57,8,-45,5,6,2)],10,.8),
        oblong("OutcropKnuckle",[(14,-6,-49,11,8,1),(17,2,-48,10,7,1),(16,10,-52,6,8,2),
               (18,19,-53,4,4,2)],23,1.5),
        oblong("SlippedIceBlock",[(80,-8,-55,10,11,1),(81,1,-56,9,9,1.8),
               (82,11,-59,5,8,1.8)],-14,2)
    ]


def eastern_apron(xz):
    x,z=xz.T
    hills=14*np.exp(-((x-38)/55)**2-((z+79)/26)**2)
    folds=3.8*np.sin(x*.17+z*.12)+2.2*np.cos(z*.31-x*.14)+1.4*np.sin(x*.41)
    coastal_rim=22*np.exp(-((z+59-(x-34)*.1)/13)**2-((x-36)/53)**2)
    return 5+hills+folds+coastal_rim


def littoral_massifs(layout,branch):
    main=np.array(layout["route"])
    low=np.array(layout["cave_route"])
    ship=np.array(layout["boat_route"])
    quay=tidal_terrain("GullShingleFan",(-23,33),(33,21),fan_height,[branch[:6],main[1:]],ship)
    west=tidal_terrain("JointedHeadlandBeach",(-61,1),(55,48),west_apron,[main[1:10],branch[:6]],ship)
    east=tidal_terrain("DissectedObservatoryHead",(38,-78),(72,49),eastern_apron,[main[9:],low],ship)
    return [quay,west,east]


def format_layout(data):
    lines = ["{", f'  "title": "{data["title"]}",', '  "rocks": [']
    for i,rock in enumerate(data["rocks"]):
        lines.extend(["    {", f'      "name": "{rock["name"]}",', '      "rings": ['])
        for j,ring in enumerate(rock["rings"]):
            vertices = ", ".join(json.dumps(p,separators=(",",":")) for p in ring)
            lines.append("        ["+vertices+"]"+("," if j+1<len(rock["rings"]) else ""))
        lines.extend(["      ]","    }"+("," if i+1<len(data["rocks"]) else "")])
    lines.append("  ],")
    fields = [(key,value) for key,value in data.items() if key not in ("title","rocks")]
    for i,(key,value) in enumerate(fields):
        if isinstance(value,list) and value and isinstance(value[0],list):
            array = ",\n".join("    "+json.dumps(p,separators=(",",":")) for p in value)
            representation = "[\n"+array+"\n  ]"
        else:
            representation = json.dumps(value,separators=(",",":"))
        lines.append(f'  "{key}": '+representation+("," if i+1<len(fields) else ""))
    return "\n".join(lines+["}",""])


def main():
    data = json.loads(LAYOUT.read_text(encoding="utf-8"))
    branch = summit_route()
    edge = np.diff(branch,axis=0)
    run = np.linalg.norm(edge[:,[0,2]],axis=1)
    if not np.array_equal(branch[0],data["route"][1]) or np.any(run<=0):
        raise ValueError("The summit walk must join the harbour trail and have positive horizontal runs.")
    if np.any(abs(edge[:,1])>MAXIMUM_TRAIL_GRADE*run) or branch[-1,1]!=SUMMIT[1]:
        raise ValueError("The summit walk must reach the crown at a walkable grade.")
    data["rocks"] = authored_rocks(data,branch)
    data["summit_route"],data["tower"] = rounded(branch), list(LIGHTHOUSE_BASE)
    data["bridge_target"] = list(BRIDGE_FRAMING_TARGET)
    data["erosion_mesh"] = "res://prototypes/twin_review/erosion/window.glb"
    LAYOUT.write_text(format_layout(data),encoding="utf-8",newline="\n")


if __name__ == "__main__":
    main()
