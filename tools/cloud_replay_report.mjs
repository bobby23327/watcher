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
const horizonMotions = ['Wind', 'Turn'];
const horizonContrastSpan = 12;

function readImage(directory, name, count = pixels) {
    const data = readFileSync(join(directory, name + '.rgba32f'));
    if (data.byteLength !== count * channels * Float32Array.BYTES_PER_ELEMENT) {
        throw new Error('Unexpected RGBA32F length for ' + join(directory, name));
    }
    return new Float32Array(data.buffer, data.byteOffset, count * channels);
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

function horizonFrame(directory, spec, motion, index) {
    const count = spec.cropWidth * spec.cropHeight;
    const image = readImage(directory, motion + '-' + String(index).padStart(2, '0'), count);
    return Float32Array.from({ length: count }, (_, pixel) => {
        const i = pixel * channels;
        return 0.2126 * image[i] + 0.7152 * image[i + 1] + 0.0722 * image[i + 2];
    });
}

function horizonWarp(spec, motion) {
    const focal = 0.5 * spec.height / Math.tan(spec.fov * Math.PI / 360);
    const yaw = motion === 'Turn' ? spec.turn : 0;
    const cosine = Math.cos(yaw);
    const sine = Math.sin(yaw);
    const centerX = spec.width / 2 - spec.x - 0.5;
    const centerY = spec.height / 2 - spec.y - 0.5;
    const points = [];
    for (let y = 1; y < spec.cropHeight - 1; y++) for (let x = 1; x < spec.cropWidth - 1; x++) {
        const rayX = (x - centerX) / focal;
        const inverseDepth = 1 / (cosine + sine * rayX);
        const oldX = focal * (cosine * rayX - sine) * inverseDepth + centerX;
        const oldY = (y - centerY) * inverseDepth + centerY;
        const left = Math.floor(oldX);
        const top = Math.floor(oldY);
        if (left < 0 || left >= spec.cropWidth - 1 || top < 0 || top >= spec.cropHeight - 1) {
            throw new Error('The horizon crop needs enough padding for the measured turn.');
        }
        points.push([y * spec.cropWidth + x, top * spec.cropWidth + left, oldX - left, oldY - top]);
    }
    return points;
}

function horizonResidual(previous, current, warp, stride) {
    let error = 0;
    for (const [index, start, x, y] of warp) {
        const top = previous[start] + x * (previous[start + 1] - previous[start]);
        const bottom = previous[start + stride] + x * (previous[start + stride + 1] - previous[start + stride]);
        error += Math.abs(current[index] - (top + y * (bottom - top)));
    }
    return error / warp.length;
}

function horizonContrast(image, spec) {
    let contrast = 0;
    for (let y = 0; y < spec.cropHeight - horizonContrastSpan; y++) for (let x = 0; x < spec.cropWidth - horizonContrastSpan; x++) {
        const i = y * spec.cropWidth + x;
        contrast += Math.abs(image[i] - image[i + horizonContrastSpan]);
        contrast += Math.abs(image[i] - image[i + horizonContrastSpan * spec.cropWidth]);
    }
    return contrast / (2 * (spec.cropWidth - horizonContrastSpan) * (spec.cropHeight - horizonContrastSpan));
}

function horizonStatistics(directory, spec, motion, warp) {
    let first = horizonFrame(directory, spec, motion, 0);
    const luminance = average(first);
    const contrast = horizonContrast(first, spec);
    const residuals = [];
    for (let frame = 1; frame < spec.frames; frame++) {
        const next = horizonFrame(directory, spec, motion, frame);
        const error = horizonResidual(first, next, warp, spec.cropWidth);
        if (!Number.isFinite(error)) throw new Error('Nonfinite value in horizon replay: ' + directory);
        residuals.push(error);
        first = next;
    }
    residuals.sort((a, b) => a - b);
    return [average(residuals), nearestRank(residuals, 0.95), luminance, contrast];
}

function reportHorizon(directories) {
    const specs = directories.map(directory => readFileSync(join(directory, 'horizon.json'), 'utf8'));
    if (specs.some(spec => spec !== specs[0])) throw new Error('Horizon replay settings must match.');
    const spec = JSON.parse(specs[0]);
    const filters = readdirSync(directories[0], { withFileTypes: true }).filter(entry => entry.isDirectory()).map(entry => entry.name);
    if (!filters.length) throw new Error('Expected horizon replay filter directories.');
    console.log('motion,filter,directory,frame_rgb_luma_mae,frame_mae_p95,first_mean_luminance,first_contrast_12px');
    for (const motion of horizonMotions) {
        const warp = horizonWarp(spec, motion);
        for (const directory of directories) for (const filter of filters) {
            const measures = horizonStatistics(join(directory, filter), spec, motion, warp);
            console.log([motion, filter, directory, ...measures.map(value => value.toFixed(7))].join(','));
        }
    }
}

const dischargeWidth = 480;
const dischargeHeight = 270;
const skyRows = 183;

function skyLuminance(directory, label) {
    const image = readImage(directory, label, dischargeWidth * dischargeHeight);
    return Float32Array.from({ length: skyRows * dischargeWidth }, (_, pixel) => {
        const i = pixel * channels;
        return 0.2126 * image[i] + 0.7152 * image[i + 1] + 0.0722 * image[i + 2];
    });
}

function dischargeFrame(directory, label, dark) {
    const frame = skyLuminance(directory, label);
    return frame.map((v, i) => Math.max(0, v - dark[i]));
}

function energyCentre(frame) {
    return frame.reduce((sum, value, i) => sum + value * (i % dischargeWidth + 0.5) / dischargeWidth, 0)
        / (average(frame) * frame.length);
}

function foregroundRetention(directory) {
    const gapDark = skyLuminance(directory, 'Gap-dark');
    const cloudDark = skyLuminance(directory, 'Foreground-dark');
    const gap = dischargeFrame(directory, 'Gap-lit', gapDark);
    const cloud = dischargeFrame(directory, 'Foreground-lit', cloudDark);
    const retained = [];
    for (let i = 0; i < gap.length; i++) {
        if (gap[i] > 0.025 && Math.abs(gapDark[i] - cloudDark[i]) > 0.025) retained.push(cloud[i] / gap[i]);
    }
    if (retained.length < 1000) throw new Error('Expected lit sky behind a visible foreground shower.');
    return nearestRank(retained.sort((a, b) => a - b), 0.50);
}

function reportDischarge(directory) {
    const dark = skyLuminance(directory, 'Inside-dark');
    const [left, right, deep, secondary, both] = ['left', 'right', 'deep', 'secondary', 'both']
        .map(label => dischargeFrame(directory, 'Inside-' + label, dark));
    const separation = energyCentre(right) - energyCentre(left);
    const deepRatio = average(deep) / average(left);
    const sameSource = average(right.map((v, i) => Math.abs(v - secondary[i]))) / average(right);
    const bothError = average(both.map((v, i) => Math.abs(v - left[i] - right[i]))) / average(both);
    const retained = foregroundRetention(directory);
    console.log(JSON.stringify({ separation, deepRatio, sameSource, bothError, retained }, null, 2));
    if (!(separation > 0.19 && deepRatio < 0.7 && sameSource < 0.025 && bothError < 0.035 && retained < 0.8)) {
        throw new Error('The cloud discharge lost its location, optical depth, foreground silhouette or independent sources.');
    }
}

const [mode, ...directories] = process.argv.slice(2);
if (mode === 'discharge' && directories.length === 1) reportDischarge(directories[0]);
else if (mode === 'timing' && directories.length) reportTiming(directories);
else if (mode === 'rails' && directories.length) {
    console.log('directory,edge_pixels,edge_rgb_mae,edge_rgb_p95,opaque_pixels,opaque_rgb_max');
    directories.forEach(reportRails);
} else if (mode === 'lighting' && directories.length === 2) {
    console.log('shot,linear_rgb_mae,rgb_error_p95,rgb_error_p99,relative_mean_brightness_change');
    for (const shot of cloudShots) {
        console.log([shot, ...lightingErrors(...directories.map(directory => readImage(directory, shot)))].join(','));
    }
} else if (mode === 'horizon' && directories.length) reportHorizon(directories);
else throw new Error('Use cloud_replay_report.mjs timing|rails|horizon <directories...> or lighting <baseline> <candidate> or discharge <directory>.');
