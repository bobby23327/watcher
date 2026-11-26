import {writeFileSync} from 'node:fs';
import {add, blend, cross, mul, sub, unit, X} from './mesh.mjs';
import {bowRailPath, stations, section} from './survey_launch.mjs';
import {canopyPosts} from './survey_wheelhouse.mjs';

const foredeckEnd = -1.81;
const soleHeight = .40;
const transomThickness = .105;
const hullOutput = new URL('../../../game/voyage/boat/launch_hull.tscn', import.meta.url);
const coordinates = points => points.flat().map(value => Number(value.toFixed(4))).join(', ');

function cockpitSection(station, side) {
  const skin = section(station, side);
  const above = skin.findIndex(point => point[1] > soleHeight);
  if (above < 1) throw new RangeError('Cockpit sole must intersect the plated side.');
  const low = skin[above-1], high = skin[above];
  const sole = blend(low, high, (soleHeight-low[1])/(high[1]-low[1]));
  return { bottom: [...skin.slice(0, above), sole], side: [sole, ...skin.slice(above)] };
}

function sectionsAtBulkhead() {
  const aft = stations.findIndex(([z]) => z > foredeckEnd);
  if (aft < 1) throw new RangeError('The cockpit bulkhead must lie between hull stations.');
  const a = stations[aft-1], b = stations[aft];
  const shared = blend(a, b, (foredeckEnd-a[0])/(b[0]-a[0]));
  return {fore: [...stations.slice(0,aft), shared], aft: [shared, ...stations.slice(aft)]};
}

function bowSection(station, side) {
  const skin = section(station, side);
  // The crown supports feet at the hatch while the outer edge meets the rubbing strake.
  return [...skin.slice(0,11), [0,station[3]-.006,station[0]]];
}

function sidePanels(shapes, frames, sign) {
  const side = sign === 1 ? 'Starboard' : 'Port';
  for (let i=1; i<frames.length; i++) {
    const points = [frames[i-1],frames[i]].flatMap(frame => cockpitSection(frame,sign).side);
    shapes.set(side+i, points);
  }
}

function fitRail(shapes, name, path, radius) {
  for (let i=1; i<path.length; i++) {
    const axis = unit(sub(path[i],path[i-1]));
    const u = unit(cross(axis,X)), v = cross(axis,u);
    const points = [path[i-1],path[i]].flatMap(point => [-1,1].flatMap(a =>
      [-1,1].map(b => add(point,add(mul(u,a*radius),mul(v,b*radius))))));
    shapes.set(name+i, points);
  }
}

function hullShapes(fore, aft) {
  const shapes = new Map(), sides = [-1,1];
  shapes.set('Forebody', fore.flatMap(frame => sides.flatMap(side => bowSection(frame,side))));
  shapes.set('Underbody', aft.flatMap(frame => sides.flatMap(side => cockpitSection(frame,side).bottom)));
  for (const sign of sides) sidePanels(shapes,aft,sign);
  const stern = sides.flatMap(sign => cockpitSection(aft.at(-1),sign).side);
  shapes.set('Transom', [...stern, ...stern.map(([x,y,z]) => [x,y,z-transomThickness])]);
  canopyPosts.forEach((post,i) => fitRail(shapes,'CanopyPost'+i+'_',post,.031));
  fitRail(shapes, 'PortBowRail', bowRailPath(-1), .022);
  fitRail(shapes, 'StarboardBowRail', bowRailPath(1), .022);
  return shapes;
}

export function bakeLaunchCollision() {
  const {fore, aft} = sectionsAtBulkhead();
  const shapes = hullShapes(fore, aft);
  const drySection = (frame,floor) => [section(frame,1)[10][0],floor,frame[0]];
  const drySections = [...fore.map(frame => drySection(frame,frame[3]-.031)),
    ...aft.map(frame => drySection(frame,soleHeight))];
  const resources = Array.from(shapes, ([name,points]) =>
    `[sub_resource type="ConvexPolygonShape3D" id="${name}"]\npoints = PackedVector3Array(${coordinates(points)})`);
  const node = `[node name="Deck" type="AnimatableBody3D"]\nmetadata/dry_sections = PackedVector3Array(${coordinates(drySections)})`;
  const children = Array.from(shapes.keys(), name =>
    `[node name="${name}" type="CollisionShape3D" parent="."]\nshape = SubResource("${name}")`);
  writeFileSync(hullOutput, ['[gd_scene format=3]', ...resources, node, ...children].join('\n\n')+'\n');
}
