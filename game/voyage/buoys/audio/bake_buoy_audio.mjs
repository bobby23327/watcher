import { readFileSync, writeFileSync } from 'node:fs';

const SampleRate = 22050;
const Tau = 2 * Math.PI;

function save(name, samples) {
  const peak = samples.reduce((value, sample) => Math.max(value, Math.abs(sample)), 0);
  if (!Number.isFinite(peak) || peak <= 0) throw new Error(`Invalid buoy sample ${name}`);
  const file = Buffer.alloc(44 + samples.length * 2);
  file.write('RIFF', 0);
  file.writeUInt32LE(file.length - 8, 4);
  file.write('WAVEfmt ', 8);
  file.writeUInt32LE(16, 16);
  file.writeUInt16LE(1, 20);
  file.writeUInt16LE(1, 22);
  file.writeUInt32LE(SampleRate, 24);
  file.writeUInt32LE(SampleRate * 2, 28);
  file.writeUInt16LE(2, 32);
  file.writeUInt16LE(16, 34);
  file.write('data', 36);
  file.writeUInt32LE(samples.length * 2, 40);
  samples.forEach((sample, index) => file.writeInt16LE(Math.round(sample * 28500 / peak), 44 + 2 * index));
  writeFileSync(new URL(name + '.wav', import.meta.url), file);
}

function chunks(file) {
  const result = new Map();
  for (let offset = 12; offset + 8 <= file.length;) {
    const size = file.readUInt32LE(offset + 4);
    result.set(file.toString('ascii', offset, offset + 4), file.subarray(offset + 8, offset + 8 + size));
    offset += 8 + size + size % 2;
  }
  return result;
}

function bell() {
  const file = readFileSync(new URL('../../../../world/soundscape/bell.wav', import.meta.url));
  const wav = chunks(file);
  const format = wav.get('fmt ');
  if (format.readUInt16LE(0) !== 1 || format.readUInt16LE(2) !== 1 ||
      format.readUInt32LE(4) !== SampleRate || format.readUInt16LE(14) !== 16) {
    throw new Error('The WATCH bell requires mono PCM16 at 22,050 Hz.');
  }
  const data = wav.get('data');
  const samples = Float64Array.from({ length: data.length / 2 }, (_, index) => data.readInt16LE(index * 2));
  const peak = samples.reduce((value, sample) => Math.max(value, Math.abs(sample)), 0);
  const onset = samples.findIndex(sample => Math.abs(sample) > 0.24 * peak);
  if (onset < 0) throw new Error('No bell strike found in the WATCH recording.');
  const start = Math.max(0, onset - Math.round(0.018 * SampleRate));
  const strike = samples.slice(start, start + Math.round(1.98 * SampleRate));
  return strike.map((sample, index) => sample * envelope(index / SampleRate, 1.98, 0.007, 0.34));
}

function envelope(time, duration, attack, release) {
  const gain = Math.max(0, Math.min(1, time / attack, (duration - time) / release));
  return gain * gain * (3 - 2 * gain);
}

function render(duration, seed, voice) {
  let filtered = 0;
  return Float64Array.from({ length: Math.round(SampleRate * duration) }, (_, index) => {
    seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
    const white = seed / 2147483648 - 1;
    filtered += 0.12 * (white - filtered);
    const t = index / SampleRate;
    return voice(t, white, filtered) * envelope(t, duration, 0.006, 0.10);
  });
}

function horn(t, white, air) {
  const phase = Tau * (106 * t + 9 * (1 - Math.exp(-1.7 * t))) + 0.22 * Math.sin(Tau * 4.6 * t);
  const edge = Math.tanh(1.75 * Math.sin(phase) + 0.31 * Math.sin(2 * phase + 0.7));
  return envelope(t, 1.75, 0.18, 0.92) * (0.63 * edge + 0.12 * Math.sin(3 * phase) + 0.15 * air + 0.024 * white);
}

function intake(t, white, air) {
  return envelope(t, 0.67, 0.16, 0.25) * (0.61 * air + 0.19 * (white - air) + 0.075 * Math.sin(Tau * 149 * t));
}

function drum(t, white, air) {
  const body = 0.57 * Math.sin(Tau * 61 * t) + 0.27 * Math.sin(Tau * 109 * t) + 0.12 * Math.sin(Tau * 177 * t);
  const splash = 0.36 * air + 0.18 * white + 0.12 * Math.sin(Tau * (81 * t - 20 * t * t));
  return body * Math.exp(-10.8 * t) + splash * Math.exp(-5.3 * t);
}

function chain(t, white, rubbing) {
  let links = 0;
  for (const [start, frequency, gain] of [[0.12, 211, 0.38], [0.38, 317, 0.51], [0.79, 267, 0.68]]) {
    const age = t - start;
    if (age >= 0) links += gain * Math.exp(-30 * age) *
      (Math.sin(Tau * frequency * age) + 0.29 * Math.sin(Tau * frequency * 2.37 * age) + 0.22 * white);
  }
  return links + (0.31 * rubbing + 0.16 * Math.sin(Tau * (72 * t + 11 * t * t))) *
    envelope(t, 1.13, 0.18, 0.28) * (0.65 + 0.35 * Math.sin(Tau * 17 * t));
}

function rubber(t, white, air) {
  const slip = Math.sin(Tau * (94 * t + 46 * t * t));
  return envelope(t, 0.61, 0.07, 0.20) * (0.37 * air + 0.29 * slip + 0.12 * white) *
    (0.72 + 0.28 * Math.sin(Tau * 21 * t));
}

save('bell_strike', bell());
save('air_horn', render(1.75, 12871, horn));
save('air_intake', render(0.67, 19071, intake));
save('drum_impact', render(0.84, 48517, drum));
save('chain_load', render(1.22, 71339, chain));
save('fender_rub', render(0.64, 98539, rubber));
