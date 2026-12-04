import { hash, weave, writeInkAtlas } from '../skin/build_sea_ink_atlas.mjs';

const gradients = Array.from({ length: 8 }, (_, i) => {
    const angle = i * Math.PI / 4;
    return [Math.cos(angle), Math.sin(angle)];
});
const wrap = (value, period) => ((value % period) + period) % period;
const lerp = (a, b, t) => a + (b - a) * t;
const fade = t => t * t * t * (t * (6 * t - 15) + 10);

function perlin(u, v, period, seed) {
    const x = u * period;
    const y = v * period;
    const left = Math.floor(x);
    const top = Math.floor(y);
    const fx = x - left;
    const fy = y - top;
    const dot = (dx, dy) => {
        const key = hash(wrap(left + dx, period), wrap(top + dy, period), seed);
        const [gx, gy] = gradients[Math.floor(key * gradients.length)];
        return gx * (fx - dx) + gy * (fy - dy);
    };
    return lerp(lerp(dot(0, 0), dot(1, 0), fade(fx)), lerp(dot(0, 1), dot(1, 1), fade(fx)), fade(fy));
}

function cloud(u, v) {
    const swell = perlin(u, v, 3, 7351);
    return 0.5 + 0.64 * swell + 0.24 * perlin(u + swell * 0.17, v, 7, 2957)
        + 0.12 * perlin(u, v, 15, 1583);
}

function cellRidge(u, v, columns, rows, seed) {
    const x = u * columns;
    const y = v * rows;
    const left = Math.floor(x);
    const top = Math.floor(y);
    let nearest = Infinity;
    let next = Infinity;
    for (let row = top - 1; row <= top + 1; row++) {
        for (let column = left - 1; column <= left + 1; column++) {
            const px = wrap(column, columns);
            const py = wrap(row, rows);
            const dx = column + 0.21 + 0.58 * hash(px, py, seed) - x;
            const dy = row + 0.21 + 0.58 * hash(px, py, seed + 197) - y;
            const distance = dx * dx + dy * dy;
            next = Math.min(next, Math.max(nearest, distance));
            nearest = Math.min(nearest, distance);
        }
    }
    return 1 - Math.min(1, 2.1 * (Math.sqrt(next) - Math.sqrt(nearest)));
}

function fibre(u, v) {
    const bend = 0.01 * perlin(u, v, 7, 7177);
    const capillary = cellRidge(u, v - u + bend, 38, 104, 6899);
    return 0.68 * capillary + 0.32 * cellRidge(u, v, 106, 147, 1459);
}

writeInkAtlas(new URL('ui_ink_atlas.png', import.meta.url), cloud, fibre,
    (x, y) => 0.5 + 0.20 * (weave(x, y) - 0.5));
