"""Bake stand-alone, unskinned handheld props. Origins are the case centre and lamp foot."""
from math import cos, sin, tau, pi
from keeper_mesh import ROOT, Glb, Surface, case, circle_loft, cord, finish, stud

ITEMS = ROOT / "game/keeper/items"
ENAMEL = finish("405850",.41,.26)
EDGE = finish("57655a",.46,.38)
BLACK = finish("273538",.68)
INK = finish("172728",.76)
CREAM = finish("ddcca0",.70)
BRASS = finish("a88044",.34,.78)
LIP = finish("c1a16b",.29,.78)
OXIDE = finish("5c6552",.52,.48)
STEEL = finish("556064",.37,.73)
BONE = "Prop"


class ToolFile(Glb):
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
        primitives, materials = [], []
        for m,mat in surfaces:
            primitives.append(self.primitive(m,len(materials)))
            materials.append(mat)
        nodes = [{"mesh":0,"name":"Housing"}]
        meshes = [{"primitives":primitives}]
        for entry in self.moving_parts:
            name, parts = entry[0], entry[1]
            node = {"mesh":len(meshes),"name":name}
            if len(entry) > 2 and entry[2] is not None:
                node["translation"] = list(entry[2])
            nodes.append(node)
            meshes.append({"primitives":[self.primitive(part,slot) for part,slot in parts]})
        return dict(asset={"version":"2.0","generator":"Watcher keeper workshop"},scene=0,
                    scenes=[{"nodes":list(range(len(nodes)))}],nodes=nodes,meshes=meshes,materials=materials)


def surface():
    return Surface([(BONE,None,(0,0,0))])


def turned(m, profile, paint, x=0, z=0, sides=44):
    circle_loft(m,[(x,y,z,r,r) for y,r in profile],paint,BONE,sides)


def dial(m,x,y,z):
    turned(m,[(y,.007),(y+.002,.009),(y+.013,.008),(y+.014,.006)],BLACK,x,z,24)
    for i in range(12):
        a = tau*i/12
        dx,dz = .0082*cos(a),.0082*sin(a)
        cord(m,[(x+dx,y+.003,z+dz),(x+dx*.96,y+.011,z+dz*.96)],.00065,EDGE,BONE,6)


def radio():
    m,led = surface(),surface()
    case(m,(0,0,0),(.080,.153,.054),.006,BLACK,BONE)
    case(m,(0,.002,.006),(.077,.146,.051),.008,ENAMEL,BONE)
    case(m,(0,-.052,.025),(.072,.034,.015),.004,EDGE,BONE)
    case(m,(0,.016,.030),(.065,.092,.010),.004,INK,BONE)
    for i in range(8):
        w = .058-.001*abs(i-4)
        y = .040-i*.0086
        case(m,(0,y,.035),(w,.0058,.007),.0018,EDGE,BONE)
    case(m,(0,.056,.034),(.054,.017,.005),.0015,ENAMEL,BONE)
    for x in (-.030,.030):
        for y in (-.060,.065):
            stud(m,(x,y,.032),(.0023,.0023,.0013),BRASS,BONE,12)
    keys = [(name,[(transmit_key(m,side),0)]) for name,side in (("LeftTransmitKey",-1),("RightTransmitKey",1))]
    turned(m,[(.073,.008),(.078,.009),(.084,.007),(.11,.005),(.114,.004),
              (.191,.0034),(.204,.003),(.206,.0018)],BLACK,-.026,-.005,24)
    for x in (.001,.025):
        dial(m,x,.075,-.001)
    stud(led,(.022,.056,.038),(.0029,.0029,.0015),CREAM,BONE,16)
    dial_markings(m)
    ToolFile(keys).write([(m,{"name":"KeeperFinish"}),(led,emission("PilotAmber",[1,.24,.02]))],ITEMS/"radio.glb")


def transmit_key(housing,side):
    # The fixed dark escutcheon remains visible around the key at full travel.
    case(housing,(side*.0392,.026,.014),(.004,.037,.024),.0025,INK,BONE)
    cap = surface()
    case(cap,(side*.0432,.026,.014),(.0072,.031,.019),.0025,BLACK,BONE)
    for y in (.016,.021,.026,.031,.036):
        case(cap,(side*.0467,y,.014),(.0024,.0018,.017),.0005,EDGE,BONE)
    return cap


def dial_markings(m):
    # Engraved marine channel plate, with the two numerals in cream enamel.
    case(m,(0,-.051,.0335),(.036,.016,.002),.0008,BLACK,BONE)
    for x,segments in ((-.009,"bc"),(.003,"acdefg")):
        for segment in segments:
            dx,dy,w,h = {"a":(0,.004,.006,.0012),"b":(.003,.002,.0012,.004),
                "c":(.003,-.002,.0012,.004),"d":(0,-.004,.006,.0012),
                "e":(-.003,-.002,.0012,.004),"f":(-.003,.002,.0012,.004),
                "g":(0,0,.006,.0012)}[segment]
            case(m,(x+dx,-.051+dy,.035),(w,h,.001),.0002,CREAM,BONE)


def emission(name,color):
    return dict(name=name,emissiveFactor=color,pbrMetallicRoughness={"baseColorFactor":[*color,1],"metallicFactor":0})


def lantern():
    m,glass,flame = surface(),surface(),surface()
    turned(m,[(0,.055),(.002,.061),(.008,.064),(.013,.064),(.016,.060),(.025,.057),
              (.032,.055),(.041,.050),(.046,.041),(.048,.033)],BRASS)
    turned(m,[(.007,.0643),(.009,.065),(.011,.0643)],LIP)
    turned(m,[(.047,.034),(.050,.038),(.056,.036),(.059,.024),(.062,.021)],OXIDE)
    turned(m,[(.060,.015),(.068,.012),(.071,.009)],BRASS)
    turned(glass,[(.054,.027),(.058,.034),(.067,.041),(.082,.045),(.104,.044),
                  (.125,.039),(.149,.034),(.157,.034)],CREAM)
    turned(m,[(.151,.035),(.153,.044),(.158,.046),(.163,.043),(.167,.035),
              (.181,.033),(.184,.037),(.187,.036),(.194,.028),(.196,.016)],BRASS)
    turned(m,[(.153,.045),(.156,.047),(.158,.046)],LIP)
    for i in range(14):
        a = tau*i/14
        stud(m,(.0347*cos(a),.171,.0347*sin(a)),(.0034,.0042,.0034),INK,BONE,12)
    lantern_frame(m)
    turned(m,[(.031,.012),(.035,.014),(.040,.013),(.043,.010)],LIP,.028,.032,24)
    circle_loft(flame,[(x,y,0,w,d) for x,y,w,d in [(0,.070,.004,.003),(.001,.078,.010,.006),
                (.002,.090,.009,.006),(.002,.100,.006,.004),(-.002,.111,.003,.002),(-.004,.12,.0004,.0003)]],
                CREAM,BONE,24)
    clear = dict(name="LampGlass",alphaMode="BLEND",pbrMetallicRoughness={
        "baseColorFactor":[.79,.91,.88,.12],"metallicFactor":.05,"roughnessFactor":.14})
    ToolFile().write([(m,{"name":"KeeperFinish"}),(glass,clear),(flame,emission("WickGlow",[1,.49,.09]))],ITEMS/"lantern.glb")


def lantern_frame(m):
    for s in (-1,1):
        path = [(s*.047,.030,0),(s*.060,.038,0),(s*.068,.052,0),(s*.069,.075,0),
                (s*.063,.137,0),(s*.061,.158,0),(s*.056,.173,0),(s*.045,.181,0),(s*.028,.181,0)]
        cord(m,path,.0065,OXIDE,BONE,14,(0,0,1))
        stud(m,(s*.063,.151,0),(.009,.009,.008),LIP,BONE,20)
        for j in (-1,1):
            arc = []
            for k in range(21):
                t = k/20
                a = pi*t
                arc.append((s*.041*cos(a),.060+.091*t,j*(.019+.027*sin(a))))
            cord(m,arc,.00165,LIP,BONE,8,(0,1,0))
    bail = [(-.064,.151,0),(-.074,.165,0),(-.077,.196,0),(-.075,.244,0),
            (-.071,.277,0),(-.061,.298,0),(-.043,.310,0),(-.022,.316,0),(0,.317,0)]
    bail += [(-x,y,z) for x,y,z in reversed(bail[:-1])]
    cord(m,bail,.00265,STEEL,BONE,12,(0,0,1))
    cord(m,[(-.033,.314,0),(-.020,.317,0),(0,.318,0),(.020,.317,0),(.033,.314,0)],
         .0046,finish("574736",.54),BONE,16,(0,0,1))


LEATHER = finish("3b2b20",.74)
AMBER = finish("d6a034",.42)
GLASS = finish("ffffff",.12)
OPTICAL_GLASS = dict(name="OpticalGlass",pbrMetallicRoughness={
    "baseColorFactor":[.019,.036,.044,1],"metallicFactor":.18,"roughnessFactor":.12})


def bore(m, profile, paint, sides):
    """Turn an open section. The profile returns along the inside wall, keeping the aperture clear."""
    angles = [(cos(tau*k/sides),sin(tau*k/sides)) for k in range(sides)]
    rings = [[m.point((r*x,y,r*z),paint,BONE,(k/sides*tau*r,y),1)
              for k,(x,z) in enumerate(angles)] for y,r in profile]
    for i,(a,b) in enumerate(zip(rings,rings[1:])):
        y,r = profile[i]
        next_y,next_r = profile[i+1]
        for k,(x,z) in enumerate(angles):
            j = (k+1)%sides
            normal = ((next_y-y)*x,r-next_r,(next_y-y)*z)
            m.quad(a[k],a[j],b[j],b[k],normal)


def telescope():
    """Two-draw brass glass along +Y, baked with both draws out: eyecap up, objective down.
    The origin is the grip, with the objective and ocular recessed inside their retaining rings."""
    m,objective,ocular = surface(),surface(),surface()
    turned(m,[(-.200,.0215),(-.198,.0240),(-.190,.0244),(-.186,.0236),(-.178,.0232)],BRASS)
    turned(m,[(-.179,.0232),(.058,.0232)],BRASS)
    turned(m,[(-.052,.0240),(-.049,.0254),(.040,.0254),(.043,.0240)],LEATHER)
    turned(m,[(.055,.0236),(.058,.0250),(.066,.0250),(.069,.0240),(.071,.0205),(.072,.0198)],LIP)
    stud(objective,(0,-.2045,0),(.0210,.0048,.0210),GLASS,BONE,32)
    stud(ocular,(0,.1464,0),(.0105,.0042,.0105),GLASS,BONE,24)
    cord(m,[(0,-.174,-.0236),(0,-.166,-.0236)],.0008,CREAM,BONE,6)
    stud(m,(0,.061,-.0250),(.003,.004,.003),LIP,BONE,12)
    # The shackle's gap sits inside the stud it hangs from; HookGrip is its crown at (0,.067,-.031).
    shackle = [(0,.061+.006*sin(tau*(k+1)/16),-.031+.006*cos(tau*(k+1)/16)) for k in range(15)]
    cord(m,shackle,.0012,STEEL,BONE,8,(1,0,0))
    draws = [("FrontRing",[(front_ring(),0)]),("DrawTube",[(draw_tube(),0)]),
             ("EyeDraw",[(eye_draw(),0),(ocular,1)])]
    ToolFile(draws).write([(m,{"name":"KeeperFinish"}),(objective,OPTICAL_GLASS)],ITEMS/"telescope.glb")


def front_ring():
    # Turning a quarter about +Y carries the amber pip from +X onto the index line at -Z.
    r = surface()
    bore(r,[(-.2125,.0205),(-.2125,.0237),(-.2115,.0254),(-.1995,.0254),(-.1985,.0244),
            (-.1985,.0214),(-.2045,.0214),(-.2075,.0205),(-.2125,.0205)],BRASS,32)
    for i in range(28):
        a = tau*i/28
        cord(r,[(.0255*cos(a),-.2085,.0255*sin(a)),(.0255*cos(a),-.2015,.0255*sin(a))],.0007,LIP,BONE,5)
    stud(r,(0,-.2105,-.0256),(.0012,.0012,.0008),CREAM,BONE,10)
    stud(r,(.0256,-.2105,0),(.0008,.0012,.0012),AMBER,BONE,10)
    return r


def draw_tube():
    d = surface()
    turned(d,[(-.020,.0196),(.104,.0196)],BRASS)
    turned(d,[(.102,.0198),(.104,.0210),(.110,.0210),(.112,.0200),(.113,.0172)],LIP)
    return d


def eye_draw():
    d = surface()
    turned(d,[(.020,.0160),(.126,.0160)],BRASS)
    turned(d,[(.124,.0162),(.126,.0172),(.131,.0172),(.133,.0166)],LIP)
    bore(d,[(.133,.0145),(.137,.0145),(.139,.0165),(.146,.0172),(.150,.0172),(.152,.0130),
            (.152,.0110),(.150,.0102),(.145,.0102),(.141,.0122),(.133,.0122)],INK,24)
    return d


BLUED_STEEL = finish("283e54",.30,.82)
VERMILION = finish("c4422c",.42,.08)
RADIUM = [0.68, 0.86, 0.56]
COMPASS_DIAL_Y = .0036
COMPASS_NEEDLE_PIVOT_Y = .0068
COMPASS_VISUAL_DIP = .12  # CompassItem.MaxVisualDipRadians
COMPASS_MIN_NEEDLE_CLEARANCE = .0005


def compass():
    """Open-face heavy brass mariner's pocket compass.
    Origin is case center; dial faces +Y, 12 o'clock is -Z, suspension bail sits at +Z (6 o'clock)
    so when clipped to a chest hook it hangs angled upward right-side-up toward the keeper's eyes."""
    housing, dial, lume_pip, glass = surface(), surface(), surface(), surface()
    # Heavy aged-brass cylindrical body with stepped bottom lip and recessed inner well.
    turned(housing, [(-.0095,.0265),(-.0085,.0312),(-.0060,.0332),(.0055,.0332),
                     (.0075,.0320),(.0075,.0294),(.0035,.0290)], BRASS, sides=48)
    turned(housing, [(-.0068,.0335),(-.0050,.0339),(-.0032,.0335)], LIP, sides=48)
    # Recessed inner well ring and brass lubber pip at 12 o'clock (-Z).
    bore(housing, [(.0032,.0276),(.0088,.0276),(.0096,.0296),(.0076,.0316),
                   (.0032,.0316),(.0032,.0276)], OXIDE, 48)
    stud(housing, (0,.0082,-.0285), (.0018,.0012,.0028), VERMILION, BONE, 12)
    stud(lume_pip, (0,.0088,-.0285), (.0009,.0006,.0012), CREAM, BONE, 10)
    # Crown stem and brass lapel shackle loop at +Z (6 o'clock).
    crown = [(0,-.0015,.0325),(0,-.0010,.0388)]
    cord(housing, crown, .0042, BRASS, BONE, 14, (1,0,0))
    stud(housing, (0,-.0010,.0385), (.0052,.0052,.0034), LIP, BONE, 16)
    bail = [(0,-.0010+.0078*sin(tau*k/20),.0425+.0078*cos(tau*k/20)) for k in range(21)]
    cord(housing, bail, .0014, LIP, BONE, 8, (1,0,0))
    # Central brass pivot post on the dial floor.
    turned(housing, [(.0034,.0034),(.0066,.0016)], LIP, sides=16)

    # Planar UV dial disc at Y=+0.0036 (maps [0..1] to compass_dial.svg, -Z is top v=0, +X is right u=1).
    dial_r = .0278
    center = dial.point((0,COMPASS_DIAL_Y,0), CREAM, BONE, (.5,.5), 1)
    ring = []
    for k in range(48):
        a = tau * k / 48
        px, pz = dial_r * sin(a), -dial_r * cos(a)
        ring.append(dial.point((px,COMPASS_DIAL_Y,pz), CREAM, BONE, (.5 + .5*sin(a), .5 - .5*cos(a)), 1))
    for k in range(48):
        dial.tri(center, ring[k], ring[(k+1)%48], (0,1,0))

    # The crystal dome covers the visual sweep of the needle above the recessed dial.
    dome_rings, dome_r, dome_h, dome_y0 = 7, .0298, .0070, .0092
    apex = glass.point((0, dome_y0 + dome_h, 0), GLASS, BONE, (.5,.5), 1)
    prev = None
    for j in range(1, dome_rings + 1):
        el = (j / dome_rings) * (pi * .5)
        r = dome_r * sin(el)
        y = dome_y0 + dome_h * cos(el)
        cur = []
        for k in range(40):
            a = tau * k / 40
            px, pz = r * sin(a), -r * cos(a)
            cur.append(glass.point((px, y, pz), GLASS, BONE, (.5 + .48*sin(el)*sin(a), .5 - .48*sin(el)*cos(a)), 1))
        for k in range(40):
            nk = (k + 1) % 40
            if prev is None:
                glass.tri(apex, cur[k], cur[nk], (0,1,0))
            else:
                glass.quad(prev[k], prev[nk], cur[nk], cur[k], (sin(tau*k/40), cos(el), -cos(tau*k/40)))
        prev = cur

    bezel_body, bezel_lume = compass_bezel()
    needle_body, needle_lume = compass_needle()
    check_compass_needle_clearance(needle_body, needle_lume)

    dial_mat = dict(name="CompassDial", pbrMetallicRoughness={"baseColorFactor":[1,1,1,1],"metallicFactor":0,"roughnessFactor":.66})
    lume_mat = dict(name="CompassLume", emissiveFactor=RADIUM, pbrMetallicRoughness={
        "baseColorFactor":[.86,.93,.76,1],"metallicFactor":0,"roughnessFactor":.45})
    clear_mat = dict(name="CompassGlass", alphaMode="BLEND", pbrMetallicRoughness={
        "baseColorFactor":[.82,.92,.90,.13],"metallicFactor":.06,"roughnessFactor":.11})

    moving = [
        ("BezelRing", [(bezel_body, 0), (bezel_lume, 2)]),
        ("NeedlePivot", [(needle_body, 0), (needle_lume, 2)], (0, COMPASS_NEEDLE_PIVOT_Y, 0)),
    ]
    ToolFile(moving).write(
        [(housing, {"name":"KeeperFinish"}), (dial, dial_mat), (lume_pip, lume_mat), (glass, clear_mat)],
        ITEMS / "compass.glb")


def check_compass_needle_clearance(*surfaces):
    # Bound the lowest Y of every vertex across the full pitch interval in either direction.
    c, s = cos(COMPASS_VISUAL_DIP), sin(COMPASS_VISUAL_DIP)
    lowest_y = min(min(y, y*c) - abs(z)*s for surface in surfaces for _, y, z in surface.positions)
    clearance = COMPASS_NEEDLE_PIVOT_Y + lowest_y - COMPASS_DIAL_Y
    if clearance < COMPASS_MIN_NEEDLE_CLEARANCE:
        raise ValueError(f"Compass needle has only {1000*clearance:.3f} mm of clearance over the dial")


def compass_bezel():
    b, lume = surface(), surface()
    bore(b, [(.0052,.0302),(.0106,.0294),(.0114,.0314),(.0108,.0346),
             (.0060,.0348),(.0052,.0334),(.0052,.0302)], BRASS, 48)
    # 36 knurled brass ridges around the perimeter for tactile vintage silhouette.
    for i in range(36):
        a = tau * i / 36
        cx, cz = .0347 * cos(a), .0347 * sin(a)
        cord(b, [(cx,.0064,cz),(cx,.0104,cz)], .00075, LIP, BONE, 5)
    # Triangular brass + luminous heading marker at 12 o'clock (-Z).
    pts = [(-.0036,.0116,-.0342),(.0036,.0116,-.0342),(0,.0116,-.0278),(0,.0132,-.0320)]
    v = [b.point(p, VERMILION, BONE, (p[0]*20,p[2]*20), 1) for p in pts]
    b.tri(v[0],v[2],v[3],(0,1,0))
    b.tri(v[2],v[1],v[3],(0,1,0))
    b.tri(v[1],v[0],v[3],(0,1,0))
    stud(lume, (0,.0126,-.0312), (.0014,.0007,.0018), CREAM, BONE, 12)
    # Opposite brass balance lug at 6 o'clock (+Z).
    stud(b, (0,.0114,.0322), (.0026,.0011,.0016), LIP, BONE, 10)
    return b, lume


def compass_needle():
    # Centered on pivot (0,0,0): vermilion north spearhead along -Z, blued-steel south tail along +Z.
    n, lume = surface(), surface()
    ridge = .0022
    # North vermilion spearhead (-Z tip).
    n_pts = [(0,.0003,-.0246),(-.0034,0,-.0022),(.0034,0,-.0022),(0,ridge,-.0040),(0,-.0005,-.0022)]
    nv = [n.point(p, VERMILION, BONE, (p[0]*30,p[2]*30), 1) for p in n_pts]
    n.tri(nv[0],nv[2],nv[3],(0,1,0))
    n.tri(nv[1],nv[0],nv[3],(0,1,0))
    n.tri(nv[2],nv[1],nv[3],(0,1,0))
    n.tri(nv[0],nv[1],nv[4],(0,-1,0))
    n.tri(nv[2],nv[0],nv[4],(0,-1,0))
    # Subtle antique radium dot near the north tip.
    stud(lume, (0,.0012,-.0172), (.0011,.0006,.0022), CREAM, BONE, 10)
    # South blued-steel tail (+Z tip).
    s_pts = [(0,.0002,.0224),(.0030,0,.0022),(-.0030,0,.0022),(0,ridge*.85,.0038),(0,-.0005,.0022)]
    sv = [n.point(p, BLUED_STEEL, BONE, (p[0]*30,p[2]*30), 1) for p in s_pts]
    n.tri(sv[0],sv[2],sv[3],(0,1,0))
    n.tri(sv[1],sv[0],sv[3],(0,1,0))
    n.tri(sv[2],sv[1],sv[3],(0,1,0))
    n.tri(sv[0],sv[1],sv[4],(0,-1,0))
    n.tri(sv[2],sv[0],sv[4],(0,-1,0))
    # Central brass jewel bearing cap.
    turned(n, [(-.0010,.0038),(.0024,.0034),(.0034,.0022),(.0038,.0012)], LIP, sides=20)
    return n, lume


if __name__ == "__main__":
    ITEMS.mkdir(exist_ok=True)
    radio()
    lantern()
    telescope()
    compass()
