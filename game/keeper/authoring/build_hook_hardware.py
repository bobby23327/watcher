"""Bake the keeper's forged hook, folded keeper strap and two-strand radio loop."""
from math import cos, sin, tau
from build_tools import BONE, BRASS, LIP, ITEMS, ToolFile, surface
from keeper_mesh import add, case, cord, cross, finish, scale, soften, stitch, stud, sub, unit

LEATHER = finish("5f4432", .75)
THREAD = finish("ac8c63", .84)
BRAID = finish("967252", .82)


def bake(mesh, path):
    ToolFile().write([(mesh, {"name": "KeeperFinish"})], path)


def hook():
    mesh, webbing = surface(), surface()
    spine = [(16,51), (12,60), (8,65), (0,68), (-9,67), (-16,62), (-19,54),
             (-18,44), (-12,12), (-9,5), (-4,1), (2,0), (10,3), (15,8), (17,16)]
    curve = soften([(x*.001,y*.001,0) for x,y in spine])
    cord(mesh, curve, .0041, BRASS, BONE, 14, (0,0,1))
    case(webbing, (-.005,.080,.009), (.023,.044,.007), .003, LEATHER, BONE)
    case(webbing, (-.005,.070,-.003), (.021,.018,.005), .002, LEATHER, BONE)
    stud(webbing, (-.005,.091,.004), (.0033,.0033,.002), LIP, BONE, 14)
    for x in (-.013,.003):
        stitch(webbing, [(x,.079,.005),(x,.097,.005)], .0034,.00048, THREAD,BONE)
    ToolFile((("Webbing", webbing),)).write([(mesh, {"name": "KeeperFinish"})], ITEMS.parent / "hook_frame.glb")


def lanyard():
    mesh = surface()
    eye = (.027,-.076,-.008)
    stud(mesh, eye,(.005,.004,.004), BRASS,BONE,14)
    # The strands meet in the crimp at the bottom; the upper bight bears on HookGrip.
    curve = soften([add(eye, (x,-y,z)) for x,y,z in [
        (-.002,0,0),(-.005,.011,-.002),(-.011,.027,-.006),(-.010,.039,-.006),
        (-.004,.046,-.003),(.003,.046,.001),(.009,.038,.005),(.009,.029,.006),
        (.004,.015,.003),(.002,0,0)]])
    for strand, paint in enumerate((LEATHER, BRAID)):
        path = []
        for i, p in enumerate(curve):
            axis = unit(sub(curve[min(i+1,len(curve)-1)],curve[max(i-1,0)]))
            u = unit(cross(axis,(0,0,1)))
            v = cross(axis,u)
            phase = tau*(i*.34+strand*.5)
            path.append(add(p, add(scale(u,.00085*cos(phase)),scale(v,.00085*sin(phase)))))
        cord(mesh, path,.00165,paint,BONE,8,(0,0,1))
    case(mesh, add(eye,(0,-.006,0)),(.010,.008,.008),.0016,BRASS,BONE)
    bake(mesh, ITEMS / "radio_lanyard.glb")


if __name__ == "__main__":
    hook()
    lanyard()
