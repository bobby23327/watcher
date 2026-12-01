"""Cut the raincoat, shoulder cape and articulated sleeves around the keeper's rig."""
from math import asin, copysign, cos, dist, sin, tau

from keeper_mesh import (add, at_height, circle_loft, cord, cross, dot, finish, mix, panel,
                         scale, shaped_loft, smooth, stitch, stud, sub, surface_row, unit)

OIL = finish("797651", .49)
CAPE = finish("4f5949", .47)
BINDING = finish("414b40", .51)
THREAD = finish("998966", .73)
BRASS = finish("a98b52", .39, .67)
KNIT = finish("4e443a", .84)

# Height, half width, centre, front and back depths. The back clears the seat at the hem.
COAT = (
    (.807, .208, .114, .142, .155), (.817, .210, .114, .143, .155),
    (.880, .204, .115, .141, .152), (.975, .192, .115, .134, .146),
    (1.06, .181, .120, .128, .140), (1.14, .182, .123, .133, .141),
    (1.23, .196, .131, .144, .139), (1.31, .210, .136, .151, .137),
    (1.365, .214, .139, .139, .131), (1.402, .196, .137, .119, .115),
    (1.44, .117, .129, .088, .086), (1.458, .087, .127, .075, .075),
)
ANGLES = tuple(i * tau / 48 for i in range(48))


def wax(paint):
    color, roughness, metal = paint

    def patina(p):
        x, y, z = p
        rub = sin(27*x + 8*y - 16*z) + .48*sin(53*x - 19*y + 29*z)
        value = .93 + .14*smooth(-.65, .65, rub)
        return scale(color, value), roughness, metal
    return patina


def coat_skin(p):
    chest = smooth(.92, 1.17, p[1])
    return {"Pelvis": 1-chest, "Chest": chest}


def coat_point(y, angle):
    w, z, front, back = at_height(COAT, y)
    s, c = sin(angle), cos(angle)
    fullness = 1 + (.018*cos(7*angle + 5*y) + .013*sin(11*angle - 8*y)) * (1-smooth(1.27, 1.44, y))
    x = w * copysign(abs(s)**.90, s)
    depth = -(front if c > 0 else back) * copysign(abs(c)**.90, c)
    drop = .014 * (1-c) * .5 * (1-smooth(.817, .95, y))
    return x*fullness, y-drop, z+depth*fullness


def coat_front(x, y, offset):
    w = at_height(COAT, y)[0]
    angle = asin(copysign(abs(x/w)**(1/.90), x))
    return add(coat_point(y, angle), (0, 0, -offset))


def pocket(mesh, side):
    def row(y, half_width, lift, bevel):
        return [coat_front(side*(.118 + half_width*u), y - bevel*(1-abs(u)), lift*(1-.22*u*u))
                for u in (-1, -.86, -.45, 0, .45, .86, 1)]
    pouch = [row(y, w, d, b) for y, w, d, b in
             ((.869,.049,.001,.006), (.874,.056,.016,.006), (.887,.057,.023,.004),
              (.953,.055,.023,.002), (.981,.052,.014,.002), (.983,.052,.001,.002))]
    panel(mesh, pouch, wax(OIL), coat_skin, (0,0,-1))
    for k in (0, -1):
        wall = [[coat_front(p[k][0], p[k][1], 0), p[k]] for p in pouch[1:-1]]
        panel(mesh, wall, CAPE, coat_skin, (side*(-1 if k == 0 else 1),0,0))
    flap = [row(y, w, d, b) for y, w, d, b in
            ((.947,.050,.024,.008), (.949,.056,.030,.008), (.956,.056,.031,.006),
             (.980,.055,.023,.002), (.988,.052,.003,.001))]
    panel(mesh, flap, wax(CAPE), coat_skin, (0,0,-1))
    stud(mesh, coat_front(side*.118,.958,.032), (.0053,.0053,.002), BRASS, coat_skin, 12)


def cape_point(a, t, lip):
    s, c = sin(a), cos(a)
    lateral = abs(s)
    # The bound cape reaches the upper arm at its side and hangs lower across the back.
    edge_y = 1.269 + .068*lateral**2 + .012*c + .027*s*max(c, 0)
    high_y = 1.462 - .010*lateral
    y = high_y + (edge_y-high_y)*t**1.58 + lip
    width = .082 + t*(.148 + .052*lateral + .007*s)
    depth = .074 + t*(.087 + .017*max(c, 0))
    z = .127 - .044*t*lateral**3
    return width*copysign(abs(s)**.89, s), y, z - depth*copysign(abs(c)**.81, c)


def cape_skin(p):
    x, y, _ = p
    arm = .91*smooth(.132, .268, abs(x))*(1-.55*smooth(1.40, 1.46, y))
    return {"Chest": 1-arm, "ArmR" if x > 0 else "ArmL": arm}


def shoulder_cape(mesh):
    sections = ((.987,-.003), (1,-.002), (1,.002), (.975,.003),
                (.83,.002), (.66,0), (.45,0), (.22,0), (0,0))
    rows = [[cape_point(a, t, lip) for a in ANGLES] for t, lip in sections]
    # Both ends lie against the coat. Closing either end with a disk would cut across the sleeves.
    rings = [surface_row(mesh, row, BINDING if i < 3 else wax(CAPE), cape_skin, .22*(1-t))
             for i, (row, (t, _)) in enumerate(zip(rows, sections))]
    for outer, inner in zip(rings, rings[1:]):
        mesh.bridge(outer, inner)


def collar(mesh):
    rows = []
    for y, w, d in ((1.427,.093,.086), (1.440,.099,.088), (1.470,.090,.080),
                    (1.481,.086,.078), (1.482,.080,.071), (1.461,.077,.069)):
        rows.append([(w*sin(a), y-.013*max(0,cos(a))**3, .126-d*cos(a)) for a in ANGLES])
    shaped_loft(mesh, rows, CAPE, "Chest")
    rib = [(0,y,.122,w,d) for y,w,d in
           ((1.448,.071,.065), (1.471,.074,.065), (1.487,.069,.061), (1.493,.066,.059))]
    circle_loft(mesh, rib, KNIT, "Chest", 48, folds=.035)


def build_coat(mesh):
    outlines = [[coat_point(y, a) for a in ANGLES] for y, *_ in COAT]
    shaped_loft(mesh, outlines, wax(OIL), coat_skin)
    hem = [coat_point(.819, a) for a in ANGLES]
    cord(mesh, hem + [hem[0]], .0016, BINDING, coat_skin, axis=(0,1,0))
    shoulder_cape(mesh)
    collar(mesh)
    for side in (-1, 1):
        pocket(mesh, side)
    rows = [[coat_front(x, y, .0035 if abs(x-.010) < .018 else .001)
             for x in (-.010,-.007,.010,.027,.030)] for y, *_ in COAT if y <= 1.31]
    panel(mesh, rows, wax(OIL), coat_skin, (0,0,-1))
    for y in (.830, .991, 1.122, 1.248):
        stud(mesh, coat_front(.010,y,.005), (.006,.006,.0027), BRASS, coat_skin, 14)
    for a, t in ((.12,.17), (.15,.78)):
        p = cape_point(a, t, .001)
        stud(mesh, add(p,(0,0,-.001)), (.006,.006,.003), BRASS, cape_skin, 14)


class Sleeve:
    def __init__(self, mesh, side, pivots):
        self.mesh, self.side = mesh, side
        self.a, self.b, self.c = (pivots[name+side] for name in ("Arm","Forearm","Hand"))
        self.upper, self.lower = unit(sub(self.b,self.a)), unit(sub(self.c,self.b))
        self.upper_length, self.lower_length = dist(self.a,self.b), dist(self.b,self.c)

    def axes(self, t):
        reach = (t-1) * (self.upper_length if t <= 1 else self.lower_length)
        bend = .105
        if abs(reach) < bend:
            f = .5 + .5*reach/bend
            start, end = add(self.b, scale(self.upper,-bend)), add(self.b, scale(self.lower,bend))
            center = mix(mix(start,self.b,f), mix(self.b,end,f), f)
            axis = unit(mix(self.upper,self.lower,f))
        else:
            axis = self.upper if reach < 0 else self.lower
            center = add(self.b, scale(axis,reach))
        across = unit(sub((1,0,0),scale(axis,axis[0])))
        return center, across, cross(axis,across)

    def skin(self, t):
        fore = smooth(.77,1.24,t)
        twist = smooth(1.17,1.75,t)
        chest = .27*(1-smooth(0,.19,t))
        weights = {"Chest":chest, "Arm"+self.side:1-fore-chest,
                   "Forearm"+self.side:fore*(1-twist), "ForearmTwist"+self.side:fore*twist}
        return lambda p: weights

    def ring(self, t, w, d, pleat=0):
        center, across, depth = self.axes(t)
        sign = 1 if self.side == "R" else -1
        points = []
        for a in ANGLES:
            fold = 1 + .026*cos(3*a + 2*t) + pleat*(.50*cos(a+.5) + .50*sin(2*a-2*t))
            points.append(add(center, add(scale(across,sign*w*fold*cos(a)), scale(depth,d*fold*sin(a)))))
        return points

    def shell(self, sections, paint):
        rings = [surface_row(self.mesh, self.ring(t,w,d,pleat), paint, self.skin(t),
                             min(t,1)*self.upper_length + max(0,t-1)*self.lower_length)
                 for t,w,d,pleat in sections]
        for lower, upper in zip(rings, rings[1:]):
            self.mesh.bridge(lower, upper)

    def build(self):
        sections = ((0,.050,.058,0), (.13,.073,.078,0), (.33,.077,.082,.02),
                    (.54,.074,.078,.04), (.68,.068,.070,.07), (.77,.072,.074,.12),
                    (.84,.062,.065,-.09), (.94,.067,.074,.10), (1.04,.061,.067,-.04),
                    (1.13,.067,.070,.12), (1.22,.060,.063,-.08), (1.36,.064,.067,.07),
                    (1.53,.058,.060,.05), (1.66,.054,.057,-.03), (1.75,.057,.059,.11),
                    (1.81,.050,.054,-.03), (1.96,.047,.049,0), (2,.045,.046,0))
        self.shell(sections, wax(OIL))
        cuff = ((1.79,.049,.052,0), (1.80,.057,.058,0), (1.83,.057,.058,0),
                (1.96,.054,.054,0), (1.985,.055,.054,0), (2,.050,.049,0), (2,.040,.039,0))
        self.shell(cuff, wax(CAPE))
        for t,w,d in ((1.835,.0574,.0584), (1.955,.0545,.0545)):
            row = self.ring(t,w,d)
            stitch(self.mesh, row+[row[0]], .009, .00065, THREAD, self.skin(t))
        snap = self.ring(1.90,.055,.057)[len(ANGLES)//8]
        stud(self.mesh, snap, (.0055,.0055,.005), BRASS, self.skin(1.90), 12)
