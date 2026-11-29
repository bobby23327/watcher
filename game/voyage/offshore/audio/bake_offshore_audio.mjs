import { writeFileSync } from "node:fs";

const sampleRate = 24000;
const tau = 2 * Math.PI;
let seed = 137701;

function noise() {
  seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
  return seed / 2147483648 - 1;
}

function bake(name, seconds, sample) {
  const count = Math.round(sampleRate * seconds);
  const data = Buffer.alloc(44 + 2 * count);
  data.write("RIFF", 0);
  data.writeUInt32LE(data.length - 8, 4);
  data.write("WAVEfmt ", 8);
  data.writeUInt32LE(16, 16);
  data.writeUInt16LE(1, 20);
  data.writeUInt16LE(1, 22);
  data.writeUInt32LE(sampleRate, 24);
  data.writeUInt32LE(sampleRate * 2, 28);
  data.writeUInt16LE(2, 32);
  data.writeUInt16LE(16, 34);
  data.write("data", 36);
  data.writeUInt32LE(count * 2, 40);
  for (let i = 0; i < count; i++) {
    const t = i / sampleRate;
    const edge = Math.min(1, t / 0.012, (seconds - t) / 0.075);
    const level = Math.max(-1, Math.min(1, sample(t) * edge));
    data.writeInt16LE(Math.round(level * 32767), 44 + i * 2);
  }
  writeFileSync(new URL(name, import.meta.url), data);
}

function resonator(t, frequency, decay) {
  return Math.sin(tau * frequency * t) * Math.exp(-decay * t);
}

let breath = 0;
bake("whale_blow.wav", 2.1, t => {
  breath += (noise() - breath) * 0.054;
  const envelope = Math.min(1, t * 19) * Math.exp(-3.4 * t);
  return envelope * (breath * 1.44 + resonator(t, 51, 3) * 0.17);
});

bake("whale_call.wav", 5.7, t => {
  const phase = tau * (117 * t - 6.5 * t * t + 0.19 * Math.sin(3.1 * t));
  const first = Math.exp(-Math.pow((t - 1.3) / 0.95, 2));
  const second = Math.exp(-Math.pow((t - 3.75) / 1.12, 2)) * 0.73;
  const glottal = 0.56 * Math.sin(phase) + 0.27 * Math.sin(2 * phase + 0.7) + 0.08 * Math.sin(3 * phase);
  return (first + second) * (0.82 + 0.18 * Math.sin(tau * 2.7 * t)) * glottal;
});

bake("container_hit.wav", 1.05, t => 0.40 * resonator(t, 66, 8) + 0.21 * resonator(t, 128, 10) +
  0.14 * resonator(t, 259, 11) + 0.17 * noise() * Math.exp(-24 * t));
bake("canister_ring.wav", 0.66, t => 0.28 * resonator(t, 918, 8) + 0.17 * resonator(t, 1474, 13) +
  0.16 * resonator(t, 480, 19));
bake("timber_tap.wav", 0.41, t => 0.31 * resonator(t, 139, 24) + 0.18 * resonator(t, 256, 39) +
  0.15 * noise() * Math.exp(-48 * t));

let sealWash = 0;
bake("seal_splash.wav", 1.06, t => {
  sealWash += (noise() - sealWash) * 0.126;
  const call = Math.sin(tau * (194 * t + 61 * t * t)) * Math.exp(-15 * t) * Math.min(1, t * 58);
  const water = Math.max(0, t - 0.15);
  return 0.28 * call + 0.47 * sealWash * Math.min(1, water * 24) * Math.exp(-6 * water);
});
