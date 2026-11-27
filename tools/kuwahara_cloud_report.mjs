import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { inflateSync } from 'node:zlib';

const presets = ['everyday', 'landscape'];
const edge = { x: 64, y: 420, width: 1000, height: 124, span: 6 };
const folds = { x: 120, y: 246, width: 735, height: 166, span: 16 };
const pan = { x: 64, y: 246, width: 1352, height: 298 };
const cliff = { x: 1744, y: 380, width: 144, height: 150 };
const edgeTileSize = 24;
const minEdgeGradient = 0.35;
const percentiles = [0.50, 0.95, 0.99];
const pngSignature = Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]);

function json(directory, name) {
    return JSON.parse(readFileSync(join(directory, name + '.json'), 'utf8'));
}

function pngRows(path, spec) {
    const data = readFileSync(path);
    if (!data.subarray(0, 8).equals(pngSignature) || data[24] !== 8 || data[25] !== 2 || data[28] !== 0
        || data.readUInt32BE(16) !== spec.width || data.readUInt32BE(20) !== spec.height) {
        throw new Error('Expected a native noninterlaced RGB8 replay PNG: ' + path);
    }
    const chunks = [];
    for (let at = 8; at < data.length;) {
        const size = data.readUInt32BE(at);
        if (data.toString('ascii', at + 4, at + 8) === 'IDAT') chunks.push(data.subarray(at + 8, at + 8 + size));
        at += size + 12;
    }
    const rows = inflateSync(Buffer.concat(chunks));
    if (rows.length !== (spec.width * 3 + 1) * spec.height) throw new Error('Invalid replay PNG length: ' + path);
    return rows;
}

function paeth(a, b, c) {
    const pa = Math.abs(b - c), pb = Math.abs(a - c), pc = Math.abs(a + b - 2 * c);
    if (pa <= pb && pa <= pc) return a;
    return pb <= pc ? b : c;
}

function unfilter(rows, start, length, above) {
    const mode = rows[start - 1];
    if (mode === 0) return;
    if (mode > 4) throw new Error('Unknown PNG filter: ' + mode);
    for (let byte = 0; byte < length; byte++) {
        const left = byte >= 3 ? rows[start + byte - 3] : 0;
        const top = above >= 0 ? rows[above + byte] : 0;
        const diagonal = above >= 0 && byte >= 3 ? rows[above + byte - 3] : 0;
        const predictor = mode === 1 ? left : mode === 2 ? top : mode === 3 ? (left + top) >> 1 : paeth(left, top, diagonal);
        rows[start + byte] += predictor;
    }
}

function luminance(directory, name, spec, lastRow) {
    const rows = pngRows(join(directory, name + '.png'), spec);
    const values = new Float32Array(spec.width * lastRow);
    const length = spec.width * 3, pitch = length + 1;
    for (let y = 0; y < lastRow; y++) {
        const start = y * pitch + 1;
        unfilter(rows, start, length, start - pitch);
        for (let x = 0; x < spec.width; x++) {
            const index = start + x * 3;
            values[y * spec.width + x] = 0.2126 * rows[index] + 0.7152 * rows[index + 1] + 0.0722 * rows[index + 2];
        }
    }
    return values;
}

function regionError(reference, image, width, region) {
    let total = 0;
    for (let y = region.y; y < region.y + region.height; y++) for (let x = region.x; x < region.x + region.width; x++) {
        const pixel = y * width + x;
        total += Math.abs(image[pixel] - reference[pixel]);
    }
    return total / (region.width * region.height);
}

function alignedContrast(reference, candidate, width, region) {
    let projection = 0, energy = 0;
    for (let y = region.y; y < region.y + region.height - region.span; y++) {
        for (let x = region.x; x < region.x + region.width - region.span; x++) {
            const start = y * width + x;
            for (const step of [region.span, region.span * width]) {
                const gradient = reference[start + step] - reference[start];
                energy += gradient * gradient;
                projection += gradient * (candidate[start + step] - candidate[start]);
            }
        }
    }
    if (energy === 0) throw new Error('The cloud region must contain visible brightness structure.');
    return projection / energy;
}

function reportStills(directories, spec) {
    const lastRow = pan.y + pan.height;
    const reference = luminance(directories[0], 'unpainted', spec, lastRow);
    const baselines = presets.map(preset => luminance(directories[0], preset, spec, lastRow));
    console.log('directory,preset,edge_contrast,fold_contrast,unpainted_luma_mae,cliff_luma_mae');
    for (const directory of directories) {
        const unpainted = luminance(directory, 'unpainted', spec, lastRow);
        const difference = regionError(reference, unpainted, spec.width, pan);
        for (const [index, preset] of presets.entries()) {
            const image = luminance(directory, preset, spec, lastRow);
            const measures = [alignedContrast(reference, image, spec.width, edge), alignedContrast(reference, image, spec.width, folds),
                difference, regionError(baselines[index], image, spec.width, cliff)];
            console.log([directory, preset, ...measures.map(value => value.toFixed(6))].join(','));
        }
    }
}

function panWarp(spec, region) {
    const focal = 0.5 * spec.height / Math.tan(spec.fov * Math.PI / 360);
    const yaw = spec.pan_span * Math.PI / (180 * (spec.pan_frames - 1));
    const cosine = Math.cos(yaw), sine = Math.sin(yaw);
    const centreX = spec.width / 2 - 0.5, centreY = spec.height / 2 - 0.5;
    const points = [];
    for (let y = region.y; y < region.y + region.height; y++) for (let x = region.x; x < region.x + region.width; x++) {
        const rayX = (x - centreX) / focal;
        const reciprocal = 1 / (cosine + sine * rayX);
        const oldX = focal * (cosine * rayX - sine) * reciprocal + centreX;
        const oldY = (y - centreY) * reciprocal + centreY;
        const left = Math.floor(oldX), top = Math.floor(oldY);
        points.push([y * spec.width + x, top * spec.width + left, oldX - left, oldY - top]);
    }
    return points;
}

function panError(previous, current, width, points) {
    let total = 0;
    for (const [now, old, x, y] of points) {
        total += Math.abs(current[now] - warpedLuma(previous, width, old, x, y));
    }
    return total / points.length;
}

function warpedLuma(image, width, start, x, y) {
    const top = image[start] + x * (image[start + 1] - image[start]);
    const below = image[start + width] + x * (image[start + width + 1] - image[start + width]);
    return top + y * (below - top);
}

function tileDisplacement(previous, current, width, points) {
    let xx = 0, xy = 0, yy = 0, xt = 0, yt = 0, mx = 0, my = 0, mt = 0;
    for (const [now, old, x, y] of points) {
        const gx = 0.25 * (current[now + 2] - current[now - 2]);
        const gy = 0.25 * (current[now + 2 * width] - current[now - 2 * width]);
        const change = current[now] - warpedLuma(previous, width, old, x, y);
        xx += gx * gx;
        xy += gx * gy;
        yy += gy * gy;
        xt += gx * change;
        yt += gy * change;
        mx += gx;
        my += gy;
        mt += change;
    }
    const count = points.length;
    xx -= mx * mx / count;
    xy -= mx * my / count;
    yy -= my * my / count;
    const power = 0.5 * (xx + yy + Math.hypot(xx - yy, 2 * xy));
    if (power < count * minEdgeGradient ** 2) return undefined;
    // Along-edge motion is underdetermined. Fit translation only along the dominant normal.
    const angle = 0.5 * Math.atan2(2 * xy, xx - yy);
    return Math.abs(Math.cos(angle) * (xt - mx * mt / count) + Math.sin(angle) * (yt - my * mt / count)) / power;
}

function edgeTiles(points) {
    const tiles = [];
    for (let y = 0; y + edgeTileSize <= edge.height; y += edgeTileSize) for (let x = 0; x + edgeTileSize <= edge.width; x += edgeTileSize) {
        const tile = [];
        for (let row = y; row < y + edgeTileSize; row++) {
            const first = row * edge.width + x;
            tile.push(...points.slice(first, first + edgeTileSize));
        }
        tiles.push(tile);
    }
    return tiles;
}

function panSamples(directory, preset, spec, points, tiles) {
    const lastRow = pan.y + pan.height + 3;
    const frames = [];
    const drift = [];
    let previous;
    for (let index = 0; index < spec.pan_frames; index++) {
        const name = preset + '-pan-' + String(index).padStart(3, '0');
        const current = luminance(directory, name, spec, lastRow);
        if (previous) {
            frames.push(points.map(region => panError(previous, current, spec.width, region)));
            for (const tile of tiles) {
                const shift = tileDisplacement(previous, current, spec.width, tile);
                if (shift !== undefined) drift.push(shift);
            }
        }
        previous = current;
    }
    return { frames, drift };
}

function quantiles(samples) {
    if (!samples.length || samples.some(value => !Number.isFinite(value))) throw new Error('Incomplete capture samples.');
    const sorted = [...samples].sort((a, b) => a - b);
    return percentiles.map(p => sorted[Math.ceil(p * sorted.length) - 1].toFixed(6));
}

function reportPan(directories, spec) {
    const regions = ['clouds', 'edge', 'folds'];
    const points = [pan, edge, folds].map(region => panWarp(spec, region));
    const tiles = edgeTiles(points[1]);
    console.log('directory,preset,measure,samples,mean,p50,p95,p99');
    for (const directory of directories) for (const preset of presets) {
        const { frames, drift } = panSamples(directory, preset, spec, points, tiles);
        for (const [index, region] of regions.entries()) {
            const samples = frames.map(row => row[index]);
            const mean = samples.reduce((sum, value) => sum + value, 0) / samples.length;
            console.log([directory, preset, region + '_luma_mae', samples.length, mean.toFixed(6), ...quantiles(samples)].join(','));
        }
        const mean = drift.reduce((sum, value) => sum + value, 0) / drift.length;
        console.log([directory, preset, 'edge_drift_pixels', drift.length, mean.toFixed(6), ...quantiles(drift)].join(','));
    }
}

function reportTiming(directories) {
    console.log('directory,preset,scope,samples,p50_ms,p95_ms,p99_ms');
    for (const directory of directories) for (const preset of presets) {
        const capture = json(directory, preset);
        const pairs = capture.gpu_oil_and_viewport_ms;
        if (pairs.some(row => !(row[0] > 0 && row[1] >= row[0]))) throw new Error('Invalid timings: ' + directory);
        for (const [index, scope] of ['oil', 'viewport'].entries()) {
            console.log([directory, preset, scope, pairs.length, ...quantiles(pairs.map(row => row[index]))].join(','));
        }
    }
}

const [mode, ...directories] = process.argv.slice(2);
if (!directories.length || !['stills', 'pan', 'timing'].includes(mode)) {
    throw new Error('Use kuwahara_cloud_report.mjs stills|pan|timing <replay directories...>.');
}
const spec = json(directories[0], 'view');
if (directories.some(directory => JSON.stringify(json(directory, 'view')) !== JSON.stringify(spec))) {
    throw new Error('Camera pose and render settings must match.');
}
if (mode === 'stills') reportStills(directories, spec);
else if (mode === 'pan') reportPan(directories, spec);
else reportTiming(directories);
