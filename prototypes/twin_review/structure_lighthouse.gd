extends RefCounted

const Fabric = preload("res://prototypes/twin_review/structure_fabric.gd")
const Walks = preload("res://prototypes/twin_review/structure_walks.gd")
const GALLERY_HEIGHT := 23.6
const BASE_RADIUS := 4.85
const CROWN_RADIUS := 2.8
const GALLERY_RADIUS := 4.45
const RAMP_WIDTH := 1.52
const HELIX_TURNS := 2.5
const HELIX_SEGMENTS := 176
const SIDES := 32
const RAMP_HEADROOM_SECTOR := TAU * 0.32


static func build(parent: Node3D, base: Vector3, route: PackedVector3Array) -> void:
	var near := _nearest_walk(base, route)
	var approach := Vector3(near.x - base.x, 0, near.z - base.z).normalized()
	assert(not approach.is_zero_approx(), "The lighthouse axis must stand beside the route.")
	var start_angle := atan2(approach.z, approach.x)
	var stairs := _spiral(base, start_angle)
	var stone := Fabric.new()
	_masonry(stone, base)
	_lantern(stone, base, start_angle + TAU * HELIX_TURNS)
	var entry_radial := Vector3(stairs[4].x - base.x, 0, stairs[4].z - base.z).normalized()
	_entry_arch(stone, stairs[4], entry_radial)
	_stair_iron(stone, stairs, base)
	stone.publish(parent, "GreatStoneLighthouse")
	_lamp(parent, base)
	Walks.branch(parent, stairs, RAMP_WIDTH, Walks.Surface.TOWER, "LighthouseAscent")
	if near.distance_to(stairs[0]) > 0.1:
		Walks.branch(parent, PackedVector3Array([near, stairs[0]]), 1.8, Walks.Surface.CLIFF, "LighthouseLanding", route)
	_marker(parent, "LighthouseEntry", stairs[0])
	_marker(parent, "LanternGallery", stairs[stairs.size() - 1])
	parent.set_meta("lighthouse_route", _full_ascent(near, stairs, base, start_angle))


static func _full_ascent(junction: Vector3, stairs: PackedVector3Array, base: Vector3, entry_angle: float) -> PackedVector3Array:
	var path := stairs.duplicate()
	if junction.distance_to(path[0]) > 0.1:
		path.insert(0, junction)
	var mullion_step := TAU / 12.0
	var arrival_angle := entry_angle + TAU * HELIX_TURNS
	var opening := (ceilf((arrival_angle + 0.2) / mullion_step) + 0.5) * mullion_step
	var direction := Fabric.horizontal(opening)
	var gallery := base + Vector3.UP * GALLERY_HEIGHT
	path.append(gallery + direction * 3.65)
	path.append(gallery + direction * 2.12 + Vector3.UP * 0.1)
	return path


static func _nearest_walk(origin: Vector3, route: PackedVector3Array) -> Vector3:
	var best := route[0]
	for i in range(route.size() - 1):
		var candidate := Geometry3D.get_closest_point_to_segment(origin, route[i], route[i + 1])
		if candidate.distance_squared_to(origin) < best.distance_squared_to(origin):
			best = candidate
	return best


static func _spiral(base: Vector3, angle: float) -> PackedVector3Array:
	var stairs := PackedVector3Array()
	for i in range(HELIX_SEGMENTS + 1):
		var progress := float(i) / HELIX_SEGMENTS
		var radius := lerpf(BASE_RADIUS, CROWN_RADIUS, progress) + 0.94
		var radial := Fabric.horizontal(angle + TAU * HELIX_TURNS * progress)
		stairs.append(base + radial * radius + Vector3.UP * progress * GALLERY_HEIGHT)
	return stairs


static func _masonry(mesh: Fabric, base: Vector3) -> void:
	mesh.frustum(base + Vector3.DOWN * 2.0, 2.02, 5.55, BASE_RADIUS, SIDES, Fabric.CORNICE, true)
	mesh.frustum(base, GALLERY_HEIGHT - 0.02, BASE_RADIUS, CROWN_RADIUS, SIDES, Fabric.STONE, true)
	for i in 26:
		var height := i * GALLERY_HEIGHT / 26.0
		var radius := lerpf(BASE_RADIUS, CROWN_RADIUS, height / GALLERY_HEIGHT)
		mesh.frustum(base + Vector3.UP * height, 0.052, radius + 0.028, radius + 0.026, SIDES, Fabric.CORNICE)
	for i in 10:
		var h := 2.0 + 2.06 * i
		var radial := Fabric.horizontal(i * 1.86)
		var radius := lerpf(BASE_RADIUS, CROWN_RADIUS, h / GALLERY_HEIGHT)
		var right := Vector3.UP.cross(radial)
		var center := base + radial * (radius + 0.025) + Vector3.UP * h
		mesh.box(center, right * 0.22, Vector3.UP * 0.56, radial * 0.028, Fabric.IRON)
		mesh.box(center - Vector3.UP * 0.58, right * 0.30, Vector3.UP * 0.045, radial * 0.1, Fabric.CORNICE)


static func _lantern(mesh: Fabric, base: Vector3, opening: float) -> void:
	var landing := base + Vector3.UP * GALLERY_HEIGHT
	_gallery_slab(mesh, landing, opening)
	mesh.frustum(landing, 0.10, 2.65, 2.56, SIDES, Fabric.IRON, true)
	for i in 12:
		var direction := Fabric.horizontal(TAU * i / 12)
		var corner := landing + direction * 2.55
		mesh.beam(corner, corner + Vector3.UP * 3.55, 0.115, 0.14, Fabric.IRON, true)
	mesh.frustum(landing + Vector3.UP * 3.49, 0.24, 2.98, 2.98, SIDES, Fabric.IRON)
	mesh.frustum(landing + Vector3.UP * 3.72, 1.95, 3.12, 0.5, 16, Fabric.OXIDE)
	mesh.frustum(landing + Vector3.UP * 5.65, 0.45, 0.55, 0.28, 12, Fabric.IRON)
	mesh.frustum(landing + Vector3.UP * 6.08, 1.1, 0.09, 0.018, 10, Fabric.IRON)


static func _gallery_slab(mesh: Fabric, landing: Vector3, opening: float) -> void:
	mesh.frustum(landing - Vector3.UP * 0.25, 0.25, CROWN_RADIUS, CROWN_RADIUS, SIDES, Fabric.STONE, true)
	for i in SIDES:
		var span := TAU - RAMP_HEADROOM_SECTOR
		var a := Fabric.horizontal(opening + span * i / SIDES)
		var b := Fabric.horizontal(opening + span * (i + 1) / SIDES)
		var outer_a := landing + a * GALLERY_RADIUS
		var outer_b := landing + b * GALLERY_RADIUS
		var deep := Vector3.DOWN * 0.25
		mesh.quad(landing + a * 2.65, landing + b * 2.65, outer_b, outer_a, Vector3.UP, Fabric.STONE, true)
		mesh.quad(outer_a, outer_b, outer_b + deep, outer_a + deep, a + b, Fabric.CORNICE, true)
		mesh.quad(outer_a + deep, outer_b + deep, landing + b * CROWN_RADIUS + deep * 5, landing + a * CROWN_RADIUS + deep * 5, a + b, Fabric.CORNICE)


static func _entry_arch(mesh: Fabric, entry: Vector3, radial: Vector3) -> void:
	var forward := radial.cross(Vector3.UP)
	for hand: float in [-1.0, 1.0]:
		var jamb := entry + radial * hand * 0.98
		mesh.box(jamb + Vector3.UP * 1.32, radial * 0.15, Vector3.UP * 1.32, forward * 0.28, Fabric.CORNICE, true)
	mesh.box(entry + Vector3.UP * 2.63, radial * 1.2, Vector3.UP * 0.19, forward * 0.37, Fabric.STONE, true)


static func _stair_iron(mesh: Fabric, stairs: PackedVector3Array, base: Vector3) -> void:
	for i in range(4, stairs.size() - 1, 2):
		var start := _outer_rim(stairs[i], base)
		var end := _outer_rim(stairs[i + 2], base)
		var height := Vector3.UP * 0.98
		mesh.beam(start + height, end + height, 0.065, 0.065, Fabric.IRON, true)
		if i % 4 == 0:
			mesh.beam(start, start + height, 0.05, 0.05, Fabric.IRON)
			var inward := Vector3(base.x - start.x, 0, base.z - start.z).normalized()
			mesh.beam(start + Vector3.DOWN * 0.30, start + inward * 1.80 + Vector3.DOWN * 1.32, 0.13, 0.14, Fabric.CORNICE)
	var arrival := stairs[stairs.size() - 1] - base
	var opening := atan2(arrival.z, arrival.x)
	_gallery_rail(mesh, base + Vector3.UP * GALLERY_HEIGHT, opening)


static func _outer_rim(point: Vector3, base: Vector3) -> Vector3:
	return point + Vector3(point.x - base.x, 0, point.z - base.z).normalized() * RAMP_WIDTH * 0.49


static func _gallery_rail(mesh: Fabric, landing: Vector3, opening: float) -> void:
	var bays := 28
	for i in bays:
		var a := opening + (TAU - RAMP_HEADROOM_SECTOR) * i / bays
		var b := opening + (TAU - RAMP_HEADROOM_SECTOR) * (i + 1) / bays
		var p := landing + Fabric.horizontal(a) * (GALLERY_RADIUS - 0.1)
		var q := landing + Fabric.horizontal(b) * (GALLERY_RADIUS - 0.1)
		mesh.beam(p, p + Vector3.UP * 1.04, 0.062, 0.062, Fabric.IRON)
		for h: float in [0.47, 1.04]:
			mesh.beam(p + Vector3.UP * h, q + Vector3.UP * h, 0.064, 0.064, Fabric.IRON, true)


static func _lamp(parent: Node3D, base: Vector3) -> void:
	var optic := Fabric.new()
	var origin := base + Vector3.UP * (GALLERY_HEIGHT + 0.38)
	optic.frustum(origin, 0.67, 0.74, 0.57, 16, Fabric.IRON)
	for i in 8:
		var y := 0.68 + i * 0.22
		var radius := 0.77 + 0.25 * sin((i + 0.5) * PI / 8.0)
		optic.frustum(origin + Vector3.UP * y, 0.18, radius - 0.1, radius, 20, Color("#ffe5a6"))
	optic.publish(parent, "LanternOptic", true)
	var light := OmniLight3D.new()
	light.name = "BeaconLamp"
	light.position = origin + Vector3.UP * 1.53
	light.light_color = Color("#ffe9bd")
	light.light_energy = 2.4
	light.omni_range = 13.0
	parent.add_child(light)


static func _marker(parent: Node3D, label: String, offset: Vector3) -> void:
	var marker := Marker3D.new()
	marker.name = label
	marker.position = offset
	parent.add_child(marker)
