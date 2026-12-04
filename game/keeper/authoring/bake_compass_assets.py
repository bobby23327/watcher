"""Generate vintage parchment dial SVGs and subtle brass/glass mechanical audio for the handheld compass."""
from math import cos, exp, pi, sin, tau
from pathlib import Path
import struct
import wave

ITEMS = Path(__file__).resolve().parents[1] / "items"


def polar(r, deg, cx=256.0, cy=256.0):
    a = deg * pi / 180.0
    return cx + r * sin(a), cy - r * cos(a)


def pt(p):
    return f"{p[0]:.2f},{p[1]:.2f}"


def poly(points, fill, stroke="none", width=0.0):
    pts = " ".join(pt(p) for p in points)
    return f'<polygon points="{pts}" fill="{fill}" stroke="{stroke}" stroke-width="{width:.2f}"/>'


def line(a, b, stroke, width):
    return f'<line x1="{a[0]:.2f}" y1="{a[1]:.2f}" x2="{b[0]:.2f}" y2="{b[1]:.2f}" stroke="{stroke}" stroke-width="{width:.2f}" stroke-linecap="round"/>'


GLYPHS = {
    "N": "M0 10V0L6.8 10V0",
    "E": "M6.4 0H0V10H6.4M0 4.9H5.0",
    "S": "M6.4 1.3L5.2 0H1.4L0 1.4V3.6L1.4 4.8H5.0L6.4 6.1V8.6L5.0 10H1.2L0 8.7",
    "W": "M0 0L1.4 10L3.6 4.2L5.8 10L7.2 0",
}


def stamp_vector(text, cx, cy, height, stroke, weight=1.35):
    scale = height / 10.0
    widths = [7.2 if ch == "W" else 6.6 for ch in text]
    gap = 1.6
    total = sum(widths) + gap * max(0, len(text) - 1)
    x_cursor = cx - total * scale * 0.5
    y_top = cy - height * 0.5
    elems = []
    for ch, w in zip(text, widths):
        d = GLYPHS[ch]
        elems.append(
            f'<g transform="translate({x_cursor:.2f} {y_top:.2f}) scale({scale:.3f})" '
            f'fill="none" stroke="{stroke}" stroke-width="{weight:.2f}" '
            f'stroke-linecap="round" stroke-linejoin="round"><path d="{d}"/></g>'
        )
        x_cursor += (w + gap) * scale
    return "".join(elems)


def build_parchment_dial():
    parts = [
        '<svg xmlns="http://www.w3.org/2000/svg" width="512" height="512" viewBox="0 0 512 512">',
        '<defs>',
        '  <radialGradient id="parchment" cx="50%" cy="48%" r="54%">',
        '    <stop offset="0%" stop-color="#ebe0c2"/>',
        '    <stop offset="68%" stop-color="#d7c59d"/>',
        '    <stop offset="92%" stop-color="#b9a378"/>',
        '    <stop offset="100%" stop-color="#8b7550"/>',
        '  </radialGradient>',
        '</defs>',
        '<rect width="512" height="512" fill="#8b7550"/>',
        '<circle cx="256" cy="256" r="250" fill="url(#parchment)"/>',
        '<circle cx="256" cy="256" r="236" fill="none" stroke="#362f23" stroke-width="4.4"/>',
        '<circle cx="256" cy="256" r="224" fill="none" stroke="#6a5c44" stroke-width="1.6"/>',
        '<circle cx="256" cy="256" r="186" fill="none" stroke="#6d5e46" stroke-width="1.5"/>',
        '<circle cx="256" cy="256" r="102" fill="none" stroke="#7f6f54" stroke-width="1.2"/>',
    ]

    # Subtle antique paper speckles (deterministic LCG).
    state = 42197
    for _ in range(180):
        state = (state * 1664525 + 1013904223) & 0xFFFFFFFF
        x = (state / 4294967296.0) * 480.0 + 16.0
        state = (state * 1664525 + 1013904223) & 0xFFFFFFFF
        y = (state / 4294967296.0) * 480.0 + 16.0
        state = (state * 1664525 + 1013904223) & 0xFFFFFFFF
        r = 0.8 + (state / 4294967296.0) * 2.4
        parts.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="{r:.1f}" fill="#6e5a3b" opacity="0.11"/>')

    # Outer 72-tick degree track (every 5 deg).
    for i in range(72):
        deg = i * 5
        cardinal = deg % 90 == 0
        major = deg % 30 == 0
        mid = deg % 15 == 0
        inner = 196 if cardinal else (205 if major else (212 if mid else 218))
        color = "#b23222" if deg == 0 else "#221e18"
        width = 6.0 if cardinal else (3.8 if major else (2.4 if mid else 1.5))
        parts.append(line(polar(234, deg), polar(inner, deg), color, width))

    # 16-point vintage maritime compass rose (soft contrast so the 3D vermilion/blued-steel needle dominates).
    for i in range(8):
        deg = 22.5 + i * 45.0
        parts.append(poly([polar(78, deg), polar(13, deg - 22), (256, 256), polar(13, deg + 22)], "#9b8969"))
    for i in range(4):
        deg = 45.0 + i * 90.0
        parts.append(poly([polar(106, deg), polar(20, deg - 28), (256, 256)], "#5f523e"))
        parts.append(poly([polar(106, deg), polar(20, deg + 28), (256, 256)], "#9f8c6a"))
    for i in range(4):
        deg = i * 90.0
        dark = "#8d3425" if i == 0 else "#332c22"
        light = "#c6583e" if i == 0 else "#8b7a5d"
        parts.append(poly([polar(114, deg), polar(22, deg - 30), (256, 256)], dark))
        parts.append(poly([polar(114, deg), polar(22, deg + 30), (256, 256)], light))

    # Bold vector-path cardinal & intercardinal letters (Godot thorvg renders paths crisply).
    for deg, text, color, size, weight in (
        (0, "N", "#b23222", 48, 1.85),
        (90, "E", "#1a1814", 42, 1.70),
        (180, "S", "#1a1814", 42, 1.70),
        (270, "W", "#1a1814", 42, 1.65),
    ):
        x, y = polar(148, deg)
        parts.append(stamp_vector(text, x, y, size, color, weight))
    for deg, text in ((45, "NE"), (135, "SE"), (225, "SW"), (315, "NW")):
        x, y = polar(154, deg)
        parts.append(stamp_vector(text, x, y, 20, "#3d3528", 1.35))

    # Four subtle antique radium-cream cardinal pips (matched in compass_dial_lume.svg).
    for deg in (0, 90, 180, 270):
        x, y = polar(206, deg)
        r = 8.5 if deg == 0 else 6.0
        parts.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="{r:.1f}" fill="#d6e2b8" stroke="#3b3428" stroke-width="1.6"/>')

    parts.append('<circle cx="256" cy="256" r="18" fill="#5e4a2b" stroke="#2c2419" stroke-width="2"/>')
    parts.append('<circle cx="256" cy="256" r="8" fill="#b79557"/>')
    parts.append('</svg>')
    (ITEMS / "compass_dial.svg").write_text("\n".join(parts) + "\n", encoding="utf-8")


def build_lume_mask():
    parts = [
        '<svg xmlns="http://www.w3.org/2000/svg" width="512" height="512" viewBox="0 0 512 512">',
        '<rect width="512" height="512" fill="#000000"/>',
    ]
    for deg in (0, 90, 180, 270):
        x, y = polar(206, deg)
        r = 9.5 if deg == 0 else 6.8
        col = "#a8ce8c" if deg == 0 else "#779a64"
        parts.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="{r:.1f}" fill="{col}"/>')
    # Subtle lume accent on the N glyph and north index tick so dark orientation reads effortlessly.
    nx, ny = polar(148, 0)
    parts.append(stamp_vector("N", nx, ny, 48, "#82a86e", 1.4))
    parts.append(line(polar(232, 0), polar(196, 0), "#9ec480", 6.5))
    parts.append('</svg>')
    (ITEMS / "compass_dial_lume.svg").write_text("\n".join(parts) + "\n", encoding="utf-8")


def write_wav(path, rate, duration, fn):
    count = int(rate * duration)
    with wave.open(str(path), "wb") as wav:
        wav.setnchannels(1)
        wav.setsampwidth(2)
        wav.setframerate(rate)
        frames = bytearray()
        for i in range(count):
            s = max(-1.0, min(1.0, fn(i / rate)))
            frames += struct.pack("<h", int(round(32767 * s)))
        wav.writeframes(bytes(frames))


def build_audio():
    # Delicate machined brass knurl rub for smooth continuous bezel rotation (~0.12s pulse).
    state = 91823
    noise = []
    for _ in range(int(22050 * 0.14) + 1):
        state = (state * 1664525 + 1013904223) & 0xFFFFFFFF
        noise.append((state / 2147483648.0) - 1.0)

    def bezel_sample(t):
        idx = int(t * 22050)
        n = noise[idx] * 0.25 + noise[max(0, idx - 2)] * 0.25
        tone = sin(tau * 1860 * t) * 0.20 + sin(tau * 3140 * t) * 0.14
        env = (1.0 - exp(-260.0 * t)) * exp(-28.0 * t) * max(0.0, 1.0 - t / 0.12)
        return (tone + n * 0.45) * env * 0.65

    # Crisp delicate needle-against-crystal tick when extreme magnetic dip/jitter taps the glass.
    def glass_tap_sample(t):
        ping = sin(tau * 3680 * t) * 0.52 + sin(tau * 5940 * t) * 0.28 + sin(tau * 1420 * t) * 0.16
        env = (1.0 - exp(-3200.0 * t)) * exp(-78.0 * t) * max(0.0, 1.0 - t / 0.08)
        return ping * env * 0.72

    write_wav(ITEMS / "compass_bezel_turn.wav", 22050, 0.12, bezel_sample)
    write_wav(ITEMS / "compass_glass_tap.wav", 22050, 0.08, glass_tap_sample)


if __name__ == "__main__":
    ITEMS.mkdir(exist_ok=True)
    build_parchment_dial()
    build_lume_mask()
    build_audio()
    print("Baked compass dial SVGs and audio assets.")
