"""Compose the six unretouched TwinCoastReference captures into the review sheet."""

from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[3]
CAPTURES = ROOT / ".godot/twin-coast-reference"
OUTPUT = ROOT / "docs/media/twin-graybox/references.webp"
FONT = Path("C:/Windows/Fonts/msyh.ttc")
TILE = (640, 360)
MARGIN = 30
ROW_LABEL = 174
GUTTER = 12
HEADER = 117
FOOTER = 53
INK = "#e7e9e7"
MUTED = "#b4bcb9"
COLUMNS = (("sea", "海上接近"), ("port", "泊位仰望"), ("bridge", "桥心回望"))
ROWS = (("watch_station", "现版主站", "WATCH"), ("legacy_watch", "原版旧站", "LEGACY"))


def label(canvas, xy, value, size, color=INK):
    canvas.text(xy, value, font=ImageFont.truetype(str(FONT), size), fill=color)


def draw_row(sheet, canvas, index, row):
    y = HEADER + index * (TILE[1] + GUTTER)
    coast, name, callsign = row
    label(canvas, (MARGIN, y + 7), name, 27)
    label(canvas, (MARGIN, y + 49), callsign, 20, MUTED)
    for column, (view, _) in enumerate(COLUMNS):
        x = MARGIN + ROW_LABEL + column * (TILE[0] + GUTTER)
        with Image.open(CAPTURES / f"{coast}-{view}.png") as source:
            if source.size != (960, 540):
                raise ValueError(f"Unexpected capture size {source.size} for {coast}-{view}")
            sheet.paste(source.convert("RGB").resize(TILE, Image.Resampling.LANCZOS), (x, y))


def main():
    width = MARGIN * 2 + ROW_LABEL + TILE[0] * len(COLUMNS) + GUTTER * (len(COLUMNS) - 1)
    height = HEADER + TILE[1] * len(ROWS) + GUTTER * (len(ROWS) - 1) + FOOTER
    sheet = Image.new("RGB", (width, height), "#192022")
    canvas = ImageDraw.Draw(sheet)
    label(canvas, (MARGIN, 15), "改建前双岛实景对照", 37)
    for column, (_, name) in enumerate(COLUMNS):
        x = MARGIN + ROW_LABEL + column * (TILE[0] + GUTTER)
        label(canvas, (x, 75), name, 24, MUTED)
    for index, row in enumerate(ROWS):
        draw_row(sheet, canvas, index, row)
    label(canvas, (MARGIN, height - 39), "基准 b17a7ba  ·  正式航区  ·  14:30 海风  ·  潮位 −0.9 m  ·  垂直视野 74°", 21, MUTED)
    OUTPUT.parent.mkdir(exist_ok=True, parents=True)
    sheet.save(OUTPUT, quality=91, method=6)


if __name__ == "__main__":
    main()
