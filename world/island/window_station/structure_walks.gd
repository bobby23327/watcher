extends RefCounted

const Fabric = preload("res://world/island/window_station/structure_fabric.gd")
const RockCut = preload("res://world/island/window_station/structure_rock_cut.gd")
const MAIN_WIDTH := 2.65
const CAVE_WIDTH := 1.7
const SUMMIT_WIDTH := 1.9
const SUMMIT_RAIL_HEIGHT := 0.98
const SUMMIT_RAIL_SPACING := 3.5
const SUMMIT_RAIL_GRADE := 0.24
const SUMMIT_RAIL_SETBACK := 1.2
const SUMMIT_FOUNDATION_DEPTH := 1.45
const BRIDGE_RAIL_HEIGHT := 1.12
const TRUSS_DEPTH := 2.05
const BAY_LENGTH := 3.8
const BRIDGE_ENTRY_CLEARANCE := 2.0
const DECK_DEPTH := 0.38

enum Surface { CLIFF, LANDING, BRIDGE, CAVE, TOWER }


static func main_route(parent: Node3D, route: PackedVector3Array, bridge_index: int, rock_cut: RockCut = null) -> void:
	var deck := Fabric.new()
	var crossing_deck := deck if rock_cut == null else Fabric.new()
	var truss := Fabric.new()
	var edges := _edges(route, MAIN_WIDTH)
	for i in range(route.size() - 1):
		var surface := Surface.CLIFF
		if i == bridge_index:
			surface = Surface.BRIDGE
		elif i == 0:
			surface = Surface.LANDING
		if surface == Surface.CLIFF and rock_cut != null:
			rock_cut.add_span(route[i], route[i + 1], edges[i], edges[i + 1])
			continue
		_span(crossing_deck if surface == Surface.BRIDGE else deck, route, edges, i, surface)
		if surface == Surface.BRIDGE:
			_bridge(truss, route[i], route[i + 1])
		elif surface == Surface.LANDING:
			_dock_timber(deck, route[i], route[i + 1])
		else:
			_retaining_wall(deck, route[i], route[i + 1])
	deck.publish(parent, "StationWalk")
	if crossing_deck != deck:
		crossing_deck.publish(parent, "BridgeDeck")
	truss.publish(parent, "SteelGorgeBridge")


static func rock_cut_routes(parent: Node3D, layout: Dictionary, material: Material) -> void:
	var main: PackedVector3Array = layout.route
	var shore := RockCut.new(material)
	main_route(parent, main, layout.bridge_index, shore)
	shore.publish(parent, "ShoreFootpath")
	_rock_branch(parent, layout.summit_route, SUMMIT_WIDTH, main, material, "SummitPath")
	_rock_branch(parent, layout.cave_route, CAVE_WIDTH, main, material, "TidalPassage")


static func _rock_branch(parent: Node3D, path: PackedVector3Array, width: float, junction: PackedVector3Array, material: Material, label: String) -> void:
	var tread := RockCut.new(material)
	var edges := _edges(path, width)
	var left_fall := walk_height(path[0] - edges[0], junction) - path[0].y
	var right_fall := walk_height(path[0] + edges[0], junction) - path[0].y
	for i in range(path.size() - 1):
		var fall := Vector2(left_fall, right_fall) if i == 0 else Vector2.ZERO
		tread.add_span(path[i], path[i + 1], edges[i], edges[i + 1], fall)
	tread.publish(parent, label)


static func branch(parent: Node3D, path: PackedVector3Array, width: float, surface: Surface, label: String, junction := PackedVector3Array()) -> void:
	assert(path.size() >= 2 and width > 0.0)
	var deck := Fabric.new()
	var edges := _edges(path, width)
	for i in range(path.size() - 1):
		_span(deck, path, edges, i, surface, junction)
	deck.publish(parent, label)


static func summit_route(parent: Node3D, summit: PackedVector3Array, route: PackedVector3Array, tower: Vector3) -> void:
	branch(parent, summit, SUMMIT_WIDTH, Surface.CLIFF, "SummitPath", route)
	var masonry := Fabric.new()
	var edges := _edges(summit, SUMMIT_WIDTH)
	for i in range(summit.size() - 1):
		var a := summit[i]
		var b := summit[i + 1]
		var side := _right(a, b)
		var outer_hand := 1.0 if side.dot((a + b) * 0.5 - tower) >= 0.0 else -1.0
		var left := a + edges[i] * outer_hand
		var right := b + edges[i + 1] * outer_hand
		_summit_retaining_face(masonry, left, right, side * outer_hand)
		var run := Vector2(b.x - a.x, b.z - a.z).length()
		if absf(b.y - a.y) >= run * SUMMIT_RAIL_GRADE and run > SUMMIT_RAIL_SPACING:
			_exposed_handrail(masonry, left, right)
	masonry.publish(parent, "SummitPathStonework")


static func _summit_retaining_face(mesh: Fabric, start: Vector3, finish: Vector3, outside: Vector3) -> void:
	var deck_base := Vector3.DOWN * DECK_DEPTH
	var footing := deck_base + Vector3.DOWN * SUMMIT_FOUNDATION_DEPTH + outside * 0.16
	mesh.quad(start + deck_base, finish + deck_base, finish + footing, start + footing, outside, Fabric.SLATE)


static func _exposed_handrail(mesh: Fabric, start: Vector3, finish: Vector3) -> void:
	# Breaking the rail at landings leaves room to turn across a hairpin or join the main patrol.
	if start.distance_to(finish) < SUMMIT_RAIL_SETBACK * 2.0 + 0.5:
		return
	var trim := (finish - start).normalized() * SUMMIT_RAIL_SETBACK
	var a := start + trim
	var b := finish - trim
	var lift := Vector3.UP * SUMMIT_RAIL_HEIGHT
	mesh.beam(a + lift, b + lift, 0.052, 0.06, Fabric.IRON, true)
	var bays := maxi(1, ceili(a.distance_to(b) / SUMMIT_RAIL_SPACING))
	for i in range(bays + 1):
		var foot := a.lerp(b, float(i) / bays)
		mesh.beam(foot, foot + lift, 0.058, 0.058, Fabric.IRON)


static func _edges(points: PackedVector3Array, width: float) -> PackedVector3Array:
	assert(points.size() >= 2)
	var result := PackedVector3Array()
	for i in points.size():
		var before := _right(points[maxi(i - 1, 0)], points[maxi(i, 1)])
		var after := _right(points[mini(i, points.size() - 2)], points[mini(i + 1, points.size() - 1)])
		var miter := (before + after).normalized()
		assert(not miter.is_zero_approx(), "A walk cannot double back at one vertex.")
		result.append(miter * width * 0.5 / maxf(0.36, after.dot(miter)))
	return result


static func _right(start: Vector3, end: Vector3) -> Vector3:
	var side := (end - start).cross(Vector3.UP)
	assert(not side.is_zero_approx(), "Walking points must have horizontal separation.")
	return side.normalized()


static func _span(mesh: Fabric, path: PackedVector3Array, edges: PackedVector3Array, i: int, kind: Surface, junction := PackedVector3Array()) -> void:
	var start := path[i]
	var finish := path[i + 1]
	var l0 := start - edges[i]
	var r0 := start + edges[i]
	var l1 := finish - edges[i + 1]
	var r1 := finish + edges[i + 1]
	if i == 0 and not junction.is_empty():
		l0.y = walk_height(l0, junction)
		r0.y = walk_height(r0, junction)
	var bottom := Vector3.DOWN * DECK_DEPTH
	var color := _surface_color(kind)
	mesh.quad(l0, start, finish, l1, Vector3.UP, color, true)
	mesh.quad(start, r0, r1, finish, Vector3.UP, color, true)
	mesh.quad(l0, l1, l1 + bottom, l0 + bottom, -edges[i], color.darkened(0.15), true)
	mesh.quad(r0, r1, r1 + bottom, r0 + bottom, edges[i], color.darkened(0.15), true)
	mesh.quad(l0 + bottom, r0 + bottom, r1 + bottom, l1 + bottom, Vector3.DOWN, color.darkened(0.22), true)
	_paving_seams(mesh, l0, r0, l1, r1, kind)


static func walk_height(point: Vector3, path: PackedVector3Array) -> float:
	var best := INF
	var elevation := point.y
	for i in range(path.size() - 1):
		var a := Vector2(path[i].x, path[i].z)
		var b := Vector2(path[i + 1].x, path[i + 1].z)
		var p := Vector2(point.x, point.z)
		var q := Geometry2D.get_closest_point_to_segment(p, a, b)
		var y := lerpf(path[i].y, path[i + 1].y, a.distance_to(q) / a.distance_to(b))
		var error := Vector3(q.x, y, q.y).distance_squared_to(point)
		if error < best:
			best = error
			elevation = y
	return elevation


static func _surface_color(surface: Surface) -> Color:
	match surface:
		Surface.BRIDGE: return Fabric.STEEL
		Surface.LANDING: return Fabric.TIMBER
		Surface.CAVE: return Color("#7c8177")
		Surface.TOWER: return Fabric.CORNICE
		_: return Color("#a6a390")


static func _paving_seams(mesh: Fabric, l0: Vector3, r0: Vector3, l1: Vector3, r1: Vector3, kind: Surface) -> void:
	var length := ((l0 + r0) * 0.5).distance_to((l1 + r1) * 0.5)
	var interval := 1.65
	if kind == Surface.LANDING:
		interval = 0.26
	elif kind == Surface.TOWER:
		return
	var count := maxi(1, roundi(length / interval))
	var edge := Vector3.UP * 0.009
	for j in range(1, count + 1):
		var t := float(j) / count
		var s := maxf(0.0, t - 0.026 / length)
		mesh.quad(l0.lerp(l1, t) + edge, r0.lerp(r1, t) + edge, r0.lerp(r1, s) + edge, l0.lerp(l1, s) + edge, Vector3.UP, _surface_color(kind).darkened(0.27))


static func _dock_timber(mesh: Fabric, start: Vector3, end: Vector3) -> void:
	var bays := maxi(1, ceili(start.distance_to(end) / 3.4))
	var side := _right(start, end)
	for i in range(bays + 1):
		var p := start.lerp(end, float(i) / bays)
		for hand: float in [-1.0, 1.0]:
			var pile := p + hand * side * (MAIN_WIDTH * 0.5 - 0.14)
			mesh.beam(pile + Vector3.UP * 0.16, pile + Vector3.DOWN * (maxf(pile.y, 0.0) + 3.1), 0.23, 0.23, Fabric.TIMBER.darkened(0.2), true)


static func _retaining_wall(mesh: Fabric, start: Vector3, end: Vector3) -> void:
	var bays := maxi(1, ceili(start.distance_to(end) / 7.0))
	var side := _right(start, end)
	for i in bays:
		var s := start.lerp(end, float(i) / bays) + Vector3.DOWN * DECK_DEPTH
		var e := start.lerp(end, float(i + 1) / bays) + Vector3.DOWN * DECK_DEPTH
		var under := Vector3.DOWN * 1.65
		for hand: float in [-1.0, 1.0]:
			var top := side * hand * (MAIN_WIDTH * 0.5 - 0.1)
			var toe := side * hand * (MAIN_WIDTH * 0.5 + 0.12)
			mesh.quad(s + top, e + top, e + toe + under, s + toe + under, top, Fabric.SLATE)


static func _bridge(mesh: Fabric, start: Vector3, end: Vector3) -> void:
	var side := _right(start, end)
	var bays := maxi(3, ceili(start.distance_to(end) / BAY_LENGTH))
	for hand: float in [-1.0, 1.0]:
		var rim := side * (MAIN_WIDTH * 0.5 - 0.08) * hand
		var last := start + rim
		for i in range(bays + 1):
			var p := start.lerp(end, float(i) / bays) + rim
			var cap := 0.0 if i == 0 or i == bays else BRIDGE_RAIL_HEIGHT
			mesh.beam(p + Vector3.DOWN * TRUSS_DEPTH, p + Vector3.UP * cap, 0.11, 0.13, Fabric.STEEL)
			if i > 0:
				_truss_bay(mesh, last, p, i, bays)
			last = p
	for i in range(bays + 1):
		var p := start.lerp(end, float(i) / bays) + Vector3.DOWN * TRUSS_DEPTH
		mesh.beam(p - side * MAIN_WIDTH * 0.51, p + side * MAIN_WIDTH * 0.51, 0.17, 0.21, Fabric.IRON)


static func _truss_bay(mesh: Fabric, start: Vector3, end: Vector3, index: int, bays: int) -> void:
	var trim := (end - start).normalized() * minf(BRIDGE_ENTRY_CLEARANCE, start.distance_to(end) * 0.8)
	var rail_start := start + trim if index == 1 else start
	var rail_end := end - trim if index == bays else end
	if index == 1 or index == bays:
		var post := rail_start if index == 1 else rail_end
		mesh.beam(post, post + Vector3.UP * BRIDGE_RAIL_HEIGHT, 0.11, 0.13, Fabric.STEEL)
	for height: float in [0.55, BRIDGE_RAIL_HEIGHT]:
		var offset := Vector3.UP * height
		mesh.beam(rail_start + offset, rail_end + offset, 0.065, 0.08, Fabric.STEEL, true)
	var low := Vector3.DOWN * TRUSS_DEPTH
	var top := Vector3.DOWN * 0.12
	mesh.beam(start + low, end + low, 0.22, 0.25, Fabric.IRON)
	mesh.beam(start + top, end + top, 0.19, 0.24, Fabric.IRON)
	var rising := index % 2 == 0
	mesh.beam(start + (low if rising else top), end + (top if rising else low), 0.15, 0.16, Fabric.OXIDE)
