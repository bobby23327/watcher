extends RefCounted

const Fabric = preload("res://world/island/window_station/structure_fabric.gd")
const Walks = preload("res://world/island/window_station/structure_walks.gd")
const RefugeFinish = preload("res://world/lighting/skylight/vertex_pigment.tres")

enum TrailStyle { PAVED, ROCK_CUT }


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
