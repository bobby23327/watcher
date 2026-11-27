"""Draw the three candidate surveys at one horizontal and vertical scale.

Run from any directory with Python 3, Pillow, NumPy and Microsoft YaHei installed:
    python prototypes/twin_review/drawings/render_surveys.py
"""

import argparse
import json
import os
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

from survey_geometry import clipped_slice, mesh, paint_section, topography

HERE = Path(__file__).resolve().parent
OUTPUT = HERE.parents[2] / "docs" / "media" / "twin-graybox"
CASES = {
    "blades": ("A", "错刃海门", (-125, -6), (125, -61), "贯穿错置的两道岩脊"),
    "window": ("B", "穿空巨壁", (-120, 8), (38, -5), "横切巨壁，显示岩窗净空"),
    "fold": ("C", "折峡叠峰", (-124, 22), (139, 5), "横切叠峰和中央峡道"),
}
PAPER, TEXT, MUTED = "#f6f5ed", "#19332e", "#49625c"
SEA, GRID, SHORE = "#d9e8e7", "#b8cdcb", "#375e57"
ROCK, ROUTE, CAVE, BOAT, STEEL = "#969c87", "#a73621", "#8b5915", "#17677e", "#38384d"
SCALE = 2.75
PLAN_SIZE = (930, 840)
PLAN_ORIGIN = (60, 211)
SECTION_SIZE = (824, 355)
SECTION_ORIGIN = (1058, 235)
SECTION_SEA = 304


def label(draw, at, words, size=21, color=TEXT, bold=False, anchor="la"):
    draw.text(tuple(at), str(words), font=fonts[(size, bold)], fill=color, anchor=anchor)


def line(draw, points, color, width=2):
    draw.line([tuple(p) for p in points], fill=color, width=width, joint="curve")


def dashed(draw, points, color, width, on, off):
    phase = 0.
    for a, b in zip(np.asarray(points[:-1]), np.asarray(points[1:])):
        length = np.linalg.norm(b - a)
        if length < 1.e-6:
            continue
        at = 0.
        while at < length:
            take = min((on if phase < on else on + off) - phase, length - at)
            if phase < on:
                line(draw, [a + (b - a) * at / length, a + (b - a) * (at + take) / length], color, width)
            at += take
            phase = (phase + take) % (on + off)


def terrain_colors(heights, shore):
    h = np.maximum(0, heights)
    dy, dx = np.gradient(h)
    shade = np.clip(-dx * 8 - dy * 6, -24, 18)
    land = np.array([165, 170, 147]) + h[:, :, None] * [0.63, 0.58, 0.68] + shade[:, :, None]
    sea = np.array([217, 232, 231]) + np.minimum(-heights, 10)[:, :, None] * [.20, .13, .15]
    colors = np.where((heights > 0)[:, :, None], land, sea)
    bands = (h.astype(int) // 20).astype(np.int16)
    contour = (bands > 0) & ((bands != np.roll(bands, 1, axis=0)) | (bands != np.roll(bands, 1, axis=1)))
    colors[contour] = colors[contour] * .79
    view = Image.fromarray(colors.clip(0, 255).astype(np.uint8))
    shore_pixels = np.asarray(shore)
    edge = (shore_pixels > 0) & ((np.asarray(shore.filter(ImageFilter.MinFilter(5)))) == 0)
    view.paste(SHORE, (0, 0, *view.size), Image.fromarray(edge))
    return view


def plan_coords(layout, terrain):
    all_points = np.vstack([np.concatenate(terrain).reshape(-1, 3), layout["boat_route"]])
    center = (all_points.min(axis=0) + all_points.max(axis=0))[[0, 2]] / 2
    origin = np.array(PLAN_SIZE) / 2 - center * SCALE
    return origin, lambda p: np.asarray(p)[..., [0, 2]] * SCALE + origin


def draw_grid(draw, origin):
    for axis in (0, 1):
        span = PLAN_SIZE[axis]
        for at in np.arange(origin[axis] % (50*SCALE), span, 50*SCALE):
            a, b = ((at, 0), (at, PLAN_SIZE[1])) if axis == 0 else ((0, at), (PLAN_SIZE[0], at))
            line(draw, [a, b], GRID, 1)


def scale_and_north(draw):
    x, y = 30, PLAN_SIZE[1] - 36
    line(draw, [(x,y), (x + 50*SCALE,y)], TEXT, 4)
    for m in (0, 25, 50):
        p = x+m*SCALE
        line(draw, [(p,y-5), (p,y+4)], TEXT, 2)
        label(draw, (p, y-11), str(m) if m < 50 else "50 m", 15, anchor="mb")
    x, y = PLAN_SIZE[0] - 43, 70
    draw.polygon([(x,y-23), (x-7,y+2), (x,y-3), (x+7,y+2)], fill=TEXT)
    label(draw, (x,y-28), "N", 18, bold=True, anchor="mb")


def map_paths(draw, layout, xy):
    route, cave, boat = (xy(layout[k]) for k in ("route", "cave_route", "boat_route"))
    idx = layout["bridge_index"]
    line(draw, boat, "#f4faf7", 6)
    dashed(draw, boat, BOAT, 3, 12, 6)
    line(draw, cave, PAPER, 7)
    dashed(draw, cave, CAVE, 4, 7, 4)
    line(draw, route, PAPER, 8)
    line(draw, route, ROUTE, 4)
    line(draw, route[idx:idx+2], STEEL, 7)
    dashed(draw, route[idx:idx+2], "#f3efdb", 2, 4, 5)
    tower_access(draw, layout, xy)


def tower_access(draw, layout, xy):
    tower, route = np.array(layout["tower"]), np.array(layout["route"])
    edges = np.diff(route,axis=0)
    fraction = np.sum((tower - route[:-1])*edges, axis=1) / np.sum(edges*edges,axis=1)
    projected = route[:-1] + np.clip(fraction,0,1)[:,None]*edges
    start = projected[np.argmin(np.linalg.norm(projected-tower,axis=1))]
    center, path = xy(tower), xy(start)
    ramp_radius = (4.85+0.94) * SCALE
    entry = center + (path-center) * (ramp_radius / np.linalg.norm(path-center))
    line(draw, [path,entry], PAPER, 5)
    dashed(draw, [path,entry], CAVE, 3, 5, 3)
    draw.ellipse(tuple(center-ramp_radius)+tuple(center+ramp_radius),outline=CAVE,width=2)


def clear_tag(draw, xy, spec, occupied):
    point, title, marker = spec
    x, y = xy(point)
    width = draw.textlength(title, font=fonts[(18, True)]) + 12
    choices = [(14,-28), (14,8), (-width-12,-28), (-width-12,8),(-width/2,-46),(-width/2,23)]
    def cost(offset):
        a, b = x+offset[0], y+offset[1]
        box = (a-3,b-3,a+width+3,b+29)
        overlap = sum(max(0, min(box[2],r)-max(box[0],l)) * max(0,min(box[3],d)-max(box[1],u))
                      for l,u,r,d in occupied)
        return overlap
    dx, dy = min(choices, key=cost)
    left, top = x+dx, y+dy
    occupied.append((left-3,top-3,left+width+3,top+29))
    line(draw, [(x,y), (np.clip(x,left,left+width), np.clip(y,top,top+25))], TEXT, 1)
    draw.rounded_rectangle((left,top,left+width,top+25), radius=4, fill=PAPER)
    label(draw,(left+6,top+12),title,18,bold=True,anchor="lm")
    draw.ellipse((x-5,y-5,x+5,y+5), fill=marker, outline=PAPER, width=2)


def plan_chart(layout, terrain, cut):
    origin, xy = plan_coords(layout, terrain)
    heights, shore = topography(terrain, PLAN_SIZE, origin, SCALE)
    view = terrain_colors(heights, shore)
    draw = ImageDraw.Draw(view)
    grid = Image.new("RGB", PLAN_SIZE, SEA)
    draw_grid(ImageDraw.Draw(grid), origin)
    view.paste(grid, (0,0), Image.fromarray((heights < -20) & (np.asarray(grid)[:,:,0] != 217)))
    section_axis(draw, xy, cut)
    map_paths(draw, layout, xy)
    idx = layout["bridge_index"]
    mid = (np.array(layout["route"][idx])+layout["route"][idx+1])/2
    marks = [(layout["tower"], "主灯塔", ROUTE), (layout["needle"], "气象针塔", STEEL),
             (mid, "悬廊", STEEL), (layout["route"][0], "内港", BOAT),
             (layout["cave_route"][-1], "潮洞高台", CAVE)]
    avoid = [(*p-4, *p+4) for p in np.vstack([xy(layout[k]) for k in ("route","cave_route","boat_route")])]
    avoid.extend((x-15,y-36,x+15,y+4) for x,y in xy(cut))
    for spec in marks:
        clear_tag(draw, xy, spec, avoid)
    scale_and_north(draw)
    draw.rectangle((0,0,view.width-1,view.height-1), outline=GRID)
    return view


def section_axis(draw, xy, cut):
    pts = xy([cut[0],cut[1]])
    dashed(draw, pts, TEXT, 2, 14, 5)
    for i, point in enumerate(pts):
        x, y = point
        draw.ellipse((x-4, y-4, x+4, y+4), fill=TEXT)
        label(draw, (x,y-8), "S" if i==0 else "S′", 18, bold=True, anchor="mb")


def section_surface(terrain, cut):
    start, end = np.array(cut)
    along = end-start
    along /= np.linalg.norm(along)
    mask = Image.new("L", SECTION_SIZE)
    offset = (SECTION_SIZE[0] - np.linalg.norm(end-start)*SCALE)/2
    for faces in terrain:
        s = clipped_slice(faces, start, along, np.array([0,1,0]))
        paint_section(mask, s, (offset,SECTION_SEA), SCALE, -1)
    clip = ImageDraw.Draw(mask)
    clip.rectangle((0,0,int(offset)-1,mask.height),fill=0)
    clip.rectangle((int(mask.width-offset)+1,0,mask.width,mask.height),fill=0)
    return mask, offset


def section_chart(terrain, cut):
    view = Image.new("RGB", SECTION_SIZE, PAPER)
    draw = ImageDraw.Draw(view)
    draw.rectangle((0, SECTION_SEA, view.width, view.height), fill=SEA)
    for height in (0,25,50,75,100):
        y = SECTION_SEA-height*SCALE
        line(draw, [(0,y),(view.width,y)], GRID)
        label(draw, (0,y-4), f"{height} m", 15, MUTED, anchor="lb")
    mask, offset = section_surface(terrain, cut)
    view.paste(ROCK, (0,0,*view.size), mask)
    edge = (np.asarray(mask) > 0) & (np.asarray(mask.filter(ImageFilter.MinFilter(3))) == 0)
    view.paste(SHORE,(0,0,*view.size),Image.fromarray(edge))
    for x,mark in ((offset, "S"),(view.width-offset, "S′")):
        label(draw,(x,view.height-2),mark,18,bold=True,anchor="mb")
    return view


def walking_chart(scene, layout):
    draw = ImageDraw.Draw(scene)
    route = np.array(layout["route"])
    run = np.linalg.norm(np.diff(route[:, [0,2]], axis=0),axis=1).cumsum()
    station = np.concatenate([[0], run])
    base_x, base_y = 1080, 934
    width = station[-1]*SCALE
    for height in (0,10,20,30,40):
        y = base_y - height*SCALE
        line(draw, [(base_x,y),(base_x+width,y)], GRID, 1)
        label(draw,(base_x-8,y),str(height),15,MUTED,anchor="rm")
    for dist in range(0,int(station[-1])+1,50):
        x = base_x+dist*SCALE
        line(draw,[(x,base_y),(x,base_y+6)],MUTED)
        label(draw,(x,base_y+12),str(dist),15,MUTED,anchor="ma")
    points = np.stack([base_x+station*SCALE,base_y-route[:,1]*SCALE],axis=1)
    line(draw,points,ROUTE,4)
    i = layout["bridge_index"]
    line(draw,points[i:i+2],STEEL,6)
    for x,y in (points[0],points[-1]):
        draw.ellipse((x-4,y-4,x+4,y+4),fill=ROUTE)
    x,y = points[i:i+2].mean(axis=0)
    label(draw,(x,y-12),"悬廊",18,STEEL,bold=True,anchor="mb")
    label(draw,(base_x,base_y+49),"内港",18,anchor="la")
    label(draw,(base_x+width,base_y+49),"对岸观测站",18,anchor="ra")
    return station[-1]


def legend(draw):
    line(draw,[(60,1092),(1880,1092)],GRID)
    entries = [(60,"平均海面处岸线",SHORE,"solid"),(330,"巡检主线",ROUTE,"solid"),
               (556,"悬廊",STEEL,"bridge"),(731,"灯塔与潮洞支路",CAVE,"dash"),(1020,"工作艇航路",BOAT,"dash")]
    for x,title,color,style in entries:
        pts = [(x,1135),(x+44,1135)]
        if style == "dash":
            dashed(draw,pts,color,4,8,5)
        else:
            line(draw,pts,color,6 if style == "bridge" else 4)
        if style == "bridge":
            dashed(draw,pts,PAPER,2,3,5)
        label(draw,(x+55,1135),title,20,anchor="lm")
    label(draw,(1880,1135),"陆上等高线间距 20 m",20,MUTED,anchor="rm")
    label(draw,(60,1190),"平面和地形剖面均由方案岩体三角网切取。剖面保留悬空体与洞隙，水面以 0 m 为基准。",18,MUTED)
    label(draw,(1880,1190),"各图采用相同米制比例",18,MUTED,anchor="ra")


def render(layout, config, output):
    key, title, a, b, desc = config
    cut = tuple(np.array([x,0,z],dtype=float) for x,z in (a,b))
    terrain = [mesh(r) for r in layout["rocks"]]
    scene = Image.new("RGB",(1940,1250),PAPER)
    draw = ImageDraw.Draw(scene)
    label(draw,(60,45),key,54,ROUTE,bold=True)
    label(draw,(122,45),title,54,bold=True)
    label(draw,(1880,69),"守望站双岛  /  灰盒测绘",24,MUTED,anchor="ra")
    line(draw,[(60,139),(1880,139)],TEXT)
    label(draw,(60,158),"岛岸平面",30,bold=True)
    label(draw,(990,174),"北向上",18,MUTED,anchor="ra")
    scene.paste(plan_chart(layout,terrain,cut),PLAN_ORIGIN)
    label(draw,(1058,158),"岩体剖面  S—S′",30,bold=True)
    label(draw,(1058,204),desc,19,MUTED)
    scene.paste(section_chart(terrain,cut),SECTION_ORIGIN)
    line(draw,[(1058,640),(1882,640)],GRID)
    label(draw,(1058,672),"主线展开纵剖面",30,bold=True)
    label(draw,(1058,722),"横轴沿步道累计水平距离，纵轴为海拔（米）",19,MUTED)
    distance = walking_chart(scene,layout)
    label(draw,(1882,1028),f"主线水平长度  {distance:.1f} m",20,MUTED,anchor="ra")
    legend(draw)
    scene.save(output,optimize=True)
    print(f"{output.name}: {scene.width} × {scene.height}, {distance:.1f} m")


def load_fonts(directory):
    sizes = (15,18,19,20,21,24,30,54)
    return {(s,b):ImageFont.truetype(str(directory / ("msyhbd.ttc" if b else "msyh.ttc")),s)
            for s in sizes for b in (False,True)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--layouts",nargs="+",type=Path,
                        default=[HERE.parent/"layouts"/f"{case}.json" for case in CASES])
    parser.add_argument("--output",type=Path,default=OUTPUT)
    parser.add_argument("--fonts",type=Path,default=Path(os.environ.get("WINDIR","C:/Windows"))/"Fonts")
    args = parser.parse_args()
    global fonts
    fonts = load_fonts(args.fonts)
    args.output.mkdir(parents=True,exist_ok=True)
    for source in args.layouts:
        layout = json.loads(source.read_text(encoding="utf-8"))
        render(layout,CASES[source.stem],args.output/f"{source.stem}-survey.png")


if __name__ == "__main__":
    main()
