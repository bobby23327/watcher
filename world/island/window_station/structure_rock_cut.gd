extends RefCounted

const Fabric = preload("res://world/island/window_station/structure_fabric.gd")
const SECTION_LENGTH := 0.95
const CUT_GOING := 0.51
const CUT_RISE_LIMIT := 0.12
const MIN_REPAIR_RUN := 8.0
const STEEP_GRADE := 0.22
const RAIL_HEIGHT := 0.88
const RAIL_LENGTH := 3.45
const TREAD_WEAR := 0.36

enum Row { LEFT_TOE, LEFT_LIP, LEFT_WORN, CENTER, RIGHT_WORN, RIGHT_LIP, RIGHT_TOE }

var _material: Material
var _worn := Fabric.new()
var _bank := Fabric.new()
var _repairs := Fabric.new()
var _repair_count := 0


func _init(material: Material) -> void:
	assert(material != null, "A rock-cut path requires the surrounding cliff material.")
	_material = material


func add_span(start: Vector3, end: Vector3, start_edge: Vector3, end_edge: Vector3, junction_fall := Vector2.ZERO) -> void:
	var axis := end - start
	var run := Vector2(axis.x, axis.z).length()
	var steep := absf(axis.y) >= STEEP_GRADE * run
	var has_cuts := steep and run >= MIN_REPAIR_RUN and _grain(start, 1.8) > -0.28
	var rows := _stations(run, has_cuts)
	var last := _section(start, start_edge, junction_fall, 0.0, 0.0)
	for i in range(1, rows.size()):
		var t := rows[i].x
		var center := start.lerp(end, t)
		var edge := start_edge.lerp(end_edge, t)
		var fall := junction_fall * maxf(0.0, 1.0 - t * run / SECTION_LENGTH)
		var next := _section(center, edge, fall, rows[i].y * signf(axis.y), sin(t * PI))
		_join(last, next)
		last = next
	if run >= MIN_REPAIR_RUN:
		_local_repairs(start, end, start_edge, end_edge, steep)


func _stations(run: float, cuts: bool) -> PackedVector2Array:
	var rows := PackedVector2Array([Vector2.ZERO])
	var cells := maxi(1, ceili(run / (CUT_GOING if cuts else SECTION_LENGTH)))
	for i in cells:
		var t := float(i + 0.5) / cells
		# Only a few exposed courses need tooling. The eased nosing stays walkable in both directions.
		if cuts and t > 0.30 and t < 0.65:
			var relief := minf(CUT_RISE_LIMIT, run / cells * STEEP_GRADE) * 0.44
			rows.append(Vector2((i + 0.69) / cells, -relief))
			rows.append(Vector2((i + 0.91) / cells, relief * 0.31))
		rows.append(Vector2(float(i + 1) / cells, 0.0))
	return rows


func _section(center: Vector3, edge: Vector3, fall: Vector2, cut: float, skew: float) -> PackedVector3Array:
	var points := PackedVector3Array()
	points.resize(Row.RIGHT_TOE + 1)
	points[Row.CENTER] = center + Vector3.UP * cut
	for hand: int in [-1, 1]:
		var outward := edge * hand
		var shoulder := center + outward
		var noise := _grain(shoulder, float(hand) * 2.85)
		var along := outward.cross(Vector3.UP).normalized()
		var seam := along * noise * 0.105 * skew
		var lip_width := 1.07 + (0.5 + 0.5 * noise) * 0.49
		var crossfall := fall.x if hand < 0 else fall.y
		var lateral := 0.07 if hand < 0 else -0.08
		var worn_width := 0.54 + 0.16 * _grain(center, hand * 0.8) + lateral
		var tool_edge := along * skew * (0.07 + 0.04 * noise)
		var rise := crossfall * worn_width + 0.016 * noise + cut * (0.61 + 0.20 * noise)
		points[Row.CENTER + hand] = center + outward * worn_width + tool_edge + Vector3.UP * rise
		points[Row.CENTER + hand * 2] = center + outward * lip_width + seam + Vector3.UP * (crossfall - 0.05 + 0.045 * noise)
		points[Row.CENTER + hand * 3] = center + outward * (lip_width + 0.42 + 0.30 * noise) + seam - Vector3.UP * (0.90 + 0.38 * _grain(center, hand * 1.42))
	return points


func _join(a: PackedVector3Array, b: PackedVector3Array) -> void:
	for i in Row.RIGHT_TOE:
		var canvas := _worn if i == Row.LEFT_WORN or i == Row.CENTER else _bank
		canvas.quad(a[i], a[i + 1], b[i + 1], b[i], Vector3.UP, Color.WHITE, true)


func _local_repairs(start: Vector3, end: Vector3, start_edge: Vector3, end_edge: Vector3, steep: bool) -> void:
	var mid := (start + end) * 0.5
	var pattern := _grain(mid, 0.21)
	if steep and pattern > 0.32 and mid.y > 5.0:
		_short_rail(start, end, start_edge, end_edge)
	elif pattern > -0.18:
		var forward := (end - start).normalized()
		var edge := start_edge.lerp(end_edge, 0.45)
		var center := start.lerp(end, 0.45) + edge * 0.44
		_chock(center, edge.normalized(), forward, 0.44)
		_chock(center + forward * 0.57 - edge * 0.31, edge.normalized(), forward, 0.30)


func _short_rail(start: Vector3, end: Vector3, start_edge: Vector3, end_edge: Vector3) -> void:
	var hand := 1.0 if _grain(start, 2.1) > 0.0 else -1.0
	var reach := minf(0.29, RAIL_LENGTH * 0.5 / start.distance_to(end))
	var offset := Vector3.UP * RAIL_HEIGHT
	var a := start.lerp(end, 0.5 - reach) + start_edge.lerp(end_edge, 0.5 - reach) * hand
	var b := start.lerp(end, 0.5 + reach) + start_edge.lerp(end_edge, 0.5 + reach) * hand
	_repairs.beam(a + offset, b + offset, 0.045, 0.052, Fabric.IRON, true)
	for foot: Vector3 in [a, b]:
		_repairs.beam(foot - Vector3.UP * 0.15, foot + offset, 0.054, 0.058, Fabric.OXIDE)
	_repair_count += 1


func _chock(point: Vector3, side: Vector3, forward: Vector3, width: float) -> void:
	var length := 0.27
	var corners := PackedVector3Array()
	for corner in 6:
		var angle := TAU * corner / 6.0 + 0.19
		var rim := side * cos(angle) * width + forward * sin(angle) * length
		corners.append(point + rim * (1.0 + 0.21 * _grain(point, angle)))
	var crown := point + Vector3.UP * 0.035
	for i in corners.size():
		var a := corners[i]
		var b := corners[(i + 1) % corners.size()]
		_repairs.triangle(crown, a, b, Vector3.UP, Color("#88918a"), true)
		_repairs.quad(a, b, b - Vector3.UP * 0.09, a - Vector3.UP * 0.09, a - point, Fabric.SLATE, true)
	_repair_count += 1


static func _grain(point: Vector3, phase: float) -> float:
	var broad := sin(point.x * 0.31 + point.z * 0.19 + phase)
	var cleft := sin(point.x * 0.74 - point.z * 0.49 - phase * 1.73)
	return 0.64 * broad + 0.36 * cleft


func publish(parent: Node3D, label: String) -> void:
	_worn.publish(parent, label)
	var footbed := parent.get_node(label) as MeshInstance3D
	footbed.material_override = _material
	footbed.set_instance_shader_parameter("trail_wear", TREAD_WEAR)
	var outer := label + "WeatheredRim"
	_bank.publish(parent, outer)
	(parent.get_node(outer) as MeshInstance3D).material_override = _material
	if _repair_count > 0:
		_repairs.publish(parent, label + "Repairs")
