import { writeFileSync } from "node:fs";

const SAMPLE_RATE = 32000;
const TAU = 2 * Math.PI;
const DURATION = 0.42;
const FADE_OUT = 0.025;
const TARGET_PEAK = 0.81;
const PCM16_PEAK = 32767;

function randomStream(seed) {
  let state = seed;
  return () => {
    state = (Math.imul(state, 1664525) + 1013904223) >>> 0;
    return state / 2 ** 32;
  };
}

function noiseBand(random, lowHz, highHz) {
  let slow = 0;
  let fast = 0;
  const slowRate = 1 - Math.exp(-TAU * lowHz / SAMPLE_RATE);
  const fastRate = 1 - Math.exp(-TAU * highHz / SAMPLE_RATE);
  return () => {
    const sample = 2 * random() - 1;
    slow += slowRate * (sample - slow);
    fast += fastRate * (sample - fast);
    return fast - slow;
  };
}

function pulse(age, attack, decay) {
  return age < 0 ? 0 : (1 - Math.exp(-age / attack)) * Math.exp(-age / decay);
}

function impact(age, pitch, attack, decay) {
  return pulse(age, attack, decay) * Math.sin(TAU * pitch * age);
}

function soleOnStone(random) {
  const tread = noiseBand(random, 150, 3200);
  const grit = noiseBand(random, 1700, 7400);
  const toe = 0.047 + 0.02 * random();
  const heelPitch = 84 + 12 * random();
  return (t) => 0.78 * impact(t, heelPitch, 0.003, 0.03)
    + 0.3 * impact(t - toe, heelPitch * 1.28, 0.008, 0.03)
    + tread() * (1.25 * pulse(t, 0.0016, 0.022) + 0.65 * pulse(t - toe, 0.009, 0.044))
    + 0.31 * grit() * pulse(t - toe, 0.0012, 0.025);
}

function soleOnWood(random) {
  const grain = noiseBand(random, 120, 1700);
  const pitch = 105 + 15 * random();
  const toe = 0.045 + 0.023 * random();
  return (t) => impact(t, pitch, 0.0018, 0.055)
    + 0.38 * impact(t, 2.36 * pitch, 0.0009, 0.038)
    + 0.21 * impact(t, 4.29 * pitch, 0.001, 0.025)
    + 0.32 * impact(t - toe, pitch * 0.94, 0.003, 0.045)
    + grain() * (1.2 * pulse(t, 0.001, 0.02) + 0.4 * pulse(t - toe, 0.003, 0.04));
}

function shiftingSand(random) {
  const grains = noiseBand(random, 430, 4900);
  const packed = noiseBand(random, 65, 680);
  const clumps = noiseBand(random, 7, 98);
  const toe = 0.07 + 0.024 * random();
  return (t) => packed() * (2.0 * pulse(t, 0.008, 0.06) + 0.87 * pulse(t - toe, 0.018, 0.069))
    + grains() * (0.3 + 7.7 * Math.abs(clumps()))
    * (pulse(t, 0.014, 0.04) + 0.95 * pulse(t - toe, 0.021, 0.063))
    + 0.24 * impact(t, 70, 0.008, 0.039);
}

function waterDroplets(random) {
  return Array.from({ length: 9 }, () => {
    const arrival = 0.023 + 0.16 * random();
    const pitch = 520 + 1600 * random();
    const gain = 0.09 + 0.16 * random();
    return (t) => {
      const age = t - arrival;
      return gain * pulse(age, 0.0007, 0.006) * Math.sin(TAU * pitch * age * (1 + 14 * age));
    };
  });
}

function shallowSplash(random) {
  const wash = noiseBand(random, 220, 4200);
  const scooping = noiseBand(random, 50, 580);
  const drops = waterDroplets(random);
  const release = 0.061 + 0.021 * random();
  return (t) => 2.4 * scooping() * pulse(t, 0.003, 0.041)
    + wash() * (1.15 * pulse(t, 0.0018, 0.021) + 0.72 * pulse(t - release, 0.011, 0.062))
    + drops.reduce((sum, drop) => sum + drop(t), 0);
}

function wavHeader(frameCount) {
  const bytesPerFrame = Int16Array.BYTES_PER_ELEMENT;
  const file = Buffer.alloc(44 + frameCount * bytesPerFrame);
  file.write("RIFF", 0);
  file.writeUInt32LE(file.length - 8, 4);
  file.write("WAVEfmt ", 8);
  file.writeUInt32LE(16, 16);
  file.writeUInt16LE(1, 20);
  file.writeUInt16LE(1, 22);
  file.writeUInt32LE(SAMPLE_RATE, 24);
  file.writeUInt32LE(SAMPLE_RATE * bytesPerFrame, 28);
  file.writeUInt16LE(bytesPerFrame, 32);
  file.writeUInt16LE(16, 34);
  file.write("data", 36);
  file.writeUInt32LE(file.length - 44, 40);
  return file;
}

function render(fileName, voice, seed) {
  const sampleAt = voice(randomStream(seed));
  const frameCount = Math.round(DURATION * SAMPLE_RATE);
  const samples = Float64Array.from({ length: frameCount }, (_, index) => {
    const t = index / SAMPLE_RATE;
    return Math.tanh(sampleAt(t)) * Math.min(1, (DURATION - t) / FADE_OUT);
  });
  const peak = Math.max(...samples.map(Math.abs));
  if (!Number.isFinite(peak) || peak <= 0) throw new RangeError("Invalid audio for " + fileName);
  const file = wavHeader(frameCount);
  samples.forEach((sample, index) => {
    file.writeInt16LE(Math.round(PCM16_PEAK * TARGET_PEAK * sample / peak), 44 + 2 * index);
  });
  writeFileSync(new URL("../" + fileName + ".wav", import.meta.url), file);
}

const soles = { stone: soleOnStone, wood: soleOnWood, sand: shiftingSand, shallows: shallowSplash };
for (const [surface, voice] of Object.entries(soles)) {
  render(surface + "_left", voice, 2903);
  render(surface + "_right", voice, 5779);
}
