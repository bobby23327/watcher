"""Sculpt the keeper's face in the head mesh and tailor the sou'wester around it."""
from math import cos, exp, pi, sin, sqrt, tau

from keeper_mesh import (add, at_height, cord, finish, mix, panel, shaped_loft,
                         smooth, stud, surface_row)
from keeper_oilskin import BINDING, BRASS, CAPE, wax

HEAD = "Head"
SKIN = finish("bd8766", .74)
CHEEK = finish("bd8163", .75)
STUBBLE = finish("685b4f", .79)
HAIR = finish("4d443c", .78)
LIP = finish("a3725d", .72)
SCLERA = finish("b6ac94", .50)
IRIS = finish("534a37", .45)
PUPIL = finish("36352c", .44)
HAT = finish("64694c", .48)
HAT_SEAM = finish("6e7254", .52)

# Horizontal landmarks from under the chin to the crown: height, width, face and occiput.
SKULL = (
    (1.451,.042,.092,.167), (1.464,.046,.067,.172), (1.473,.049,.037,.178),
    (1.479,.054,.026,.184), (1.489,.066,.025,.195), (1.504,.074,.031,.207),
    (1.521,.078,.037,.217), (1.542,.082,.042,.224), (1.557,.086,.043,.228),
    (1.579,.088,.044,.230), (1.597,.087,.040,.230), (1.612,.089,.035,.228),
    (1.633,.090,.037,.226), (1.651,.086,.046,.221), (1.674,.077,.063,.210),
    (1.690,.058,.082,.196), (1.702,.028,.108,.163),
)
# The nose grows directly out of the bridge and turns under at the septum.
NOSE = (
    (1.531,.000,.011), (1.537,.003,.012), (1.541,.017,.014),
    (1.546,.038,.014), (1.552,.041,.013), (1.559,.031,.011),
    (1.571,.023,.009), (1.585,.013,.009), (1.600,.006,.011), (1.611,.000,.014),
)
EYE_Y = 1.582
EYE_X = .035
EYE_HALF = .0158
FACE_ANGLES = tuple(tau*i/96 for i in range(96))
HAT_ANGLES = tuple(tau*i/56 for i in range(56))


def bell(x, width):
    return exp(-(x/width)**2)


def relief(x, y):
    x = abs(x)
    cheek = .014*bell(x-.052,.021)*bell(y-1.560,.017)
    muzzle = .010*bell(x,.037)*bell(y-1.519,.015)
    socket = .009*bell(x-EYE_X,.021)*bell(y-EYE_Y,.012)
    brow = .007*bell(x-.037,.025)*bell(y-1.598,.009)
    nose = 0
    if NOSE[0][0] <= y <= NOSE[-1][0]:
        height, width = at_height(NOSE,y)
        nose = height*bell(x,width) + .014*bell(x-.012,.006)*bell(y-1.546,.006)
    return socket - cheek - muzzle - brow - nose


def face_z(x, y, section=None):
    w, front, back = section or at_height(SKULL,y)
    curve = max(0, 1-(abs(x)/w)**2.36)**(1/2.36)
    return (front+back)/2 - (back-front)/2*curve + curve*relief(x,y)


def complexion(p):
    x, y, z = p
    cheek = bell(abs(x)-.053,.026)*bell(y-1.554,.025)
    color = mix(SKIN[0],CHEEK[0],cheek)
    jawline = 1.510 + .047*(min(1,abs(x)/.083)**1.6) + .012*smooth(.072,.14,z)
    beard = (1-smooth(jawline-.005,jawline+.005,y))*smooth(1.456,1.477,y)
    temple = smooth(.097,.128,z)*smooth(1.553,1.573,y)*(1-smooth(1.626,1.65,y))
    whisker = bell(abs(x)-.012,.014)*bell(y-1.529+.15*abs(x),.0032)
    grain = .56 + .12*sin(149*x+91*y)*cos(117*z-61*y)
    color = mix(color,STUBBLE[0], min(1,beard*grain+.38*whisker))
    return mix(color,HAIR[0],temple*.88), SKIN[1], 0


def build_cranium(mesh):
    heights = {y for y,*_ in SKULL} | {y for y,*_ in NOSE}
    heights.update((1.514,1.518,1.525,1.529,1.540,1.544,1.549,1.565,
                    1.574,1.582,1.587,1.591,1.602,1.606,1.619))
    rows = []
    for y in sorted(heights):
        section = at_height(SKULL,y)
        w, front, back = section
        row = []
        for a in FACE_ANGLES:
            x = w*sin(a)
            z = face_z(x,y,section) if cos(a) >= 0 else (front+back)/2-(back-front)/2*cos(a)
            row.append((x,y,z))
        rows.append(row)
    shaped_loft(mesh, rows, complexion, HEAD)


def eye_point(side, t, v):
    opening = max(0,1-t*t)
    x = side*(EYE_X + EYE_HALF*t)
    y = EYE_Y + .0011*t + opening*v*(.0047 if v > 0 else .0034)
    return x, y, face_z(x,y)-.0017-.0030*opening*max(0,1-.63*v*v)


def eye_color(p):
    x, y, _ = p
    radius = sqrt((abs(x)-EYE_X)**2 + (y-EYE_Y-.0005)**2)
    iris = mix(IRIS[0],SCLERA[0],smooth(.0044,.0053,radius))
    return mix(PUPIL[0],iris,smooth(.0018,.0028,radius)), .46, 0


def eyelids(mesh, side, samples):
    for direction in (-1,1):
        rows = []
        for fraction in (0,.32,1):
            row = []
            for t in samples:
                x,y,z = eye_point(side,t,direction)
                y += direction*fraction*(.001+.004*(1-t*t))
                depth = (1-fraction)*z + fraction*(face_z(x,y)+.0003)
                row.append((x,y,depth-.0015*sin(pi*fraction)*(1-t*t)))
            rows.append(row)
        panel(mesh, rows, SKIN if direction > 0 else CHEEK, HEAD, (0,0,-1))
    edge = [eye_point(side,t,1) for t in samples[1:-1]]
    cord(mesh, edge, .00070, HAIR, HEAD, 6, (0,1,0))


def eyebrow(mesh, side):
    rows = []
    for v in (-1,0,1):
        row = []
        for i in range(15):
            t = i/14
            x = side*(.016+.046*t)
            ridge = 1.596 + .0045*sin(pi*t) + .0008*t
            width = .001 + .0028*(1-t)*smooth(0,.14,t)
            y = ridge + v*width
            row.append((x,y,face_z(x,y)-.0019-.0012*(1-v*v)))
        rows.append(row)
    panel(mesh, rows, HAIR, HEAD, (0,0,-1))


def lips(mesh):
    rows = []
    for v in (-1,-.42,0,.38,1):
        row = []
        for i in range(25):
            t = (i-12)/12
            x, arch = .025*t, 1-t*t
            crease = 1.515 + .0008*t*t - .0007*bell(t,.26)
            y = crease + v*arch*(.0036 + .002*bell(abs(t)-.30,.20))
            z = face_z(x,y) - arch*(.0007 + .0026*sin(abs(v)*pi))
            row.append((x,y,z))
        rows.append(row)
    panel(mesh, rows, LIP, HEAD, (0,0,-1))
    cord(mesh, [add(p,(0,0,-.0008)) for p in rows[2][1:-1]], .00075, HAIR, HEAD, 6, (0,1,0))


def ear(mesh, side):
    rows = []
    for radius, depth in ((1,.079),(.93,.090),(.77,.094),(.62,.091),(.43,.085),(.15,.087)):
        row = []
        for i in range(32):
            a = tau*i/32
            y = 1.564+.021*radius*cos(a)
            z = .126+radius*(.0125*sin(a)+.0038*cos(a))
            row.append((side*(depth+.002*cos(a)),y,z))
        rows.append(row)
    rings = [surface_row(mesh, row, SKIN if i < 4 else LIP, HEAD, .025-i*.003)
             for i,row in enumerate(rows)]
    for outer, inner in zip(rings,rings[1:]):
        for i in range(32):
            k = (i+1)%32
            mesh.quad(outer[i],outer[k],inner[k],inner[i],(side,0,0))
    stud(mesh,(side*.087,1.563,.124),(.0025,.004,.003),LIP,HEAD,12)


def build_face(mesh):
    build_cranium(mesh)
    lips(mesh)
    samples = [(i-14)/14 for i in range(29)]
    for side in (-1,1):
        rows = [[eye_point(side,t,v/4) for t in samples] for v in range(-4,5)]
        panel(mesh,rows,eye_color,HEAD,(0,0,-1))
        eyelids(mesh,side,samples)
        eyebrow(mesh,side)
        ear(mesh,side)
        x, y = side*.012, 1.544
        stud(mesh,(x,y,face_z(x,y)-.0006),(.0033,.0016,.0016),STUBBLE,HEAD,12)


CROWN = ((1.625,.098,.107), (1.640,.100,.110), (1.658,.096,.107),
         (1.682,.089,.102), (1.703,.077,.092), (1.718,.058,.073),
         (1.725,.035,.049), (1.728,.012,.024))


def crown_point(a, section):
    y,w,d = section
    gather = smooth(1.64,1.70,y)*(.030*cos(6*a+.30)+.014*sin(3*a))
    return w*(1+gather)*sin(a), y+.0018*sin(2*a)*smooth(1.65,1.70,y), .126-d*(1+gather)*cos(a)


def brim_point(a, reach, offset):
    back = (1-cos(a))/2
    w, d = .097+reach*(.034+.008*back), .107+reach*(.038+.041*back)
    y = 1.636 - reach*(.013 + .058*back**1.25) + reach**2*.004*cos(3*a+.4)
    return w*sin(a), y+offset, .127-d*cos(a)


def build_hat(mesh):
    shaped_loft(mesh, [[crown_point(a,s) for a in HAT_ANGLES] for s in CROWN], wax(HAT), HEAD)
    sections = ((0,0),(.53,-.002),(1,-.002),(1,.001),(.96,.002),(.50,.002),(0,.003))
    rings = [surface_row(mesh,[brim_point(a,t,dy) for a in HAT_ANGLES],
                         BINDING if i < 4 else wax(HAT),HEAD,.059*t) for i,(t,dy) in enumerate(sections)]
    for i,(inside,outside) in enumerate(zip(rings,rings[1:])):
        for j,a in enumerate(HAT_ANGLES):
            k = (j+1)%len(HAT_ANGLES)
            normal = (sin(a),0,-cos(a)) if i == 2 else (0,-1 if i < 2 else 1,0)
            mesh.quad(inside[j],inside[k],outside[k],outside[j],normal)
    band = [(y,w,d) for y,w,d in ((1.632,.100,.110),(1.634,.102,.112),(1.646,.101,.112),(1.648,.099,.110))]
    shaped_loft(mesh, [[crown_point(a,s) for a in HAT_ANGLES] for s in band], CAPE, HEAD)
    for a in (.25*pi,.75*pi,1.25*pi,1.75*pi):
        cord(mesh,[crown_point(a,s) for s in CROWN[2:]], .0011,HAT_SEAM,HEAD)
    for side in (-1,1):
        stud(mesh,(side*.095,1.641,.087),(.003,.0045,.0045),BRASS,HEAD,12)


def build_portrait(mesh):
    build_face(mesh)
    build_hat(mesh)
