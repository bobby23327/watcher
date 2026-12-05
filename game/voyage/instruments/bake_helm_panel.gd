extends SceneTree

const OUTPUT_DIR := "res://game/voyage/instruments/"
const UV_PER_METER := 2.4
const CORNER_STEPS := 3

var _enamel: Material
var _brass: Material
var _steel: Material
var _hardware: Material
var _rubber_cap: Material
var _exit_cap: Material

func _initialize() -> void:
	_enamel = load("res://game/voyage/boat/receiver_enamel.tres")
	_brass = load("res://game/voyage/boat/fitting_brass.tres")
	_steel = load("res://game/voyage/boat/instrument_steel.tres")
	_hardware = load("res://game/voyage/boat/fitting_hardware.tres")
	_rubber_cap = load("res://game/voyage/instruments/helm_cap_rubber.tres")
	_exit_cap = load("res://game/voyage/instruments/helm_cap_exit.tres")

	var outputs := {
		"helm_panel_housing.res": _build_housing(),
		"helm_panel_extension.res": _build_extension(),
		"helm_panel_mount.res": _build_mount(),
		"helm_button_bezel.res": _build_standard_bezel(_brass),
		"helm_aux_bezel.res": _build_standard_bezel(_hardware),
		"helm_button_cap.res": _build_cap(0.064, 0.042, 0.0055, _rubber_cap),
		"helm_exit_bezel.res": _build_exit_bezel(),
		"helm_exit_cap.res": _build_cap(0.136, 0.035, 0.0055, _exit_cap),
	}
	for filename: String in outputs:
		var err := ResourceSaver.save(outputs[filename], OUTPUT_DIR + filename, ResourceSaver.FLAG_COMPRESS)
		if err != OK:
			push_error("Failed to save %s (error %d)." % [filename, err])
			quit(err)
			return
	print("Baked %d helm panel meshes." % outputs.size())
	quit(0)

func _build_housing() -> ArrayMesh:
	var enamel := _surface(_enamel)
	var brass := _surface(_brass)
	var steel := _surface(_steel)

	const CX := 0.038
	const CY := 0.029
	# Tapered marine instrument cabinet with cast-steel rear, kelp-enamel body, and raised brass rim.
	var back := _rounded_ring(CX, CY, -0.104, 0.168, 0.324, 0.012)
	var rear_step := _rounded_ring(CX, CY, -0.096, 0.180, 0.336, 0.014)
	var body_front := _rounded_ring(CX, CY, -0.014, 0.186, 0.342, 0.015)
	var flange_outer := _rounded_ring(CX, CY, -0.008, 0.191, 0.347, 0.016)
	var flange_lip := _rounded_ring(CX, CY, -0.002, 0.185, 0.341, 0.014)
	var recess_front := _rounded_ring(CX, CY, -0.002, 0.176, 0.332, 0.010)
	var faceplate := _rounded_ring(CX, CY, -0.006, 0.174, 0.330, 0.009)

	_cap_back(steel, back)
	_join_rings(steel, rear_step, back)
	_join_rings(enamel, body_front, rear_step)
	_join_rings(brass, flange_outer, body_front)
	_join_rings(brass, flange_lip, flange_outer)
	_join_annulus(brass, flange_lip, recess_front)
	_join_inner_wall(enamel, recess_front, faceplate)
	_cap_front(enamel, faceplate)

	# Protective rain-drip hood across the upper edge of the switchboard.
	_chamfered_slab(enamel, Vector3(CX, 0.201, 0.001), Vector3(0.172, 0.008, 0.030), 0.004, 0.0016)
	_chamfered_slab(brass, Vector3(CX, 0.2005, 0.0155), Vector3(0.168, 0.0045, 0.0035), 0.002, 0.0008)

	# Brass divider separating the top exit release key from the two-column instrument bank.
	_chamfered_slab(brass, Vector3(CX, 0.1275, -0.0036), Vector3(0.156, 0.0048, 0.0052), 0.0016, 0.0009)
	# Subtle vertical rib dividing left navigation keys from right machinery keys.
	_chamfered_slab(steel, Vector3(CX, -0.002, -0.0048), Vector3(0.0034, 0.244, 0.0026), 0.0009, 0.0005)

	# Four slotted aged-brass corner mounting screws on the recessed faceplate.
	var screw_angles := [0.42, 1.18, 2.04, 0.86]
	var screw_index := 0
	for sx: float in [-0.0415, 0.1175]:
		for sy: float in [-0.1285, 0.1865]:
			_slotted_screw(brass, steel, Vector3(sx, sy, -0.006), 0.0038, 0.0020, screw_angles[screw_index])
			screw_index += 1

	# Side ventilation louver ribs on the starboard housing wall.
	for ly: float in [-0.036, -0.008, 0.020]:
		_chamfered_slab(steel, Vector3(0.131, ly, -0.056), Vector3(0.0035, 0.0055, 0.042), 0.0012, 0.0006)

	return _commit([enamel, brass, steel])

func _build_extension() -> ArrayMesh:
	var enamel := _surface(_enamel)
	var brass := _surface(_brass)
	var steel := _surface(_steel)

	const CX := -0.004
	const CY := -0.148
	var back := _rounded_ring(CX, CY, -0.104, 0.090, 0.056, 0.010)
	var rear_step := _rounded_ring(CX, CY, -0.096, 0.098, 0.064, 0.011)
	var body_front := _rounded_ring(CX, CY, -0.014, 0.102, 0.068, 0.012)
	var flange_outer := _rounded_ring(CX, CY, -0.008, 0.106, 0.072, 0.012)
	var flange_lip := _rounded_ring(CX, CY, -0.002, 0.100, 0.066, 0.010)
	var recess_front := _rounded_ring(CX, CY, -0.002, 0.092, 0.058, 0.008)
	var faceplate := _rounded_ring(CX, CY, -0.0055, 0.090, 0.056, 0.007)

	_cap_back(steel, back)
	_join_rings(steel, rear_step, back)
	_join_rings(enamel, body_front, rear_step)
	_join_rings(brass, flange_outer, body_front)
	_join_rings(brass, flange_lip, flange_outer)
	_join_annulus(brass, flange_lip, recess_front)
	_join_inner_wall(enamel, recess_front, faceplate)
	_cap_front(enamel, faceplate)

	_slotted_screw(brass, steel, Vector3(-0.0415, -0.168, -0.0055), 0.0036, 0.0019, 0.65)
	_slotted_screw(brass, steel, Vector3(0.0335, -0.168, -0.0055), 0.0036, 0.0019, 1.92)
	return _commit([enamel, brass, steel])

func _build_mount() -> ArrayMesh:
	var steel := _surface(_steel)
	var brass := _surface(_brass)

	# Heavy angled instrument-steel mounting pedestal and dashboard flange anchoring the switchboard.
	_chamfered_slab(steel, Vector3(-0.058, -0.094, -0.094), Vector3(0.114, 0.148, 0.066), 0.008, 0.003)
	_chamfered_slab(steel, Vector3(-0.014, -0.020, -0.098), Vector3(0.096, 0.128, 0.026), 0.007, 0.0025)
	# Twin stiffening gusset ribs along the pedestal sides.
	for gy: float in [-0.128, -0.058]:
		_chamfered_slab(steel, Vector3(-0.064, gy, -0.058), Vector3(0.092, 0.014, 0.024), 0.003, 0.0015)
	# Lower dashboard flange plate with twin brass hex bolts.
	_chamfered_slab(steel, Vector3(-0.072, -0.172, -0.092), Vector3(0.128, 0.018, 0.088), 0.009, 0.003)
	for bz: float in [-0.118, -0.066]:
		_hex_bolt(brass, Vector3(-0.116, -0.163, bz), Vector3.UP, 0.0065)
	return _commit([steel, brass])

func _build_standard_bezel(rim_material: Material) -> ArrayMesh:
	var steel := _surface(_steel)
	var rim := _surface(rim_material)
	_add_recessed_bezel(steel, rim, 0.072, 0.050, 0.0658, 0.0438, 0.0065, 0.0135)
	return _commit([steel, rim])

func _build_exit_bezel() -> ArrayMesh:
	var steel := _surface(_steel)
	var brass := _surface(_brass)
	_add_recessed_bezel(steel, brass, 0.148, 0.044, 0.1378, 0.0368, 0.0065, 0.0145)
	# Twin protective marine guard cheeks flanking the wide release switch.
	for side: float in [-1.0, 1.0]:
		_chamfered_slab(steel, Vector3(side * 0.0735, 0.0, 0.0165), Vector3(0.0065, 0.042, 0.0135), 0.002, 0.0010)
		_chamfered_slab(brass, Vector3(side * 0.0735, 0.0, 0.0235), Vector3(0.0052, 0.038, 0.0032), 0.0015, 0.0007)
	return _commit([steel, brass])

func _add_recessed_bezel(body: SurfaceTool, rim: SurfaceTool, outer_w: float, outer_h: float,
		inner_w: float, inner_h: float, corner: float, front_z: float) -> void:
	var back := _rounded_ring(0.0, 0.0, -0.011, outer_w, outer_h, corner)
	var collar := _rounded_ring(0.0, 0.0, 0.009, outer_w, outer_h, corner)
	var outer_lip := _rounded_ring(0.0, 0.0, front_z, outer_w - 0.0024, outer_h - 0.0024, maxf(0.002, corner - 0.0012))
	var inner_lip := _rounded_ring(0.0, 0.0, front_z, inner_w, inner_h, maxf(0.002, corner - 0.0024))
	var well_back := _rounded_ring(0.0, 0.0, 0.003, inner_w, inner_h, maxf(0.002, corner - 0.0024))

	_cap_back(body, back)
	_join_rings(body, collar, back)
	_join_rings(rim, outer_lip, collar)
	_join_annulus(rim, outer_lip, inner_lip)
	_join_inner_wall(body, inner_lip, well_back)
	_cap_front(body, well_back)

func _build_cap(width: float, height: float, corner: float, material: Material) -> ArrayMesh:
	var cap := _surface(material)
	# Front face lands exactly on Z = +0.010 so Cap at Z = 0.025 meets CapFace = 0.035.
	var back := _rounded_ring(0.0, 0.0, -0.010, width, height, corner)
	var shoulder := _rounded_ring(0.0, 0.0, 0.0074, width, height, corner)
	var face := _rounded_ring(0.0, 0.0, 0.0100, width - 0.0044, height - 0.0044, maxf(0.002, corner - 0.0015))
	_cap_back(cap, back)
	_join_rings(cap, shoulder, back)
	_join_rings(cap, face, shoulder)
	_cap_front(cap, face)
	return _commit([cap])

func _chamfered_slab(surface: SurfaceTool, center: Vector3, size: Vector3, corner: float, bevel: float) -> void:
	var hz := size.z * 0.5
	var b := minf(bevel, minf(hz * 0.45, corner * 0.6))
	var r0 := _rounded_ring(center.x, center.y, center.z - hz, size.x - b * 2.0, size.y - b * 2.0, maxf(0.0005, corner - b))
	var r1 := _rounded_ring(center.x, center.y, center.z - hz + b, size.x, size.y, corner)
	var r2 := _rounded_ring(center.x, center.y, center.z + hz - b, size.x, size.y, corner)
	var r3 := _rounded_ring(center.x, center.y, center.z + hz, size.x - b * 2.0, size.y - b * 2.0, maxf(0.0005, corner - b))
	_cap_back(surface, r0)
	_join_rings(surface, r1, r0)
	_join_rings(surface, r2, r1)
	_join_rings(surface, r3, r2)
	_cap_front(surface, r3)

func _slotted_screw(head_surface: SurfaceTool, slot_surface: SurfaceTool, seat: Vector3,
		radius: float, height: float, angle: float) -> void:
	var segments := 10
	var base := _circle_ring(seat.x, seat.y, seat.z, radius, segments)
	var crown := _circle_ring(seat.x, seat.y, seat.z + height, radius * 0.84, segments)
	_join_rings(head_surface, crown, base)
	_cap_front(head_surface, crown)
	# Dark slotted groove across the screw face.
	var dir := Vector3(cos(angle), sin(angle), 0.0)
	var perp := Vector3(-dir.y, dir.x, 0.0)
	var half_len := radius * 0.68
	var half_w := radius * 0.16
	var z0 := seat.z + height
	var z1 := z0 + 0.00035
	var p := Vector3(seat.x, seat.y, 0.0)
	var f0 := p - dir * half_len + perp * half_w + Vector3(0, 0, z1)
	var f1 := p + dir * half_len + perp * half_w + Vector3(0, 0, z1)
	var f2 := p + dir * half_len - perp * half_w + Vector3(0, 0, z1)
	var f3 := p - dir * half_len - perp * half_w + Vector3(0, 0, z1)
	var b0 := Vector3(f0.x, f0.y, z0)
	var b1 := Vector3(f1.x, f1.y, z0)
	var b2 := Vector3(f2.x, f2.y, z0)
	var b3 := Vector3(f3.x, f3.y, z0)
	_face(slot_surface, [f0, f1, f2, f3])
	_join_rings(slot_surface, [f0, f1, f2, f3], [b0, b1, b2, b3])

func _hex_bolt(surface: SurfaceTool, base: Vector3, direction: Vector3, radius: float) -> void:
	var washer := CylinderMesh.new()
	washer.bottom_radius = radius * 1.25
	washer.top_radius = radius * 1.25
	washer.height = radius * 0.24
	washer.radial_segments = 10
	washer.rings = 0
	var head := CylinderMesh.new()
	head.bottom_radius = radius * 0.85
	head.top_radius = radius * 0.78
	head.height = radius * 0.55
	head.radial_segments = 6
	head.rings = 0
	var rot := Basis(Quaternion(Vector3.UP, direction.normalized()))
	_append_primitive(surface, washer, Transform3D(rot, base + direction * (washer.height * 0.5)))
	_append_primitive(surface, head, Transform3D(rot, base + direction * (washer.height + head.height * 0.5)))

# Clockwise XY ring when viewed from +Z so _face produces +Z outward front normals.
func _rounded_ring(cx: float, cy: float, z: float, width: float, height: float, radius: float) -> Array[Vector3]:
	var r := minf(radius, minf(width, height) * 0.48)
	var hx := width * 0.5 - r
	var hy := height * 0.5 - r
	var corners := [
		[Vector2(cx - hx, cy + hy), PI, PI * 0.5],
		[Vector2(cx + hx, cy + hy), PI * 0.5, 0.0],
		[Vector2(cx + hx, cy - hy), 0.0, -PI * 0.5],
		[Vector2(cx - hx, cy - hy), -PI * 0.5, -PI],
	]
	var ring: Array[Vector3] = []
	for corner in corners:
		var center: Vector2 = corner[0]
		var a0: float = corner[1]
		var a1: float = corner[2]
		for step in range(CORNER_STEPS + 1):
			var a := lerpf(a0, a1, float(step) / CORNER_STEPS)
			ring.append(Vector3(center.x + cos(a) * r, center.y + sin(a) * r, z))
	return ring

func _circle_ring(cx: float, cy: float, z: float, radius: float, segments: int) -> Array[Vector3]:
	var ring: Array[Vector3] = []
	for i in segments:
		var a := -TAU * float(i) / segments
		ring.append(Vector3(cx + cos(a) * radius, cy + sin(a) * radius, z))
	return ring

func _surface(material: Material) -> SurfaceTool:
	var surface := SurfaceTool.new()
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	surface.set_material(material)
	return surface

func _commit(surfaces: Array[SurfaceTool]) -> ArrayMesh:
	var mesh := ArrayMesh.new()
	for surface in surfaces:
		surface.index()
		surface.commit(mesh)
	return mesh

func _cap_front(surface: SurfaceTool, ring: Array[Vector3]) -> void:
	_face(surface, ring)

func _cap_back(surface: SurfaceTool, ring: Array[Vector3]) -> void:
	var reversed := ring.duplicate()
	reversed.reverse()
	_face(surface, reversed)

func _join_rings(surface: SurfaceTool, front: Array[Vector3], back: Array[Vector3]) -> void:
	for i in front.size():
		var next := (i + 1) % front.size()
		_face(surface, [front[i], back[i], back[next], front[next]])

func _join_annulus(surface: SurfaceTool, outer: Array[Vector3], inner: Array[Vector3]) -> void:
	for i in outer.size():
		var next := (i + 1) % outer.size()
		_face(surface, [outer[i], outer[next], inner[next], inner[i]])

func _join_inner_wall(surface: SurfaceTool, front: Array[Vector3], back: Array[Vector3]) -> void:
	for i in front.size():
		var next := (i + 1) % front.size()
		_face(surface, [front[i], front[next], back[next], back[i]])

func _face(surface: SurfaceTool, points: Array[Vector3]) -> void:
	var normal := (points[2] - points[0]).cross(points[1] - points[0]).normalized()
	if normal.length_squared() < 0.0001:
		return
	var tangent := (points[1] - points[0]).normalized()
	var bitangent := normal.cross(tangent)
	surface.set_normal(normal)
	for i in range(1, points.size() - 1):
		for corner: int in [0, i, i + 1]:
			var point := points[corner]
			surface.set_uv(Vector2(point.dot(tangent), point.dot(bitangent)) * UV_PER_METER)
			surface.add_vertex(point)

func _append_primitive(surface: SurfaceTool, mesh: PrimitiveMesh, pose: Transform3D) -> void:
	var arrays := mesh.get_mesh_arrays()
	var vertices: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var normals: PackedVector3Array = arrays[Mesh.ARRAY_NORMAL]
	var uvs: PackedVector2Array = arrays[Mesh.ARRAY_TEX_UV]
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX] if arrays[Mesh.ARRAY_INDEX] != null else PackedInt32Array()
	var count := vertices.size() if indices.is_empty() else indices.size()
	for c in count:
		var idx := c if indices.is_empty() else indices[c]
		surface.set_normal(pose.basis * normals[idx])
		surface.set_uv(uvs[idx])
		surface.add_vertex(pose * vertices[idx])
