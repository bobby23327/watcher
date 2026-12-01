"""Build each glove as one skinned surface, including the skin between digits."""
from collections import defaultdict
from math import atan2, cos, dist, floor, pi, radians, sin, tan, tau

from keeper_mesh import add, cross, dot, finish, mix, scale, sub, unit

FORWARD = (0, 0, -1)
LEATHER = finish("645047", .62)
FINGER_ARC = 6
SIDE_ARC = 4
PALM_ARC = 4 * FINGER_ARC
PALM_LOOP = 2 * (PALM_ARC + SIDE_ARC)
THUMB_ROWS = (4, 6)
THUMB_COLUMNS = (PALM_LOOP - 12, PALM_LOOP)
JOINT_BLEND = .011

# Gloved knuckles and phalanx lengths in millimetres, from index to little finger.
# Local coordinates run across the hand toward the little finger, dorsally, and forward.
FINGERS = (
    ((-30, 3, 89), (42, 27, 20), 9.7, -6),
    ((-9.5, 5, 94), (46, 30, 21), 9.9, -1),
    ((11, 4, 90), (43, 28, 20), 9.5, 2),
    ((30, 0, 80), (34, 23, 17), 8.6, 7),
)
THUMB = ((-18, -5, 14), (-43, -14, 42), (-58, -20, 65), (-64, -26, 83))

# Stations count phalanges, from the root at zero to the centre of the pad at three.
DIGIT_SECTIONS = (
    (.55, 1.03, .99), (.72, 1.01, .96), (.86, .98, .94), (.93, 1.0, .99), (1, .98, .96),
    (1.16, .93, .94), (1.32, .90, .90), (1.62, .87, .86), (1.83, .84, .86),
    (1.93, .86, .91), (2, .85, .89), (2.18, .83, .86), (2.38, .83, .83), (2.58, .81, .79),
    (2.74, .79, .76), (2.88, .75, .69), (3, .67, .58),
)


def relaxed_digit(index, root, lengths, spread):
    pivots = [root]
    spread = radians(spread)
    for length, flex in zip(lengths, (8 + 2.5*index, 18 + 4.5*index, 29 + 6*index)):
        flex = radians(flex)
        direction = (sin(spread)*cos(flex), -sin(flex), cos(spread)*cos(flex))
        pivots.append(add(pivots[-1], scale(direction, length)))
    return pivots


def build_glove(mesh, side, elbow, wrist):
    right = side == "R"
    across = (1, 0, 0) if right else (0, -1, 0)
    dorsal = (0, 1, 0) if right else (-1, 0, 0)

    def point(local):
        x, y, z = local
        return add(wrist, scale(add(add(scale(across, x), scale(dorsal, y)), scale(FORWARD, z)), .001))

    palm = [point(p) for p in ((0, 0, 0), (0, 0, 18), (1, 0, 37), (1, 1, 58))]
    specs = []
    for i, (root, lengths, width, spread) in enumerate(FINGERS):
        pivots = [point(p) for p in relaxed_digit(i, root, lengths, spread)]
        specs.append((pivots, width * .001, width * .00090))
    specs.append(([point(p) for p in THUMB], .0122, .0103))
    Glove(mesh, side, elbow, palm, specs, across, dorsal).build()

def smooth(a, b, x):
    t = max(0, min(1, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


def frame(along, width_axis, winding):
    width = unit(sub(width_axis, scale(along, dot(width_axis, along))))
    return width, scale(cross(width, along), winding)


def arc(start, end, count):
    return [start + (end - start) * k / count for k in range(count)]


def loop_angles(across):
    return (arc(-pi/3, pi/3, across) + arc(pi/3, 2*pi/3, SIDE_ARC) +
            arc(2*pi/3, 4*pi/3, across) + arc(4*pi/3, 5*pi/3, SIDE_ARC))


class FingerBend:
    def __init__(self, pivot, station, incoming, outgoing, depth, available):
        self.incoming = incoming
        alignment = dot(incoming, outgoing)
        normal = sub(outgoing, scale(incoming, alignment))
        self.inward = unit(normal)
        self.angle = atan2(dist(normal, (0, 0, 0)), alignment)
        tangent = tan(self.angle * .5)
        self.trim = min(available, max(JOINT_BLEND, depth * 1.65))
        self.radius = self.trim / tangent
        self.station = station
        self.start = add(pivot, scale(incoming, -self.trim))

    def sample(self, fraction):
        a = self.angle * fraction
        forward = scale(self.incoming, sin(a))
        inward = scale(self.inward, 1 - cos(a))
        center = add(self.start, scale(add(forward, inward), self.radius))
        direction = add(scale(self.incoming, cos(a)), scale(self.inward, sin(a)))
        return center, direction


class Digit:
    def __init__(self, mesh, hand, index, pivots, width, depth, axis, winding):
        self.pivots, self.axis, self.winding = pivots, axis, winding
        self.width, self.depth = width, depth
        self.directions = [unit(sub(b, a)) for a, b in zip(pivots, pivots[1:])]
        a, b, c = (dist(p, q) for p, q in zip(pivots, pivots[1:]))
        self.stations = (0, a, a + b, a + b + c)
        # The inside wall of each curved finger needs room before it reaches the next phalanx.
        self.bends = [FingerBend(pivots[i], self.stations[i], *self.directions[i-1:i+1],
                                 depth, trim) for i, trim in ((1, min(a*.49, b*.49)),
                                                             (2, min(b*.49, c*.76)))]
        self.names = [hand]
        for prefix, p in zip(("Digit", "Middle", "Tip", "Pad"), pivots):
            name = f"{prefix}{index}{hand[-1]}"
            mesh.ids[name] = len(mesh.bones)
            mesh.bones.append((name, self.names[-1], p))
            self.names.append(name)

    def bind_frame(self, fraction):
        segment = min(floor(fraction), 2)
        a, b = self.stations[segment:segment+2]
        station = a + (b - a) * (fraction - segment)
        for i, bend in enumerate(self.bends):
            if abs(station - bend.station) < bend.trim:
                t = .5 + (station - bend.station) / (2 * bend.trim)
                center, tangent = bend.sample(t)
                # Spread flexion across the knuckle so the palm-side wall stays outside the joint on a tight grip.
                weight = .75 * t + .25 * smooth(0, 1, t)
                return center, tangent, {self.names[i+1]: 1 - weight, self.names[i+2]: weight}
        center = add(self.pivots[segment], scale(self.directions[segment], station - a))
        hand = .15 * (1 - smooth(.27, .66, fraction))
        return center, self.directions[segment], {self.names[0]: hand, self.names[segment+1]: 1 - hand}

    def thumb_angles(self, positions):
        width, depth = frame(self.directions[0], self.axis, self.winding)
        center = mean(positions)
        phase = arc(0, tau, len(positions))
        # Align the thumb ring to the palm opening by fitting a rotation in the root frame.
        alignment = sum(complex(dot(sub(p, center), depth), dot(sub(p, center), width)) *
                        complex(cos(a), -sin(a)) for p, a in zip(positions, phase))
        offset = atan2(alignment.imag, alignment.real)
        return [a + offset for a in phase]


def mean(points):
    return scale(tuple(map(sum, zip(*points))), 1 / len(points))


class Glove:
    def __init__(self, mesh, side, elbow, palm_path, specs, across, dorsal):
        self.mesh, self.hand, self.twist = mesh, "Hand" + side, "ForearmTwist" + side
        self.links, self.relaxation = defaultdict(set), {}
        self.wrist = palm_path[0]
        self.winding = 1 if side == "R" else -1
        self.span, self.dorsal = across, dorsal
        self.digits = [Digit(mesh, self.hand, i, pivots, width, depth,
                             across if i < 4 else dorsal, self.winding)
                       for i, (pivots, width, depth) in enumerate(specs)]
        self.knuckles = [digit.pivots[0] for digit in self.digits[:4]]
        self.ridge = add(mean(self.knuckles), scale(FORWARD, -.008))
        forearm = unit(sub(self.wrist, elbow))
        self.rows = [add(self.wrist, scale(forearm, t)) for t in (-.028, -.016, -.005)]
        self.rows += [mix(self.wrist, palm_path[1], .5), *palm_path[1:3],
                      mix(palm_path[2], palm_path[3], .53), palm_path[3]]

    def grain_position(self, p):
        offset = sub(p, self.wrist)
        return dot(offset, self.span), dot(offset, self.dorsal), dot(offset, FORWARD)

    def point(self, p, skin, polish=0, shade=1):
        x, y, z = self.grain_position(p)
        i = self.mesh.point(p, LEATHER, lambda _: skin, (x, y), shade * (1 + .07 * polish))
        self.mesh.finish[i] = (z, LEATHER[1] - .04 * polish)
        return i

    def face(self, a, b, c):
        self.mesh.indices.extend((a, b, c) if self.winding > 0 else (a, c, b))

    def link(self, a, b):
        self.links[a].add(b)
        self.links[b].add(a)

    def join(self, start, end, skip=()):
        for k, a in enumerate(start):
            if k not in skip:
                j = (k + 1) % len(start)
                self.face(a, start[j], end[j])
                self.face(a, end[j], end[k])
                self.link(a, start[j])
                self.link(a, end[k])
                self.link(start[j], end[j])
                self.link(end[k], end[j])

    def cap(self, ring, center, skin, proximal=False):
        pole = self.point(center, skin)
        for k, a in enumerate(ring):
            b = ring[(k + 1) % len(ring)]
            start, end = (b, a) if proximal else (a, b)
            self.face(start, end, pole)

    def palm_row(self, row, width, depth, angles):
        center = self.rows[row]
        before = self.rows[max(0, row - 1)]
        after = (self.rows + [self.ridge])[row + 1]
        along = unit(mix(unit(sub(after, before)), FORWARD, smooth(4, 7, row)))
        across, dorsal = frame(along, self.span, self.winding)
        points = []
        for angle in angles:
            x, y = sin(angle), cos(angle)
            # The thenar and hypothenar pads stand above the shallow hollow of the palm.
            pads = .005 * smooth(.54, 0, abs(x + .54)) + .004 * smooth(.50, 0, abs(x - .62))
            hollow = .003 * smooth(.53, 0, abs(x))
            relief = (pads - hollow) * smooth(2, 5, row) * smooth(8, 6, row) * min(0, y)
            web = .010 * smooth(3, 6, row) * max(0, -x)**3
            points.append(add(center, add(scale(across, width * x + web), scale(dorsal, depth * y + relief))))
        return points

    def palm_weights(self, row, column):
        wrist = smooth(1, 4, row)
        a, b = THUMB_COLUMNS
        near_thumb = 0 if a <= column <= b else min((a - column) % PALM_LOOP, (column - b) % PALM_LOOP)
        thumb = .70 * smooth(9, 0, near_thumb) * smooth(1, 4, row) * smooth(8, 6, row)
        return {self.hand: wrist * (1 - thumb), self.twist: 1 - wrist, self.digits[4].names[1]: wrist * thumb}

    def palm(self):
        profile = ((.027, .021), (.029, .022), (.031, .022), (.033, .021),
                   (.035, .020), (.039, .018), (.043, .016), (.043, .013))
        angles = loop_angles(PALM_ARC)
        rings = []
        start, end = THUMB_ROWS
        a, b = THUMB_COLUMNS
        for row, (w, d) in enumerate(profile):
            points = self.palm_row(row, w, d, angles)
            inner = range(a + 1, b) if start < row < end else ()
            rings.append([self.point(p, self.palm_weights(row, k), .5 - .5 * cos(angles[k]))
                          if k not in inner else None for k, p in enumerate(points)])
        self.cap(rings[0], self.rows[0], {self.twist: 1}, proximal=True)
        for row, (a, b) in enumerate(zip(rings, rings[1:])):
            cut = range(*THUMB_COLUMNS) if start <= row < end else ()
            self.join(a, b, cut)
        self.connect_thumb(rings)
        return rings[-1]

    def knuckle_point(self, column, dorsal, top):
        lane = .4 if column == 0 else .6 if column == PALM_ARC else .5
        span = column / FINGER_ARC - lane
        i = max(0, min(2, floor(span)))
        center = add(mix(self.knuckles[i], self.knuckles[i+1], span - i), scale(FORWARD, -.008))
        dome = sin(pi * column / FINGER_ARC)**2
        edge = smooth(0, FINGER_ARC * .48, min(column, PALM_ARC - column))
        depth = ((.009 + .005 * dome) if top else -(.008 + .0021 * dome)) * (.68 + .32 * edge)
        bones = {self.hand: 1}
        for j, digit in enumerate(self.digits[:4]):
            influence = .38 * smooth(.96, 0, abs(column / FINGER_ARC - .5 - j))
            bones[digit.names[1]] = influence
            bones[self.hand] -= influence
        return add(center, scale(dorsal, depth)), bones

    def knuckle_rows(self):
        _, dorsal = frame(FORWARD, self.span, self.winding)
        top = [self.knuckle_point(j, dorsal, True) for j in range(PALM_ARC+1)]
        bottom = [self.knuckle_point(j, dorsal, False) for j in range(PALM_ARC+1)]
        webs = [self.web(top[j], bottom[j], j) for j in range(0, PALM_ARC+1, FINGER_ARC)]
        rim = top + webs[-1] + bottom[::-1] + webs[0][::-1]
        return rim, webs

    def web(self, top, bottom, column):
        position, skin = top
        if column == 0 or column == PALM_ARC:
            push = scale(self.span, -.004 if column == 0 else .003)
        else:
            i = column // FINGER_ARC
            along = unit(add(self.digits[i-1].directions[0], self.digits[i].directions[0]))
            push = scale(along, .006)
        return [(add(mix(position, bottom[0], t/SIDE_ARC), scale(push, sin(pi*t/SIDE_ARC))), skin)
                for t in range(1, SIDE_ARC)]

    def connect_fingers(self, palm):
        points, webs = self.knuckle_rows()
        # An extra palm ring eases the change from the palm oval into the knuckle ridge.
        middle = [self.point(mix(self.mesh.positions[i], p, .57), {self.hand: 1}) for i, (p, _) in zip(palm, points)]
        self.relaxation.update(dict.fromkeys(middle, .30))
        rim = [self.point(p, weights) for p, weights in points]
        self.join(palm, middle)
        self.join(middle, rim)
        top, bottom = rim[:PALM_ARC+1], rim[PALM_ARC+SIDE_ARC:2*PALM_ARC+SIDE_ARC+1][::-1]
        sides = [rim[-SIDE_ARC+1:][::-1]] + [[self.point(p, w) for p, w in web] for web in webs[1:-1]]
        sides.append(rim[PALM_ARC+1:PALM_ARC+SIDE_ARC])
        angles = loop_angles(FINGER_ARC)
        for i, digit in enumerate(self.digits[:4]):
            a, b = i * FINGER_ARC, (i+1) * FINGER_ARC
            ring = top[a:b+1] + sides[i+1] + bottom[a:b+1][::-1] + sides[i][::-1]
            self.relaxation.update(dict.fromkeys(ring, .40))
            self.digit(digit, ring, angles, .33)

    def connect_thumb(self, palm):
        a, b = THUMB_ROWS
        start_column, end_column = THUMB_COLUMNS
        columns = [i % PALM_LOOP for i in range(start_column, end_column+1)]
        start = [palm[a][i] for i in columns]
        end = [palm[b][i] for i in columns]
        right = [palm[i][columns[-1]] for i in range(a+1, b)]
        left = [palm[i][start_column] for i in range(b-1, a, -1)]
        ring = start + right + end[::-1] + left
        thumb = self.digits[4]
        angles = thumb.thumb_angles([self.mesh.positions[i] for i in ring])
        self.relaxation.update(dict.fromkeys(ring, .65))
        self.digit(thumb, ring, angles, 1.16, thumb=True)

    def collar(self, ring, digit_ring, skin):
        positions = self.mesh.positions
        names = [name for name, _, _ in self.mesh.bones]
        opening = ring
        for take in (.33, .67):
            collar = []
            for a, b in zip(opening, digit_ring):
                base_skin = {names[j]: w for j, w in zip(self.mesh.joints[a], self.mesh.weights[a]) if w}
                blend = {name: (1 - take) * base_skin.get(name, 0) + take * skin.get(name, 0)
                         for name in sorted(base_skin.keys() | skin.keys())}
                collar.append(self.point(mix(positions[a], positions[b], take), blend, .35))
            self.join(ring, collar)
            self.relaxation.update(dict.fromkeys(collar, .66))
            ring = collar
        return ring

    def relax_junctions(self):
        # Use the quad edges so triangle diagonals cannot pull a web or thumb collar sideways.
        positions = self.mesh.positions
        for _ in range(5):
            updates = {i: mix(positions[i], mean([positions[j] for j in sorted(self.links[i])]), amount)
                       for i, amount in self.relaxation.items()}
            for i, p in updates.items():
                positions[i] = p
        for i in self.relaxation:
            x, y, z = self.grain_position(positions[i])
            self.mesh.uv[i] = (x, y)
            self.mesh.finish[i] = (z, self.mesh.finish[i][1])

    def digit(self, digit, ring, angles, start, thumb=False):
        sections = [(start, 1, 1)] + [row for row in DIGIT_SECTIONS if row[0] > start]
        for station, w, d in sections:
            center, along, skin = digit.bind_frame(station)
            pad = smooth(2.05, 2.78, station) if thumb or digit is self.digits[0] else 0
            w += pad * (max(.72 - w, 0) + .045)
            knuckle = smooth(.43, 0, min(abs(station - 1), abs(station - 2)))
            inset = 0 if thumb else .21 * knuckle
            crease = smooth(.14, 0, min(abs(station - 1), abs(station - 2)))
            next_ring = self.digit_ring(digit, angles, center, along, skin, (w, d), inset, crease, pad)
            if thumb and station == start:
                ring = self.collar(ring, next_ring, skin)
            amount = .48 * smooth(1.77, start, station) if thumb else .26 * max(knuckle, float(station == start))
            if amount > 0:
                self.relaxation.update(dict.fromkeys(next_ring, amount))
            self.join(ring, next_ring)
            ring = next_ring
        for a in (pi/8, pi/4, 3*pi/8):
            end = add(center, scale(along, digit.width * .64 * sin(a)))
            last = self.digit_ring(digit, angles, end, along, skin, (w*cos(a), d*cos(a)), 0, pad=pad)
            self.join(ring, last)
            ring = last
        self.cap(ring, add(center, scale(along, digit.width * .64)), skin)

    def digit_ring(self, digit, angles, center, along, skin, profile, inset, crease=0, pad=0):
        width, depth = frame(along, digit.axis, digit.winding)
        w, d = profile
        ring = []
        for angle in angles:
            s, c = sin(angle), cos(angle)
            x = w * digit.width * s * (1 + .10 * c*c)
            y = d * digit.depth * c * (1 + .08 * s*s)
            if y < 0:
                # The leather on the pressing face spreads across the pad, while the nail side stays rounded.
                contact = pad * c*c
                x *= 1 + .12 * contact
                y *= (1 - inset) * (1 - .18 * contact)
            p = add(center, add(scale(width, x), scale(depth, y)))
            shade = 1 - .09 * s**16 - crease * (.10 + .10 * max(0, -c)) * c*c
            ring.append(self.point(p, skin, .5 - .5 * c, shade))
        return ring

    def build(self):
        self.connect_fingers(self.palm())
        self.relax_junctions()
