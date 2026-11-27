extends SceneTree

const SIDE := 256
const FIELD_M := 0.36
const MAX_FLAKE_M := 0.21
const SPUME := preload("res://world/weather/spindrift.tscn")

var field := SubViewport.new()
var camera := Camera3D.new()
var sample_mesh := MultiMesh.new()


func _initialize() -> void:
	run.call_deferred()


func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("Spume coverage requires Forward+.")
		return
	setup()
	var passes := true
	var total := 0.0
	for i in 6:
		var spin := (i + 0.5) / 6.0
		var flake := await capture(spin, false, false, 3.0)
		var metrics := coverage(flake)
		total += metrics.x
		passes = passes and metrics.x > 10 and metrics.y > 0.14 and metrics.y < 0.84 and metrics.z < MAX_FLAKE_M
		save_capture(flake, "airborne-%d" % i)
	var airborne := coverage(await capture(0.75, false, false, 0.27))
	var attached := coverage(await capture(0.75, false, true, 0.27))
	var kelp := coverage(await capture(0.75, true, false, 0.27))
	print("Spume six-flake coverage sum %.1f, near flight/caught/kelp opacity peaks %.3f/%.3f/%.3f." % [total, airborne.y, attached.y, kelp.y])
	if not passes or airborne.y > 0.01 or attached.y <= 0.1 or kelp.y < 0.98:
		fail("Spume requires six translucent, sub-21 cm fragments, soft approach and visible stuck foam and kelp.")
		return
	quit()


func setup() -> void:
	field.size = Vector2i(SIDE, SIDE)
	field.world_3d = World3D.new()
	field.transparent_bg = true
	field.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(field)
	field.add_child(camera)
	camera.set_orthogonal(FIELD_M, 0.03, 10.0)
	camera.make_current()
	var sun := DirectionalLight3D.new()
	field.add_child(sun)
	var original := SPUME.instantiate()
	var spume := original.get_node("Spume") as GPUParticles3D
	sample_mesh.transform_format = MultiMesh.TRANSFORM_3D
	sample_mesh.use_custom_data = true
	sample_mesh.use_colors = true
	sample_mesh.mesh = spume.draw_pass_1
	sample_mesh.instance_count = 1
	sample_mesh.set_instance_transform(0, Transform3D.IDENTITY)
	sample_mesh.set_instance_color(0, Color(0.3, 0.85, 0, 1))
	var flake := MultiMeshInstance3D.new()
	flake.multimesh = sample_mesh
	field.add_child(flake)
	original.free()


func capture(spin: float, kelp: bool, caught: bool, distance_m: float) -> Image:
	camera.position = Vector3(0, 0, distance_m)
	sample_mesh.set_instance_custom_data(0, Color(spin, 0.4 if caught else 0.0, 0.5, 1.0 if kelp else 0.0))
	for frame in 3: await RenderingServer.frame_post_draw
	return field.get_texture().get_image()


func coverage(frame: Image) -> Vector3:
	var mass := 0.0
	var peak := 0.0
	var bounds := Rect2i()
	for y in SIDE:
		for x in SIDE:
			var a := frame.get_pixel(x, y).a
			if a < 0.025: continue
			mass += a
			peak = maxf(peak, a)
			var pixel := Rect2i(x, y, 1, 1)
			bounds = pixel if not bounds.has_area() else bounds.merge(pixel)
	return Vector3(mass, peak, float(maxi(bounds.size.x, bounds.size.y)) * FIELD_M / SIDE)


func save_capture(image: Image, label: String) -> void:
	if not OS.get_cmdline_user_args().has("--capture"): return
	var out := "res://.godot/spume-fragments"
	assert(DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(out)) == OK)
	assert(image.save_png(out.path_join(label + ".png")) == OK)


func fail(reason: String) -> void:
	push_error(reason)
	quit(1)
