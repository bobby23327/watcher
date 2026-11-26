import {Asset, save, Z} from './mesh.mjs';
import {loft} from './boatwright.mjs';
import {pathToFileURL} from 'node:url';

const dialX = -.071;

function roundedSection(x, y, z, width, height, radius) {
  const points = [];
  const corners = [[1,1],[-1,1],[-1,-1],[1,-1]];
  for (const [i, [sx,sy]] of corners.entries()) {
    const cx = x+sx*(width/2-radius), cy = y+sy*(height/2-radius);
    for (let j=0; j<=5; j++) {
      const a = (i+j/5)*Math.PI/2;
      points.push([cx+Math.cos(a)*radius,cy+Math.sin(a)*radius,z]);
    }
  }
  return points;
}

function shell(body, x, y, sections, finishes) {
  loft(body,sections.map(([z,w,h,r]) => roundedSection(x,y,z,w,h,r)),finishes);
}

function cabinet(body) {
  shell(body,0,0,[[-.068,.241,.075,.012],[-.064,.249,.083,.013],[-.009,.252,.086,.013],
    [-.006,.256,.09,.014],[-.003,.256,.09,.014],[0,.250,.084,.012]],
    ['beam','kelp','kelp','brass','kelp']);
  for (const x of [-.095,-.086,-.077,-.068,-.059,-.050])
    body.block([x,.04215,-.039],[.0032,.0009,.020],'beam');
  for (const x of [-.105,.105])
    body.block([x,-.0436,-.041],[.024,.004,.035],'tire');
  shell(body,.039,0,[[-.0004,.142,.062,.008],[.0018,.144,.064,.009],[.003,.138,.057,.006],
    [.0034,.133,.053,.005]],['beam','brass','SmokedDisplay']);
}

function faceScrews(body) {
  for (const [i,x] of [-.114,.114].entries()) for (const [j,y] of [-.032,.032].entries()) {
    const seat = [x,y,0], head = [x,y,.0014];
    body.pipe(seat,head,.0033,'brass',12,.0028);
    const angle = (i*2+j)*.73+.36;
    const dx = Math.cos(angle)*.0021, dy = Math.sin(angle)*.0021;
    body.beam([x-dx,y-dy,.0015],[x+dx,y+dy,.0015],.00065,.00030,'coal');
  }
}

function dialFace(body) {
  const at = (radius,angle,z) => [dialX+Math.sin(angle)*radius,Math.cos(angle)*radius,z];
  body.pipe([dialX,0,-.0001],[dialX,0,.0034],.0366,'beam',52,.0362);
  body.pipe([dialX,0,.0033],[dialX,0,.0046],.0332,'coal',52);
  body.ring([dialX,0,.0044],Z,.0344,.0018,'brass',52,8);
  for (let i=0; i<24; i++) {
    const angle = Math.PI*i/12, major = i%3 === 0;
    body.beam(at(major ? .024 : .0275,angle,.0050),at(.0305,angle,.0050),
      major ? .0014 : .00085,.00045,major ? 'ivory' : 'brass');
  }
  body.face([[dialX-.0033,.0300,.0055],[dialX+.0033,.0300,.0055],[dialX,.0337,.0055]],'amber');
}

function pointer(body) {
  body.group('BearingPointer',{translation:[dialX,0,.006]});
  const shaft = [[-.00145,-.010,0],[.00145,-.010,0],[.00145,.016,0],[-.00145,.016,0]];
  body.face(shaft,'ivory');
  body.face([[-.0053,.012,.0002],[.0053,.012,.0002],[0,.025,.0002]],'amber');
  body.pipe([0,0,0],[0,0,.0015],.00315,'brass',16);
}

export function bakeBearingReceiver() {
  const body = new Asset('island_bearing_receiver',{SmokedDisplay:'tire'});
  body.group('ReceiverCabinet');
  cabinet(body);
  faceScrews(body);
  dialFace(body);
  pointer(body);
  save(body,new URL('../models/',import.meta.url));
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) bakeBearingReceiver();
