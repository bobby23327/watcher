extends SceneTree

const WINDLASS := "res://game/voyage/boat/anchor_windlass.tscn"
const HARDWARE_UV_PER_METER := 4.0
const GYPSY_TEETH := 8
const TOOTH_PROFILE: Array[float] = [0.0, 0.25, 0.49, 0.72]
const MOTOR_RATE := 22050
const MOTOR_LOOP_SECONDS := 1
const DETAIL_RANGE_METERS := 48.0

func _initialize() -> void:
	var authored := load(WINDLASS) as PackedScene
	var model := authored.instantiate()
	var panel := model.get_node(^"Panel") as Node3D
	_fit(model, ^"Castings", _castings())
	_fit(model, ^"Fittings", _fittings(panel.transform))
	_fit(model, ^"Seals", _seals(panel.transform))
	_fit(model, ^"Gypsy", _gypsy())
	_fit(model, ^"Anchor", _anchor())
	_fit(model, ^"Panel/Stencils", _stencils())
	_fit(model, ^"Panel/RunButton", _run_button())
	for path: NodePath in [^"Panel/StowedLens", ^"Panel/DeployedLens", ^"Chain"]:
		var detail := model.get_node(path) as GeometryInstance3D
		detail.visibility_range_end = DETAIL_RANGE_METERS
	var motor := model.get_node(^"Motor") as AudioStreamPlayer3D
	motor.stream = load("res://game/voyage/boat/audio/windlass_chain_loop.wav") as AudioStreamWAV
	var baked := PackedScene.new()
	var error := baked.pack(model)
	if error == OK:
		error = ResourceSaver.save(baked, WINDLASS)
	model.free()
	if error != OK:
		push_error("Could not save windlass geometry and sound (error %s)." % error)
	quit(error)

func _fit(model: Node, path: NodePath, surface: SurfaceTool) -> void:
	var piece := model.get_node(path) as MeshInstance3D
	surface.index()
	piece.mesh = surface.commit()
	piece.mesh.resource_name = piece.name
	piece.visibility_range_end = DETAIL_RANGE_METERS

func _castings() -> SurfaceTool:
	var surface := _surface()
	_chamfered_box(surface, Vector3(-0.004, 0.017, 0.015), Vector3(0.429, 0.024, 0.261), 0.018, 0.004)
	_chamfered_box(surface, Vector3(0.128, 0.074, 0.023), Vector3(0.137, 0.102, 0.175), 0.018, 0.008)
	_chamfered_box(surface, Vector3(0.129, 0.130, 0.013), Vector3(0.125, 0.135, 0.160), 0.019, 0.009)
	_chamfered_box(surface, Vector3(-0.144, 0.051, 0.009), Vector3(0.107, 0.058, 0.123), 0.014, 0.005)
	_motor_housing(surface)
	return surface

func _motor_housing(surface: SurfaceTool) -> void:
	var center := Vector3(-0.145, 0.111, 0.011)
	_tube(surface, center + Vector3.LEFT * 0.053, center + Vector3.LEFT * 0.042, 0.045, 0.055)
	_tube(surface, center + Vector3.LEFT * 0.042, center + Vector3.RIGHT * 0.062, 0.055, 0.055)
	for rib in range(-3, 4):
		var angle := rib * PI / 5.0
		var radial := Vector3(0.0, cos(angle), sin(angle))
		var box := BoxMesh.new()
		box.size = Vector3(0.077, 0.008, 0.006)
		_append_primitive(surface, box, Transform3D(Basis(Vector3.RIGHT, angle), center + Vector3.RIGHT * 0.005 + radial * 0.054))

func _fittings(panel: Transform3D) -> SurfaceTool:
	var surface := _surface()
	for x: float in [-0.171, 0.166]:
		for z: float in [-0.084, 0.111]:
			_bolt(surface, Vector3(x, 0.027, z), Vector3.UP, 0.012)
	_tube(surface, Vector3(-0.087, 0.111, 0.011), Vector3(-0.029, 0.111, 0.011), 0.044, 0.035)
	_tube(surface, Vector3(0.054, 0.111, 0.011), Vector3(0.078, 0.111, 0.011), 0.039, 0.039)
	_bolt(surface, Vector3(-0.198, 0.111, 0.011), Vector3.LEFT, 0.017)
	_fairlead(surface)
	for x: float in [-0.038, 0.038]:
		var bezel := panel * Vector3(x, -0.010, 0.008)
		_tube(surface, bezel, bezel + panel.basis.z * 0.004, 0.013, 0.012, 12)
	return surface

func _fairlead(surface: SurfaceTool) -> void:
	for x: float in [-0.027, 0.051]:
		var cheek: Array[Vector3] = [
			Vector3(x, 0.027, -0.074), Vector3(x, 0.052, -0.220),
			Vector3(x, 0.139, -0.221), Vector3(x, 0.155, -0.199),
			Vector3(x, 0.141, -0.167), Vector3(x, 0.081, -0.086)]
		_extrude(surface, cheek, Vector3.LEFT * 0.012)
		var outboard := Vector3.LEFT if x < 0.0 else Vector3.RIGHT
		var outer_face := x - 0.013 if x < 0.0 else x + 0.001
		_bolt(surface, Vector3(outer_face, 0.132, -0.192), outboard, 0.010)
	_tube(surface, Vector3(-0.026, 0.132, -0.192), Vector3(0.039, 0.132, -0.192), 0.025, 0.025)

func _seals(panel: Transform3D) -> SurfaceTool:
	var surface := _surface()
	_chamfered_box(surface, Vector3.ZERO, Vector3(0.122, 0.076, 0.016), 0.007, 0.003, panel)
	_chamfered_box(surface, Vector3(-0.004, 0.004, 0.015), Vector3(0.421, 0.008, 0.247), 0.016, 0.002)
	_tube(surface, Vector3(-0.193, 0.111, 0.011), Vector3(-0.196, 0.111, 0.011), 0.050, 0.049)
	var strain := Vector3(0.181, 0.081, 0.063)
	_tube(surface, strain, strain + Vector3.BACK * 0.025, 0.013, 0.009)
	_tube(surface, strain + Vector3.BACK * 0.025, Vector3(0.183, 0.018, 0.108), 0.006, 0.006, 6)
	_tube(surface, panel * Vector3(0.0, -0.004, 0.008), panel * Vector3(0.0, -0.004, 0.020), 0.018, 0.015, 12)
	return surface

func _gypsy() -> SurfaceTool:
	var surface := _surface()
	_tube(surface, Vector3.LEFT * 0.048, Vector3.RIGHT * 0.048, 0.045, 0.045)
	for x: float in [-0.031, 0.014]:
		_tooth_plate(surface, x, 0.017)
	_tube(surface, Vector3(0.031, 0, 0), Vector3(0.043, 0, 0), 0.050, 0.043)
	_bolt(surface, Vector3(0.048, 0, 0), Vector3.RIGHT, 0.021)
	return surface

func _tooth_plate(surface: SurfaceTool, x: float, width: float) -> void:
	var front: Array[Vector3] = []
	for tooth in GYPSY_TEETH:
		for step in TOOTH_PROFILE.size():
			var angle := -TAU * (tooth + TOOTH_PROFILE[step]) / GYPSY_TEETH
			var radius := 0.071 if step == 1 or step == 2 else 0.058
			front.append(Vector3(x + width, cos(angle) * radius, sin(angle) * radius))
	var rear := _offset(front, Vector3.LEFT * width)
	var front_center := Vector3.RIGHT * (x + width)
	var rear_center := Vector3.RIGHT * x
	for i in front.size():
		var next := (i + 1) % front.size()
		_face(surface, [front_center, front[i], front[next]])
		_face(surface, [rear_center, rear[next], rear[i]])
		_face(surface, [front[i], rear[i], rear[next], front[next]])

func _anchor() -> SurfaceTool:
	var surface := _surface()
	var shank := Transform3D(Basis(Vector3.RIGHT, 0.20), Vector3.ZERO)
	_chamfered_box(surface, Vector3(0, -0.092, 0), Vector3(0.023, 0.151, 0.020), 0.004, 0.003, shank)
	_tube(surface, Vector3(-0.106, -0.176, -0.034), Vector3(0.106, -0.176, -0.034), 0.008, 0.008, 10)
	var eye := TorusMesh.new()
	eye.inner_radius = 0.008
	eye.outer_radius = 0.016
	eye.rings = 10
	eye.ring_segments = 5
	_append_primitive(surface, eye, Transform3D(Basis(Vector3.RIGHT, PI / 2.0), Vector3.ZERO))
	for side: float in [-1.0, 1.0]:
		var fluke: Array[Vector3] = [
			Vector3(side * 0.014, -0.179, -0.031), Vector3(side * 0.085, -0.168, -0.060),
			Vector3(side * 0.075, -0.090, -0.108), Vector3(side * 0.037, -0.106, -0.084)]
		_extrude(surface, fluke, Vector3(0, -0.004, 0.004))
	return surface

func _stencils() -> SurfaceTool:
	var surface := _surface()
	for side: float in [-1.0, 1.0]:
		var x := side * 0.038
		var tip := 0.021 - side * 0.009
		_extrude(surface, [Vector3(x - 0.005, 0.020, 0.009), Vector3(x + 0.005, 0.020, 0.009),
			Vector3(x, tip, 0.009)], Vector3.FORWARD * 0.001)
		_chamfered_box(surface, Vector3(x, 0.022 + side * 0.002, 0.0085), Vector3(0.003, 0.008, 0.001), 0.0004, 0.0002)
	return surface

func _run_button() -> SurfaceTool:
	var surface := _surface()
	_chamfered_box(surface, Vector3.ZERO, Vector3(0.027, 0.026, 0.012), 0.005, 0.003)
	return surface

func _surface() -> SurfaceTool:
	var surface := SurfaceTool.new()
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	return surface

func _chamfered_box(surface: SurfaceTool, center: Vector3, size: Vector3, corner: float, bevel: float,
		pose: Transform3D = Transform3D.IDENTITY) -> void:
	var half_size := size / 2.0
	var steps: Array[Vector2] = [Vector2(-half_size.y, bevel), Vector2(-half_size.y + bevel, 0),
		Vector2(half_size.y - bevel, 0), Vector2(half_size.y, bevel)]
	var rings: Array[Array] = []
	for step in steps:
		var outline := _outline(half_size.x - step.y, half_size.z - step.y, corner - step.y, step.x)
		for i in outline.size():
			outline[i] = pose * (outline[i] + center)
		rings.append(outline)
	for i in range(1, rings.size()):
		_join_rings(surface, rings[i], rings[i - 1])
	_face(surface, rings.back())
	rings.front().reverse()
	_face(surface, rings.front())

func _outline(x: float, z: float, corner: float, y: float) -> Array[Vector3]:
	return [Vector3(-x + corner, y, -z), Vector3(x - corner, y, -z), Vector3(x, y, -z + corner),
		Vector3(x, y, z - corner), Vector3(x - corner, y, z), Vector3(-x + corner, y, z),
		Vector3(-x, y, z - corner), Vector3(-x, y, -z + corner)]

func _extrude(surface: SurfaceTool, top: Array[Vector3], depth: Vector3) -> void:
	if _normal(top).dot(depth) > 0:
		top.reverse()
	var bottom := _offset(top, depth)
	_join_rings(surface, top, bottom)
	_face(surface, top)
	bottom.reverse()
	_face(surface, bottom)

func _join_rings(surface: SurfaceTool, top: Array[Vector3], bottom: Array[Vector3]) -> void:
	for i in top.size():
		var next := (i + 1) % top.size()
		_face(surface, [top[i], bottom[i], bottom[next], top[next]])

func _offset(points: Array[Vector3], delta: Vector3) -> Array[Vector3]:
	var result: Array[Vector3] = []
	for point in points:
		result.append(point + delta)
	return result

func _normal(points: Array[Vector3]) -> Vector3:
	return (points[2] - points[0]).cross(points[1] - points[0]).normalized()

func _face(surface: SurfaceTool, points: Array[Vector3]) -> void:
	var normal := _normal(points)
	var tangent := (points[1] - points[0]).normalized()
	var bitangent := normal.cross(tangent)
	surface.set_normal(normal)
	for i in range(1, points.size() - 1):
		for corner: int in [0, i, i + 1]:
			var point := points[corner]
			var uv := Vector2(point.dot(tangent), point.dot(bitangent)) * HARDWARE_UV_PER_METER
			surface.set_uv(uv)
			surface.add_vertex(point)

func _tube(surface: SurfaceTool, start: Vector3, end: Vector3, lower: float, upper: float, segments := 16) -> void:
	var cylinder := CylinderMesh.new()
	cylinder.bottom_radius = lower
	cylinder.top_radius = upper
	cylinder.height = start.distance_to(end)
	cylinder.rings = 0
	cylinder.radial_segments = segments
	var rotation := Basis(Quaternion(Vector3.UP, (end - start).normalized()))
	_append_primitive(surface, cylinder, Transform3D(rotation, start.lerp(end, 0.5)))

func _append_primitive(surface: SurfaceTool, mesh: PrimitiveMesh, pose: Transform3D) -> void:
	# Index once after combining the primitive and hand-authored triangles.
	var arrays := mesh.get_mesh_arrays()
	var vertices: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var normals: PackedVector3Array = arrays[Mesh.ARRAY_NORMAL]
	var uvs: PackedVector2Array = arrays[Mesh.ARRAY_TEX_UV]
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX] if arrays[Mesh.ARRAY_INDEX] != null else PackedInt32Array()
	var corners := vertices.size() if indices.is_empty() else indices.size()
	for corner in corners:
		var index := corner if indices.is_empty() else indices[corner]
		surface.set_normal(pose.basis * normals[index])
		surface.set_uv(uvs[index])
		surface.add_vertex(pose * vertices[index])

func _bolt(surface: SurfaceTool, base: Vector3, direction: Vector3, radius: float) -> void:
	var head := base + direction * radius * 0.22
	_tube(surface, base, head, radius, radius, 10)
	_tube(surface, head, head + direction * radius * 0.43, radius * 0.71, radius * 0.65, 6)

func _motor_loop() -> AudioStreamWAV:
	const SAMPLES := MOTOR_RATE * MOTOR_LOOP_SECONDS
	var data := PackedByteArray()
	data.resize(SAMPLES * 2)
	for i in SAMPLES:
		var t := float(i) / MOTOR_RATE
		var motor := _armature(t)
		var chain := _chain_contacts(t)
		var sample := int(clampf(motor + chain, -1.0, 1.0) * 32767.0)
		data.encode_s16(i * 2, sample)
	var voice := AudioStreamWAV.new()
	voice.resource_name = "Windlass motor and chain"
	voice.format = AudioStreamWAV.FORMAT_16_BITS
	voice.mix_rate = MOTOR_RATE
	voice.data = data
	voice.loop_mode = AudioStreamWAV.LOOP_FORWARD
	voice.loop_end = SAMPLES
	return voice

func _armature(time: float) -> float:
	var phase := TAU * 119.0 * time + 0.24 * sin(TAU * 15.0 * time) + 0.19 * sin(TAU * 3.0 * time)
	var torque := 0.88 + 0.12 * cos(TAU * 2.0 * time)
	return torque * (0.25 * sin(phase) + 0.11 * sin(2.0 * phase) + 0.045 * sin(5.0 * phase))

func _chain_contacts(time: float) -> float:
	var link := fposmod(15.0 * time + 0.15 * sin(TAU * 3.0 * time) + 0.06 * cos(TAU * 7.0 * time), 1.0)
	var strike := smoothstep(0.0, 0.027, link) * exp(-12.0 * link)
	var steel := 0.23 * sin(TAU * 769.0 * time) + 0.12 * sin(TAU * 1411.0 * time) + 0.08 * sin(TAU * 2089.0 * time)
	return strike * steel * (0.84 + 0.16 * cos(TAU * 4.0 * time))
