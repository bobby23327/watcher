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
    const hiss = 0.6 + 0.21 * Math.cos(t * 0.75) + 0.15 * Math.sin(t * 1.44);
    return 0.62 * (body * 3.4 + breath * 1.22) + hiss * (air - breath) * 0.27;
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

function waterBed(seed) {
  const noise = noiseGenerator(seed);
  let drift = 0, body = 0, silt = 0, lastBubble = -1, nextBubble = 0.37, pitch = 0;
  return (t) => {
    const sample = noise();
    drift += 0.004 * (sample - drift);
    body += 0.024 * (sample - body);
    silt += 0.090 * (sample - silt);
    if (t >= nextBubble) {
      lastBubble = t;
      nextBubble = t + 0.32 + (noise() + 1) * 0.73;
      pitch = 360 + 170 * noise();
    }
    const age = t - lastBubble;
    const bubble = (1 - Math.exp(-age * 360)) * Math.exp(-age * 33) *
      Math.sin(TAU * pitch * (age + 0.8 * age * age));
    const surge = 0.74 + 0.14 * Math.sin(0.83 * t) + 0.09 * Math.cos(1.41 * t);
    return surge * (3.6 * drift + 0.65 * body + 0.13 * silt) + 0.057 * bubble;
  };
}

function waterCrossing(seed, rising) {
  const noise = noiseGenerator(seed);
  let thud = 0, splash = 0, tick = 0;
  return (t) => {
    const sample = noise();
    thud += 0.032 * (sample - thud);
    const cutoff = rising ? 0.15 + 0.42 * Math.min(1, t * 4) : 0.08 + 0.54 * Math.exp(-12 * t);
    splash += cutoff * (sample - splash);
    tick += 0.6 * (sample - tick);
    const attack = 1 - Math.exp(-t * 100);
    const wash = 1.9 * thud * Math.exp(-6 * t) + 0.85 * splash * Math.exp(-9 * t);
    const drip = rising ? 0.28 * tick * Math.exp(-9 * t) * (0.5 + 0.5 * Math.sin(43 * t)) ** 4 : 0;
    return attack * (wash + drip);
  };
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

const linearBlend = (tail, head, t) => (1 - t) * tail + t * head;
// Uncorrelated wind samples need equal-power gains across the loop seam.
const equalPowerBlend = (tail, head, t) => Math.cos(t * TAU / 4) * tail + Math.sin(t * TAU / 4) * head;

function render(name, duration, sampleAt, blend = linearBlend) {
  const length = Math.round(duration * RATE);
  const overlap = blend ? Math.round(CROSSFADE * RATE) : 0;
  const samples = Float32Array.from({ length: length + overlap }, (_, i) => sampleAt(i / RATE));
  const wav = header(length);
  for (let i = 0; i < length; i++) {
    const weight = i < overlap ? i / overlap : 1;
    const sample = weight === 1 ? samples[i] : blend(samples[length + i], samples[i], weight);
    wav.writeInt16LE(Math.round(32767 * Math.tanh(sample)), 44 + i * 2);
  }
  writeFileSync(new URL("../" + name + ".wav", import.meta.url), wav);
}

render("surf", 17, beach(421));
render("wind", 13, gusts(219), equalPowerBlend);
render("diesel", 4, motor);
render("bell", 9, buoyBell, null);
render("water_bed", 12, waterBed(1703));
render("plunge", 1.0, waterCrossing(917, false), null);
render("resurface", 1.05, waterCrossing(731, true), null);
