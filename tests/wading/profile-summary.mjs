import assert from 'node:assert/strict';
import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const folder = process.argv[2];
const files = readdirSync(folder).filter(file => /^[1-9]\d*-\w+\.json$/.test(file))
    .sort((a, b) => parseInt(a) - parseInt(b));
const inputs = files.map(file => ({ file, ...JSON.parse(readFileSync(join(folder, file))) }));
const runs = inputs.filter(r => r.frames);
const quantile = (values, q) => values.toSorted((a, b) => a - b)[Math.ceil(q * values.length) - 1];
const mean = values => values.reduce((a, b) => a + b, 0) / values.length;
const metric = values => Object.fromEntries([0.5, 0.95, 0.975].map(q => [String(q), quantile(values, q)]));
const milliseconds = (r, name) => (r[name + '.end'][1] - r[name + '.begin'][1]) / 1e6;
const gpuThroughRoot = r => (r['root.end'][1] - r.frame[1]) / 1e6;
const gpuWaterStages = r => milliseconds(r, 'transparent') + (r.steps ? milliseconds(r, 'solve') : 0);
const timings = ['wall_us', 'before_physics_us', 'physics_us', 'process_us', 'draw_us', 'ripple_cpu_us'];
const msKey = key => key.replace(/_us$/, '_ms');
const dynamic = runs.filter(r => ['off', 'full', 'solve', 'normal'].includes(r.mode));

function validate(run) {
    const { frames, mode } = run;
    assert.equal(frames.length, 480);
    assert.deepEqual(run.camera, runs[0].camera);
    assert.deepEqual(run.extent, [1920, 1080]);
    assert.equal(run.msaa, 1);
    const first = frames[0].frame, last = frames.at(-1).frame;
    const elapsedNs = BigInt(frames.at(-1).gpu_epoch_ns) - BigInt(frames[0].gpu_epoch_ns);
    const ratio = Number(elapsedNs) / (last[0] - first[0]);
    assert.ok(ratio > 800 && ratio < 1200, 'GPU clock must be nanoseconds per CPU microsecond');
    frames.forEach((r, i) => {
        assert.equal(r.token, i);
        if (i) assert.equal(r.rd_frame, frames[i - 1].rd_frame + 1);
        const steps = mode.startsWith('switch') ? r.phase : mode === 'double' ? 2 : Number(['solve', 'full'].includes(mode));
        assert.equal(r.steps, steps);
        assert.equal(r.wall_us, r.before_physics_us + r.physics_us + r.process_us + r.draw_us);
        if (i > 0) timings.forEach(key => assert.ok(r[key] >= 0, key));
        if (dynamic.includes(run)) assert.equal(r.wet, dynamic[0].frames[i].wet);
    });
    return ratio;
}

function liveMetrics(frames) {
    assert.ok(frames.length > 0, 'No frames in timing population');
    const components = Object.fromEntries(timings.map(k => [msKey(k), metric(frames.map(r => r[k] / 1000))]));
    for (const label of ['solve', 'root', 'transparent']) {
        if (frames[0][label + '.begin']) components[label] = metric(frames.map(r => milliseconds(r, label)));
    }
    components.renderRecordMs = metric(frames.map(r => (r['root.end'][0] - r['root.begin'][0]) / 1000));
    components.gpuThroughRootMs = metric(frames.map(gpuThroughRoot));
    const byWall = frames.toSorted((a, b) => a.wall_us - b.wall_us);
    const tail = byWall.slice(Math.floor(0.925 * byWall.length), Math.ceil(0.975 * byWall.length));
    const tailBand = Object.fromEntries(timings.map(k => [msKey(k), mean(tail.map(r => r[k] / 1000))]));
    return { count: frames.length, ...components, tailBand, tailGCs: tail.filter(r => r.gen0 > 0).length,
        tailPauseMs: mean(tail.map(r => r.pause_us / 1000)),
        tailRootGpuMs: mean(tail.map(r => milliseconds(r, 'root'))) };
}

function unitDistribution(run, draws = 1) {
    const frames = run.frames, active = [], control = [], blockMedians = [], forward = [], reverse = [];
    const difference = row => (milliseconds(row, 'left') - milliseconds(row, 'right')) / draws;
    for (let group = 0; group < frames.length; group += 24) {
        for (let offset = 1; offset < 8; offset++) {
            const [a, b, c] = [0, 8, 16].map(start => frames[group + start + offset]);
            assert.deepEqual([a.phase, b.phase, c.phase], [0, 1, 2]);
            active.push((difference(a) - difference(b)) / 2);
            forward.push(difference(a));
            reverse.push(-difference(b));
            control.push(difference(c));
        }
        blockMedians.push(quantile(active.slice(-7), 0.5));
    }
    return { pairs: active.length, normalMs: metric(active), identicalViewBiasMs: metric(control),
        absoluteControlMs: metric(control.map(Math.abs)), blockMedianMs: metric(blockMedians),
        forwardMs: metric(forward), reverseMs: metric(reverse) };
}

function frozenDistribution(run) {
    const frames = run.frames, active = [], control = [];
    for (let group = 0; group < frames.length; group += 48) {
        for (let offset = 1; offset < 8; offset++) {
            const times = Array.from({ length: 6 }, (_, phase) => {
                const row = frames[group + phase * 8 + offset];
                assert.equal(row.phase, phase);
                return milliseconds(row, 'transparent');
            });
            active.push((times[1] - times[0] + times[2] - times[3]) / 2);
            control.push(times[5] - times[4]);
        }
    }
    return { pairs: active.length, normalMs: metric(active), identicalFrameDeltaMs: metric(control),
        absoluteControlMs: metric(control.map(Math.abs)) };
}

function switchback(a, b) {
    const groups = { off: [], full: [] }, changes = [], gpuChanges = [], stageChanges = [];
    for (let group = 0; group < a.frames.length; group += 24) {
        for (let offset = 2; offset < 12; offset++) {
            const indices = [group + offset, group + offset + 12];
            const on = [a.frames[indices[0]], b.frames[indices[1]]];
            const off = [b.frames[indices[0]], a.frames[indices[1]]];
            indices.forEach((_, i) => {
                assert.equal(on[i].wet, off[i].wet);
                assert.equal(on[i].phase, 1);
                assert.equal(off[i].phase, 0);
                if (on[i].wet) { groups.full.push(on[i]); groups.off.push(off[i]); }
            });
            if (on.every(r => r.wet)) {
                changes.push((mean(on.map(r => r.wall_us)) - mean(off.map(r => r.wall_us))) / 1000);
                gpuChanges.push(mean(on.map(gpuThroughRoot)) - mean(off.map(gpuThroughRoot)));
                stageChanges.push(mean(on.map(gpuWaterStages)) - mean(off.map(gpuWaterStages)));
            }
        }
    }
    const result = { off: liveMetrics(groups.off), full: liveMetrics(groups.full) };
    result.matchedWallDeltaMs = metric(changes);
    result.matchedGpuThroughRootMs = metric(gpuChanges);
    result.matchedWaterStagesMs = metric(stageChanges);
    result.matchedReversedPairs = changes.length;
    return result;
}

const clocks = runs.map(validate);
assert.equal(dynamic.length, 16);
const unit = unitDistribution(runs.find(r => r.mode === 'unit'));
const frozen = frozenDistribution(runs.find(r => r.mode === 'frozen'));
const scene = dynamic.map(r => ({ file: r.file, mode: r.mode,
    all: liveMetrics(r.frames.slice(1)), wet: liveMetrics(r.frames.slice(1).filter(row => row.wet)),
    originalWindow: liveMetrics(r.frames.slice(0, 240)) }));
const contrasts = [];
for (let block = 0; block < scene.length; block += 4) {
    const group = Object.fromEntries(scene.slice(block, block + 4).map(r => [r.mode, r]));
    for (const [from, to] of [['off','full'], ['off','solve'], ['solve','full'], ['off','normal']]) {
        const delta = (accessor) => accessor(group[to]) - accessor(group[from]);
        const bandMs = Object.fromEntries(timings.map(msKey).map(k => [k, delta(r => r.all.tailBand[k])]));
        contrasts.push({ block: block / 4 + 1, from, to, wallP95: delta(r => r.all.wall_ms['0.95']),
            originalP95: delta(r => r.originalWindow.wall_ms['0.95']), wetP95: delta(r => r.wet.wall_ms['0.95']),
            transparentP95: delta(r => r.wet.transparent['0.95']), bandMs });
    }
}
const solve = scene.filter(r => r.mode === 'full').map(r => r.wet.solve['0.975']);
const result = { clocks, unit, frozen, scene, contrasts, gpuComponentEstimateMs: {
    solveUpper: Math.max(...solve), isolatedNormalUpper: unit.normalMs['0.975'],
    frozenNormalUpper: frozen.normalMs['0.975'] } };
const repeated = runs.find(r => r.mode === 'repeat');
const doubleStep = runs.find(r => r.mode === 'double');
if (repeated) result.eightDraws = unitDistribution(repeated, 8);
if (doubleStep) result.twoStepGpuMs = metric(doubleStep.frames.filter(r => r.wet).map(r => milliseconds(r, 'solve')));
const switched = runs.filter(r => r.mode.startsWith('switch'));
if (switched.length === 2) result.switchback = switchback(switched[0], switched[1]);
result.uninstrumented = inputs.filter(r => r.wall_ms).map(r => {
    assert.equal(r.wet_ticks, 186);
    assert.deepEqual(r.camera, runs[0].camera);
    return { file: r.file, wallMs: metric(r.wall_ms), rootGpuMs: metric(r.viewport_gpu_ms) };
});
const artifact = join(folder, 'summary.json');
writeFileSync(artifact, JSON.stringify(result, null, 2));
console.log(artifact, result.gpuComponentEstimateMs, { unit, frozen });
