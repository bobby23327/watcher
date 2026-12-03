import { pathToFileURL } from 'node:url';
import { writeFileSync } from 'node:fs';
import { deflateSync } from 'node:zlib';

const ATLAS_SIZE = 512;
const DITHER_SIZE = 128;
const DITHER_SEED = 42163;
const TAU = Math.PI * 2;

function hash(x, y, seed) {
    let value = Math.imul(x + seed, 0x9e3779b1) ^ Math.imul(y - seed, 0x85ebca77);
    value = Math.imul(value ^ (value >>> 15), 0xc2b2ae3d);
    return ((value ^ (value >>> 16)) >>> 0) / 0x100000000;
}

function lerp(a, b, progress) {
    return a + (b - a) * progress;
}

function smooth(progress) {
    return progress * progress * (3 - 2 * progress);
}

function periodicNoise(u, v, columns, rows, seed) {
    const x = u * columns;
    const y = v * rows;
    const left = Math.floor(x);
    const top = Math.floor(y);
    const fx = smooth(x - left);
    const fy = smooth(y - top);
    const at = (i, j) => hash((i % columns + columns) % columns, (j % rows + rows) % rows, seed);
    const upper = lerp(at(left, top), at(left + 1, top), fx);
    const lower = lerp(at(left, top + 1), at(left + 1, top + 1), fx);
    return lerp(upper, lower, fy);
}

function cloud(u, v) {
    const swell = periodicNoise(u, v, 3, 3, 73429);
    const wash = periodicNoise(u + 0.16 * swell, v, 7, 5, 31763);
    const granulation = periodicNoise(u, v, 15, 13, 80701);
    return 0.62 * swell + 0.28 * wash + 0.10 * granulation;
}

function inkFibre(u, v) {
    const bend = 0.03 * periodicNoise(u, v, 6, 5, 45691);
    const longFibre = periodicNoise(u + 0.41 * bend, v - u + bend, 72, 208, 70823);
    const shortFibre = periodicNoise(u, v, 215, 132, 10597);
    return 0.72 * longFibre + 0.28 * shortFibre;
}

function weave(x, y) {
    // Pack the signed four-texel weave from BakeImpasto.cs around a neutral 0.5.
    return 0.5 + 0.5 * Math.sin(TAU * x / 4) * Math.sin(TAU * y / 4);
}

function gaussianStencil() {
    const stencil = [];
    const radius = 5;
    const sigma = 1.5;
    for (let y = -radius; y <= radius; y++) {
        for (let x = -radius; x <= radius; x++) {
            const weight = Math.round(4096 * Math.exp(-(x * x + y * y) / (2 * sigma * sigma)));
            stencil.push({ x, y, weight });
        }
    }
    return stencil;
}

const STENCIL = gaussianStencil();

function changePixel(mask, density, pixel, occupied) {
    mask[pixel] = occupied;
    const delta = occupied ? 1 : -1;
    const x = pixel % DITHER_SIZE;
    const y = Math.floor(pixel / DITHER_SIZE);
    for (const offset of STENCIL) {
        const px = (x + offset.x + DITHER_SIZE) % DITHER_SIZE;
        const py = (y + offset.y + DITHER_SIZE) % DITHER_SIZE;
        density[py * DITHER_SIZE + px] += delta * offset.weight;
    }
}

function findExtreme(mask, density, occupied) {
    let bestPixel = -1;
    let bestScore = Infinity;
    const order = occupied ? -1 : 1;
    for (let pixel = 0; pixel < mask.length; pixel++) {
        const score = order * density[pixel];
        if (mask[pixel] === occupied && score < bestScore) {
            bestPixel = pixel;
            bestScore = score;
        }
    }
    return bestPixel;
}

function spreadSeed(mask, density, count) {
    const seeds = Array.from(mask.keys()).sort((a, b) => hash(a, 0, DITHER_SEED) - hash(b, 0, DITHER_SEED));
    for (let index = 0; index < count; index++) {
        changePixel(mask, density, seeds[index], 1);
    }
    for (;;) {
        const cluster = findExtreme(mask, density, 1);
        changePixel(mask, density, cluster, 0);
        const hole = findExtreme(mask, density, 0);
        if (density[hole] >= density[cluster]) {
            changePixel(mask, density, cluster, 1);
            return;
        }
        changePixel(mask, density, hole, 1);
    }
}

function blueNoise() {
    const pixels = DITHER_SIZE * DITHER_SIZE;
    const seedCount = Math.floor(pixels / 10);
    const mask = new Uint8Array(pixels);
    const density = new Int32Array(pixels);
    const ranks = new Uint8Array(pixels);
    spreadSeed(mask, density, seedCount);
    const seedMask = mask.slice();
    const seedDensity = density.slice();

    // Ranking both sides of the relaxed seed preserves spacing at distant thresholds.
    for (let rank = seedCount - 1; rank >= 0; rank--) {
        const cluster = findExtreme(mask, density, 1);
        ranks[cluster] = Math.floor(256 * rank / pixels);
        changePixel(mask, density, cluster, 0);
    }
    for (let rank = seedCount; rank < pixels; rank++) {
        const hole = findExtreme(seedMask, seedDensity, 0);
        ranks[hole] = Math.floor(256 * rank / pixels);
        changePixel(seedMask, seedDensity, hole, 1);
    }
    return ranks;
}

function atlasRows(dither, cloudNoise, fibreNoise, weaveNoise) {
    const rowSize = 1 + ATLAS_SIZE * 4;
    const rows = Buffer.alloc(rowSize * ATLAS_SIZE);
    for (let y = 0; y < ATLAS_SIZE; y++) {
        for (let x = 0; x < ATLAS_SIZE; x++) {
            const u = x / ATLAS_SIZE;
            const v = y / ATLAS_SIZE;
            const pixel = y * rowSize + 1 + x * 4;
            rows[pixel] = Math.round(255 * cloudNoise(u, v));
            rows[pixel + 1] = Math.round(255 * fibreNoise(u, v));
            rows[pixel + 2] = Math.round(255 * weaveNoise(x, y));
            rows[pixel + 3] = dither[(y % DITHER_SIZE) * DITHER_SIZE + x % DITHER_SIZE];
        }
    }
    return rows;
}

function crc32(bytes) {
    let checksum = 0xffffffff;
    for (const byte of bytes) {
        checksum ^= byte;
        for (let bit = 0; bit < 8; bit++) {
            checksum = (checksum >>> 1) ^ ((checksum & 1) ? 0xedb88320 : 0);
        }
    }
    return (checksum ^ 0xffffffff) >>> 0;
}

function pngChunk(type, data) {
    const chunk = Buffer.alloc(data.length + 12);
    chunk.writeUInt32BE(data.length, 0);
    chunk.write(type, 4, 4, 'ascii');
    data.copy(chunk, 8);
    chunk.writeUInt32BE(crc32(chunk.subarray(4, data.length + 8)), data.length + 8);
    return chunk;
}

function encodeAtlas(rows) {
    const header = Buffer.alloc(13);
    header.writeUInt32BE(ATLAS_SIZE, 0);
    header.writeUInt32BE(ATLAS_SIZE, 4);
    header[8] = 8;
    header[9] = 6;
    return Buffer.concat([
        Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
        pngChunk('IHDR', header),
        pngChunk('IDAT', deflateSync(rows, { level: 9 })),
        pngChunk('IEND', Buffer.alloc(0)),
    ]);
}

export function writeInkAtlas(output, cloudNoise = cloud, fibreNoise = inkFibre, weaveNoise = weave) {
    writeFileSync(output, encodeAtlas(atlasRows(blueNoise(), cloudNoise, fibreNoise, weaveNoise)));
}

export { hash, weave };

if (process.argv[1] && pathToFileURL(process.argv[1]).href === import.meta.url) {
    writeInkAtlas(new URL('sea_ink_atlas.png', import.meta.url));
}
