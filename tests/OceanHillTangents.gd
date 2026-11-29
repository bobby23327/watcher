extends SceneTree

const PROBE := preload("res://tests/ocean_hill_tangents.gdshader")
const MESH_PROBE := preload("res://tests/ocean_hill_mesh_tangents.gdshader")
const SIDE := 20
const MESH_SIDE := 128
const MAX_TANGENT_ERROR := 0.002
const OUTPUT_MARKER := 0.03125

func _initialize() -> void:
	_check.call_deferred()

func _check() -> void:
	if not RenderingServer.get_rendering_device() or PROBE.get_shader_uniform_list().is_empty():
		push_error("The projected hill tangents require a compiled shader and Forward+.")
		quit(1)
		return
	var maximum := await _point_errors()
	var mesh_ok := await _check_mesh()
	print("Projected wave tangent errors (east, south, horizontal determinant) ", maximum)
	quit(0 if maximum.is_finite() and maximum[maximum.max_axis_index()] < MAX_TANGENT_ERROR and mesh_ok else 1)

func _point_errors() -> Vector3:
	var field := SubViewport.new()
	field.size = Vector2i(SIDE, SIDE)
	field.disable_3d = true
	field.use_hdr_2d = true
	field.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	var pass_material := ShaderMaterial.new()
	pass_material.shader = PROBE
	var canvas := ColorRect.new()
	canvas.size = Vector2(field.size)
	canvas.material = pass_material
	field.add_child(canvas)
	root.add_child(field)
	for i in 3:
		await RenderingServer.frame_post_draw
	var maximum := _measure(field.get_texture().get_image())
	field.queue_free()
	await field.tree_exited
	return maximum

func _check_mesh() -> bool:
	var field := SubViewport.new()
	field.size = Vector2i(MESH_SIDE, MESH_SIDE)
	field.disable_3d = true
	field.use_hdr_2d = true
	field.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	var pass_material := ShaderMaterial.new()
	pass_material.shader = MESH_PROBE
	var mesh := PlaneMesh.new()
	mesh.orientation = PlaneMesh.FACE_Z
	mesh.size = Vector2(field.size)
	mesh.subdivide_width = MESH_SIDE - 2
	mesh.subdivide_depth = MESH_SIDE - 2
	var surface := MeshInstance2D.new()
	surface.mesh = mesh
	surface.material = pass_material
	surface.position = Vector2(field.size) / 2.0
	field.add_child(surface)
	root.add_child(field)
	var corrected := await _mesh_errors(field, pass_material, 1)
	var planar := await _mesh_errors(field, pass_material, 0)
	var previous := await _mesh_errors(field, pass_material, 2)
	var difference := await _mesh_errors(field, pass_material, 3)
	field.queue_free()
	await field.tree_exited
	print("Rasterized 0.22 m errors (slopes, inverse map, compression) curved ", corrected,
			" / planar ", planar, " / three reads ", previous, " / changed ", difference)
	return corrected.is_finite() and difference.is_finite() and planar.z > 5.0 * corrected.z and difference[difference.max_axis_index()] < MAX_TANGENT_ERROR

func _mesh_errors(field: SubViewport, pass_material: ShaderMaterial, mode: int) -> Vector3:
	pass_material.set_shader_parameter(&"curvature_mode", mode)
	var maximum := Vector3.ZERO
	for center: Vector2 in [Vector2(-17, -8), Vector2(15, 11), Vector2(31, -21)]:
		pass_material.set_shader_parameter(&"patch", center)
		for i in 2:
			await RenderingServer.frame_post_draw
		maximum = maximum.max(_measure(field.get_texture().get_image()))
	return maximum

func _measure(pixels: Image) -> Vector3:
	var result := Vector3.ZERO
	for y in pixels.get_height():
		for x in pixels.get_width():
			var sample := pixels.get_pixel(x, y)
			if not is_finite(sample.r + sample.g + sample.b) or sample.b < OUTPUT_MARKER or sample.a < 0.99:
				return Vector3(INF, INF, INF)
			result = result.max(Vector3(sample.r, sample.g, sample.b - OUTPUT_MARKER))
	return result
