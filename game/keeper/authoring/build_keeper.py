"""Bake the keeper at rest facing -Z, with a left side grip and right carry grip."""
from math import cos, dist, sin, tau
from keeper_mesh import (ROOT, KeeperFile, add, case, circle_loft, cord, cross, dot,
                         finish, mix, scale, soften, stitch, stud, sub, sweep, tailored_sweep, unit)

ART = ROOT / "game/keeper"
OIL = finish("58634b", .48)
YOKE = finish("445344", .46)
TRIM = finish("343f39", .47)
THREAD = finish("ac9873", .72)
TWILL = finish("3d5059", .78)
HIDE = finish("4e4138", .55)
PATCH = finish("665446", .56)
WELT = finish("816b56", .59)
RUBBER = finish("303b3a", .65)
BRASS = finish("b08b4e", .35, .72)
SKIN = finish("ad785b", .71)
PEACOAT = finish("273a3d", .75)
BODY = "Chest"
BONES = [("Pelvis",None,(0,.88,.12)), (BODY,"Pelvis",(0,1.06,.13)), ("Head",BODY,(0,1.48,.13))]

for side,s in (("L",-1),("R",1)):
    shoulder = (s*.19,1.395,.105)
    elbow = (-.302,1.122,-.072) if s < 0 else (.356,1.175,-.070)
    wrist = (-.302,1.256,-.333) if s < 0 else (.338,1.384,-.326)
    joints = [("Arm",BODY,shoulder),("Forearm","Arm"+side,elbow),
              ("ForearmTwist","Forearm"+side,mix(elbow,wrist,.45)),("Hand","ForearmTwist"+side,wrist),
              ("Thigh","Pelvis",(s*.105,.88,.116)),("Shin","Thigh"+side,(s*.115,.465,.084)),
              ("Boot","Shin"+side,(s*.118,.095,.104))]
    BONES.extend((name+side,parent,p) for name,parent,p in joints)

RIG = KeeperFile(BONES)
UNIFORM = RIG.parts["Uniform"][0]
PIVOTS = {name:p for name,_,p in BONES}


def torso():
    profile = [(.795,.198,.140,.112),(.804,.202,.141,.112),(.829,.201,.139,.111),
               (.91,.191,.133,.113),(.98,.173,.125,.115),(1.045,.166,.117,.121),
               (1.113,.173,.122,.128),(1.215,.192,.132,.137),(1.31,.201,.131,.141),
               (1.375,.216,.115,.139),(1.408,.197,.103,.138),(1.445,.107,.082,.14)]
    rows = [(0,y,z,w,d) for y,w,d,z in profile]
    def spine(p):
        t = max(0,min(1,(p[1]-.94)/.24))
        return {"Pelvis":1-t, BODY:t}
    circle_loft(UNIFORM,rows,OIL,spine,48,.88,.036)
    circle_loft(UNIFORM,[(0,y,.112,.203,d) for y,d in ((.795,.140),(.802,.143),(.809,.141))],
                YOKE,"Pelvis",48,.88,.025)
    circle_loft(UNIFORM,[(0,y,z,w+.006,d+.007) for _,y,z,w,d in rows[-4:]],YOKE,BODY,48,.88,.036)
    # Raised storm placket follows the changing front depth of the coat.
    path = [(.012,y,z-d-.006) for y,w,d,z in profile[1:]]
    sweep(UNIFORM,path,[(.018,.005)]*len(path),YOKE,spine,(1,0,0),16)
    for p in path[1::2]:
        stud(UNIFORM,add(p,(.003,0,-.004)),(.006,.006,.0028),BRASS,spine,12)
    for s in (-1,1):
        pocket(s,spine)
        lapel = [(s*.065,1.482,.077),(s*.091,1.457,.082),(s*.104,1.427,.068),
                 (s*.092,1.398,.045),(s*.068,1.388,.032),(s*.048,1.411,.042)]
        sweep(UNIFORM,lapel,[(.009,.004),(.016,.007),(.022,.007),(.019,.007),(.011,.005),(.003,.002)],
              TRIM,BODY,(0,0,1),16)
    circle_loft(UNIFORM,[(0,y,.147,w,d) for y,w,d in ((1.418,.107,.079),(1.447,.105,.076),
                (1.485,.091,.072),(1.492,.089,.071))],TRIM,BODY,40)


def pocket(s,spine):
    x,z = s*.103,-.008
    case(UNIFORM,(x,.93,z),(.104,.118,.031),.01,YOKE,spine)
    flap = [(x-.052,.971,z-.011),(x-.046,.969,z-.022),(x,.963,z-.025),(x+.046,.969,z-.022),(x+.052,.972,z-.010)]
    sweep(UNIFORM,flap,[(.016,.004)]*5,OIL,spine,(0,1,0))
    stud(UNIFORM,(x,.96,z-.029),(.006,.006,.002),BRASS,spine,12)
    for i in range(10):
        a = (x-.044+.009*i,.908,z-.017)
        cord(UNIFORM,[a,add(a,(.004,0,0))],.00065,THREAD,spine,6)


def leg(side,s):
    thigh,shin,boot = (n+side for n in ("Thigh","Shin","Boot"))
    def knee(p):
        t = max(0,min(1,(p[1]-.407)/.122))
        return {shin:1-t,thigh:t}
    sections = [(.226,.065,.068),(.263,.077,.074),(.296,.071,.07),(.34,.077,.078),
                (.397,.072,.075),(.432,.076,.084),(.451,.08,.089),(.478,.078,.09),
                (.51,.083,.093),(.58,.088,.095),(.68,.098,.103),(.80,.107,.115),(.888,.103,.11)]
    circle_loft(UNIFORM,[(s*.111,y,.106-.025*sin((y-.22)*4),w,d) for y,w,d in sections],
                TWILL,knee,32,.92,.065)
    sections = [(.015,.07,.141,-.002),(.024,.075,.145,-.003),(.047,.076,.143,-.002),
                (.059,.075,.141,0),(.076,.073,.137,.003),(.095,.07,.119,.015),
                (.112,.067,.103,.034),(.14,.059,.081,.060),(.17,.055,.061,.088),
                (.202,.058,.065,.094),(.244,.062,.069,.097),(.278,.068,.073,.097)]
    circle_loft(UNIFORM,[(s*.118,y,z,w,d) for y,w,d,z in sections],RUBBER,boot,36,.77,.018)
    circle_loft(UNIFORM,[(s*.118,y,z,w+.002,d+.002) for y,w,d,z in sections[:4]],PEACOAT,boot,36,.75)
    circle_loft(UNIFORM,[(s*.118,y,.097,w,d) for y,w,d in ((.265,.069,.074),(.269,.072,.076),
                (.278,.072,.077),(.284,.069,.075))],TRIM,boot,32,.85)
    for i in range(4):
        case(UNIFORM,(s*.118,.012,-.101+.053*i),(.128,.018,.029),.003,RUBBER,boot)


def sleeve(side):
    arm,fore,twist,hand = (name+side for name in ("Arm","Forearm","ForearmTwist","Hand"))
    a,b,c = (PIVOTS[name] for name in (arm,fore,hand))
    axis = sub(c,b)
    def elbow(p):
        flex = max(0,min(1,(b[2]+.053-p[2])/.106))
        along = dot(sub(p,b),axis)/dot(axis,axis)
        roll = max(0,min(1,(along-.15)/.65))
        return {arm:1-flex,fore:flex*(1-roll),twist:flex*roll}
    points = [mix(a,b,t) for t in (0,.12,.25,.48,.64,.78,.86,.94,1)]
    points.extend(mix(b,c,t) for t in (.10,.19,.28,.40,.53,.65,.72,.78,.85,.94,1))
    widths = [.059,.079,.083,.077,.072,.073,.068,.077,.073,.068,.071,.063,.066,.062,.053,.058,.052,.056,.052,.049]
    tailored_sweep(UNIFORM,points,[(r,r*.94) for r in widths],OIL,elbow,(1,0,0),36)
    raglan(arm,a,b)
    cuff = [mix(b,c,t) for t in (.78,.79,.83,.97,.99,1.0)]
    sweep(UNIFORM,cuff,[(r,r*.96) for r in (.053,.058,.056,.054,.055,.05)],YOKE,elbow,(1,0,0),32,True)
    strap = [mix(b,c,t) for t in (.87,.875,.91,.915)]
    sweep(UNIFORM,strap,[(r,r) for r in (.055,.056,.055,.054)],TRIM,elbow,(1,0,0),28)
    side_sign = 1 if side=="R" else -1
    stud(UNIFORM,add(strap[1],(side_sign*.025,.036,.027)),(.007,.005,.006),BRASS,twist)
    sleeve_seams(b,c,elbow,side_sign)


def raglan(arm,a,b):
    s = 1 if a[0]>0 else -1
    path = [(s*.116,1.392,.13),(s*.153,1.40,.126),a,mix(a,b,.12),mix(a,b,.27)]
    def shoulder(p):
        t = min(1,max(0,(s*p[0]-.137)/.062))
        return {BODY:1-t,arm:t}
    tailored_sweep(UNIFORM,path,[(.078,.048),(.094,.058),(.088,.066),(.082,.076),(.08,.077)],
                   YOKE,shoulder,(0,0,1),32)


def sleeve_seams(b,c,fore,side_sign):
    flat = unit(sub(c,b))
    w = unit(sub((1,0,0),scale(flat,flat[0])))
    n = unit(cross(flat,w))
    for t in (.801,.965):
        center = mix(b,c,t)
        edge = [add(center,add(scale(w,.057*cos(a*tau/40)),scale(n,.054*sin(a*tau/40)))) for a in range(41)]
        stitch(UNIFORM,edge,.0062,.00075,THREAD,fore)
    for t in (.13,.25,.66):
        seam = []
        for i in range(17):
            a = (i/16-.5)*2.3
            r = .064 if t < .3 else .056
            center = mix(b,c,t+.036*cos(2*a))
            seam.append(add(center,add(scale(w,side_sign*r*cos(a)),scale(n,r*.94*sin(a)))))
        sweep(UNIFORM,seam,[(.001+.0025*sin(i/16*tau*.5),.002) for i in range(17)],OIL,fore,flat,9)


def finger_bind_frames(path, pivots, axis):
    frames, stations = [], [0.]
    for a,b in zip(pivots,pivots[1:]):
        chord = sub(path[b],path[a])
        tangent = unit(chord)
        width = unit(sub(axis,scale(tangent,dot(axis,tangent))))
        frames.append((path[a],width,cross(tangent,width),tangent,stations[-1]))
        arc = [dist(path[i],path[i+1]) for i in range(a,b)]
        meters_per_arc = dist(path[a],path[b]) / sum(arc)
        for length in arc:
            stations.append(stations[-1] + meters_per_arc * length)
    return frames,stations


def finger_weights(z, joints, names):
    # Each entire cross-section has the same weights, including the piping on its outer edge.
    band = .007
    for i,station in enumerate(joints):
        if z < station - band:
            return {names[i]:1}
        if z <= station + band:
            t = max(0,min(1,(z-station+band)/(2*band)))
            t = t*t*(3-2*t)
            return {names[i]:1-t,names[i+1]:t}
    return {names[-1]:1}


def bind_finger_vertices(mesh, first_vertex, frames):
    for i in range(first_vertex,len(mesh.positions)):
        x,y,z = mesh.positions[i]
        p = (0,0,0)
        for joint,weight in zip(mesh.joints[i],mesh.weights[i]):
            if weight:
                origin,width,depth,along,start = frames[joint]
                offset = add(add(scale(width,x),scale(depth,y)),scale(along,z-start))
                p = add(p,scale(add(origin,offset),weight))
        mesh.positions[i] = p


def finger(hand,index,path,radii,axis):
    knuckle = f"Digit{index}{hand[-1]}"
    middle = f"Middle{index}{hand[-1]}"
    distal = f"Tip{index}{hand[-1]}"
    pad = f"Pad{index}{hand[-1]}"
    first,second = len(path)//3, 2*len(path)//3
    chain = ((knuckle,hand,path[0]),(middle,knuckle,path[first]),
             (distal,middle,path[second]),(pad,distal,path[-1]))
    for name,parent,p in chain:
        UNIFORM.ids[name] = len(BONES)
        BONES.append((name,parent,p))
    frames,stations = finger_bind_frames(path,(0,first,second,len(path)-1),axis)
    names = (hand,knuckle,middle,distal)
    joints = (0,stations[first],stations[second])
    def skin(p):
        return finger_weights(p[2],joints,names)
    # Cut and stitch the glove straight; the three bone frames bend it into the authored tool grip.
    start = len(UNIFORM.positions)
    straight = [(0,0,z) for z in stations]
    tailored_sweep(UNIFORM,straight,[(r,r*.87) for r in radii],HIDE,skin,(1,0,0),18)
    ridge = [(r*.95,0,z) for r,z in zip(radii,stations)]
    cord(UNIFORM,ridge[1:-1],.00115,WELT,skin,7,(1,0,0))
    stitch(UNIFORM,[add(p,(.0008,0,0)) for p in ridge[1:-1]],.0048,.00055,THREAD,skin)
    bind_frames = {UNIFORM.ids[name]:frame for name,frame in zip(names[1:],frames)}
    bind_frames[UNIFORM.ids[hand]] = frames[0]
    bind_finger_vertices(UNIFORM,start,bind_frames)


def right_glove():
    b = "HandR"
    path = [PIVOTS[b],(.329,1.392,-.347),(.319,1.401,-.365),(.308,1.413,-.391),
            (.295,1.419,-.418),(.286,1.416,-.436),(.283,1.408,-.445)]
    sizes = [(.035,.028),(.039,.031),(.043,.029),(.048,.026),(.048,.024),(.043,.021),(.036,.016)]
    tailored_sweep(UNIFORM,path,sizes,HIDE,b,(1,0,0),36)
    for i,length in enumerate((1.0,1.06,.98,.82)):
        x = .252+.0212*i
        z = -.431+.008*abs(i-1)
        pts = [(x,1.415,z),(x-.003,1.422,z-.013),(x-.004,1.419,z-.031*length),
               (x-.006,1.408,z-.045*length),(x-.007,1.393,z-.047*length),
               (x-.007,1.379,z-.041*length),(x-.006,1.373,z-.028*length),
               (x-.004,1.377,z-.016*length),(x-.003,1.381,z-.013*length)]
        k = 1-.055*abs(i-1)
        finger(b,i,pts,[r*k for r in (.012,.013,.012,.012,.011,.0105,.01,.008,.003)],(1,0,0))
    finger(b,4,[(.292,1.385,-.371),(.270,1.388,-.384),(.258,1.387,-.398),(.246,1.381,-.417),
           (.243,1.380,-.431),(.247,1.385,-.442),(.254,1.391,-.447)],
           [.021,.019,.016,.014,.013,.011,.005],(0,1,0))
    glove_seams(path,sizes,b,(1,0,0),-1)


def left_glove():
    b = "HandL"
    path = [PIVOTS[b],(-.308,1.269,-.351),(-.315,1.283,-.368),(-.319,1.299,-.386),
            (-.321,1.316,-.407),(-.317,1.326,-.428),(-.309,1.333,-.439)]
    sizes = [(.032,.029),(.036,.032),(.042,.032),(.046,.029),(.048,.025),(.043,.020),(.034,.015)]
    tailored_sweep(UNIFORM,path,sizes,HIDE,b,(0,1,0),36)
    for i,reach in enumerate((1,1.05,.96,.79)):
        y = 1.36-.0202*i
        # Start at the palm's knuckle ridge; the fingers need only span the rear of the radio.
        pts = [(-.315,y,-.435),(-.309,y+.002,-.444),(-.294,y+.004,-.450),
               (-.281,y+.005,-.453),(-.267,y+.006,-.454),(-.251,y+.005,-.453),
               (-.242,y+.004,-.451),(-.232,y+.002,-.447),(-.225,y,-.441),
               (-.223,y-.002,-.432)]
        pts = [(-.315+(x+.315)*reach,py,z) for x,py,z in pts]
        finger(b,i,pts,[.013,.013,.012,.011,.011,.0105,.0105,.0105,.009,.004],(0,1,0))
    finger(b,4,[(-.310,1.293,-.367),(-.315,1.313,-.373),(-.315,1.334,-.378),
           (-.309,1.352,-.379),(-.300,1.365,-.380),(-.285,1.372,-.380),(-.276,1.373,-.384)],
           [.022,.020,.017,.015,.013,.011,.006],(0,0,1))
    glove_seams(path,sizes,b,(0,1,0),-1)


def glove_seams(path,sizes,b,axis,face):
    def on_hide(i,a,bias):
        along = unit(sub(path[i+1],path[i-1]))
        width = unit(sub(axis,scale(along,dot(axis,along))))
        normal = scale(unit(cross(along,width)),face)
        w,d = sizes[i]
        return add(path[i],add(scale(width,(w+bias)*sin(a)),scale(normal,(d+bias)*cos(a))))
    for a in (-1.01,-.30,.30,1.01):
        line = [on_hide(i,a*(.73+i*.065),.0007) for i in range(1,6)]
        cord(UNIFORM,line,.00125,WELT,b,8,axis)
        stitch(UNIFORM,[on_hide(i,a*(.73+i*.065)+.065,.001) for i in range(1,6)],.0051,.00065,THREAD,b)
    for i in (1,4):
        path_on_hide = [on_hide(i,a*.06,.0013) for a in range(-17,18)]
        cord(UNIFORM,path_on_hide,.0011,PATCH,b,8)


def hood():
    m = RIG.parts["SouWester"][0]
    profile = [(1.451,.045,.056,.132),(1.475,.058,.068,.121),(1.494,.059,.080,.108),
               (1.511,.074,.084,.111),(1.543,.083,.090,.119),(1.57,.086,.096,.122),
               (1.60,.086,.102,.126),(1.632,.092,.102,.127),(1.667,.083,.093,.13),(1.69,.057,.07,.13)]
    circle_loft(m,[(0,y,z,w,d) for y,w,d,z in soften(soften(profile))],complexion,"Head",48,.89)
    facial_features(m)
    crown = [(1.625,.095,.108),(1.637,.101,.111),(1.659,.101,.111),(1.681,.093,.105),
             (1.702,.079,.094),(1.716,.058,.073),(1.725,.032,.047),(1.726,.013,.021)]
    circle_loft(m,[(0,y,.128,w,d) for y,w,d in crown],OIL,"Head",48,.96,.048)
    hat_brim(m)
    circle_loft(m,[(0,y,.128,.104,.113) for y in (1.640,1.648)],TRIM,"Head",48)
    for s in (-1,1):
        path = [(s*w*.71,y,.128-d*.71) for y,w,d in crown[1:-1]]
        cord(m,path,.0013,THREAD,"Head")


def complexion(p):
    x,y,z = p
    cheek = (min(1,abs(x)/.083))**1.7
    beard_line = 1.519+.045*cheek+.010*min(1,max(0,(z-.10)/.06))
    beard = min(1,max(0,(beard_line-y)/.007)) * min(1,max(0,(y-1.467)/.016))
    silver = .5+.5*sin(127*x+184*y+71*z)
    hair = mix(finish("514840",.74)[0],finish("887b69",.74)[0],.40*silver)
    return mix(SKIN[0],hair,beard),.72,0


def facial_features(m):
    hair,lip,eyes = finish("4a423c",.76),finish("936a56",.71),finish("9d9880",.49)
    for s in (-1,1):
        stud(m,(s*.084,1.559,.118),(.013,.024,.014),SKIN,"Head")
        stud(m,(s*.092,1.560,.115),(.006,.014,.009),lip,"Head")
        stud(m,(s*.040,1.589,.030),(.022,.010,.010),lip,"Head")
        stud(m,(s*.040,1.589,.024),(.016,.004,.008),eyes,"Head")
        stud(m,(s*.038,1.589,.017),(.005,.005,.003),PEACOAT,"Head")
        lid = [(s*.024,1.589,.025),(s*.034,1.593,.019),(s*.043,1.593,.018),(s*.055,1.589,.026)]
        cord(m,lid,.0028,SKIN,"Head",10,(0,1,0))
        brow = [(s*.019,1.599,.023),(s*.033,1.602,.024),(s*.048,1.602,.032),(s*.060,1.596,.042)]
        sweep(m,brow,[(.003,.003),(.004,.005),(.004,.004),(.0015,.002)],hair,"Head",(0,1,0))
        moustache = [(0,1.536,.025),(s*.011,1.537,.025),(s*.021,1.535,.029),(s*.031,1.529,.037)]
        sweep(m,moustache,[(.003,.003),(.004,.005),(.004,.003),(.001,.0015)],hair,"Head",(0,1,0))
    nose = [(0,1.601,.030),(0,1.585,.026),(0,1.565,.016),(0,1.554,.010),(0,1.550,.020)]
    sweep(m,nose,[(.008,.008),(.008,.008),(.011,.010),(.014,.010),(.010,.006)],SKIN,"Head",(1,0,0),24)
    cord(m,[(-.020,1.527,.030),(0,1.525,.024),(.019,1.528,.03)],.0026,lip,"Head")


def hat_brim(m):
    rings = []
    for frac,lip in ((0,0),(.52,-.002),(1,-.001),(1,.002),(.52,.003),(0,.004)):
        ring = []
        for i in range(64):
            a = tau*i/64
            back = (1+sin(a))*.5
            w = .096 + frac*(.034+.006*back)
            d = .105 + frac*(.035+.046*back)
            y = 1.631 + lip - frac*(.005+.062*back**1.7) + frac*.005*cos(3*a+.24)
            p = (w*cos(a),y,.129+d*sin(a))
            ring.append(m.point(p,YOKE,"Head",(a*.114,frac*.055),1))
        rings.append(ring)
    for i in range(len(rings)-1):
        for j in range(64):
            k=(j+1)%64
            normal = (cos(tau*j/64),0,sin(tau*j/64)) if i==2 else (0,-1 if i<2 else 1,0)
            m.quad(rings[i][j],rings[i][k],rings[i+1][k],rings[i+1][j],normal)


if __name__ == "__main__":
    torso()
    for side,s in (("L",-1),("R",1)):
        leg(side,s)
        sleeve(side)
    right_glove()
    left_glove()
    hood()
    RIG.write([{"name":"KeeperFinish"}], ART/"keeper.glb")
