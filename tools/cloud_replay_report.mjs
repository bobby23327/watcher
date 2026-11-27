import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';

const width = 1920;
const height = 1080;
const pixels = width * height;
const channels = 4;
const phases = 8;
const railEdgeRadius = 2;
const percentiles = [0.5, 0.95, 0.99];
const cloudShots = ['FairDeck', 'LowSun', 'SquallDeck', 'Mammatus', 'Supercell'];

function readImage(directory, name) {
    const data = readFileSync(join(directory, name + '.rgba32f'));
    if (data.byteLength !== pixels * channels * Float32Array.BYTES_PER_ELEMENT) {
        throw new Error('Unexpected RGBA32F length for ' + join(directory, name));
    }
    return new Float32Array(data.buffer, data.byteOffset, pixels * channels);
}

function nearestRank(values, fraction) {
    return values[Math.ceil(fraction * values.length) - 1];
}

function timing(directory, name) {
    const lines = readFileSync(join(directory, name), 'utf8').trim().split(/\r?\n/);
    if (lines.shift() !== 'frame,history_reset,trace_ms,composite_ms,msaa_ms,cloud_ms') {
        throw new Error('Unknown cloud timing CSV: ' + join(directory, name));
    }
    return lines.map(line => {
        const stages = line.split(',').slice(2).map(Number);
        if (stages.length !== 4 || stages.some(value => !Number.isFinite(value) || value <= 0)) {
            throw new Error('Invalid timing row: ' + line);
        }
        return stages;
    });
}

function reportTiming(directories) {
    const shots = readdirSync(directories[0]).filter(name => name.endsWith('.csv')).sort();
    if (!shots.length) throw new Error('The first directory has no replay timing CSV files.');
    console.log('shot,directory,stage,n,p50_ms,p95_ms,p99_ms');
    for (const shot of shots) for (const directory of directories) {
        const rows = timing(directory, shot);
        for (const [index, stage] of ['trace', 'composite', 'msaa', 'total'].entries()) {
            const samples = rows.map(row => row[index]).sort((a, b) => a - b);
            const values = percentiles.map(p => nearestRank(samples, p).toFixed(3));
            console.log([shot.slice(0, -4), directory, stage, samples.length, ...values].join(','));
        }
    }
}

function rgbSum(image, index) {
    return image[index] + image[index + 1] + image[index + 2];
}

function rgbError(image, reference, index, visibility = 1) {
    let sum = 0;
    for (let channel = 0; channel < 3; channel++) {
        sum += Math.abs(image[index + channel] - reference[index + channel] * visibility);
    }
    return sum / 3;
}

function railMask(mask, clear) {
    const visibility = new Float32Array(pixels);
    for (let pixel = 0; pixel < pixels; pixel++) {
        const index = pixel * channels;
        const sky = rgbSum(clear, index);
        if (sky <= 0.001) throw new Error('The rail mask requires a visible clear sky.');
        visibility[pixel] = Math.max(0, Math.min(1, rgbSum(mask, index) / sky));
    }
    return visibility;
}

function nearRail(visibility, pixel) {
    const column = pixel % width;
    if (visibility[pixel] < 0.98) return true;
    for (let offset = 1; offset <= railEdgeRadius; offset++) {
        if ((column >= offset && visibility[pixel - offset] < 0.98)
            || (column < width - offset && visibility[pixel + offset] < 0.98)
            || (pixel >= width * offset && visibility[pixel - width * offset] < 0.98)
            || (pixel < pixels - width * offset && visibility[pixel + width * offset] < 0.98)) return true;
    }
    return false;
}

function railErrors(directory, phase, open, clear) {
    const actual = readImage(directory, 'rails-' + phase);
    const visibility = railMask(readImage(directory, 'mask-' + phase), clear);
    const edges = [];
    let opaqueMax = 0;
    let opaquePixels = 0;
    for (let pixel = 0; pixel < pixels; pixel++) {
        const sky = visibility[pixel];
        const index = pixel * channels;
        if (sky <= 0.001) {
            opaquePixels++;
            opaqueMax = Math.max(opaqueMax, rgbError(actual, open, index, 0));
        }
        else if (nearRail(visibility, pixel)) edges.push(rgbError(actual, open, index, sky));
    }
    if (!edges.length || !opaquePixels) throw new Error('Expected both silhouettes and opaque coverage.');
    return { edges, opaqueMax, opaquePixels };
}

function average(values) {
    return values.reduce((sum, value) => sum + value, 0) / values.length;
}

function reportRails(directory) {
    const open = readImage(directory, 'rails-open');
    const clear = readImage(directory, 'sky-open');
    const errors = Array.from({ length: phases }, (_, phase) => railErrors(directory, phase, open, clear));
    const all = errors.flatMap(error => error.edges).sort((a, b) => a - b);
    const opaque = Math.max(...errors.map(error => error.opaqueMax));
    const opaqueCount = errors.reduce((sum, error) => sum + error.opaquePixels, 0);
    console.log([directory, all.length, average(all), nearestRank(all, 0.95), opaqueCount, opaque].join(','));
}

function lightingErrors(reference, candidate) {
    const errors = new Float32Array(pixels);
    let energy = 0;
    let change = 0;
    for (let pixel = 0; pixel < pixels; pixel++) {
        const index = pixel * channels;
        const referenceBrightness = rgbSum(reference, index);
        energy += referenceBrightness;
        change += rgbSum(candidate, index) - referenceBrightness;
        errors[pixel] = rgbError(candidate, reference, index);
    }
    errors.sort();
    return [average(errors), nearestRank(errors, 0.95), nearestRank(errors, 0.99), change / energy];
}

const [mode, ...directories] = process.argv.slice(2);
if (mode === 'timing' && directories.length) reportTiming(directories);
else if (mode === 'rails' && directories.length) {
    console.log('directory,edge_pixels,edge_rgb_mae,edge_rgb_p95,opaque_pixels,opaque_rgb_max');
    directories.forEach(reportRails);
} else if (mode === 'lighting' && directories.length === 2) {
    console.log('shot,linear_rgb_mae,rgb_error_p95,rgb_error_p99,relative_mean_brightness_change');
    for (const shot of cloudShots) {
        console.log([shot, ...lightingErrors(...directories.map(directory => readImage(directory, shot)))].join(','));
    }
} else {
    throw new Error('Use cloud_replay_report.mjs timing|rails <directories...> or lighting <baseline> <candidate>.');
}
