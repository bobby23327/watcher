import {readFileSync, writeFileSync} from 'node:fs';

export const Tiles = Object.freeze({
  speed: 0, tachometer: 1, volts: 2, fuel: 3, oil: 4, compass: 5, tilt: 6, chart: 7,
  brass: 8, teal: 9, rubber: 10, red: 11, copper: 12, key: 13, steel: 14, ivory: 15,
});
const grid = 4;
const cell = 256;
const chalk = '#e5dbc1';
const white = '#f6edd8';
const rust = '#c26948';
const green = '#91a695';
const tau = Math.PI * 2;

const letters = {
  A:'M0 8L2.4 0L4.8 8M1 5.1H3.8', C:'M4.4 1L3.5 0H1.1L0 1.2V6.8L1.1 8H3.5L4.4 7',
  D:'M0 0H2.7L4.5 1.9V6.1L2.7 8H0Z', E:'M4.6 0H0V8H4.6M0 3.9H3.6', F:'M0 8V0H4.6M0 3.9H3.7',
  G:'M4.4 1L3.5 0H1.1L0 1.2V6.8L1.1 8H3.5L4.4 7V4.2H2.8',
  H:'M0 0V8M4.5 0V8M0 4H4.5', I:'M0 0H4M2 0V8M0 8H4', K:'M0 0V8M4.7 0L0 4L4.7 8',
  L:'M0 0V8H4.6', M:'M0 8V0L2.4 4.1L4.8 0V8', N:'M0 8V0L4.7 8V0',
  O:'M.9 0H3.6L4.5 1V7L3.6 8H.9L0 7V1Z', P:'M0 8V0H3.5L4.5 1V3.2L3.5 4.2H0',
  R:'M0 8V0H3.5L4.5 1V3.2L3.5 4.2H0M2.1 4.2L4.7 8',
  S:'M4.6 0H1L0 1V3L1 4H3.5L4.5 5V7L3.5 8H0', T:'M0 0H4.8M2.4 0V8', U:'M0 0V6.8L1.1 8H3.4L4.5 6.8V0',
  V:'M0 0L2.4 8L4.8 0', W:'M0 0L.8 8L2.4 3.5L4 8L4.8 0', X:'M0 0L4.7 8M4.7 0L0 8',
  Y:'M0 0L2.4 4L4.8 0M2.4 4V8',
  '0':'M1 0H3.5L4.5 1V7L3.5 8H1L0 7V1Z', '1':'M.6 1.7L2.5 0V8M.5 8H4.5',
  '2':'M0 1L1 0H3.5L4.5 1V3L0 7V8H4.5', '3':'M0 0H3.4L4.5 1.1V3L3.5 4L4.5 5V7L3.5 8H0M1.7 4H3.5',
  '4':'M3.8 8V0L0 5.5H4.9', '5':'M4.4 0H0V3.9H3.4L4.5 5V7L3.4 8H0',
  '6':'M4.4 0H1.2L0 1.4V7L1 8H3.5L4.5 7V5L3.5 4H0', '7':'M0 0H4.6L1.4 8',
  '8':'M1 0H3.5L4.5 1V3L3.5 4H1L0 3V1ZM1 4H3.5L4.5 5V7L3.5 8H1L0 7V5Z',
  '9':'M4.5 4H1L0 3V1L1 0H3.5L4.5 1V6.8L3.4 8H.1', '°':'M1.5 0H3L3.8 .8V2.2L3 3H1.5L.7 2.2V.8Z',
  '-':'M.5 4H4.2', '/':'M4.5 0L.4 8',
};

function stamp(text, x, y, height, ink = chalk, weight = .84) {
  const scale = height / 8;
  const start = x - (text.length * 6.4 - 1.6) * scale / 2;
  const paths = [...text].map((char, i) => {
    if (char === ' ') return '';
    const path = letters[char];
    if (!path) throw new RangeError('Cabin font has no glyph for ' + char);
    return '<path d="' + path + '" transform="translate(' + i * 6.4 + ' 0)"/>';
  }).join('');
  return '<g transform="translate(' + start + ' ' + (y-height/2) + ') scale(' + scale + ')" fill="none" stroke="' + ink
    + '" stroke-width="' + weight + '" stroke-linecap="round" stroke-linejoin="round">' + paths + '</g>';
}

export function tileUV(tile, u, v) {
  return [(tile % grid + u) / grid, (Math.floor(tile / grid) + v) / grid];
}

const pt = ([x,y]) => x.toFixed(2) + ',' + y.toFixed(2);
const line = (a, b, stroke, width) =>
  '<polyline points="' + pt(a) + ' ' + pt(b) + '" fill="none" stroke="' + stroke + '" stroke-width="' + width + '"/>';
const disc = (x,y,r,fill) => '<circle cx="' + x + '" cy="' + y + '" r="' + r + '" fill="' + fill + '"/>';
const poly = (points, fill, stroke = 'none', width = 1) => '<polygon points="' + points.map(pt).join(' ')
  + '" fill="' + fill + '" stroke="' + stroke + '" stroke-width="' + width + '"/>';
const polar = (radius, angle, x = 128, y = 128) => [x + radius * Math.sin(angle), y - radius * Math.cos(angle)];
const rangeAngle = fraction => Math.PI * 1.5 * (fraction - .5);

function plate(outer, middle, inner) {
  return '<rect width="256" height="256" fill="' + outer + '"/>' + disc(128,128,121,middle) + disc(128,128,110,inner);
}

function arc(radius, start, end, ink, width) {
  const a = polar(radius,rangeAngle(start)), b = polar(radius,rangeAngle(end));
  return '<path d="M' + pt(a) + ' A' + radius + ' ' + radius + ' 0 ' + (end-start > 2/3 ? 1 : 0)
    + ' 1 ' + pt(b) + '" fill="none" stroke="' + ink + '" stroke-width="' + width + '"/>';
}

function dial(labels, label, subdivisions, alertAt = 1, safe = null) {
  const majorCount = labels.length - 1;
  const intervals = majorCount * subdivisions;
  let drawing = plate('#232723', '#303a34', '#202a29') + arc(106, 0, 1, '#7b796a', 1.1)
    + arc(92, .01, .99, '#43524c', .7);
  if (alertAt < 1) drawing += arc(102, alertAt, 1, rust, 4);
  if (safe) drawing += arc(102, safe[0], safe[1], green, 3);
  for (let i=0; i<=intervals; i++) {
    const angle = rangeAngle(i / intervals);
    const major = i % subdivisions === 0;
    drawing += line(polar(103,angle), polar(major ? 87 : 95,angle), i / intervals >= alertAt ? '#df8e6b' : chalk, major ? 2.8 : 1.45);
    if (major && labels[i/subdivisions]) {
      const [x,y] = polar(labels.length > 6 ? 70 : 71,angle);
      drawing += stamp(labels[i/subdivisions], x, y, labels.length > 6 ? 15 : 17, white);
    }
  }
  return drawing + stamp(label, 128, 198, 14, '#d2c6a8') + stamp('WATCH', 128, 220, 7, '#879287', .70);
}

function compass() {
  let drawing = plate('#102024', '#1d3b40', '#132a2f')
    + disc(128,128,95,'#152e33')
    + arc(108,0,1,'#7d988c',1.15)
    + arc(84,0,1,'#4d6b66',.85)
    + arc(50,0,1,'#395452',.75);
  for(let i=0; i<72; i++) {
    const a = i * tau / 72;
    const cardinal = i % 18 === 0;
    const major = i % 6 === 0;
    const inner = cardinal ? 91 : (major ? 96 : 102);
    const stroke = i === 0 ? '#eb7450' : (cardinal ? white : chalk);
    drawing += line(polar(110,a), polar(inner,a), stroke, cardinal ? 3.2 : (major ? 2.1 : 1.15));
  }
  for (let i=0; i<8; i++) {
    const a = tau/16 + i*tau/8;
    drawing += poly([polar(40,a),polar(6,a-.45),[128,128],polar(6,a+.45)], '#2b4749');
  }
  for (let i=0; i<4; i++) {
    const a = tau/8 + i*tau/4;
    drawing += poly([polar(54,a),polar(10,a-.52),[128,128],polar(10,a+.52)], '#426461');
    drawing += poly([polar(54,a),polar(10,a+.52),[128,128]], '#263f40');
  }
  for (const [i,label] of ['N','E','S','W'].entries()) {
    const a = i*tau/4;
    const [x,y] = polar(70,a);
    const ink = i === 0 ? '#ef7952' : '#f8f0dc';
    drawing += poly([polar(50,a),polar(12,a-.55),[128,128],polar(12,a+.55)], i === 0 ? '#8c4435' : '#4a6b68');
    drawing += poly([polar(50,a),polar(12,a+.55),[128,128]], i === 0 ? '#5d2b24' : '#2d4748');
    drawing += stamp(label,x,y,27,ink,1.15);
  }
  for (const [deg,text] of [[45,'NE'],[135,'SE'],[225,'SW'],[315,'NW']]) {
    const [x,y] = polar(76, deg * Math.PI / 180);
    drawing += stamp(text,x,y,10.5,'#a9bbb0',.82);
  }
  return drawing + disc(128,128,11,'#2d4547') + disc(128,128,6,'#b39155');
}

function tilt() {
  let drawing = '<rect width="256" height="256" fill="#c1aa80"/>' + disc(128,112,110,'#cab58a');
  const gauge = (r, a) => [128 + r * Math.sin(a), 64 + r * Math.cos(a)];
  for (let degrees=-30; degrees<=30; degrees+=5) {
    const angle = degrees * Math.PI/180;
    const labeled = degrees % 15 === 0;
    const color = Math.abs(degrees) >= 25 ? '#864233' : '#323d35';
    drawing += line(gauge(labeled ? 93 : 96,angle), gauge(104,angle), color, labeled ? 2.8 : 1.8);
    if (labeled) {
      const [x,y] = gauge(76,angle);
      drawing += stamp(String(Math.abs(degrees)), x, y, 9.5, color, .95);
    }
  }
  drawing += '<path d="M76,154 Q128,184 180,154" fill="none" stroke="#645a44" stroke-width="1.2"/>';
  return drawing + stamp('ROLL', 128, 68+24, 11, '#5e5745') + stamp('°', 128, 180, 12, '#66563f');
}

function parsePoints(asset, field) {
  const values = asset.match(new RegExp('^' + field + ' = PackedVector2Array\\(([^)]*)\\)', 'm'))?.[1];
  if (!values) return [];
  const numbers = values.split(', ').map(Number);
  return Array.from({length:numbers.length/2}, (_,i) => numbers.slice(i*2,i*2+2));
}

function readChart(source) {
  const asset = readFileSync(new URL('../../../../../world/voyage/' + source, import.meta.url), 'utf8');
  const [,x,z] = asset.match(/^Center = Vector2\(([^,]+), ([^)]+)\)/m).map(Number);
  const shorelines = ['Shoreline','SecondaryShoreline'].map(field => parsePoints(asset,field)).filter(points => points.length);
  const [,dockX,,dockZ] = asset.match(/^Mooring = Vector3\(([^,]+), ([^,]+), ([^)]+)\)/m).map(Number);
  return {x, z, dock:[dockX,dockZ], shorelines};
}

function chartGrid() {
  let drawing = '<rect width="256" height="256" fill="#d4c5a5"/><rect x="12" y="34" width="232" height="198" fill="#b9c4ab"/>';
  for(let x=16; x<=240; x+=16) drawing += line([x,35],[x,232],'#9eaf9d',.52);
  for(let y=40; y<=232; y+=16) drawing += line([12,y],[244,y],'#9eaf9d',.52);
  return drawing + '<rect x="12" y="34" width="232" height="198" fill="none" stroke="#566e64" stroke-width="1"/>';
}

function chart() {
  const map = ([x,z]) => [160+x*.098,62+z*.0838];
  const sites = [readChart('island/watch_chart.tres'),readChart('island/kittiwake_chart.tres'),readChart('north_reach.tres')];
  let drawing = chartGrid() + stamp('NORTH REACH',128,20,12,'#344e42');
  for (const site of sites) for (const shoreline of site.shorelines) {
    for (const [growth,stroke,width] of [[2.4,'#8ba391',.8],[1.62,'#789988',.7]]) {
      drawing += poly(shoreline.map(([x,z]) => map([site.x+x*growth,site.z+z*growth])),'none',stroke,width);
    }
    drawing += poly(shoreline.map(([x,z]) => map([site.x+x,site.z+z])),'#c0ad78','#657454',.9);
  }
  drawing += '<polyline points="' + [sites[2].dock,[-490,320],sites[0].dock,[155,690],[200,1240],sites[1].dock]
    .map(p => pt(map(p))).join(' ') + '" fill="none" stroke="#9a5a49" stroke-width="1.6" stroke-dasharray="4 2"/>';
  for (const site of sites) {
    const dock = map(site.dock);
    drawing += disc(...dock,2.3,'#a44e3a') + disc(...dock,.85,'#dbccb0');
  }
  return drawing + stamp('WATCH',193,50,8,'#425346') + stamp('KITTIWAKE',194,219,8,'#425346')
    + stamp('LEGACY',58,153,8,'#425346') + stamp('N',225,47,8,'#425346')
    + poly([[225,55],[222,66],[225,63],[228,66]],'#425346') + stamp('SURVEY 07',184,242,7,'#5b6450');
}

function wear(seed, count, tint) {
  let state = seed;
  const next = () => ((state = (Math.imul(state,1664525)+1013904223) >>> 0) / 4294967296);
  let drawing = '';
  for(let i=0; i<count; i++) {
    const x=next()*247, y=next()*252, length=1+next()*7.0, opacity=.05+next()*.13;
    drawing += '<g opacity="' + opacity.toFixed(2) + '">' + line([x,y],[x+length,y+length*.36],tint,.5+next()*1.15) + '</g>';
  }
  return drawing;
}

function finish(fill, streak, seed) {
  return '<rect width="256" height="256" fill="' + fill + '"/>' + wear(seed,215,streak) + wear(seed+8,125,'#312f27');
}

function key() {
  return finish('#974d3a','#c29167',698) + '<rect x="25" y="21" width="206" height="210" rx="23" fill="none" stroke="#633a2e" stroke-width="6"/>'
    + '<path d="M43 49Q55 35 83 39H195" fill="none" stroke="#bc8165" stroke-width="5"/>'
    + stamp('WATCH',128,111,24,'#e6cfab') + stamp('07',128,167,35,'#f2dfb9',.96);
}

export function bakeAtlas() {
  const cells = [
    dial(['0','5','10','15','20','25','30'],'KTS',5,.85),
    dial(['0','1','2','3','4','5','6'],'RPM X1000',3,.83),
    dial(['8','10','12','14','16'],'V',2,1,[.47,.78]),
    dial(['E','','1/2','','F'],'FUEL',3,1,[.22,.94]) + arc(102,0,.18,rust,4),
    dial(['40','60','80','100','120'],'OIL °C',3,.81),
    compass(), tilt(), chart(), finish('#a38147','#d4b578',691), finish('#355e5e','#6a9b8f',692),
    finish('#303532','#5e6258',693), finish('#a6503c','#e49570',694), finish('#a97252','#d5a483',695),
    key(), finish('#828981','#b3b9a5',696), finish('#e7d7ac','#f8edca',697),
  ];
  const artwork = cells.map((image, i) => '<g transform="translate(' + (i%grid)*cell + ' ' + Math.floor(i/grid)*cell
    + ')">' + image + (i<8 ? wear(i+45,90,'#eee0b6') : '') + '</g>').join('\n');
  writeFileSync(new URL('../cabin_atlas.svg',import.meta.url),
    '<svg xmlns="http://www.w3.org/2000/svg" width="1024" height="1024" viewBox="0 0 1024 1024">\n' + artwork + '\n</svg>\n');
}
