"""Build each glove as one skinned surface, including the skin between digits."""
from collections import defaultdict
from math import atan2, cos, dist, floor, pi, sin, tan, tau

from keeper_mesh import add, cross, dot, finish, mix, scale, sub, unit

FORWARD = (0, 0, -1)
LEATHER = finish("4e4138", .55)
FINGER_ARC = 6
SIDE_ARC = 4
PALM_ARC = 4 * FINGER_ARC
PALM_LOOP = 2 * (PALM_ARC + SIDE_ARC)
THUMB_ROWS = (4, 6)
THUMB_COLUMNS = (PALM_LOOP - SIDE_ARC - 4, PALM_LOOP - 2)
JOINT_BLEND = .011

# Stations count phalanges, from the root at zero to the centre of the pad at three.
DIGIT_SECTIONS = (
    (.55, 1.03, .99), (.72, 1.01, .96), (.86, .98, .92), (1, .97, .94),
    (1.16, .93, .94), (1.32, .90, .90), (1.62, .87, .86), (1.83, .84, .86),
    (2, .83, .87), (2.18, .81, .86), (2.38, .79, .83), (2.58, .76, .79),
    (2.74, .70, .72), (2.88, .61, .61), (3, .46, .45),
)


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
        self.trim = min(available, max(JOINT_BLEND, depth * 1.26 * tangent))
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
                weight = smooth(0, 1, t)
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
    def __init__(self, mesh, side, elbow, palm_path, specs):
        self.mesh, self.hand, self.twist = mesh, "Hand" + side, "ForearmTwist" + side
        self.links, self.relaxation = defaultdict(set), {}
        self.wrist = palm_path[0]
        self.right = side == "R"
        self.winding = 1 if self.right else -1
        self.span = (1, 0, 0) if self.right else (0, -1, 0)
        thumb_axis = (0, 1, 0) if self.right else (0, 0, 1)
        self.digits = [Digit(mesh, self.hand, i, pivots, width, depth,
                             self.span if i < 4 else thumb_axis, self.winding)
                       for i, (pivots, width, depth) in enumerate(specs)]
        self.knuckles = [digit.pivots[0] for digit in self.digits[:4]]
        self.ridge = add(mean(self.knuckles), scale(FORWARD, -.008))
        forearm = unit(sub(self.wrist, elbow))
        self.rows = [add(self.wrist, scale(forearm, t)) for t in (-.028, -.016, -.005)]
        self.rows += [mix(self.wrist, palm_path[1], .5), *palm_path[1:3],
                      mix(palm_path[2], palm_path[3], .53), palm_path[3]]

    def point(self, p, skin, polish=0):
        x, y, z = sub(p, self.wrist)
        i = self.mesh.point(p, LEATHER, lambda _: skin, (x, y), 1 + .07 * polish)
        # This surface stores three rest-space coordinates and the leather roughness.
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
        thenar_taper = .019 * smooth(2, 5, row)
        points = []
        for angle in angles:
            s = sin(angle)
            x = width * s - thenar_taper * min(0, s)**3
            points.append(add(center, add(scale(across, x), scale(dorsal, depth * cos(angle)))))
        return points

    def palm_weights(self, row, column):
        wrist = smooth(1, 4, row)
        a, b = THUMB_COLUMNS
        near_thumb = 0 if a <= column <= b else min((a - column) % PALM_LOOP, (column - b) % PALM_LOOP)
        thumb = .20 * smooth(6, 0, near_thumb) * smooth(2, 5, row) * smooth(8, 6, row)
        return {self.hand: wrist * (1 - thumb), self.twist: 1 - wrist, self.digits[4].names[1]: wrist * thumb}

    def palm(self):
        profile = ((.027, .022), (.029, .024), (.032, .026), (.035, .027),
                   (.038, .028), (.042, .026), (.044, .024), (.042, .020))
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
        depth = (.009 + .0028 * dome) if top else -(.008 + .0021 * dome)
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
        start = palm[a][start_column:end_column+1]
        end = palm[b][start_column:end_column+1]
        right = [palm[i][end_column] for i in range(a+1, b)]
        left = [palm[i][start_column] for i in range(b-1, a, -1)]
        ring = start + right + end[::-1] + left
        thumb = self.digits[4]
        angles = thumb.thumb_angles([self.mesh.positions[i] for i in ring])
        if self.right:
            # Follow the skew of the thumb web in the right hand's carry grip.
            angles = [a - pi/12 for a in angles]
        self.relaxation.update(dict.fromkeys(ring, .65))
        self.digit(thumb, ring, angles, 1.19 if self.right else 1.14, thumb=True)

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
            x, y, z = sub(positions[i], self.wrist)
            self.mesh.uv[i] = (x, y)
            self.mesh.finish[i] = (z, self.mesh.finish[i][1])

    def digit(self, digit, ring, angles, start, thumb=False):
        sections = [(start, 1, 1)] + [row for row in DIGIT_SECTIONS if row[0] > start]
        for station, w, d in sections:
            center, along, skin = digit.bind_frame(station)
            if thumb and self.right:
                # The pad sits on the outside of the carry grip, clear of the curled index finger.
                pad = smooth(1.15, 1.9, station)
                taper = 1 - .44 * smooth(2.60, 3, station)
                center = add(center, scale((-.008 - .006 * pad, .010 * pad, 0), taper))
            knuckle = smooth(.43, 0, min(abs(station - 1), abs(station - 2)))
            inset = 0 if thumb else .21 * knuckle
            next_ring = self.digit_ring(digit, angles, center, along, skin, (w, d), inset)
            if thumb and station == start:
                ring = self.collar(ring, next_ring, skin)
            amount = .48 * smooth(1.77, start, station) if thumb else .26 * max(knuckle, float(station == start))
            if amount > 0:
                self.relaxation.update(dict.fromkeys(next_ring, amount))
            self.join(ring, next_ring)
            ring = next_ring
        end = add(center, scale(along, digit.width * .23))
        last = self.digit_ring(digit, angles, end, along, skin, (.30, .29), 0)
        self.join(ring, last)
        self.cap(last, add(center, scale(along, digit.width * .41)), skin)

    def digit_ring(self, digit, angles, center, along, skin, profile, inset):
        width, depth = frame(along, digit.axis, digit.winding)
        w, d = profile
        ring = []
        for angle in angles:
            x, y = w * digit.width * sin(angle), d * digit.depth * cos(angle)
            if y < 0:
                y *= 1 - inset
            p = add(center, add(scale(width, x), scale(depth, y)))
            ring.append(self.point(p, skin, .5 - .5 * cos(angle)))
        return ring

    def build(self):
        self.connect_fingers(self.palm())
        self.relax_junctions()
