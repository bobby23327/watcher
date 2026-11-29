import { writeFileSync } from "node:fs";

const rate = 22050;
const tau = 2 * Math.PI;
// Impacts per second, two resonances, decay (seconds), noise colour and noise share.
const surfaces = {
  stone: [85, 1180, 2760, 0.013, 0.67, 0.82],
  timber: [65, 270, 640, 0.027, 0.32, 0.43],
  sand: [145, 390, 870, 0.008, 0.18, 0.98],
  canvas: [57, 147, 319, 0.034, 0.27, 0.51],
  needles: [106, 1900, 4100, 0.010, 0.85, 0.90],
  puddle: [37, 760, 1340, 0.024, 0.58, 0.34],
  drip: [2.8, 620, 1130, 0.035, 0.38, 0.35],
  roof: [72, 420, 1750, 0.045, 0.87, 0.53],
  sea: [240, 1480, 2880, 0.018, 0.46, 0.94],
  glass_drops: [96, 2270, 4320, 0.011, 0.78, 0.46],
  gutter_runoff: [52, 480, 1090, 0.029, 0.53, 0.62],
};

function render(name, [density, low, high, decay, colour, noiseShare], seed) {
  const samples = new Float64Array(rate * 8);
  function random() {
    seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
    return (seed + 1) / 4294967297;
  }
  for (let time = 0; time < 8; time -= Math.log(random()) / density) {
    const start = Math.floor(time * rate), pitch = 0.68 + 0.68 * random();
    const volume = 0.12 + 0.88 * random() ** 2;
    let noise = 0;
    for (let i = 0; i < rate * decay * 8; i++) {
      const t = i / rate, age = t / decay;
      noise += colour * (2 * random() - 1 - noise);
      const bubble = name === "puddle" || name === "drip" ? 1 + 3.5 * t : 1;
      const phase = tau * pitch * t * bubble;
      const tone = 0.72 * Math.sin(low * phase) + 0.28 * Math.sin(high * phase);
      const impact = volume * (1 - Math.exp(-i / 7)) * Math.exp(-age);
      samples[(start + i) % samples.length] += impact * (tone * (1 - noiseShare) + 2 * noise * noiseShare);
    }
  }
  writeWav(name, samples);
}

function writeWav(name, samples) {
  const wav = Buffer.alloc(44 + samples.length * 2);
  wav.write("RIFF", 0); wav.writeUInt32LE(wav.length - 8, 4);
  wav.write("WAVEfmt ", 8); wav.writeUInt32LE(16, 16);
  wav.writeUInt16LE(1, 20); wav.writeUInt16LE(1, 22);
  wav.writeUInt32LE(rate, 24); wav.writeUInt32LE(rate * 2, 28);
  wav.writeUInt16LE(2, 32); wav.writeUInt16LE(16, 34);
  wav.write("data", 36); wav.writeUInt32LE(samples.length * 2, 40);
  const peak = samples.reduce((largest, value) => Math.max(largest, Math.abs(value)), 0);
  samples.forEach((value, i) => wav.writeInt16LE(Math.round(26000 * value / peak), 44 + i * 2));
  writeFileSync(new URL("../rain/" + name + ".wav", import.meta.url), wav);
}

Object.entries(surfaces).forEach(([name, params], index) => render(name, params, 3413 + index));
