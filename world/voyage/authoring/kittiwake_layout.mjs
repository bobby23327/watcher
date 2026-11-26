export const chartBounds = [-8000, -8000, 16000, 16000];
export const destinationCenter = [0, 1660];
export const homeOutline = [
  [0, -24], [16, -20], [29, -11], [30, 1], [26, 13], [16, 21], [5, 24],
  [-6, 32], [-16, 33], [-24, 25], [-34, 18], [-34, 2], [-32, -9], [-17, -19],
];
export const skerryOutline = [
  [-48, 24], [-37, 27], [-33, 35], [-37, 44], [-46, 47], [-56, 45], [-62, 39], [-60, 30],
];
export const homeBerth = { callsign: 'WATCH', land: [-6.2, 1.45, 37], boat: [-3.59, 0, 37.4], yaw: Math.PI };
export const destinationBerth = { callsign: 'KITTIWAKE', land: [3, 1.45, 1527], boat: [5.55, 0, 1522], yaw: 0 };
const shoreBearings = [
  128, 143, 151, 135, 151, 126, 143, 137, 156, 152, 140, 134,
  152, 142, 150, 142, 154, 143, 147, 147, 134, 151, 149, 143,
];
const fullResolutionSector = 2;
export const shore = shoreBearings.flatMap((radius, index) => Array.from({length: fullResolutionSector}, (_, slice) => {
  const fraction = slice / fullResolutionSector;
  const meters = radius + (shoreBearings[(index + 1) % shoreBearings.length] - radius) * fraction;
  const angle = (index + fraction) * Math.PI * 2 / shoreBearings.length;
  return [Math.sin(angle) * meters, -Math.cos(angle) * meters];
}));
export const profile = [
  [0.04, 24], [0.13, 24], [0.23, 22], [0.34, 19], [0.45, 15], [0.57, 11], [0.69, 7],
  [0.80, 4.4], [0.885, 2.4], [0.94, 1.05], [1, 0], [1.035, -0.8], [1.085, -2.4],
  [1.15, -5.4], [1.28, -10.8], [1.43, -19], [1.56, -30], [1.70, -48],
];
export const lookout = { x: 0, z: -35, rock: 21, clearRadius: 9 };

export function terrainHeight(outlineIndex, radius, baseHeight) {
  const point = shore[outlineIndex];
  if (radius >= 1 || baseHeight < 1.1) return baseHeight;
  const angle = outlineIndex * Math.PI * 2 / shore.length;
  const hillFade = Math.max(0, 1 - Math.abs(radius - 0.53) / 0.41);
  const coastalTeeth = 9.2 * (0.33 + Math.cos(angle * 2 - 1.28) ** 2 * 0.67) * hillFade;
  const seam = (Math.sin(angle * 7 + radius * 17) + Math.cos(angle * 11)) * 0.86 * hillFade;
  const pathClear = Math.min(1, Math.abs(point[0] * radius) / 18);
  const ground = baseHeight + (coastalTeeth + seam) * pathClear;
  const distance = Math.hypot(point[0] * radius - lookout.x, point[1] * radius - lookout.z);
  const pad = 1 - Math.min(1, Math.max(0, (distance - lookout.clearRadius) / 7));
  return ground + (lookout.rock - ground) * pad;
}

export function terrainColor(x, y, z, radius) {
  const tones = {
    bed: [0.22, 0.28, 0.25],
    gravel: [0.29, 0.23, 0.14],
    moss: [0.15, 0.20, 0.077],
    cliff: [0.082, 0.112, 0.104],
    heath: [0.24, 0.27, 0.108],
  };
  const pathX = 4 * Math.sin(z * 0.07);
  const footpath = Math.max(0, 1 - Math.abs(x - pathX) / 9);
  const windward = (Math.sin(0.051 * x - 0.045 * z) + 1) * 0.5;
  if (radius >= 1.045) return tones.bed;
  if (y < 2.4) return tones.gravel;
  const surface = windward > 0.69 ? tones.cliff : y < 18 ? tones.moss : tones.heath;
  const amount = z < -33 && z > -133 ? footpath * 0.68 : y < 4 ? 0.22 : 0;
  return surface.map((channel, index) => channel + (tones.gravel[index] - channel) * amount);
}
