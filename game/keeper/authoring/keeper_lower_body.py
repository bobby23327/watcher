"""Sew the trouser seat and fit the rubber boots to the articulated lower body."""
from math import copysign, cos, exp, pi, sin, tau

from keeper_mesh import (at_height, circle_loft, cord, finish, mix, panel, shaped_loft,
                         smooth, surface_row)

TWILL = finish("495662", .80)
RUBBER = finish("41483f", .66)
FOXING = finish("343c36", .61)
SOLE = finish("2e3432", .76)
RIM = finish("505647", .61)
SIDES = 40
ANGLES = tuple(tau*i/SIDES for i in range(SIDES))

# Height, leg axis X/Z, half-width, forward/back volumes, and diagonal fold inclination.
LEG = (
    (.259,.117,.098,.060,.060,.065, .000), (.293,.117,.098,.067,.066,.070, .002),
    (.309,.117,.097,.068,.065,.072, .006), (.326,.118,.093,.080,.083,.079, .012),
    (.351,.114,.096,.071,.069,.079, .010), (.373,.114,.096,.074,.074,.082,-.006),
    (.402,.116,.093,.083,.077,.085,-.011), (.424,.118,.090,.072,.070,.079,-.009),
    (.448,.116,.083,.068,.080,.072, .006), (.471,.115,.079,.075,.088,.073, .013),
    (.493,.114,.080,.082,.095,.077, .008), (.522,.114,.087,.078,.085,.079,-.003),
    (.580,.113,.093,.084,.099,.090,-.005), (.652,.109,.101,.096,.109,.110, .000),
    (.707,.106,.109,.100,.111,.119, .000),
)


def trouser_skin(p):
    x, y, _ = p
    thigh = smooth(.393,.539,y)
    side = "R" if x > 0 else "L"
    if y < .707:
        return {"Shin"+side:1-thigh, "Thigh"+side:thigh}
    pelvis = smooth(.732,.906,y)
    right = smooth(-.049,.049,x)
    return {"Pelvis":pelvis, "ThighL":(1-pelvis)*(1-right), "ThighR":(1-pelvis)*right}


def leg_point(side, section, a):
    y, x, z, w, front, back, tilt = section
    s, c = sin(a), cos(a)
    crease = abs(tilt)*(.58*sin(2*a+.7) + .42*cos(3*a-1.2))
    height = y + tilt*(.74*s + .26*sin(2*a+.4))
    return side*(x + (w+crease)*s), height, z-(front if c > 0 else back)*c


def fork_point(side, a):
    s, c = sin(a), cos(a)
    # The inseams meet along a saddle from the front fly to the back seam.
    x = side*.204*max(0, s)
    y = .872 - .124*max(0,-s)**1.5
    return x, y, .115 - (.125 if c > 0 else .145)*c


def leg_rings(mesh, side):
    outlines = [[leg_point(side, section, a) for a in ANGLES] for section in LEG]
    fork = [fork_point(side, a) for a in ANGLES]
    outlines.append([mix(p,q,.54) for p,q in zip(outlines[-1],fork)])
    rings = [surface_row(mesh, points, TWILL, trouser_skin, points[0][1]) for points in outlines]
    for bottom, top in zip(rings, rings[1:]):
        mesh.bridge(bottom, top)
    bottom = rings[0]
    for i in range(1, SIDES-1):
        mesh.tri(bottom[0],bottom[i],bottom[i+1],(0,-1,0))
    return rings[-1], fork


def build_trousers(mesh):
    half = SIDES//2
    left, left_fork = leg_rings(mesh, -1)
    right, right_fork = leg_rings(mesh, 1)
    seam = surface_row(mesh, left_fork, TWILL, trouser_skin, .872)
    # The saddle vertices belong to both legs so a long stride cannot open the crotch.
    right_outer = surface_row(mesh, right_fork[1:half], TWILL, trouser_skin, .872)
    other = [seam[0], *right_outer, *seam[half:]]
    mesh.bridge(left, seam)
    mesh.bridge(right, other)
    waist = seam[:half+1] + right_outer[::-1]
    rim = [(mesh.positions[i][0]*.94, .925, mesh.positions[i][2]) for i in waist]
    top = surface_row(mesh, rim, TWILL, "Pelvis", .925)
    mesh.bridge(waist, top)
    for i in range(1, len(top)-1):
        mesh.tri(top[0],top[i],top[i+1],(0,1,0))


# The toe box, instep, Achilles and calf are measured independently along the last.
BOOT = (
    (.035,-.130,.170,.072), (.049,-.131,.170,.074), (.063,-.128,.169,.074),
    (.079,-.116,.166,.071), (.095,-.091,.164,.068), (.113,-.057,.162,.063),
    (.139,-.014,.159,.058), (.170,.020,.154,.054), (.192,.032,.154,.054),
    (.222,.031,.159,.058), (.265,.028,.168,.065), (.297,.023,.173,.070),
)


def boot_skin(side):
    def weights(p):
        shin = smooth(.135,.255,p[1])
        return {"Boot"+side:1-shin, "Shin"+side:shin}
    return weights


def boot_point(side, section, a, extra=0):
    y, toe, heel, w = section
    s, c = sin(a), cos(a)
    forefoot = 1 - smooth(-.20,.78,-c)*(1-smooth(.12,.21,y))*.22
    x = .118 + (w+extra)*forefoot*copysign(abs(s)**.76,s)
    z = (heel+toe)/2 - ((heel-toe)/2+extra)*copysign(abs(c)**.81,c)
    return side*x, y, z


def boot_sole(mesh, side, bone):
    rows = []
    for y, extra in ((.012,-.001),(.016,.002),(.033,.003),(.042,.002),(.045,0)):
        row = []
        for a in ANGLES:
            x, _, z = boot_point(side, BOOT[0], a, extra)
            arch = .020*exp(-((z-.066)/.037)**4)*(1-smooth(.017,.042,y))
            toe_spring = .008*(1-smooth(-.130,-.086,z))
            row.append((x, y+arch+toe_spring, z))
        rows.append(row)
    shaped_loft(mesh, rows, SOLE, bone)
    for z, w, d in ((-.091,.055,.011),(-.058,.065,.011),(-.024,.064,.011),
                    (.010,.056,.010),(.121,.049,.012),(.147,.047,.013)):
        profile = [(side*.118,y,z,w*f,d*f) for y,f in ((.005,.89),(.008,1),(.016,1))]
        circle_loft(mesh, profile, SOLE, bone, 16, .32)


def build_boot(mesh, side_name, side):
    skin, bone = boot_skin(side_name), "Boot"+side_name
    shaped_loft(mesh, [[boot_point(side, sec, a) for a in ANGLES] for sec in BOOT], RUBBER, skin)
    boot_sole(mesh, side, bone)
    rows = [[boot_point(side, (y,*at_height(BOOT,y)), a, extra) for a in ANGLES]
            for y,extra in ((.040,.001),(.043,.003),(.052,.002),(.056,.001))]
    shaped_loft(mesh, rows, FOXING, bone)
    rim = [[boot_point(side,(y,.022,.174,w),a) for a in ANGLES] for y,w in
           ((.273,.067),(.277,.073),(.300,.075),(.305,.074),(.306,.069))]
    shaped_loft(mesh, rim, RIM, skin)
    back = [[boot_point(side,sec,pi+angle,.0012) for angle in (-.14,0,.14)] for sec in BOOT[4:]]
    panel(mesh, back, FOXING, skin, (0,0,1))
    toe = [boot_point(side,BOOT[3],a,.0008) for a in ANGLES if cos(a) > .20]
    mid = (len(toe)+1)//2
    cord(mesh, toe[mid:] + toe[:mid], .0016, FOXING, bone, axis=(0,1,0))
