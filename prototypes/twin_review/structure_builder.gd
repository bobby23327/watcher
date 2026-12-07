extends "res://world/island/window_station/structure_builder.gd"

const Lighthouse = preload("res://prototypes/twin_review/structure_lighthouse.gd")
const MAST_HEIGHT := 11.4
const OBSERVATORY_RADIUS := 2.65


static func build(parent: Node3D, layout: Dictionary, style: TrailStyle, rock: Material) -> void:
	var site := _build_coastal_walks(parent, layout, style, rock)
	Lighthouse.build(site, layout.tower, layout.summit_route)
	_observatory(site, layout.route, layout.cave_route, layout.needle)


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
