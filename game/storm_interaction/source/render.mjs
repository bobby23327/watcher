import {writeFileSync} from 'node:fs';

const rate = 22050;
const tau = 2 * Math.PI;
let seed = 71457;
function noise() {
    seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
    return seed / 2147483648 - 1;
}

function render(name, duration, sample) {
    const count = Math.round(rate * duration);
    const wav = Buffer.alloc(44 + 2 * count);
    wav.write('RIFF', 0); wav.writeUInt32LE(wav.length - 8, 4); wav.write('WAVEfmt ', 8);
    wav.writeUInt32LE(16, 16); wav.writeUInt16LE(1, 20); wav.writeUInt16LE(1, 22);
    wav.writeUInt32LE(rate, 24); wav.writeUInt32LE(rate * 2, 28);
    wav.writeUInt16LE(2, 32); wav.writeUInt16LE(16, 34); wav.write('data', 36);
    wav.writeUInt32LE(2 * count, 40);
    for (let i = 0; i < count; ++i) {
        const value = Math.max(-1, Math.min(1, sample(i / rate)));
        wav.writeInt16LE(Math.round(32766 * value), 44 + 2 * i);
    }
    writeFileSync(new URL('../' + name + '.wav', import.meta.url), wav);
}

let friction = 0;
render('hinge', 2, t => {
    const sticks = 0.48 + 0.52 * Math.sin(tau * 3 * t + Math.sin(tau * t)) ** 2;
    const phase = tau * 143 * t + 1.9 * Math.sin(tau * 2 * t) + 0.4 * Math.sin(tau * 6.5 * t);
    const flex = 0.23 * Math.sin(phase) + 0.13 * Math.sin(2 * phase) + 0.075 * Math.sin(5 * phase);
    friction += 0.21 * (noise() - friction);
    return sticks * (flex + 0.33 * friction) * Math.min(1, t * 65, (2 - t) * 65);
});

render('strike', 0.9, t => {
    const knock = (0.49 * Math.sin(tau * 76 * t) + 0.26 * Math.sin(tau * 149 * t)) * Math.exp(-17 * t);
    const plate = (0.18 * Math.sin(tau * 357 * t) + 0.105 * Math.sin(tau * 583 * t)) * Math.exp(-8 * t);
    const latch = 0.32 * noise() * (Math.exp(-110 * t) + 0.6 * Math.exp(-120 * Math.abs(t - 0.042)));
    return (knock + plate + latch) * Math.min(1, t * 1300, (0.9 - t) * 80);
});
