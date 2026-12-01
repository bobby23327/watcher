import { readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const runOrder = ['A1', 'B1', 'B2', 'A2'];
const visualOrder = ['A1', 'B1'];
const settings = ['schema_version', 'scene', 'route', 'mode', 'width', 'height', 'msaa', 'scale', 'engine',
    'driver', 'adapter', 'device_api', 'debug', 'fixed_fps', 'warmup_frames', 'rate', 'seed', 'hour',
    'preset', 'process', 'paint', 'hdr_2d', 'fog', 'shore_spray'];
const gpuBudgetMs = 0;
const wallBudgetMs = 1;
const eyeToleranceMeters = 0.08;
const airTolerance = 0.08;
const phaseClockToleranceSeconds = 0.025;
const expectedFeatures = { off: 'Off', sun: 'SolarStreaks', field: 'SharedField', porch: 'PorchWetness', all: 'All' };

function requireMatch(condition, message) {
    if (!condition) throw new Error(message);
}

function distribution(samples) {
    requireMatch(samples.length > 0 && samples.every(value => Number.isFinite(value) && value > 0),
        'Timing samples must be finite and positive.');
    const sorted = samples.toSorted((a, b) => a - b);
    const percentile = p => sorted[Math.ceil(p * sorted.length) - 1];
    return {
        frames: sorted.length, mean: samples.reduce((sum, value) => sum + value, 0) / samples.length,
        p50: percentile(0.50), p95: percentile(0.95), p99: percentile(0.99), maximum: sorted.at(-1),
    };
}

function deltas(before, after) {
    return { mean: after.mean - before.mean, p95: after.p95 - before.p95, p99: after.p99 - before.p99 };
}

function closePoint(left, right) {
    return left?.length === 3 && right?.length === 3 &&
        Math.hypot(...left.map((coordinate, axis) => coordinate - right[axis])) <= eyeToleranceMeters;
}

function assertMatchingFrame(a, b, label) {
    const matches = {
        frame: a.frame === b.frame,
        phase: a.phase === b.phase,
        eye: closePoint(a.eye, b.eye),
        aim: closePoint(a.aim, b.aim),
        environment_seconds: Math.abs(a.environment_seconds - b.environment_seconds) <= phaseClockToleranceSeconds,
        wave_seconds: Math.abs(a.wave_seconds - b.wave_seconds) <= phaseClockToleranceSeconds,
        local_rain_mm_h: Math.abs(a.local_rain_mm_h - b.local_rain_mm_h) <= airTolerance,
        aimed_rain_mm_h: Math.abs(a.aimed_rain_mm_h - b.aimed_rain_mm_h) <= airTolerance,
        wind_mps: Math.abs(a.wind_mps - b.wind_mps) <= airTolerance,
        front_meters: a.front_meters === b.front_meters,
        sheltered: a.sheltered === b.sheltered,
        door_opening: a.door_opening === b.door_opening,
    };
    const different = Object.keys(matches).filter(key => !matches[key]);
    requireMatch(different.length === 0, `${label}: fixed replay diverged at frame ${a.frame} (${different.join(', ')}).`);
}

function readRun(directory, label) {
    const evidence = JSON.parse(readFileSync(join(directory, label, 'replay.json'), 'utf8'));
    requireMatch(evidence.schema_version === 1 && settings.every(key => Object.hasOwn(evidence, key)),
        `${label}: missing replay settings.`);
    requireMatch(evidence.driver === 'd3d12' && evidence.scale === 1 && evidence.msaa === 'msaa2-x'
        && ['1920x1080', '2560x1440'].includes(`${evidence.width}x${evidence.height}`),
        `${label}: expected native D3D12 2x MSAA.`);
    requireMatch(evidence.active_features === expectedFeatures[evidence.features], `${label}: unmatched active features.`);
    requireMatch(evidence.frames?.length >= 60 && evidence.frames.every((row, index) => row.frame === index),
        `${label}: malformed replay frame sequence.`);
    if (evidence.mode === 'gpu') assertGpuTrace(evidence, label);
    else if (evidence.mode === 'visual') requireMatch(evidence.rate === 1 && evidence.fixed_fps === 60 && evidence.photos?.length > 0,
        `${label}: missing fixed-step visual evidence.`);
    else requireMatch(evidence.mode === 'wall' && evidence.rate === 20 && evidence.fixed_fps === null && evidence.gpu === null,
        `${label}: expected true-clock 20x wall timing.`);
    return evidence;
}

function assertGpuTrace(evidence, label) {
    const trace = evidence.gpu;
    requireMatch(evidence.rate === 1 && evidence.fixed_fps === 60 &&
        [1000, 1000000].includes(trace?.ticks_per_ms) && trace.frames?.length === evidence.frames.length,
        `${label}: missing fixed-clock hardware GPU evidence.`);
    trace.frames.forEach((frame, index) => {
        const durations = frame.viewports.map(view => (view.end_ticks - view.begin_ticks) / trace.ticks_per_ms);
        const rootIndices = frame.viewports.flatMap((view, i) => view.path === '/root' ? [i] : []);
        const sum = durations.reduce((total, ms) => total + ms, 0);
        requireMatch(frame.frame === index && frame.total_ticks > 0 && frame.end_label
            && /^\d+$/.test(frame.begin_gpu_epoch_ticks) && frame.total_ms === frame.total_ticks / trace.ticks_per_ms
            && rootIndices.length === 1 && frame.root_ms === durations[rootIndices[0]]
            && Math.abs(frame.viewport_sum_ms - sum) < 0.000001 && durations.every(value => value > 0)
            && frame.viewports.every(view => view.begin_ticks >= 0 && view.end_ticks <= frame.total_ticks),
            `${label}: invalid hardware GPU intervals at frame ${index}.`);
    });
}

function readCase(directory, name) {
    const baseline = readRun(directory, 'A1');
    const order = baseline.mode === 'visual' ? visualOrder : runOrder;
    const runs = { A1: baseline };
    for (const label of order.slice(1)) {
        runs[label] = readRun(directory, label);
        assertMatchingSetup(baseline, runs[label], name, label);
    }
    requireMatch(baseline.features === 'off', `${name}: A1 must be the off baseline.`);
    if (baseline.mode !== 'visual') requireMatch(runs.A2.features === baseline.features &&
        runs.A2.revision === baseline.revision && runs.B1.features === runs.B2.features && runs.B1.revision === runs.B2.revision,
        `${name}: A/B variant or revision labels differ within one side.`);
    return runs;
}

function assertMatchingSetup(baseline, candidate, route, label) {
    requireMatch(baseline.route === route && settings.every(key => baseline[key] === candidate[key]) &&
        baseline.frames.length === candidate.frames.length, `${route}/${label}: replay settings differ.`);
    if (baseline.mode !== 'wall') baseline.frames.forEach((row, index) =>
        assertMatchingFrame(row, candidate.frames[index], `${route}/${label}`));
}

function comparePhotos(before, after) {
    requireMatch(before.photos.length === after.photos.length, 'Visual runs have different shot counts.');
    return before.photos.map((photo, index) => {
        const candidate = after.photos[index];
        requireMatch(photo.frame === candidate.frame && photo.file_name === candidate.file_name,
            `Visual runs diverged at shot ${index}.`);
        return {
            frame: photo.frame, phase: before.frames[photo.frame].phase, file_name: photo.file_name,
            baseline_horizon_contrast: photo.relative_horizon_contrast,
            candidate_horizon_contrast: candidate.relative_horizon_contrast,
            delta_horizon_contrast: candidate.relative_horizon_contrast - photo.relative_horizon_contrast,
        };
    });
}

function values(run, metric) {
    if (metric === 'wall') return run.frames.map(row => row.wall_ms);
    return run.gpu.frames.map(row => row[metric]);
}

function compare(cases, metric) {
    const samples = label => cases.flatMap(runs => values(runs[label], metric));
    const each = Object.fromEntries(runOrder.map(label => [label, distribution(samples(label))]));
    const baseline = distribution([...samples('A1'), ...samples('A2')]);
    const candidate = distribution([...samples('B1'), ...samples('B2')]);
    const delta = deltas(baseline, candidate);
    const budget = metric === 'total_ms' ? { mean: gpuBudgetMs, p95: gpuBudgetMs }
        : metric === 'wall' ? { p95: wallBudgetMs, p99: wallBudgetMs } : {};
    const pooledPass = Object.entries(budget).every(([stat, limit]) => delta[stat] <= limit);
    const upperDelta = Object.fromEntries(Object.keys(budget).map(stat => [stat,
        Math.max(each.B1[stat], each.B2[stat]) - Math.min(each.A1[stat], each.A2[stat])]));
    const stable = Object.entries(budget).every(([stat, limit]) => upperDelta[stat] <= limit);
    return {
        baseline, candidate, delta, budget, pooled_passed: pooledPass, upper_round_delta: upperDelta, passed: pooledPass && stable,
        a_a_drift: deltas(each.A1, each.A2), a1_b1: deltas(each.A1, each.B1), a2_b2: deltas(each.A2, each.B2), each,
    };
}

function summarize(cases, mode) {
    return mode === 'gpu' ? {
        hardware_gpu: compare(cases, 'total_ms'), root_gpu: compare(cases, 'root_ms'),
        viewport_sum_gpu: compare(cases, 'viewport_sum_ms'),
    } : { true_clock_wall: compare(cases, 'wall') };
}

function workload(cases) {
    const fields = ['physics_steps', 'full_cloud_traces', 'checkerboard_cloud_traces', 'static_cover_repaints', 'moving_cover_repaints'];
    return Object.fromEntries(runOrder.map(label => {
        const rows = cases.flatMap(runs => runs[label].frames);
        const totals = Object.fromEntries(fields.map(field => [field, rows.every(row => Number.isFinite(row.work?.[field]))
            ? rows.reduce((sum, row) => sum + row.work[field], 0) : null]));
        return [label, { frames: rows.length, ...totals }];
    }));
}

function makeReport(cases, names) {
    const { mode, width, height } = cases[0].A1;
    const { features } = cases[0].B1;
    if (mode === 'visual') return {
        mode, width, height, features,
        routes: Object.fromEntries(cases.map(({ A1, B1 }, index) => [names[index], comparePhotos(A1, B1)])),
    };
    const aggregate = summarize(cases, mode);
    const routes = Object.fromEntries(cases.map((runs, index) => [names[index], summarize([runs], mode)]));
    const control = features === 'off';
    const passed = control ? null : [aggregate, ...Object.values(routes)]
        .every(metrics => Object.values(metrics).every(stat => stat.passed));
    const routeWorkload = Object.fromEntries(cases.map((runs, index) => [names[index], workload([runs])]));
    return { mode, width, height, features, control, passed, aggregate, routes, workload: routeWorkload };
}

function main(directory) {
    const names = readdirSync(directory, { withFileTypes: true }).filter(entry => entry.isDirectory())
        .map(entry => entry.name).sort();
    requireMatch(names.length > 0, 'No ABBA replay routes found.');
    const cases = names.map(name => readCase(join(directory, name), name));
    const compatible = ['mode', 'width', 'height', 'engine', 'driver', 'adapter', 'debug', 'revision', 'features'];
    requireMatch(cases.every(runs => compatible.every(key =>
        runs.A1[key] === cases[0].A1[key] && runs.B1[key] === cases[0].B1[key])), 'Pooled routes disagree on hardware, revision or features.');
    const report = makeReport(cases, names);
    const { mode, width, height, features, control, passed } = report;
    const path = join(directory, 'comparison.json');
    writeFileSync(path, JSON.stringify(report, null, 2) + '\n');
    const outcome = mode === 'visual' ? 'ROI' : control ? 'A/A' : passed ? 'PASS' : 'FAIL';
    console.log(`${width}x${height} ${mode} off/${features} ${outcome} ${path}`);
    if (passed === false) process.exitCode = 2;
}

if (process.argv.length !== 3) throw new Error('Usage: node tools/compare_rain_upgrade.mjs RESOLUTION_CAPTURE_DIRECTORY');
main(process.argv[2]);
