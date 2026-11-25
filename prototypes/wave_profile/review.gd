extends RefCounted

const REFERENCE := "res://.godot/wave-profile-reference/prototypes/wave_profile/"
const OUTPUT := "res://.godot/wave-profile-comparison/"
const SETTLE := 20
const SAMPLES := 64
const ORDER := [false, true, true, false, true, false, false, true]

static func reference_material(bay: Node) -> ShaderMaterial:
	var path := REFERENCE + "profile_lip.gdshader"
	if not FileAccess.file_exists(path):
		push_error("Extract the 16a5da0 reference assets as described in the bay task.")
		return null
	var shader := Shader.new()
	shader.code = FileAccess.get_file_as_string(path)
	var mat: ShaderMaterial = bay.material_from_shader(shader)
	for binding in [["section_map", "section.res"], ["section_slopes", "section_slopes.res"]]:
		var texture := ResourceLoader.load(REFERENCE + binding[1], "Texture2D", ResourceLoader.CACHE_MODE_IGNORE)
		if texture == null:
			push_error("Could not read the archived profile " + binding[1])
			return null
		mat.set_shader_parameter(binding[0], texture)
	return mat

func time_bay(bay: Node) -> bool:
	var old := reference_material(bay)
	if old == null or DirAccess.make_dir_recursive_absolute(OUTPUT) != OK: return false
	var file := FileAccess.open(OUTPUT + "gpu.csv", FileAccess.WRITE)
	if file == null: return false
	file.store_line("viewport,block,variant,frame,gpu_ms")
	var current: ShaderMaterial = bay.profile
	var root_view: Viewport = bay.get_viewport()
	var valid := await time_target(bay, root_view, bay.strip, "bay", old, current, file)
	var view := isolated_view(bay)
	var draw: MultiMeshInstance3D = bay.strip.duplicate()
	draw.multimesh = bay.strip.multimesh.duplicate()
	view.add_child(draw)
	if valid: valid = await time_target(bay, view, draw, "strip", old, current, file)
	view.queue_free()
	file.close()
	return valid

func isolated_view(bay: Node) -> SubViewport:
	var view := SubViewport.new()
	view.size = bay.get_viewport().get_texture().get_size()
	view.msaa_3d = bay.get_viewport().msaa_3d
	view.own_world_3d = true
	view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	bay.add_child(view)
	var camera := Camera3D.new()
	camera.fov = bay.eye.fov
	camera.near = bay.eye.near
	view.add_child(camera)
	camera.global_transform = bay.eye.global_transform
	var env := Environment.new()
	env.background_mode = Environment.BG_COLOR
	camera.environment = env
	camera.make_current()
	for source: DirectionalLight3D in bay.find_children("*", "DirectionalLight3D", true, false):
		if not source.is_visible_in_tree(): continue
		var light := DirectionalLight3D.new()
		light.light_color = source.light_color
		light.light_energy = source.light_energy
		view.add_child(light)
		light.global_transform = source.global_transform
	return view

func time_target(bay: Node, view: Viewport, draw: MultiMeshInstance3D, label: String, old: ShaderMaterial, current: ShaderMaterial, file: FileAccess) -> bool:
	var rid := view.get_viewport_rid()
	RenderingServer.viewport_set_measure_render_time(rid, true)
	for block in ORDER.size():
		var revised: bool = ORDER[block]
		var mat := current if revised else old
		mat.set_shader_parameter("life", bay.FREEZE_PHASE)
		draw.multimesh.mesh = bay.profile_mesh if revised else bay.fine_mesh
		draw.material_override = mat
		for i in SETTLE: await RenderingServer.frame_post_draw
		var samples := PackedFloat64Array()
		for i in SAMPLES:
			await RenderingServer.frame_post_draw
			var ms := RenderingServer.viewport_get_measured_render_time_gpu(rid)
			if not is_finite(ms) or ms <= 0.0:
				push_error("Missing GPU timestamp for " + label)
				return false
			samples.append(ms)
		for i in SAMPLES:
			file.store_csv_line([label, str(block), "revised" if revised else "previous", str(i), "%.6f" % samples[i]])
		samples.sort()
		print(label, " block ", block, " revised=", revised, " P50=", samples[SAMPLES/2], "ms")
	RenderingServer.viewport_set_measure_render_time(rid, false)
	return true
