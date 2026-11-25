extends RefCounted

const REVIEW := preload("res://prototypes/wave_profile/review.gd")
const OUTPUT := "res://.godot/wave-profile-comparison/motion/"
const SIM_HZ := 60
const MOVIE_HZ := 20
const WARMUP_S := 9
const DURATION_S := 7
const CAMERA_M := Vector3(-11.526, 6.80, 50.065)
const FOCUS_M := Vector3(-17.4, 4.59, 45.0)
const LIFE_SECONDS := Vector2(2.1, 3.8)
const SETTLE_DRAWS := 2
const CONTROL_STRIDE := 8
var visible_revised_peak := 0
var birth := {}
var next_expiry_check := 0.0
var previous_clock := 0.0
var current_fields := {}
var slots: Array[MultiMeshInstance3D] = []
var old_materials: Array[ShaderMaterial] = []
var shared_uniforms: Array[StringName] = []
var remainder: MultiMeshInstance3D
var surf: MultiMeshInstance3D
var old_template: ShaderMaterial
var new_template: ShaderMaterial

func play(bay: Node) -> void:
	bay.baseline = bay.fronts.material_override
	setup_water(bay)
	while bay.is_inside_tree():
		await RenderingServer.frame_pre_draw
		observe_births(bay)
		var clock: float = bay.sea.material_override.get_shader_parameter("wave_clock")
		prepare_fronts(bay, clock)

func record(bay: Node) -> bool:
	if DirAccess.make_dir_recursive_absolute(OUTPUT + "native") != OK: return false
	bay.baseline = bay.fronts.material_override
	old_template = REVIEW.reference_material(bay)
	if old_template == null: return false
	setup_water(bay)
	for frame in WARMUP_S * SIM_HZ:
		await RenderingServer.frame_post_draw
		observe_births(bay)
	var report := FileAccess.open(OUTPUT + "frames.csv", FileAccess.WRITE)
	if report == null: return false
	report.store_line("frame,clock,active")
	var passed := await film(bay, report)
	report.close()
	bay.get_tree().paused = false
	Engine.time_scale = 1.0
	for slot in slots: slot.queue_free()
	remainder.queue_free()
	surf.queue_free()
	return passed

func setup_water(bay: Node) -> void:
	new_template = bay.make_profile_material()
	new_template.set_shader_parameter("use_front_age", true)
	var inputs := {}
	for uniform in new_template.shader.get_shader_uniform_list(): inputs[uniform.name] = true
	if old_template != null:
		for uniform in old_template.shader.get_shader_uniform_list(): inputs[uniform.name] = true
	for uniform in bay.baseline.shader.get_shader_uniform_list():
		if inputs.has(uniform.name): shared_uniforms.append(uniform.name)
	remainder = band(bay, bay.fine_mesh, bay.baseline)
	surf = band(bay, bay.profile_mesh, new_template)
	bay.fronts.hide()
	bay.eye.look_at_from_position(CAMERA_M, FOCUS_M)

func film(bay: Node, report: FileAccess) -> bool:
	var active_frames := 0
	for frame in MOVIE_HZ * DURATION_S:
		for step in SIM_HZ / MOVIE_HZ:
			await RenderingServer.frame_post_draw
			observe_births(bay)
		bay.get_tree().paused = true
		Engine.time_scale = 0.0
		var clock: float = bay.sea.material_override.get_shader_parameter("wave_clock")
		var count := prepare_fronts(bay, clock)
		active_frames += int(count > 0)
		if not await take_pair(bay, frame, count): return false
		report.store_csv_line([str(frame), "%.6f" % clock, str(count)])
		bay.get_tree().paused = false
		Engine.time_scale = 1.0
	print("Recorded ", MOVIE_HZ * DURATION_S, " paired moving-water samples; active bay frames ", active_frames)
	print("Peak visible revised lip against the hidden control: ", visible_revised_peak, " pixels")
	return active_frames > MOVIE_HZ and visible_revised_peak >= bay.CAPTURE.MIN_VISIBLE_PIXELS

func observe_births(bay: Node) -> void:
	var mesh: MultiMesh = bay.fronts.multimesh
	var clock: float = bay.sea.material_override.get_shader_parameter("wave_clock")
	if clock < previous_clock:
		birth.clear()
		next_expiry_check = clock
	if clock >= next_expiry_check:
		for key in birth.keys():
			if clock - float(birth[key]) > LIFE_SECONDS.y: birth.erase(key)
		next_expiry_check = clock + LIFE_SECONDS.y
	for i in mesh.visible_instance_count:
		var key := mesh.get_instance_custom_data(i).b
		if not birth.has(key): birth[key] = clock
	previous_clock = clock

func band(bay: Node, mesh: Mesh, material: ShaderMaterial) -> MultiMeshInstance3D:
	var draw := MultiMeshInstance3D.new()
	draw.multimesh = bay.fronts.multimesh.duplicate()
	draw.multimesh.mesh = mesh
	draw.multimesh.visible_instance_count = 0
	draw.layers = bay.fronts.layers
	draw.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	draw.extra_cull_margin = bay.fronts.extra_cull_margin
	draw.material_override = material
	bay.add_child(draw)
	return draw

func prepare_fronts(bay: Node, clock: float) -> int:
	var mesh: MultiMesh = bay.fronts.multimesh
	var keep := 0
	var active := 0
	for i in mesh.visible_instance_count:
		var tr := mesh.get_instance_transform(i)
		var event := mesh.get_instance_custom_data(i)
		var p := Vector2(tr.origin.x, tr.origin.z)
		if bay.BAY.has_point(p) and bay.sandy_water_at(p) and tr.basis.z.normalized().z < -bay.MIN_SHOREWARD:
			var phase := clampf((clock - float(birth[event.b])) / lerpf(LIFE_SECONDS.x, LIFE_SECONDS.y, event.b), 0, 1)
			event.a = phase
			surf.multimesh.set_instance_transform(active, tr)
			surf.multimesh.set_instance_custom_data(active, event)
			if old_template != null:
				if active == slots.size(): add_slot(bay, tr, event)
				update_slot(active, tr, event, phase)
			active += 1
		else:
			remainder.multimesh.set_instance_transform(keep, tr)
			remainder.multimesh.set_instance_custom_data(keep, event)
			keep += 1
	remainder.multimesh.visible_instance_count = keep
	surf.multimesh.visible_instance_count = active
	if active > 0: update_shared_fields(bay.baseline)
	for i in range(active, slots.size()): slots[i].hide()
	return active

func add_slot(bay: Node, tr: Transform3D, event: Color) -> void:
	var slot := MultiMeshInstance3D.new()
	slot.multimesh = bay.single_strip(tr, event)
	slot.layers = bay.fronts.layers
	slot.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	slot.extra_cull_margin = bay.fronts.extra_cull_margin
	bay.add_child(slot)
	slots.append(slot)
	var old: ShaderMaterial = old_template.duplicate()
	for name in current_fields: old.set_shader_parameter(name, current_fields[name])
	old_materials.append(old)

func update_slot(i: int, tr: Transform3D, event: Color, phase: float) -> void:
	slots[i].multimesh.set_instance_transform(0, tr)
	slots[i].multimesh.set_instance_custom_data(0, event)
	old_materials[i].set_shader_parameter("life", phase)
	slots[i].material_override = old_materials[i]

func update_shared_fields(source: ShaderMaterial) -> void:
	for name in shared_uniforms:
		var value: Variant = source.get_shader_parameter(name)
		if value == null or (current_fields.has(name) and current_fields[name] == value): continue
		current_fields[name] = value
		new_template.set_shader_parameter(name, value)
		for mat in old_materials: mat.set_shader_parameter(name, value)

func read_variant(bay: Node, count: int, revised: bool) -> Image:
	for i in count:
		slots[i].visible = not revised
	surf.visible = revised
	for settle in SETTLE_DRAWS: await RenderingServer.frame_post_draw
	var image: Image = bay.get_viewport().get_texture().get_image()
	image.convert(Image.FORMAT_RGB8)
	return image

func save_game_lip(bay: Node, frame: int) -> bool:
	for slot in slots: slot.hide()
	surf.hide()
	remainder.hide()
	bay.fronts.show()
	for settle in SETTLE_DRAWS: await RenderingServer.frame_post_draw
	var image: Image = bay.get_viewport().get_texture().get_image()
	bay.fronts.hide()
	surf.show()
	remainder.show()
	image.convert(Image.FORMAT_RGB8)
	return image.save_png(OUTPUT + "native/%04d.png" % frame) == OK

func take_pair(bay: Node, frame: int, count: int) -> bool:
	var a := await read_variant(bay, count, false)
	var b := await read_variant(bay, count, true)
	if count > 0 and frame % CONTROL_STRIDE == 0:
		surf.hide()
		for i in SETTLE_DRAWS: await RenderingServer.frame_post_draw
		var hidden: Image = bay.get_viewport().get_texture().get_image()
		hidden.convert(Image.FORMAT_RGB8)
		visible_revised_peak = maxi(visible_revised_peak, bay.CAPTURE.new().changed_pixels(hidden, b))
		surf.show()
	if frame == MOVIE_HZ * DURATION_S / 2:
		var repeat := await read_variant(bay, count, false)
		if bay.CAPTURE.new().changed_pixels(a, repeat) > 0:
			push_error("Simulation changed between paired readbacks")
			return false
	if not await save_game_lip(bay, frame): return false
	var pair := Image.create_empty(a.get_width() * 2, a.get_height(), false, Image.FORMAT_RGB8)
	pair.blit_rect(a, Rect2i(Vector2i.ZERO, a.get_size()), Vector2i.ZERO)
	pair.blit_rect(b, Rect2i(Vector2i.ZERO, b.get_size()), Vector2i(a.get_width(), 0))
	return pair.save_png(OUTPUT + "%04d.png" % frame) == OK
