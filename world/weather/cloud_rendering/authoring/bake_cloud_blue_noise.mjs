import { writeFileSync } from "node:fs";
import { deflateSync } from "node:zlib";

const side = 32;
const slices = 32;
const tilesPerRow = 8;
const rankLevels = 256;
const sampleCount = side * side * slices;
const energyScale = 100_000;
const gaussianSigma = 1.9;
const kernelRadius = 6;
const initialCount = Math.floor(sampleCount * 0.10);
const output = new URL("../cloud_blue_noise.png", import.meta.url);

function gaussian(distanceSquared) {
  return Math.round(energyScale * Math.exp(-distanceSquared / (2 * gaussianSigma * gaussianSigma)));
}

function energyKernel() {
  const taps = [];
  for (let y = -kernelRadius; y <= kernelRadius; y++) {
    for (let x = -kernelRadius; x <= kernelRadius; x++) {
      taps.push([x, y, 0, gaussian(x * x + y * y)]);
    }
  }
  // A contribution exists within the current spatial slice or at the same pixel over time.
  for (let time = -kernelRadius; time <= kernelRadius; time++) {
    if (time !== 0) taps.push([0, 0, time, gaussian(time * time)]);
  }
  return taps;
}

function seededRandom() {
  let state = 0x1948c254;
  return () => {
    state ^= state << 13;
    state ^= state >>> 17;
    state ^= state << 5;
    return state >>> 0;
  };
}

class EnergyField {
  energy = new Int32Array(sampleCount);
  occupied = new Uint8Array(sampleCount);
  #taps = energyKernel();

  toggle(index) {
    const change = this.occupied[index] ? -1 : 1;
    this.occupied[index] ^= 1;
    const x = index % side;
    const y = Math.floor(index / side) % side;
    const time = Math.floor(index / (side * side));
    for (const [dx, dy, dt, weight] of this.#taps) {
      const neighbor = (x + dx + side) % side + side * (
        (y + dy + side) % side + side * ((time + dt + slices) % slices));
      this.energy[neighbor] += weight * change;
    }
  }

  strongest() {
    return this.#find(1, 1);
  }

  weakest() {
    return this.#find(0, -1);
  }

  #find(occupied, direction) {
    let index = -1;
    let best = Number.NEGATIVE_INFINITY;
    for (let i = 0; i < sampleCount; i++) {
      const score = this.energy[i] * direction;
      if (this.occupied[i] === occupied && score > best) {
        best = score;
        index = i;
      }
    }
    if (index < 0) throw new Error("The cloud noise rank field has no eligible sample.");
    return index;
  }

  invert() {
    const fullEnergy = this.#taps.reduce((sum, tap) => sum + tap[3], 0);
    for (let i = 0; i < sampleCount; i++) {
      this.occupied[i] ^= 1;
      this.energy[i] = fullEnergy - this.energy[i];
    }
  }
}

function initialPattern(field) {
  const next = seededRandom();
  for (let i = 0; i < initialCount; i++) {
    let index;
    do index = next() % sampleCount;
    while (field.occupied[index]);
    field.toggle(index);
  }
  for (let i = 0; i < sampleCount; i++) {
    const cluster = field.strongest();
    field.toggle(cluster);
    const hole = field.weakest();
    field.toggle(hole);
    if (hole === cluster) return field.occupied.slice();
  }
  throw new Error("The initial cloud noise seed failed to converge.");
}

function rankSamples() {
  const field = new EnergyField();
  const seed = initialPattern(field);
  const ranks = new Uint16Array(sampleCount);
  const halfway = sampleCount / 2;
  for (let rank = initialCount - 1; rank >= 0; rank--) {
    const cluster = field.strongest();
    ranks[cluster] = rank;
    field.toggle(cluster);
  }
  seed.forEach((sample, index) => { if (sample) field.toggle(index); });
  for (let rank = initialCount; rank < halfway; rank++) {
    const hole = field.weakest();
    ranks[hole] = rank;
    field.toggle(hole);
  }
  field.invert();
  for (let rank = halfway; rank < sampleCount; rank++) {
    const cluster = field.strongest();
    ranks[cluster] = rank;
    field.toggle(cluster);
  }
  return ranks;
}

function atlasPixels(ranks, width, height) {
  const rows = Buffer.alloc((width + 1) * height);
  for (let time = 0; time < slices; time++) {
    const left = time % tilesPerRow * side;
    const top = Math.floor(time / tilesPerRow) * side;
    for (let y = 0; y < side; y++) {
      for (let x = 0; x < side; x++) {
        const rank = ranks[(time * side + y) * side + x];
        const pixel = (top + y) * (width + 1) + left + x + 1;
        rows[pixel] = Math.floor(rank * rankLevels / sampleCount);
      }
    }
  }
  return rows;
}

function crc(bytes) {
  const polynomial = 0xedb88320;
  let value = 0xffffffff;
  for (const byte of bytes) {
    value ^= byte;
    for (let bit = 0; bit < 8; bit++) value = (value >>> 1) ^ ((value & 1) ? polynomial : 0);
  }
  return (value ^ 0xffffffff) >>> 0;
}

function pngChunk(name, data) {
  const size = Buffer.alloc(4);
  size.writeUInt32BE(data.length);
  const body = Buffer.concat([Buffer.from(name, "ascii"), data]);
  const checksum = Buffer.alloc(4);
  checksum.writeUInt32BE(crc(body));
  return Buffer.concat([size, body, checksum]);
}

function saveAtlas(ranks) {
  const width = side * tilesPerRow;
  const height = side * slices / tilesPerRow;
  const header = Buffer.alloc(13);
  header.writeUInt32BE(width);
  header.writeUInt32BE(height, 4);
  header[8] = 8;
  const signature = Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]);
  const pixels = atlasPixels(ranks, width, height);
  writeFileSync(output, Buffer.concat([signature, pngChunk("IHDR", header),
    pngChunk("IDAT", deflateSync(pixels)), pngChunk("IEND", Buffer.alloc(0))]));
}

saveAtlas(rankSamples());
