extends RefCounted

const Layout := preload("site_layout.gd")
const Builder := preload("mesh_builder.gd")
const RailMaker := preload("linework.gd")
const MAX_RISE := 0.235
const MAX_GOING := 0.62
const ASHLAR := Color(0.22, 0.22, 0.202)
const CHIPPED_EDGE := 0.046
const STONE_DEPTH := 1.52
var stairs := Builder.new()
var ramp := Builder.new()
var lines := RailMaker.new()
var random := RandomNumberGenerator.new()

func build(points: PackedVector3Array, rail_side: float, circuits: int, seed_value: int) -> void:
	assert(points.size() >= 2 and circuits > 0)
	random.seed = seed_value
	var edges := PackedVector3Array()
	for i in points.size():
		edges.push_back(side_at(points, i))
	for i in points.size() - 1:
		cut_flight(points[i], points[i + 1], edges[i], edges[i + 1])
	lines.build(points, rail_side, circuits)

func side_at(points: PackedVector3Array, index: int) -> Vector3:
	var start := maxi(0, index - 1)
	var end := mini(points.size() - 1, index + 1)
	var before := Vector3.UP.cross(points[index] - points[start]).normalized()
	var after := Vector3.UP.cross(points[end] - points[index]).normalized()
	var miter := (before + after).normalized()
	var projection := miter.dot(after if index < points.size() - 1 else before)
	return miter * (Layout.PATH_HALF_WIDTH / maxf(0.5, projection))

func cut_flight(a: Vector3, b: Vector3, side_a: Vector3, side_b: Vector3) -> void:
	var offset := b - a
	var run := Vector2(offset.x, offset.z).length()
	assert(run > 0.05)
	var count := ceili(maxf(absf(offset.y) / MAX_RISE, run / MAX_GOING))
	for i in count:
		var start := float(i) / count
		var end := float(i + 1) / count
		var height := lerpf(a.y, b.y, (start + end) * 0.5)
		var left0 := (a - side_a).lerp(b - side_b, start)
		var right0 := (a + side_a).lerp(b + side_b, start)
		var left1 := (a - side_a).lerp(b - side_b, end)
		var right1 := (a + side_a).lerp(b + side_b, end)
		place_course(level(left0, height), level(right0, height), level(left1, height), level(right1, height))
	ramp.quad(a + side_a, a, b, b + side_b, Color.WHITE)
	ramp.quad(a, a - side_a, b - side_b, b, Color.WHITE)

func level(point: Vector3, height: float) -> Vector3:
	return Vector3(point.x, height, point.z)

func place_course(left0: Vector3, right0: Vector3, left1: Vector3, right1: Vector3) -> void:
	if random.randf() > 0.51:
		tread([left0, right0, right1, left1])
		return
	var seam := random.randf_range(0.30, 0.70)
	var gap := 0.004
	tread([left0, left0.lerp(right0, seam - gap), left1.lerp(right1, seam - gap), left1])
	tread([left0.lerp(right0, seam + gap), right0, right1, left1.lerp(right1, seam + gap)])

func tread(corners: PackedVector3Array) -> void:
	var outline := PackedVector3Array()
	var centre := Vector3.ZERO
	for i in corners.size():
		var corner := corners[i]
		var cut := CHIPPED_EDGE * random.randf_range(0.50, 1.00)
		outline.push_back(corner.move_toward(corners[posmod(i - 1, corners.size())], cut))
		outline.push_back(corner.move_toward(corners[(i + 1) % corners.size()], cut))
		centre += corner / corners.size()
	var color := ASHLAR * random.randf_range(0.78, 1.20)
	for i in outline.size():
		var a := outline[i]
		var b := outline[(i + 1) % outline.size()]
		var lip_a := centre.lerp(a, 1.016) - Vector3.UP * 0.029
		var lip_b := centre.lerp(b, 1.016) - Vector3.UP * 0.029
		stairs.triangle(centre, b, a, color)
		stairs.quad(lip_a, a, b, lip_b, color.lightened(0.09))
		stairs.quad(lip_a - Vector3.UP * STONE_DEPTH, lip_a, lip_b, lip_b - Vector3.UP * STONE_DEPTH, color.darkened(0.38))
