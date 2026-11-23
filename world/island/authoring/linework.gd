extends RefCounted

const Layout := preload("site_layout.gd")
const Builder := preload("mesh_builder.gd")
const RAIL_INTERVAL := 3.3
const LINK_PITCH := 0.144
const CHAIN_SAG := 0.24
const BOLLARD := Color(0.17, 0.112, 0.067)
const IRON := Color(0.092, 0.086, 0.072)
const RUBBER := Color(0.032, 0.036, 0.035)
const COLLAR := Color(0.30, 0.27, 0.21)
const CABLE_SLICES := 8
const CLAMPED_SPAN_FRACTION := 0.125
var rail := Builder.new()
var cables := Builder.new(Builder.VertexData.WIND_WEIGHTED)

func build(route: PackedVector3Array, side: float, circuits: int) -> void:
	var previous_post := Vector3.ZERO
	var previous_clip := Vector3.ZERO
	var next_bollard := 0
	for i in route.size() - 1:
		var a := route[i]
		var b := route[i + 1]
		var segments := maxi(1, roundi(a.distance_to(b) / RAIL_INTERVAL))
		for j in range(0 if i == 0 else 1, segments + 1):
			var t := float(j) / segments
			var tangent := blended_tangent(route, i, t)
			var lateral := Vector3.UP.cross(tangent).normalized() * side
			var centre := a.lerp(b, t)
			var post := centre + lateral * (Layout.PATH_HALF_WIDTH - 0.11)
			var clip := centre - lateral * (Layout.PATH_HALF_WIDTH - 0.14)
			var eye := bollard(post, lateral)
			var saddle := cable_mount(clip, lateral, next_bollard)
			if next_bollard > 0:
				chain_span(previous_post, eye)
				cable_span(previous_clip, saddle, lateral, circuits)
			previous_post = eye
			previous_clip = saddle
			next_bollard += 1

func blended_tangent(route: PackedVector3Array, segment: int, fraction: float) -> Vector3:
	var forward := (route[segment + 1] - route[segment]).normalized()
	if fraction == 0 and segment > 0:
		return (forward + (route[segment] - route[segment - 1]).normalized()).normalized()
	if fraction == 1 and segment + 2 < route.size():
		return (forward + (route[segment + 2] - route[segment + 1]).normalized()).normalized()
	return forward

func bollard(base: Vector3, normal: Vector3) -> Vector3:
	var foot := base + Vector3.UP * 0.04
	var cap := foot + Vector3.UP * 0.91 - normal * 0.095
	rail.tube(base - Vector3.UP * 0.19, foot, 0.105, IRON, 6)
	rail.tube(foot, cap, 0.041, BOLLARD)
	rail.tube(cap - Vector3.UP * 0.16, cap - Vector3.UP * 0.112, 0.060, IRON)
	rail.tube(cap - Vector3.UP * 0.044, cap + Vector3.UP * 0.014, 0.057, BOLLARD)
	return cap - Vector3.UP * 0.102

func cable_mount(base: Vector3, normal: Vector3, index: int) -> Vector3:
	var height := 0.39 if index % 4 in [1, 2] else 0.12
	var cap := base + Vector3.UP * height - normal * 0.055
	cables.tube(base - Vector3.UP * 0.13, cap, 0.034, BOLLARD)
	cables.tube(cap + normal * 0.22, cap - normal * 0.22, 0.026, COLLAR)
	return cap + Vector3.UP * 0.051

func sag_point(a: Vector3, b: Vector3, t: float, sag: float) -> Vector3:
	return a.lerp(b, t) - Vector3.UP * (4.0 * sag * t * (1.0 - t))

func chain_span(a: Vector3, b: Vector3) -> void:
	var count := maxi(1, roundi(a.distance_to(b) / LINK_PITCH))
	for i in count:
		var p := sag_point(a, b, float(i) / count, CHAIN_SAG)
		var q := sag_point(a, b, float(i + 1) / count, CHAIN_SAG)
		var axis := (q - p).normalized()
		var width := axis.cross(Vector3.UP).normalized()
		if i % 2 == 0:
			width = width.cross(axis).normalized()
		link(p.lerp(q, 0.5), axis, width, p.distance_to(q) * 0.69)

func link(mid: Vector3, axis: Vector3, across: Vector3, length: float) -> void:
	var normal := axis.cross(across)
	const SEGMENTS := 10
	const SECTIONS := 4
	for i in SEGMENTS:
		var t0 := TAU * i / SEGMENTS
		var t1 := TAU * (i + 1) / SEGMENTS
		for j in SECTIONS:
			var p0 := TAU * j / SECTIONS
			var p1 := TAU * (j + 1) / SECTIONS
			rail.quad(link_point(mid, axis, across, normal, length, t0, p0),
				link_point(mid, axis, across, normal, length, t1, p0),
				link_point(mid, axis, across, normal, length, t1, p1),
				link_point(mid, axis, across, normal, length, t0, p1), IRON)

func link_point(c: Vector3, axis: Vector3, width: Vector3, normal: Vector3, length: float, t: float, angle: float) -> Vector3:
	var oval := axis * length * cos(t) + width * 0.046 * sin(t)
	var radial := (axis * 0.046 * cos(t) + width * length * sin(t)).normalized()
	return c + oval + (radial * cos(angle) + normal * sin(angle)) * 0.014

func cable_span(a: Vector3, b: Vector3, side: Vector3, count: int) -> void:
	for circuit in count:
		var delta := side * (float(circuit) - (count - 1) * 0.5) * 0.084
		var previous := a + delta
		var weight := 0.0
		for i in range(1, CABLE_SLICES + 1):
			var t := float(i) / CABLE_SLICES
			var current := sag_point(a, b, t, 0.075 + 0.009 * circuit) + delta
			var flex := smoothstep(CLAMPED_SPAN_FRACTION, 0.5, minf(t, 1.0 - t))
			var tint := RUBBER * (0.85 + circuit * 0.07)
			if i == 3 and circuit % 2 == 0:
				tint = tint.lerp(COLLAR, 0.22)
			cables.tube(previous, current, 0.038, tint, Builder.TUBE_SIDES, Vector2(weight, flex))
			if i == CABLE_SLICES:
				cables.tube(current.lerp(previous, 0.21), current, 0.041, COLLAR.darkened(0.26))
			previous = current
			weight = flex
