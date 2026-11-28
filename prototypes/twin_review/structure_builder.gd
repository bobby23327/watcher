extends RefCounted

const Fabric = preload("res://prototypes/twin_review/structure_fabric.gd")
const Walks = preload("res://prototypes/twin_review/structure_walks.gd")
const Lighthouse = preload("res://prototypes/twin_review/structure_lighthouse.gd")
const RefugeFinish = preload("res://world/lighting/skylight/vertex_pigment.tres")
const MAST_HEIGHT := 11.4
const OBSERVATORY_RADIUS := 2.65
enum TrailStyle { PAVED, ROCK_CUT }


static func build(parent: Node3D, layout: Dictionary, style: TrailStyle, rock: Material) -> void:
	var site := _build_coastal_walks(parent, layout, style, rock)
	Lighthouse.build(site, layout.tower, layout.summit_route)
	_observatory(site, layout.route, layout.cave_route, layout.needle)


static func build_watch_station(parent: Node3D, layout: Dictionary, rock: Material, entrance: Vector3) -> void:
	var site := _build_coastal_walks(parent, layout, TrailStyle.ROCK_CUT, rock)
	var refuge := site.get_node("TidalRefugeRock") as MeshInstance3D
	refuge.material_override = RefugeFinish
	var summit: PackedVector3Array = layout.summit_route
	var porch := PackedVector3Array([summit[-1], entrance])
	Walks.branch(site, porch, Walks.SUMMIT_WIDTH, Walks.Surface.TOWER, "PorchApproach")


static func _build_coastal_walks(parent: Node3D, layout: Dictionary, style: TrailStyle, rock: Material) -> Node3D:
	var route: PackedVector3Array = layout.route
	var cave: PackedVector3Array = layout.cave_route
	var summit: PackedVector3Array = layout.summit_route
	var crossing: int = layout.bridge_index
	assert(route.size() > 3 and cave.size() >= 2)
	assert(crossing > 0 and crossing < route.size() - 2)
	var site := Node3D.new()
	site.name = "StationStructures"
	parent.add_child(site)
	if style == TrailStyle.ROCK_CUT:
		Walks.rock_cut_routes(site, layout, rock)
	else:
		Walks.main_route(site, route, crossing)
		Walks.branch(site, cave, Walks.CAVE_WIDTH, Walks.Surface.CAVE, "TidalPassage", route)
		Walks.summit_route(site, summit, route, layout.tower)
	_refuge(site, cave)
	_marker(site, "BridgeCenter", (route[crossing] + route[crossing + 1]) * 0.5)
	_marker(site, "PortLanding", route[0])
	return site


static func _observatory(parent: Node3D, route: PackedVector3Array, cave: PackedVector3Array, needle: Vector3) -> void:
	var facility := Fabric.new()
	var end := route[route.size() - 1]
	var back := Vector3(needle.x - end.x, 0, needle.z - end.z).normalized()
	assert(not back.is_zero_approx(), "The mast must stand beside the observation deck.")
	var right := back.cross(Vector3.UP)
	_landing_floor(facility, end, OBSERVATORY_RADIUS, route, cave)
	facility.frustum(needle - Vector3.UP * 1.18, 1.20, 1.96, 1.64, 8, Fabric.SLATE, true)
	_mast(facility, needle)
	var room := needle + back * 4.5
	_station_room(facility, room, right, back)
	facility.publish(parent, "WeatherObservatory")
	_marker(parent, "ObservationPoint", end)
	_marker(parent, "MeteorologicalNeedle", needle)


static func _landing_floor(mesh: Fabric, origin: Vector3, radius: float, route: PackedVector3Array, branch := PackedVector3Array()) -> void:
	var rim := PackedVector3Array()
	for i in 24:
		var point := origin + Fabric.horizontal(TAU * i / 24.0) * radius
		point.y = Walks.walk_height(point, route)
		if not branch.is_empty() and origin.distance_to(branch[0]) <= radius:
			point.y = minf(point.y, Walks.walk_height(point, branch))
		rim.append(point - Vector3.UP * 0.02)
	for i in rim.size():
		var a := rim[i]
		var b := rim[(i + 1) % rim.size()]
		mesh.triangle(origin - Vector3.UP * 0.02, a, b, Vector3.UP, Fabric.CORNICE, true)
		mesh.quad(a, b, b - Vector3.UP * 0.8, a - Vector3.UP * 0.8, a - origin, Fabric.SLATE, true)


static func _mast(mesh: Fabric, base: Vector3) -> void:
	var bays := 6
	for i in bays:
		var start := float(i) / bays
		var finish := float(i + 1) / bays
		for leg in 3:
			var a := _mast_leg(base, leg, start)
			var b := _mast_leg(base, leg, finish)
			var c := _mast_leg(base, (leg + 1) % 3, start)
			var d := _mast_leg(base, (leg + 1) % 3, finish)
			mesh.beam(a, b, 0.13, 0.13, Fabric.STEEL, true)
			mesh.beam(a, c, 0.09, 0.09, Fabric.IRON)
			mesh.beam(a if i % 2 == 0 else c, d if i % 2 == 0 else b, 0.075, 0.075, Fabric.IRON)
	var cap := base + Vector3.UP * MAST_HEIGHT
	mesh.frustum(cap, 1.1, 0.13, 0.03, 8, Fabric.OXIDE)
	mesh.beam(cap - Vector3.RIGHT * 0.93, cap + Vector3.RIGHT * 0.93, 0.08, 0.08, Fabric.IRON)
	for side: float in [-1.0, 1.0]:
		mesh.frustum(cap + Vector3.RIGHT * side * 0.88, 0.27, 0.22, 0.15, 8, Fabric.STEEL)


static func _mast_leg(base: Vector3, leg: int, fraction: float) -> Vector3:
	return base + Fabric.horizontal(TAU * leg / 3.0) * lerpf(1.28, 0.13, fraction) + Vector3.UP * MAST_HEIGHT * fraction


static func _station_room(mesh: Fabric, base: Vector3, right: Vector3, back: Vector3) -> void:
	mesh.box(base - Vector3.UP * 0.57, right * 2.16, Vector3.UP * 0.57, back * 1.78, Fabric.SLATE, true)
	mesh.box(base + Vector3.UP * 1.28, right * 2.04, Vector3.UP * 1.28, back * 1.65, Fabric.CORNICE, true)
	for hand: float in [-1.0, 1.0]:
		var eave := base + back * 1.87 * hand + Vector3.UP * 2.55
		var ridge := base + Vector3.UP * 3.18
		mesh.quad(eave - right * 2.35, eave + right * 2.35, ridge + right * 2.35, ridge - right * 2.35, Vector3.UP, Fabric.IRON)
	var face := base - back * 1.67
	mesh.box(face + right * 0.97 + Vector3.UP * 1.02, right * 0.45, Vector3.UP * 1.02, back * 0.04, Fabric.IRON)
	mesh.box(face - right * 0.75 + Vector3.UP * 1.46, right * 0.65, Vector3.UP * 0.37, back * 0.045, Color("#697f82"))


static func _refuge(parent: Node3D, cave: PackedVector3Array) -> void:
	var end := cave[cave.size() - 1]
	var shelf := Fabric.new()
	_landing_floor(shelf, end, 2.08, cave)
	shelf.publish(parent, "TidalRefugeRock")
	_marker(parent, "TidalRefuge", end)


static func _marker(parent: Node3D, label: String, point: Vector3) -> void:
	var node := Marker3D.new()
	node.name = label
	node.position = point
	parent.add_child(node)
