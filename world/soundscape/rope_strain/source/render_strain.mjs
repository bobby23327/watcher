import { writeFileSync } from "node:fs";

const SAMPLE_RATE = 32000;
const TAU = Math.PI * 2;
const PEAK_LEVEL = 0.77;

function randomSource(seed) {
  let bits = seed;
  return () => {
    bits = (Math.imul(bits, 1664525) + 1013904223) >>> 0;
    return bits / 4294967296;
  };
}

function resonator(frequency, decaySeconds, gain) {
  const angle = TAU * frequency / SAMPLE_RATE;
  const damping = Math.exp(-1 / (SAMPLE_RATE * decaySeconds));
  const feedback = 2 * damping * Math.cos(angle);
  const drive = gain * Math.sin(angle);
  let current = 0;
  let previous = 0;
  return impulse => {
    const next = feedback * current - damping * damping * previous + impulse * drive;
    previous = current;
    current = next;
    return next;
  };
}

function taperedPacket(age, length, attackFraction) {
  if (age <= 0 || age >= length) return 0;
  const phase = age / length;
  const attack = Math.min(1, phase / attackFraction);
  return attack * Math.pow(1 - phase, 1.15);
}

function woodModel(random, tuning) {
  const modes = [[89, .064, .88], [183, .045, .48], [318, .031, .41], [517, .020, .26], [932, .009, .21]];
  const timber = modes.map(([hz, decay, gain]) => resonator(hz * tuning, decay, gain));
  const strainLength = .27 + .16 * random();
  let nextRelease = .009;
  let releasePulse = 0;
  let brown = 0;
  return time => {
    const load = taperedPacket(time - .032, strainLength, .23);
    if (time >= nextRelease && time < strainLength) {
      releasePulse = (.22 + load) * (.22 + .77 * random());
      nextRelease += (.002 + random() ** 1.7 * .018) / (.45 + load);
    }
    const grit = random() * 2 - 1;
    brown += .19 * (grit - brown);
    const bite = releasePulse * (.72 + .28 * grit);
    releasePulse *= .48;
    const heel = Math.exp(-time * 63) * Math.min(1, time * 420);
    const excitation = bite + heel * brown * .38 + load * brown * .023;
    return timber.reduce((sum, mode) => sum + mode(excitation), 0) + bite * .22;
  };
}

function ropeModel(random, tuning) {
  const hemp = [[392, .010, .38], [734, .009, .72], [1253, .006, .54], [2071, .003, .30]]
    .map(([hz, decay, gain]) => resonator(hz * tuning, decay, gain));
  const secondBite = .082 + random() * .095;
  const drag = .11 + random() * .10;
  let nextSlip = .018;
  let pressure = .0;
  let slow = 0;
  let fast = 0;
  return time => {
    const stress = taperedPacket(time, drag, .22) + .77 * taperedPacket(time - secondBite, drag * .78, .32);
    if (time >= nextSlip) {
      pressure = stress * (.35 + .65 * random());
      nextSlip += (.0019 + random() * .0055) / (.50 + stress);
    }
    const air = random() * 2 - 1;
    slow += .12 * (air - slow);
    fast += .59 * (air - fast);
    const fibre = fast - slow;
    const slip = pressure * (.65 + .55 * fibre) + stress * fibre * .14;
    pressure *= .32;
    return hemp.reduce((sum, mode) => sum + mode(slip), 0) + .13 * stress * fibre;
  };
}

function encodePcm(samples) {
  const blockBytes = 2;
  const wave = Buffer.alloc(44 + blockBytes * samples.length);
  wave.write("RIFF", 0);
  wave.writeUInt32LE(wave.length - 8, 4);
  wave.write("WAVEfmt ", 8);
  wave.writeUInt32LE(16, 16);
  wave.writeUInt16LE(1, 20);
  wave.writeUInt16LE(1, 22);
  wave.writeUInt32LE(SAMPLE_RATE, 24);
  wave.writeUInt32LE(SAMPLE_RATE * blockBytes, 28);
  wave.writeUInt16LE(blockBytes, 32);
  wave.writeUInt16LE(16, 34);
  wave.write("data", 36);
  wave.writeUInt32LE(samples.length * blockBytes, 40);
  let peak = 0;
  for (const sample of samples) peak = Math.max(peak, Math.abs(sample));
  if (!Number.isFinite(peak) || peak === 0) throw new RangeError("A rendered strain sample is silent or invalid.");
  samples.forEach((value, i) => wave.writeInt16LE(Math.round(32767 * PEAK_LEVEL * value / peak), 44 + i * blockBytes));
  return wave;
}

function render(name, model, seed, tuning, duration) {
  const sampleAt = model(randomSource(seed), tuning);
  const count = Math.round(duration * SAMPLE_RATE);
  const samples = Float32Array.from({ length: count }, (_, i) => {
    const endFade = Math.min(1, (count - 1 - i) / (.02 * SAMPLE_RATE));
    return sampleAt(i / SAMPLE_RATE) * endFade;
  });
  writeFileSync(new URL("../" + name + ".wav", import.meta.url), encodePcm(samples));
}

render("plank_flex", woodModel, 27421, .87, .71);
render("board_joint", woodModel, 8533, 1.19, .62);
render("hemp_draw", ropeModel, 78027, .91, .46);
render("lashing_slip", ropeModel, 3197, 1.21, .44);
