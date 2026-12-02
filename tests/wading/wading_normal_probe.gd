extends RefCounted

const NORMAL_INCLUDE := '#include "res://world/weather/wading/ripple_normal.gdshaderinc"'
const FRAGMENT := """
void fragment() {
	HillMeshTangents frame = hill_mesh_tangents(water_position.xz, hill_face.yz, hill_projection,
			mesh_slopes, mesh_inverse_map, mesh_short, mesh_crests.z);
	vec3 face = normalize(vec3(-frame.slopes.z, 1.0, -frame.slopes.w));
	%s
	ALBEDO = vec3(0.0);
	EMISSION = vec3(0.5) + 0.5 * face;
	ALPHA = 1.0;
}
"""
const APPLY := "face = wading_face(face, water_position.xz, FRONT_FACING);"
const PHASE_FRAMES := 8
const AMPLIFIED_DRAWS := 8
var draws_per_view := 1
var views: Array[SubViewport] = []
var meshes: Array[MultiMeshInstance3D] = []
var materials: Array[ShaderMaterial] = []

func setup(lab: Node, root: Window, trace: RefCounted) -> bool:
	var sea: MultiMeshInstance3D = lab.get_node("Station/Weather/Sea")
	var eye: Camera3D = lab.get_node("Camera")
	var source: ShaderMaterial = sea.material_override
	if source.get_shader_parameter("wading_window").z <= 0: return false
	if "--repeat-normal" in OS.get_cmdline_user_args(): draws_per_view = AMPLIFIED_DRAWS
	lab.process_mode = Node.PROCESS_MODE_DISABLED
	for active: bool in [false, true]:
		var material := make_material(source, active)
		if material == null: return false
		materials.append(material)
	for label: String in ["left", "right"]:
		create_view(root, eye, sea, trace, label)
	return true

func make_material(source: ShaderMaterial, active: bool) -> ShaderMaterial:
	var code := source.shader.code
	var end_vertex := code.find("\n}", code.find("void vertex() {"))
	if end_vertex < 0: return null
	var shader := Shader.new()
	var vertex := code.left(end_vertex + 2)
	if draws_per_view > 1: vertex = vertex.replace("depth_draw_always", "depth_draw_never, depth_test_disabled")
	shader.code = vertex + "\n" + NORMAL_INCLUDE + "\n" + FRAGMENT % (APPLY if active else "")
	var material := ShaderMaterial.new()
	material.shader = shader
	var uniforms := shader.get_shader_uniform_list()
	if uniforms.is_empty(): return null
	for info in uniforms:
		if info.type != TYPE_NIL:
			material.set_shader_parameter(info.name, source.get_shader_parameter(info.name))
	return material

func create_view(root: Window, eye: Camera3D, sea: MultiMeshInstance3D, trace: RefCounted, label: String) -> void:
	var view := SubViewport.new()
	view.size = root.size
	view.msaa_3d = root.msaa_3d
	view.own_world_3d = true
	view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(view)
	for i in draws_per_view: add_ocean(view, sea)
	var camera := Camera3D.new()
	camera.fov = eye.fov
	camera.near = eye.near
	camera.far = eye.far
	view.add_child(camera)
	camera.global_transform = eye.global_transform
	trace.attach(camera, label)
	views.append(view)

func add_ocean(view: SubViewport, sea: MultiMeshInstance3D) -> void:
	var mesh := MultiMeshInstance3D.new()
	mesh.multimesh = sea.multimesh
	mesh.custom_aabb = sea.custom_aabb
	mesh.material_override = materials[0]
	mesh.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	view.add_child(mesh)
	mesh.global_transform = sea.global_transform
	meshes.append(mesh)

func select(token: int) -> int:
	# Both orders see the same frozen waves. The third phase measures identical draws.
	var phase := floori(float(token) / PHASE_FRAMES) % 3
	for i in draws_per_view:
		meshes[i].material_override = materials[1 if phase == 0 else 0]
		meshes[draws_per_view + i].material_override = materials[1 if phase == 1 else 0]
	return phase

func different_pixels() -> int:
	var left := views[0].get_texture().get_image()
	var right := views[1].get_texture().get_image()
	var changed := 0
	for y in range(0, left.get_height(), 4):
		for x in range(0, left.get_width(), 4):
			if left.get_pixel(x, y) != right.get_pixel(x, y): changed += 1
	return changed

func release() -> void:
	for view in views: view.queue_free()
