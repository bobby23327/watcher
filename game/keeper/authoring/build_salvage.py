"""Bake the marlinspike, the harbour's rusted deck locker and the engineer salvage it holds.

Handheld origins sit on the carry grip; the locker origin is the centre of its footprint.
"""
from math import cos, sin, tau
from keeper_mesh import ROOT, Glb, Surface, case, circle_loft, cord, finish, mix, stud

ITEMS = ROOT / "game/keeper/items"
SALVAGE = ITEMS / "salvage"
LOCKER = ROOT / "world/interaction/rusted_box"
FORGED = finish("4a4f4c",.46,.74)
BRIGHT = finish("8a908a",.28,.82)
BRASS = finish("a88044",.34,.78)
OXIDE = finish("5c6552",.52,.48)
ENAMEL = finish("4e6b5c",.47,.22)
BLACK = finish("273538",.68)
CREAM = finish("ddcca0",.70)
TIN = finish("8f8c74",.38,.66)
TAG = finish("b99b5c",.62,.30)
SCALE = finish("6b3a22",.86,.18)
BONE = "Prop"
# A waist-high bosun's locker keeps both the pry lever and the bracing hand within a standing keeper's reach.
HEIGHT, WIDTH, DEPTH, TRAY = .88, .70, .42, .62
# Hinge axis of the lid in locker space: rear top edge, so the lid opens away from the keeper.
LID_HINGE = (0,HEIGHT,DEPTH/2)


def rust(base, amount):
    """Flaking paint over scale: deterministic blotches so every bake matches."""
    def paint(p):
        x,y,z = p
        blotch = sin(23*x+7*y)*cos(19*z-11*y) + .55*sin(61*y+37*x)*cos(53*z) + .3*sin(97*z-71*x)
        t = max(0,min(1,(blotch-.25+amount)*1.6))
        streak = max(0,min(1,(.06-y)*4)) * .35
        color = mix(base[0],SCALE[0],min(1,t+streak))
        return color, base[1]+(SCALE[1]-base[1])*t, base[2]+(SCALE[2]-base[2])*t
    return paint


class SalvageFile(Glb):
    """Static housing plus optional moving parts, each placed at its own pivot."""
    def __init__(self, moving_parts=()):
        super().__init__()
        self.moving_parts = moving_parts

    def primitive(self, m, material):
        attrs = {"POSITION":self.stream(m.positions,"f",5126,"VEC3",bounds=True),
                 "NORMAL":self.stream(m.normals(m.positions),"f",5126,"VEC3"),
                 "COLOR_0":self.stream(m.colors,"B",5121,"VEC4",normalized=True),
                 "TEXCOORD_0":self.stream(m.uv,"f",5126,"VEC2"),
                 "TEXCOORD_1":self.stream(m.finish,"f",5126,"VEC2")}
        ix = self.stream([(i,) for i in m.indices],"I",5125,"SCALAR")
        return dict(attributes=attrs,indices=ix,material=material)

    def scene(self, surfaces):
        nodes = [{"mesh":0,"name":"Housing"}]
        meshes = [{"primitives":[self.primitive(m,0) for m in surfaces]}]
        for name,pivot,part in self.moving_parts:
            nodes.append({"mesh":len(meshes),"name":name,"translation":list(pivot)})
            meshes.append({"primitives":[self.primitive(part,0)]})
        return dict(asset={"version":"2.0","generator":"Watcher keeper workshop"},scene=0,
                    scenes=[{"nodes":list(range(len(nodes)))}],nodes=nodes,meshes=meshes,
                    materials=[{"name":"KeeperFinish"}])


def surface():
    return Surface([(BONE,None,(0,0,0))])


def turned(m, profile, paint, x=0, z=0, sides=32):
    circle_loft(m,[(x,y,z,r,r) for y,r in profile],paint,BONE,sides)


def ring(m, center, radius, thickness, paint, plane="xy", sides=24):
    # A forged eye is closed by a scarf weld; leaving the seam open keeps the sweep's ends distinct.
    cx,cy,cz = center
    path = []
    for k in range(sides):
        a = tau*.97*k/(sides-1) - tau*.235
        u,v = radius*cos(a),radius*sin(a)
        path.append((cx+u,cy+v,cz) if plane == "xy" else (cx,cy+v,cz+u))
    cord(m,path,thickness,paint,BONE,8,(0,0,1) if plane == "xy" else (1,0,0))


def marlinspike():
    m = surface()
    # Taper from the swelled grip to a cold-chisel tip that is forged flat for prying.
    rows = [(0,.016,.0105,.0105),(0,.008,.0118,.0118),(0,-.004,.0112,.0112),(0,-.06,.0094,.0094),
            (0,-.12,.0072,.0070),(0,-.17,.0058,.0050),(0,-.20,.0058,.0032),(0,-.222,.0060,.0018),(0,-.230,.0050,.0008)]
    circle_loft(m,[(x,y,0,w,d) for x,y,w,d in rows],FORGED,BONE,18)
    turned(m,[(-.012,.0124),(-.009,.0128),(-.006,.0124)],BRIGHT,sides=20)
    turned(m,[(.016,.0080),(.020,.0062),(.023,.0050)],FORGED,sides=16)
    ring(m,(0,.0335,0),.0095,.0026,FORGED)
    for i in range(5):
        y = -.03-.008*i
        turned(m,[(y,.0098),(y+.0025,.0101),(y+.005,.0098)],OXIDE,sides=16)
    SalvageFile().write([m],ITEMS/"marlinspike.glb")


def locker():
    body, lid = surface(), surface()
    tub(body)
    for x in (-.29,.29):
        case(body,(x,.012,0),(.06,.024,DEPTH+.04),.006,rust(OXIDE,.4),BONE)
    for x in (-WIDTH/2-.012,WIDTH/2+.012):
        case(body,(x,HEIGHT*.62,0),(.022,.05,.16),.006,rust(OXIDE,.3),BONE)
        s = 1 if x > 0 else -1
        cord(body,[(x,HEIGHT*.65,-.05),(x+s*.03,HEIGHT*.67,-.02),(x+s*.03,HEIGHT*.67,.02),(x,HEIGHT*.65,.05)],.006,FORGED,BONE,8)
    case(body,(0,HEIGHT-.035,-DEPTH/2-.007),(.12,.05,.014),.004,rust(FORGED,.25),BONE)
    stud(body,(0,HEIGHT-.048,-DEPTH/2-.016),(.012,.012,.006),BRASS,BONE,14)
    cord(body,[(-.33,HEIGHT,DEPTH/2+.002),(.33,HEIGHT,DEPTH/2+.002)],.011,rust(FORGED,.35),BONE,12)
    lid_shell(lid)
    SalvageFile([("Lid",LID_HINGE,lid)]).write([body],LOCKER/"rusted_locker.glb")


def tub(body):
    # An open tub with a tool tray, not a solid block, so the salvage shows once the lid lifts.
    paint, inside = rust(ENAMEL,.18), rust(OXIDE,.55)
    case(body,(0,.035,0),(WIDTH,.05,DEPTH),.008,paint,BONE)
    for z in (-DEPTH/2+.011,DEPTH/2-.011):
        case(body,(0,HEIGHT/2,z),(WIDTH,HEIGHT,.022),.008,paint,BONE)
    for x in (-WIDTH/2+.011,WIDTH/2-.011):
        case(body,(x,HEIGHT/2,0),(.022,HEIGHT,DEPTH),.008,paint,BONE)
    case(body,(0,TRAY-.006,0),(WIDTH-.04,.012,DEPTH-.04),.003,inside,BONE)
    for z in (-.08,.08):
        case(body,(0,TRAY+.002,z),(WIDTH-.06,.004,.012),.002,rust(OXIDE,.7),BONE)


def lid_shell(lid):
    paint = rust(ENAMEL,.26)
    # Authored around the hinge axis so the imported Lid node rotates about its own origin.
    case(lid,(0,.022,-DEPTH/2),(WIDTH+.02,.044,DEPTH+.02),.012,paint,BONE)
    case(lid,(0,.000,-DEPTH-.007),(WIDTH,.034,.012),.004,rust(OXIDE,.35),BONE)
    case(lid,(0,.048,-DEPTH/2),(.56,.012,.30),.006,rust(ENAMEL,.32),BONE)
    case(lid,(0,-.012,-DEPTH-.014),(.11,.05,.008),.003,rust(FORGED,.3),BONE)
    for x in (-.24,.24):
        cord(lid,[(x,.03,-.02),(x,.03,.012),(x,0,.012)],.007,rust(FORGED,.4),BONE,8)


def spare_valve():
    m = surface()
    turned(m,[(-.075,.004),(-.072,.010),(-.050,.011),(-.046,.016),(-.034,.016),(-.030,.012),
              (-.006,.012),(-.002,.015),(.010,.015),(.014,.009),(.030,.007)],BRASS,sides=24)
    for i in range(6):
        y = -.070+.0035*i
        turned(m,[(y,.0105),(y+.0015,.0112),(y+.003,.0105)],BRIGHT,sides=16)
    turned(m,[(.026,.020),(.029,.022),(.033,.020)],BLACK,sides=24)
    ring(m,(0,.044,0),.010,.0016,FORGED)
    case(m,(.018,.022,0),(.022,.032,.002),.002,TAG,BONE)
    SalvageFile().write([m],SALVAGE/"spare_valve.glb")


def fuse_box():
    m = surface()
    case(m,(0,0,0),(.10,.072,.045),.005,ENAMEL,BONE)
    case(m,(0,.002,.023),(.084,.054,.004),.002,BLACK,BONE)
    for i in range(4):
        x = -.03+.02*i
        case(m,(x,.002,.027),(.007,.034,.006),.002,CREAM,BONE)
        stud(m,(x,.021,.029),(.003,.003,.0018),BRASS,BONE,10)
    # Wire carrying bail riveted to the end plates; its crown is the hook and grip point.
    cord(m,[(-.035,.036,0),(-.035,.050,0),(-.021,.058,0),(0,.060,0),(.021,.058,0),(.035,.050,0),(.035,.036,0)],
         .0018,FORGED,BONE,8,(0,0,1))
    SalvageFile().write([m],SALVAGE/"fuse_box.glb")


def spanner():
    m = surface()
    # Handle hangs below the hook eye; the jaw is at the far end, as it is carried head down.
    case(m,(0,-.085,0),(.020,.15,.007),.003,FORGED,BONE)
    case(m,(0,-.175,0),(.046,.036,.010),.004,FORGED,BONE)
    case(m,(-.013,-.200,0),(.012,.028,.010),.003,BRIGHT,BONE)
    case(m,(.011,-.196,0),(.012,.020,.010),.003,BRIGHT,BONE)
    turned(m,[(-.165,.006),(-.163,.0065),(-.152,.0065),(-.150,.006)],BRASS,.0,.0,12)
    ring(m,(0,.006,0),.0075,.0026,FORGED)
    SalvageFile().write([m],SALVAGE/"spanner.glb")


def biscuit_tin():
    m = surface()
    turned(m,[(-.12,.036),(-.12,.040),(-.118,.043),(-.115,.044),(-.03,.044),(-.027,.046),
              (-.020,.046),(-.017,.043),(-.016,.0)],TIN,sides=36)
    case(m,(0,-.070,-.0445),(.05,.045,.002),.002,CREAM,BONE)
    for s in (-1,1):
        stud(m,(s*.044,-.028,0),(.003,.004,.004),BRASS,BONE,10)
    bail = [(-.045,-.028,0),(-.046,-.012,0),(-.036,.000,0),(-.018,.006,0),(0,.007,0)]
    bail += [(-x,y,z) for x,y,z in reversed(bail[:-1])]
    cord(m,bail,.0016,FORGED,BONE,8,(0,0,1))
    SalvageFile().write([m],SALVAGE/"biscuit_tin.glb")


if __name__ == "__main__":
    SALVAGE.mkdir(parents=True,exist_ok=True)
    LOCKER.mkdir(parents=True,exist_ok=True)
    marlinspike()
    locker()
    spare_valve()
    fuse_box()
    spanner()
    biscuit_tin()
