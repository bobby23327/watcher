import { writeFileSync } from "node:fs";

const RATE = 22050;
const TAU = 2 * Math.PI;
const CROSSFADE = 0.7;

function noiseGenerator(seed) {
  let bits = seed >>> 0;
  return () => {
    bits = (Math.imul(bits, 1664525) + 1013904223) >>> 0;
    return bits / 0x80000000 - 1;
  };
}

function beach(seed) {
  const noise = noiseGenerator(seed);
  let deep = 0, swell = 0, hiss = 0, wash = 0;
  return (t) => {
    const source = noise();
    deep += 0.021 * (source - deep);
    swell += 0.057 * (source - swell);
    wash += 0.17 * (source - wash);
    hiss += 0.48 * (source - hiss);
    const wave = 0.5 + 0.5 * Math.sin(t * 1.07 + 1.45 * Math.sin(t * 0.42));
    const crest = wave ** 3 * (0.7 + 0.3 * Math.cos(t * 1.57));
    return deep * 2.25 + swell * 0.45 + crest * (wash * 0.83 + hiss * 0.24);
  };
}

function gusts(seed) {
  const noise = noiseGenerator(seed);
  let body = 0, breath = 0, air = 0;
  return (t) => {
    const sample = noise();
    body += 0.015 * (sample - body);
    breath += 0.075 * (sample - breath);
    air += 0.32 * (sample - air);
    const gust = 0.6 + 0.21 * Math.cos(t * 0.75) + 0.15 * Math.sin(t * 1.44);
    return gust * (body * 3.4 + breath * 0.95 + air * 0.27);
  };
}

function motor(t) {
  const cycle = t * TAU * 19;
  const stroke = Math.cos(cycle + 0.42 * Math.sin(cycle * 0.25));
  return 0.24 * stroke + 0.11 * Math.sin(cycle * 3) + 0.06 * Math.sin(cycle * 6.5);
}

function buoyBell(t) {
  const age = t % 9;
  if (age > 3.8) return 0;
  const strike = 1 - Math.exp(-age * 125);
  const partials = [[224, 0.21, 1], [513, 0.12, 1.5], [690, 0.075, 1.9], [1074, 0.055, 3.6]];
  return strike * partials.reduce((sum, [hz, gain, decay]) =>
    sum + gain * Math.exp(-age * decay) * Math.sin(TAU * hz * age), 0);
}

function header(samples) {
  const wav = Buffer.alloc(44 + samples * 2);
  wav.write("RIFF", 0);
  wav.writeUInt32LE(wav.length - 8, 4);
  wav.write("WAVEfmt ", 8);
  wav.writeUInt32LE(16, 16);
  wav.writeUInt16LE(1, 20);
  wav.writeUInt16LE(1, 22);
  wav.writeUInt32LE(RATE, 24);
  wav.writeUInt32LE(RATE * 2, 28);
  wav.writeUInt16LE(2, 32);
  wav.writeUInt16LE(16, 34);
  wav.write("data", 36);
  wav.writeUInt32LE(samples * 2, 40);
  return wav;
}

function render(name, duration, sampleAt, blendLoop = true) {
  const length = Math.round(duration * RATE);
  const overlap = blendLoop ? Math.round(CROSSFADE * RATE) : 0;
  const samples = Float32Array.from({ length: length + overlap }, (_, i) => sampleAt(i / RATE));
  const wav = header(length);
  for (let i = 0; i < length; i++) {
    const weight = i < overlap ? i / overlap : 1;
    const sample = weight === 1 ? samples[i] : weight * samples[i] + (1 - weight) * samples[length + i];
    wav.writeInt16LE(Math.round(32767 * Math.tanh(sample)), 44 + i * 2);
  }
  writeFileSync(new URL("../" + name + ".wav", import.meta.url), wav);
}

render("surf", 17, beach(421));
render("wind", 13, gusts(219));
render("diesel", 4, motor);
render("bell", 9, buoyBell, false);
