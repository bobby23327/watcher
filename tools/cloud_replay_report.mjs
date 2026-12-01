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
const pairedShots = [...cloudShots, 'CameraCut', 'Rails'];
const p95ReductionShots = new Set(['SquallDeck', 'Supercell', 'CameraCut']);
const horizonMotions = ['Wind', 'Turn'];
const horizonContrastSpan = 12;
const silhouetteMaeLimit = 0.00517;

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
    let precedingFrame = -1;
    return lines.map(line => {
        const [frameLabel, reset, ...times] = line.split(',');
        const frame = Number(frameLabel);
        const stages = times.map(Number);
        if (!Number.isSafeInteger(frame) || frame <= precedingFrame || !/^[A-Za-z]+$/.test(reset)
            || stages.length !== 4 || stages.some(value => !Number.isFinite(value) || value <= 0)) {
            throw new Error('Invalid timing row: ' + line);
        }
        precedingFrame = frame;
        return { frame, reset, stages };
    });
}

function reportTiming(directories) {
    const shots = readdirSync(directories[0]).filter(name => name.endsWith('.csv')).sort();
    if (!shots.length) throw new Error('The first directory has no replay timing CSV files.');
    console.log('shot,directory,stage,n,p50_ms,p95_ms,p99_ms');
    for (const shot of shots) for (const directory of directories) {
        const rows = timing(directory, shot);
        for (const [index, stage] of ['trace', 'composite', 'msaa', 'total'].entries()) {
            const samples = rows.map(row => row.stages[index]).sort((a, b) => a - b);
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

function railsStatistics(directory) {
    const open = readImage(directory, 'rails-open');
    const clear = readImage(directory, 'sky-open');
    const errors = Array.from({ length: phases }, (_, phase) => railErrors(directory, phase, open, clear));
    const all = errors.flatMap(error => error.edges).sort((a, b) => a - b);
    const opaque = Math.max(...errors.map(error => error.opaqueMax));
    const opaqueCount = errors.reduce((sum, error) => sum + error.opaquePixels, 0);
    const result = [all.length, average(all), nearestRank(all, 0.95), opaqueCount, opaque];
    if (result.some(value => !Number.isFinite(value))) throw new Error('Nonfinite rail error: ' + directory);
    return result;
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

function readJson(directory, name) {
    return JSON.parse(readFileSync(join(directory, name + '.json'), 'utf8'));
}

function requireReplaySettings(directories) {
    const settings = directories.map(directory => readJson(directory, 'replay'));
    const expected = {
        width, height, renderScale: 1, msaa: 'Msaa2X', driver: 'd3d12', renderer: 'forward_plus',
        vsync: 'Disabled', warmupFrames: 48, timingFrames: 120,
    };
    for (const [index, observed] of settings.entries()) {
        for (const [key, value] of Object.entries(expected)) {
            if (observed[key] !== value) throw new Error(`${directories[index]} ${key} must be ${value}, got ${observed[key]}.`);
        }
        if (observed.gpu !== 'NVIDIA GeForce RTX 4060' || !observed.godot || !observed.gpuApi) {
            throw new Error(`${directories[index]} requires an identified RTX 4060, D3D12 API and Godot build.`);
        }
        for (const key of ['gpu', 'godot', 'gpuApi']) {
            if (observed[key] !== settings[0][key]) throw new Error(`${directories[index]} has a different ${key}.`);
        }
    }
}

function pairedP95(directory, shot, reset) {
    const samples = timing(directory, shot + '.csv');
    if (samples.length !== 120 || samples.some((row, index) => row.reset !== reset || row.frame !== samples[0].frame + index)) {
        throw new Error(`${directory} ${shot} requires 120 consecutive ${reset} timing samples.`);
    }
    return nearestRank(samples.map(row => row.stages[3]).sort((a, b) => a - b), 0.95);
}

function checkPairedTiming(directories, failures) {
    console.log('shot,pair,baseline_p95_ms,candidate_p95_ms,change_pct,pass');
    for (const shot of pairedShots) for (const [baseline, candidate, label] of [[0, 1, 'A1/B1'], [3, 2, 'A2/B2']]) {
        const reset = shot === 'CameraCut' ? 'Camera' : 'None';
        const a = pairedP95(directories[baseline], shot, reset);
        const b = pairedP95(directories[candidate], shot, reset);
        const improved = p95ReductionShots.has(shot) ? b < a : b <= a;
        console.log([shot, label, a.toFixed(6), b.toFixed(6), ((b / a - 1) * 100).toFixed(2), improved].join(','));
        if (!improved) failures.push(`${label} ${shot} GPU P95 (${a.toFixed(3)} → ${b.toFixed(3)} ms)`);
    }
}

function checkHorizonImprovement(directories, failures) {
    const specs = directories.map(directory => readFileSync(join(directory, 'horizon.json'), 'utf8'));
    if (specs[0] !== specs[1]) throw new Error('Horizon replay settings must match.');
    const spec = JSON.parse(specs[0]);
    if (spec.width !== width || spec.height !== height || spec.frames !== 36) {
        throw new Error('Phase one requires the 1080p 36-frame horizon replay.');
    }
    console.log('horizon_motion,baseline_mean_luma_error,candidate_mean_luma_error,pass');
    for (const motion of horizonMotions) {
        const warp = horizonWarp(spec, motion);
        const [a, b] = directories.map(directory => horizonStatistics(join(directory, 'Unpainted'), spec, motion, warp)[0]);
        console.log([motion, a.toFixed(7), b.toFixed(7), b < a].join(','));
        if (!(b < a)) failures.push(`far-cloud ${motion} luminance error (${a.toFixed(7)} → ${b.toFixed(7)})`);
    }
}

function stabilityRows(report, label, frameCount, start = 0) {
    const rows = report.samples.filter(sample => sample.Case === label);
    if (rows.length !== frameCount || rows.some((row, index) => row.Frame !== start + index)) {
        throw new Error(`${label} requires ${frameCount} consecutive rendered frames from ${start}.`);
    }
    for (const row of rows) for (const delta of [row.Step, row.FromFirst, row.Reference]) {
        if (!Number.isFinite(row.Mean) || row.Mean < 0 || !Number.isFinite(delta.Mad) || delta.Mad < 0
            || !Number.isFinite(delta.Max) || delta.Max < delta.Mad || !Number.isFinite(delta.PercentOverOneHundredth)
            || delta.PercentOverOneHundredth < 0 || delta.PercentOverOneHundredth > 100) {
            throw new Error(`Invalid linear luminance metrics in ${label}, frame ${row.Frame}.`);
        }
    }
    return rows;
}

function requireStabilitySize(rows, expectedWidth, expectedHeight) {
    for (const row of rows) {
        if (row.Width !== expectedWidth || row.Height !== expectedHeight) {
            throw new Error(`${row.Case} expected ${expectedWidth}×${expectedHeight}, read ${row.Width}×${row.Height}.`);
        }
    }
}

const frozenMadLimit = 0.00001;
const frozenPeakLimit = 0.001;
const viewportPeakLimit = 0.02;
const dischargeTransitionLimit = 0.002;
const visibleSignalMinimum = 0.001;
const cutFirstFrameLimit = 0.005;
const cutSettledLimit = 0.001;
const zoomFrameLimit = 0.02;
const riseInFarRainMinimum = 0.005;
const occludedRainLimit = 0.001;

function reportStabilityCheck(label, value, limit, pass, failures) {
    console.log([label, value, limit, pass].join(','));
    if (!pass) failures.push(`${label} (${value}, limit ${limit})`);
}

function checkFrozenLuminance(rows, label, failures, measure = 'FromFirst', peakLimit = frozenPeakLimit) {
    const mad = Math.max(...rows.map(row => row[measure].Mad));
    const peak = Math.max(...rows.map(row => row[measure].Max));
    reportStabilityCheck(label + '-mad', mad, frozenMadLimit, mad <= frozenMadLimit, failures);
    reportStabilityCheck(label + '-max', peak, peakLimit, peak <= peakLimit, failures);
}

function checkMotionStability(report, failures) {
    const [cut] = stabilityRows(report, 'CameraCutControl', 1);
    reportStabilityCheck('CameraCut-visible', cut.Reference.Mad, cutFirstFrameLimit, cut.Reference.Mad > cutFirstFrameLimit, failures);
    for (const row of stabilityRows(report, 'CameraCut', 5)) {
        const limit = row.Frame === 4 ? cutSettledLimit : cutFirstFrameLimit;
        reportStabilityCheck(`CameraCut-${row.Frame}-target-mad`, row.Reference.Mad, limit, row.Reference.Mad <= limit, failures);
    }
    const zoom = stabilityRows(report, 'Zoom', 24);
    const worst = Math.max(...zoom.map(row => row.Reference.Mad));
    reportStabilityCheck('Zoom-target-mad', worst, zoomFrameLimit, worst <= zoomFrameLimit, failures);
    const traces = report.zoomTraces;
    reportStabilityCheck('Zoom-full-traces', traces.Full, 0, traces.Full === 0, failures);
    reportStabilityCheck('Zoom-checkerboard-traces', traces.Checkerboard, zoom.length, traces.Checkerboard === zoom.length, failures);
}

function checkRainStability(report, failures) {
    const [far] = stabilityRows(report, 'RainFarControl', 1);
    reportStabilityCheck('RainFar-visible', far.Reference.Mad, riseInFarRainMinimum, far.Reference.Mad >= riseInFarRainMinimum, failures);
    const near = stabilityRows(report, 'RainOcclusion', 5);
    const residual = Math.max(...near.map(row => row.Reference.Max));
    reportStabilityCheck('RainNear-opaque-max', residual, occludedRainLimit, residual <= occludedRainLimit, failures);
}

function checkViewportStability(report, failures) {
    const viewports = [
        ['ViewportOriginal', width, height], ['ViewportOdd', 641, 361], ['ViewportNarrowWidth', 4, 361],
        ['ViewportNarrowHeight', 641, 4], ['ViewportRestored', width, height],
    ];
    for (const [label, expectedWidth, expectedHeight] of viewports) {
        const [lit] = stabilityRows(report, label + 'Flash', 1);
        reportStabilityCheck(label + '-flash-visible', lit.Reference.Mad, visibleSignalMinimum, lit.Reference.Mad >= visibleSignalMinimum, failures);
        const frames = stabilityRows(report, label, 5);
        requireStabilitySize([lit, ...frames], expectedWidth, expectedHeight);
        checkFrozenLuminance(frames, label, failures, 'Reference', viewportPeakLimit);
    }
}

function checkStability(directory, failures) {
    const report = readJson(directory, 'stability');
    requireStabilitySize(report.samples.filter(row => !row.Case.startsWith('Viewport')), width, height);
    console.log('stability_check,value,limit,pass');
    for (const label of ['FrozenNoFlash', 'FrozenPrimaryFlash', 'FrozenSecondaryFlash']) {
        const rows = stabilityRows(report, label, 9, 1);
        checkFrozenLuminance(rows, label, failures);
        if (label !== 'FrozenNoFlash') {
            const signal = Math.min(...rows.map(row => row.Reference.Mad));
            reportStabilityCheck(label + '-visible', signal, visibleSignalMinimum, signal >= visibleSignalMinimum, failures);
            for (const transition of ['Onset', 'Release']) {
                const [row] = stabilityRows(report, label + transition, 1);
                const error = row.Reference.Mad;
                reportStabilityCheck(label + transition + '-mad', error, dischargeTransitionLimit, error <= dischargeTransitionLimit, failures);
            }
        }
    }
    checkMotionStability(report, failures);
    checkRainStability(report, failures);
    checkViewportStability(report, failures);
}

function requireNoFailures(failures) {
    if (failures.length) throw new Error('Cloud replay failed:\n' + failures.join('\n'));
}

function reportPhaseOne(directories) {
    const [a1, b1] = directories;
    const images = [a1, b1].map(directory => join(directory, 'images'));
    const horizons = [a1, b1].map(directory => join(directory, 'horizon'));
    const stability = join(b1, 'stability');
    requireReplaySettings([...directories, ...images, ...horizons, stability]);
    const failures = [];
    checkPairedTiming(directories, failures);
    const [, aMae] = railsStatistics(images[0]);
    const [, bMae] = railsStatistics(images[1]);
    console.log('baseline_edge_rgb_mae,candidate_edge_rgb_mae,limit,pass');
    console.log([aMae, bMae, silhouetteMaeLimit, bMae <= silhouetteMaeLimit].join(','));
    if (bMae > silhouetteMaeLimit) failures.push(`silhouette RGB MAE (${bMae}, limit ${silhouetteMaeLimit})`);
    checkHorizonImprovement(horizons, failures);
    checkStability(stability, failures);
    requireNoFailures(failures);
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
    directories.forEach(directory => console.log([directory, ...railsStatistics(directory)].join(',')));
} else if (mode === 'lighting' && directories.length === 2) {
    console.log('shot,linear_rgb_mae,rgb_error_p95,rgb_error_p99,relative_mean_brightness_change');
    for (const shot of cloudShots) {
        console.log([shot, ...lightingErrors(...directories.map(directory => readImage(directory, shot)))].join(','));
    }
} else if (mode === 'horizon' && directories.length) reportHorizon(directories);
else if (mode === 'stability' && directories.length === 1) {
    const failures = [];
    checkStability(directories[0], failures);
    requireNoFailures(failures);
} else if (mode === 'phase1' && directories.length === 4) reportPhaseOne(directories);
else throw new Error('Use cloud_replay_report.mjs timing|rails|horizon <directories...>, lighting <A> <B>, ' +
    'discharge|stability <directory>, or phase1 <A1> <B1> <B2> <A2>.');
