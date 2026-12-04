import { writeFileSync } from "node:fs";

const sampleRate = 24000;
const tau = 2 * Math.PI;
let seed = 419283;

function noise() {
  seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
  return seed / 2147483648 - 1;
}

function bakeSeamlessLoop(name, seconds, generator) {
  const count = Math.round(sampleRate * seconds);
  const cross = Math.round(sampleRate * 0.45);
  const raw = new Float32Array(count + cross);
  for (let i = 0; i < raw.length; i++) {
    raw[i] = generator(i / sampleRate, i);
  }
  const out = new Float32Array(count);
  for (let i = 0; i < count; i++) {
    if (i < cross) {
      const w = i / cross;
      const a = Math.sin(w * Math.PI * 0.5);
      const b = Math.cos(w * Math.PI * 0.5);
      out[i] = raw[i] * a + raw[count + i] * b;
    } else {
      out[i] = raw[i];
    }
  }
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
    const level = Math.max(-1, Math.min(1, out[i]));
    data.writeInt16LE(Math.round(level * 32767), 44 + i * 2);
  }
  writeFileSync(new URL(name, import.meta.url), data);
}

// 1. Surface & funnel roar: deep swirling sub-rumble + modulated rushing whitewater hiss.
let lpDeep = 0;
let lpMid = 0;
let lpFoam = 0;
let hpPrev = 0;
bakeSeamlessLoop("whirlpool_roar.wav", 4.0, t => {
  const n = noise();
  lpDeep += (n - lpDeep) * 0.018;
  lpMid += (n - lpMid) * 0.085;
  lpFoam += (n - lpFoam) * 0.24;
  const foamBand = lpFoam - hpPrev * 0.65;
  hpPrev = lpFoam;
  const swirlSwish = 0.78 + 0.22 * Math.sin(tau * 0.5 * t) * Math.cos(tau * 0.75 * t + 0.6);
  const deepGroan = 0.55 * lpDeep + 0.14 * Math.sin(tau * 34 * t + 0.8 * Math.sin(tau * 0.5 * t));
  const rush = (0.48 * lpMid + 0.34 * foamBand) * swirlSwish;
  return (deepGroan + rush) * 0.85;
});

// 2. Hydrophone deep-water vortex pulsation: sub-bass rhythmic pressure throb.
let lpSub = 0;
bakeSeamlessLoop("whirlpool_deep_pulse.wav", 4.0, t => {
  const n = noise();
  lpSub += (n - lpSub) * 0.012;
  const pulse = 0.58 + 0.42 * Math.sin(tau * 0.75 * t);
  const tone = 0.42 * Math.sin(tau * 42 * t) + 0.26 * Math.sin(tau * 63 * t + 0.4) + 0.12 * Math.sin(tau * 21 * t);
  return (tone * 0.62 + lpSub * 1.15) * pulse * 0.82;
});

console.log("Baked whirlpool_roar.wav and whirlpool_deep_pulse.wav");
