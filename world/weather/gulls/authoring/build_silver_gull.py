"""Build the adult silver gull in glTF metres, +Z toward the bill, +Y up."""
from bisect import bisect_right
from functools import partial
from math import atan2, cos, exp, pi, sin, sqrt, tau
from pathlib import Path
from gull_mesh import Glb, Mesh, add, cross, dot, mix, pigment, scale, smooth, sub, unit

SNOW, CREAM, SHADE = map(pigment, ("f6f4ea","e7e5d7","c8ced0"))
SLATE, PEARL, PALE = map(pigment, ("7d8b9a","a6b1bc","c7cdd0"))
INK, SMOKE = map(pigment, ("222a35","45505c"))
PINK, ROSE, TALON = map(pigment, ("c89687","af786b","796655"))
GOLD, BILL_EDGE = map(pigment, ("efbf47","c99b41"))
RIGHT, LEFT = (1,"R"), (-1,"L")
BONES = [("Body",None,(0,0,0)), ("Neck","Body",(0,.055,.12)),
         ("Head","Neck",(0,.09,.21)), ("Tail","Body",(0,.03,-.16))]
LIMBS = [("UpperWing","Body",(.057,.05,.04)), ("ForeWing","UpperWing",(.27,.075,-.005)),
         ("HandWing","ForeWing",(.48,.11,.08)), ("Thigh","Body",(.047,-.01,-.02)),
         ("Shin","Thigh",(.05,-.102,-.045)), ("Foot","Shin",(.05,-.195,.005)),
         ("Toes","Foot",(.05,-.20,.022))]
for sign, side in (RIGHT, LEFT):
    for joint, parent, (x,y,z) in LIMBS:
        BONES.append((f"{joint}_{side}",parent if parent=="Body" else f"{parent}_{side}",(x*sign,y,z)))
BONES.append(("Jaw", "Head", (0, .068, .243)))
M = Mesh(BONES)


def blend(first, second, t):
    return {first:1-t,second:t}


def body_skin(x,y,z):
    if z > .08:
        neck = smooth(.075,.156,z)
        head = smooth(.140,.218,z)
        return {"Body":1-neck,"Neck":neck*(1-head),"Head":neck*head}
    hip = 0.55 * exp(-((abs(x)-.047)/.039)**2-((z+.02)/.048)**2) * (1-smooth(-.05,-.002,y))
    return blend("Body","Thigh_"+("R" if x>0 else "L"),hip)


def wing_skin(x,side):
    s,f,h = (f"{n}_{side}" for n in ("UpperWing","ForeWing","HandWing"))
    if x < .095: return blend("Body",s,smooth(.029,.091,x))
    if x < .38: return blend(s,f,smooth(.225,.317,x))
    return blend(f,h,smooth(.445,.521,x))


def subdivide(spec, count):
    result = []
    for i in range(len(spec)-1):
        prev, a = spec[max(0,i-1)],spec[i]
        b, following = spec[i+1],spec[min(len(spec)-1,i+2)]
        for j in range(count):
            t=j/count
            h=b[0]-a[0]
            row = [a[0]+t*h]
            for k in range(1,len(a)):
                da=(b[k]-prev[k])/(b[0]-prev[0])
                db=(following[k]-a[k])/(following[0]-a[0])
                row.append((2*t**3-3*t*t+1)*a[k]+(t**3-2*t*t+t)*da*h+
                           (-2*t**3+3*t*t)*b[k]+(t**3-t*t)*db*h)
            result.append(row)
    return result+[spec[-1]]


# z, vertical centre, half breadth, half depth. Rings continue from tail to forehead.
BODY = [(-.265,.032,.003,.004),(-.224,.032,.032,.033),(-.164,.026,.062,.051),
        (-.103,.021,.078,.066),(-.052,.014,.085,.073),(.010,.017,.088,.082),
        (.075,.026,.082,.087),(.111,.039,.072,.079),(.146,.060,.062,.066),
        (.179,.085,.058,.062),(.210,.096,.061,.068),(.239,.096,.059,.061),
        (.262,.089,.048,.047),(.284,.077,.027,.025),(.293,.076,.011,.012)]


def torso_vertex(section,angle):
    z,y,w,h = section
    x, raised = w*cos(angle),sin(angle)
    p = (x,y+h*raised,z)
    saddle = smooth(0.02,.68,raised) * (1-smooth(.052,.139,z))
    base = mix(SHADE,SNOW,smooth(-1.0,.20,raised)*.68+.30)
    color = mix(base,PEARL,saddle)
    return M.vertex(p,color,body_skin(*p))


def aperture(row, opening, lo, hi):
    start,end = opening
    indices = [(lo,k) for k in range(start,end)] + [(j,end) for j in range(lo,hi)]
    indices += [(hi,k) for k in range(end,start,-1)] + [(j,start) for j in range(hi,lo,-1)]
    return [row[j][k] for j,k in indices]


def torso(sections, slices, build_leg):
    openings = {"R": (8*slices//10, 9*slices//10), "L": (6*slices//10, 7*slices//10)}
    loops=[[torso_vertex(section,tau*i/slices) for i in range(slices)] for section in sections]
    lo = min(range(len(sections)), key=lambda i:abs(sections[i][0]+.052))
    hi = min(range(len(sections)), key=lambda i:abs(sections[i][0]-.010))
    for j in range(len(loops)-1):
        for i in range(slices):
            if lo<=j<hi and any(start<=i<end for start,end in openings.values()): continue
            n=(i+1)%slices
            angle=tau*(i+.5)/slices
            M.quad(loops[j][i],loops[j][n],loops[j+1][n],loops[j+1][i],(cos(angle),sin(angle),0))
    for sign,side in (RIGHT,LEFT):
        build_leg(aperture(loops,openings[side],lo,hi),sign,side)
    for row,out in ((loops[0],(0,0,-1)),(loops[-1],(0,0,1))):
        for i in range(1,len(row)-1): M.tri(row[0],row[i],row[i+1],out)


# Areas where leg skin gives way to feather and the broadening of the sole are modelled in one tube.
LEG = [(-.059,.048,-.022,.019,.026),(-.073,.050,-.026,.016,.021),
       (-.085,.050,-.034,.012,.015),(-.093,.050,-.041,.008,.010),
       (-.102,.050,-.045,.0086,.0095),(-.112,.050,-.041,.0066,.0074),
       (-.147,.050,-.023,.0061,.0066),(-.176,.050,-.005,.0067,.0072),
       (-.190,.050,.002,.009,.011),(-.199,.050,.007,.013,.016),
       (-.207,.050,.011,.014,.017),(-.213,.050,.012,.010,.011)]


def leg_skin(y,side):
    thigh,shin,foot = (f"{n}_{side}" for n in ("Thigh","Shin","Foot"))
    if y>-.082: return blend("Body",thigh,smooth(.042,.077,-y))
    if y>-.15: return blend(thigh,shin,smooth(.083,.120,-y))
    return blend(shin,foot,smooth(.173,.202,-y))


def leg(boundary,sign,side,sections,build_foot):
    center = tuple(sum(M.positions[i][k] for i in boundary)/len(boundary) for k in range(3))
    angles = [atan2(M.positions[i][2]-center[2],M.positions[i][0]-center[0]) for i in boundary]
    for y,x,z,rx,rz in sections:
        def make(a):
            p=(sign*x+rx*cos(a),y,z+rz*sin(a))
            base=mix(PINK,ROSE,smooth(.0,1.0,(cos(a)+1)/2)*.5)
            color=mix(CREAM,base,smooth(.081,.098,-y))
            return M.vertex(p,color,leg_skin(y,side))
        ring=[make(a) for a in angles]
        M.bridge(boundary,ring)
        boundary=ring
    for i in range(1,len(ring)-1): M.tri(ring[0],ring[i],ring[i+1],(0,-1,0))
    build_foot(sign,side)


def tube(points,radii,colors,skin,slices=9):
    rings=[]
    for j,(p,r) in enumerate(zip(points,radii)):
        along=unit(sub(points[min(len(points)-1,j+1)],points[max(0,j-1)]))
        side=unit(cross(along,(0,1,0) if abs(along[1])<.93 else (0,0,1)))
        up=unit(cross(side,along))
        ring=[M.vertex(add(p,add(scale(side,r*cos(k*tau/slices)),scale(up,r*sin(k*tau/slices)))),
                       colors[j],skin(p)) for k in range(slices)]
        if rings: M.bridge(rings[-1],ring)
        rings.append(ring)
    for row,out in ((rings[0],sub(points[0],points[1])),(rings[-1],sub(points[-1],points[-2]))):
        for i in range(1,len(row)-1): M.tri(row[0],row[i],row[i+1],out)


def foot_skin(p, side):
    return blend("Foot_"+side,"Toes_"+side,smooth(.014,.038,p[2]))


def foot(sign,side):
    skin = partial(foot_skin, side=side)
    paths=[]
    for digit,reach in ((-1,.053),(0,.072),(1,.058)):
        path=[(sign*.050+digit*x,y,z) for x,y,z in [
            (.004,-.202,.013),(.013,-.204,.031),(.024,-.207,.044),(.032,-.209,reach),(.035,-.212,reach+.009)]]
        tube(path,[.0062,.0051,.0048,.0032,.0009],[PINK,PINK,ROSE,TALON,TALON],skin)
        paths.append(path)
    for i in range(2):
        prev=[]
        for j,edge in enumerate((.0,.29,.62,.84)):
            a=mix(paths[i][0],paths[i][3],edge)
            b=mix(paths[i+1][0],paths[i+1][3],edge)
            sag=.003+j*.0008
            pts=[a,add(mix(a,b,.5),(0,-.001,-sag)),b]
            row=[M.vertex(p,mix(ROSE,PINK,(1-j*.14)*.64),skin(p)) for p in pts]
            if prev:
                for k in range(2): M.quad(prev[k],prev[k+1],row[k+1],row[k],(0,1,0))
            prev=row
    toe=[(sign*.050,-.201,.004),(sign*.055,-.202,-.008),(sign*.058,-.209,-.018)]
    tube(toe,[.005,.004,.0015],[PINK,ROSE,TALON],skin)


def distant_foot(sign, side):
    outline = [(-.010,-.205,.008),(-.034,-.212,.061),(0,-.214,.080),
               (.034,-.212,.067),(.010,-.205,.008),(.008,-.209,-.018)]
    center = (sign*.050,-.210,.035)
    middle = M.vertex(center, PINK, foot_skin(center, side))
    rim = []
    for x,y,z in outline:
        p = (sign*(.050+x), y, z)
        rim.append(M.vertex(p, ROSE, foot_skin(p, side)))
    for i in range(len(rim)):
        M.tri(middle,rim[i],rim[(i+1)%len(rim)],(0,1,0))


def oval(center,radii,color,joint):
    rings=[]
    for j in range(11):
        lat=pi*(.001+.998*j/10)-pi/2
        row=[]
        for k in range(20):
            angle=tau*k/20
            arc=(cos(lat)*cos(angle),sin(lat),cos(lat)*sin(angle))
            p=add(center,tuple(a*r for a,r in zip(arc,radii)))
            row.append(M.vertex(p,color,{joint:1}))
        if rings:
            for k in range(20):
                n=(k+1)%20
                outward=sub(M.positions[row[k]],center)
                M.quad(rings[-1][k],rings[-1][n],row[n],row[k],outward)
        rings.append(row)


BILL = [(.261,.075,.031,.026,.020),(.286,.074,.030,.023,.016),(.31,.073,.025,.019,.014),
        (.334,.071,.021,.018,.017),(.350,.069,.016,.019,.016),(.365,.063,.010,.016,.010),
        (.375,.054,.001,.002,.002)]


def bill(sections, angles):
    mandible(sections, angles, 1, "Head")
    mandible(sections, angles, -1, "Jaw")


def mandible(sections, angles, facing, bone):
    inside = pigment("694535")
    skin = {bone: 1}
    previous_arc, previous_lip = [], []
    for z, y, width, above, below in sections:
        gap = facing * .00018
        depth = above if facing > 0 else below
        arc = []
        for angle in angles:
            rise = sin(angle)
            p = (width*cos(angle), y + facing*depth*rise + gap*(1-rise), z)
            arc.append(M.vertex(p, beak_color(z, facing*rise), skin))
        # A separate inner surface keeps the cutting edge sharp when the jaw opens.
        lip = [M.vertex(M.positions[i], inside, skin) for i in (arc[0], arc[-1])]
        if previous_arc:
            join_mandible(previous_arc, arc, (0, y, z))
            M.quad(*previous_lip, *reversed(lip), (0, -facing, 0))
        previous_arc, previous_lip = arc, lip
    for i in range(1, len(arc)-1):
        M.tri(arc[0], arc[i], arc[i+1], (0, 0, 1))


def join_mandible(previous, current, center):
    for i in range(len(current)-1):
        a, b = current[i:i+2]
        outward = sub(mix(M.positions[a], M.positions[b], .5), center)
        M.quad(previous[i], previous[i+1], b, a, outward)


def beak_color(z, rise):
    color = mix(BILL_EDGE, GOLD, .59 + .36*rise)
    mask = smooth(.316,.337,z) * (1-smooth(.344,.356,z)) * smooth(.10,.60,-rise)
    color = mix(color, pigment("b94c32"), mask)
    crease = (1-smooth(.006,.04,abs(rise))) * smooth(.267,.287,z) * (1-smooth(.352,.370,z))
    return mix(color, pigment("81623c"), crease*.88)


def eye(sign, slices=40, ring_indices=range(10)):
    prev=[]
    profile=subdivide(BODY,3)
    rings=[(1.0,"d7c8a5"),(.93,"af9678"),(.86,"675843"),(.81,"a29871"),
           (.74,"ddc794"),(.55,"b8a67d"),(.49,"36312d"),(.42,"1e2021"),(.12,"23262a"),(.002,"26272b")]
    for index in ring_indices:
        r,tint = rings[index]
        row=[]
        for k in range(slices):
            a=tau*k/slices
            z=.224+.0103*r*cos(a)
            y=.113+.0088*r*sin(a)+.0008*r*cos(a)
            _,axis,w,h=cross_section(profile,z)
            x=w*sqrt(max(0,1-((y-axis)/h)**2))
            p=(sign*(x+.00032+.00165*(1-r*r)),y,z)
            highlight=exp(-((r*cos(a)-.32)/.15)**2-((r*sin(a)-.37)/.18)**2)
            col=mix(pigment(tint),SNOW,highlight*.88)
            row.append(M.vertex(p,col,body_skin(*p)))
        if prev:
            for k in range(len(row)):
                n=(k+1)%len(row)
                M.quad(prev[k],prev[n],row[n],row[k],(sign,0,0))
        prev=row


def face():
    angles = sorted([pi*i/16 for i in range(17)] + [.032, pi-.032])
    bill(subdivide(BILL, 3), angles)
    for sign,_ in (RIGHT,LEFT):
        eye(sign)
        oval((sign*.0255,.0804,.302),(.0016,.0013,.0063),pigment("947544"),"Head")


# The carpal bend drives both the outline and the cambered cross-sections of the wing.
WING=[(.021,.041,.103,-.164),(.084,.049,.112,-.210),(.157,.058,.108,-.215),
      (.256,.073,.109,-.213),(.357,.089,.139,-.207),(.466,.104,.144,-.202),
      (.552,.103,.120,-.214),(.630,.089,.078,-.219),(.713,.074,.010,-.216),
      (.776,.053,-.053,-.218),(.830,.042,-.108,-.213),(.904,.029,-.166,-.212),
      (.950,.020,-.193,-.201)]
AIRFOIL=[(.0,.0),(.025,.52),(.11,.86),(.28,1.),(.49,.82),(.71,.52),(.92,.19),
         (1.,.03),(.84,-.11),(.55,-.21),(.29,-.30),(.092,-.29),(.024,-.19)]


def wing_surface(sign, side, sections, airfoil):
    prev=[]
    for x,y,lead,aft in sections:
        row=[]
        for chord,camber in airfoil:
            depth=(.061-.041*smooth(.06,.75,x))
            p=(x*sign,y+depth*camber,lead+(aft-lead)*chord)
            dorsal=mix(SLATE,PEARL,.36+.32*smooth(.08,.53,x)+.15*chord)
            base=mix(PALE,CREAM,.48+.30*chord) if camber < 0 else dorsal
            base=mix(base,INK,.92*smooth(.63,.86,x))
            base=mix(base,SNOW,smooth(.78,.98,chord)*(.95-.82*smooth(.52,.82,x)))
            row.append(M.vertex(p,base,wing_skin(x,side)))
        if prev: M.bridge(prev,row)
        prev=row


def feather_pigment(colors, span, length, vane, mirror, layered):
    base = mix(colors[0], colors[1], .30 * length + .25 * (vane + 1))
    if mirror:
        base = mix(base, SNOW, smooth(.73, .83, length) * (1 - smooth(.87, .92, length)))
    base = mix(base, colors[2], smooth(.90, .976, length) * .92)
    margin = smooth(.70, 1, abs(vane)) * .16
    rachis = (1 - smooth(0, .071, abs(vane))) * smooth(0, .20, length) * (1 - smooth(.82, 1, length))
    base = mix(base, colors[2], margin)
    base = mix(base, mix(colors[1], PALE, .50), .35 * rachis)
    if layered:
        mantle = mix(SLATE, PEARL, .43 + .29 * smooth(.08, .53, span))
        mantle = mix(mantle, INK, .92 * smooth(.63, .86, span))
        base = mix(mantle, base, smooth(.04, .39, length))
    return base


def feather(root,tip,bow,width,colors,skin,mirror=False,layer=None,pointed=False,
            length_samples=(0,.19,.40,.58,.73,.84,.91,.967,1),
            vane_samples=(-1.,-.74,-.30,-.063,0,.058,.34,.73,1.)):
    direction=unit(sub(tip,root))
    across=unit(cross(direction,(0,1,0)))
    prev=[]
    for t in length_samples:
        center=add(mix(root,tip,t),scale(bow,4*t*(1-t)))
        end_width=(1-smooth(.76,1,t)) if pointed else 1-.18*smooth(.80,1,t)
        radius=width*(.10+.90*smooth(0,.34,t))*max(.015,end_width)
        row=[]
        for v in vane_samples:
            p=add(center,scale(across,radius*v))
            if not pointed:
                p=add(p,scale(direction,-width*.72*v*v*smooth(.76,1,t)))
            if layer is not None:
                p=(p[0],dorsal_surface(abs(p[0]),p[2])+layer*smooth(0,.34,t),p[2])
            p=add(p,(0,width*.13*(1-v*v),0))
            c = feather_pigment(colors, abs(p[0]), t, v, mirror, layer is not None)
            row.append(M.vertex(p,c,skin(p)))
        if prev:
            for k in range(len(row)-1):
                M.quad(prev[k],prev[k+1],row[k+1],row[k],(0,1,0))
        prev=row


def remap_x(coords,sign):
    x,y,z=coords
    return x*sign,y,z


def flight_feathers(sign,side,build_feather=feather):
    skin=lambda p:wing_skin(abs(p[0]),side)
    # The white secondary trailing band meets the dark hand gradually, as on an adult gull.
    for i in range(11):
        t=i/10
        x=.083+.389*t
        y=.055+.044*t
        root=(x,y,-.018+.032*t)
        tip=(x+.055+.054*t,y-.014-.012*t,-.221+.017*t)
        build_feather(remap_x(root,sign),remap_x(tip,sign),(sign*.009,.006,0),.036,
                      (SLATE,PEARL,SNOW),skin,layer=.0015+i*.00017)
    for i in range(10):
        t=i/9
        root=(.406+.249*t,.098-.012*t,-.013+.026*t)
        tip=(.560+.399*t,.080-.061*t,-.224+.026*t-.009*sin(pi*t))
        start=mix(PEARL,INK,smooth(.03,.67,t))
        end=mix(PALE,SMOKE,smooth(.03,.67,t))
        build_feather(remap_x(root,sign),remap_x(tip,sign),(sign*.014,.005,-.012),.032-.009*t,
                      (start,end,mix(SNOW,PALE,.4*t)),skin,mirror=i in (8,9),layer=.0016+i*.00023,pointed=True)


def coverts(sign,side):
    skin=lambda p:wing_skin(abs(p[0]),side)
    for i in range(14):
        t=i/13
        x=.075+.62*t
        sec=cross_section(WING,x)
        _,y,lead,aft=sec
        depth=.061-.041*smooth(.06,.75,x)
        root=(x,y+depth*.95,lead*.73+aft*.27)
        tip=(x+.043+t*.048,y+depth*.17,-.143-.019*t)
        shade=mix(SLATE,SMOKE,.67*smooth(.76,1,t))
        feather(remap_x(root,sign),remap_x(tip,sign),(sign*.002,.002,.003),.025,
                (shade,mix(shade,PEARL,.51),mix(shade,PALE,.58)),skin,layer=.0062+i*.00015)


def tail(build_feather=feather):
    for i in range(-5,6):
        t=abs(i)/5
        root=(i*.005,.027-.003*t,-.155)
        tip=(i*.019,.017-.009*t,-.367+.041*t**1.5)
        skin=lambda p:blend("Body","Tail",smooth(.148,.209,-p[2]))
        build_feather(root,tip,(i*.0006,.004,0),.0175,(SHADE,CREAM,SNOW),skin)


def cross_section(points, x):
    row = min(len(points)-2,max(0,bisect_right([p[0] for p in points],x)-1))
    a,b=points[row:row+2]
    t=max(0,min(1,(x-a[0])/(b[0]-a[0])))
    return mix(a,b,t)


def dorsal_surface(x,z):
    _,ridge,lead,aft=cross_section(WING,x)
    chord=(lead-z)/max(.013,lead-aft)
    _,camber=cross_section(AIRFOIL[:8],chord)
    depth=(.061-.041*smooth(.06,.75,x))
    return ridge + camber * depth - max(0,chord-1)*.005


def folded_wing(p,sign):
    x,y,z=p
    span=abs(x)
    _,ridge,lead,aft=cross_section(WING,span)
    chord=max(-.15,min(1.05,(z-aft)/max(.025,lead-aft)))
    t=max(0,(span-.032)/(.96-.032))
    tailward=.120-.535*t+.19*(z-lead)
    half_depth=.071*(.64+.36*sin(pi*t))*(1-.94*smooth(.49,1.0,t))
    level=.039+.012*sin(pi*t)+(2*chord-1)*half_depth - .016*smooth(.64,1,t)
    level += (.005 if sign<0 else 0)*smooth(.65,1,t)
    _,axis_y,half_w,half_h=cross_section(BODY,tailward)
    flank=half_w*sqrt(max(0,1-((level-axis_y)/half_h)**2))
    trailing=.050*(1-.56*t)
    thick=(y-ridge)*.31 + .006*sin(pi*chord)
    breadth=max(trailing,flank+.0015)+thick
    breadth -= (.046 if sign<0 else .034)*smooth(.68,.995,t)
    folded=(sign*breadth,level,tailward-(.006 if sign<0 else 0)*smooth(.65,1,t))
    return mix(p,folded,smooth(.024,.087,span))


def build_wings(build_wing):
    for sign,side in (RIGHT,LEFT):
        start=len(M.positions)
        build_wing(sign,side)
        for i in range(start,len(M.positions)):
            M.folded[i]=folded_wing(M.positions[i],sign)


def full_wing(sign, side):
    wing_surface(sign,side,subdivide(WING,2),AIRFOIL)
    flight_feathers(sign,side)
    coverts(sign,side)


def distant_feather(*args, mirror=False, **kwargs):
    # Keep samples on both sides of the white primary mirror.
    lengths = (0,.73,.84,.91,1) if mirror else (0,1)
    feather(*args, **kwargs, mirror=mirror, length_samples=lengths, vane_samples=(-1.,1.))


def distant_wing(sign, side):
    sections = [WING[i] for i in (0,1,3,4,5,7,9,11,12)]
    airfoil = [AIRFOIL[i] for i in (0,2,4,6,7,10)]
    wing_surface(sign,side,sections,airfoil)
    flight_feathers(sign,side,distant_feather)


def write(name):
    target=Path(__file__).resolve().parents[1]/"art"/name
    Glb().write(M,target)
    print(f"{target.name}: {len(M.positions)} vertices, {len(M.indices)//3} triangles, {len(BONES)} bones")


def build():
    global M
    M = Mesh(BONES)
    torso(subdivide(BODY,3),40,partial(leg, sections=LEG, build_foot=foot))
    face()
    tail()
    build_wings(full_wing)
    write("silver_gull.glb")

    M = Mesh(BONES)
    body_sections = [BODY[i] for i in (0,1,2,3,4,5,6,7,8,9,10,12,14)]
    leg_sections = [LEG[i] for i in (0,2,4,6,8,11)]
    torso(body_sections,10,partial(leg, sections=leg_sections, build_foot=distant_foot))
    bill([BILL[i] for i in (0,3,6)],(0,pi/2,pi))
    for sign,_ in (RIGHT,LEFT):
        eye(sign,6,(0,9))
    tail(partial(feather, length_samples=(0,.65,1), vane_samples=(-1.,0.,1.)))
    build_wings(distant_wing)
    write("silver_gull_distant.glb")


if __name__=="__main__":
    build()

