extends Node3D

enum Variant { EXISTING, PROFILE }
const STATION := preload("res://world/watch_station.tscn")
const BED: Image = preload("res://world/weather/coastal_bed.res")
const PROFILE := preload("res://prototypes/wave_profile/profile_lip.gdshader")
const SECTION := preload("res://prototypes/wave_profile/section.res")
const SLOPES := preload("res://prototypes/wave_profile/section_slopes.res")
const SHORE := preload("res://prototypes/wave_profile/shore_guide.res")
const CAPTURE := preload("res://prototypes/wave_profile/capture.gd")
const REVIEW := preload("res://prototypes/wave_profile/review.gd")
const LIVE := preload("res://prototypes/wave_profile/live_replay.gd")
const ALONG_SUBDIVISIONS := 14
const BAY := Rect2(-21, 32, 23, 13)
const SHOREWARD := Vector2(0, -1)
const MIN_SHOREWARD := 0.25
const MIN_STRENGTH := 0.77
const MIN_HALF_LENGTH_M := 1.85
const MIN_BREAK_DEPTH_M := 0.35
const MAX_ROCK_FRACTION := 0.20
const SEED := 40352
const SQUALL := 1
const SUN_HOUR := 15.0
const SEARCH_FRAMES := 1800
const SURVEY_STRIDE := 3
const RETRY_WAVE_FRAMES := 20
const FREEZE_PHASE := 0.58
const CYCLE_SEC := 3.35
const CAMERA_ALONG_M := 6.8
const CAMERA_SHOREWARD_M := 2.20
const CAMERA_FREEBOARD_M := 1.02
const PROBE_GRID_SPAN_M := 0.8
const AUDIO_DRAIN_MS := 700
const PREVIEW_ORIGIN := Vector3(-15, 3, 34)
const SANDBAR := Vector3(-10, 0, 37)

@onready var eye: Camera3D = $Camera
@onready var caption: Label = $Mode
var station: Node3D
var sea: MeshInstance3D
var fronts: MultiMeshInstance3D
var strip: MultiMeshInstance3D
var baseline: ShaderMaterial
var profile: ShaderMaterial
var mode := Variant.PROFILE
var phase := FREEZE_PHASE
var animating := false
var last_tick := 0
var frozen_clock := 0.0
var fine_mesh: PlaneMesh
var profile_mesh: PlaneMesh

func _ready() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("Open the bay in Forward+ for the material comparison.")
		return
	process_mode = Node.PROCESS_MODE_ALWAYS
	seed(SEED)
	eye.look_at_from_position(PREVIEW_ORIGIN, SANDBAR)
	station = STATION.instantiate()
	station.process_mode = Node.PROCESS_MODE_PAUSABLE
	station.InitialWeather = SQUALL
	add_child(station)
	if station.Clock.SetHour(SUN_HOUR) != OK:
		fail("Cannot set the south bay observation time.")
		return
	sea = station.get_node("Weather/Sea")
	fronts = sea.get_node("CrestFronts")
	fine_mesh = fronts.multimesh.mesh
	profile_mesh = fine_mesh.duplicate()
	profile_mesh.subdivide_width = ALONG_SUBDIVISIONS
	await run_lab()

func run_lab() -> void:
	var args := OS.get_cmdline_user_args()
	if args.has("--wave-profile-live"):
		caption.hide()
		await LIVE.new().play(self)
		return
	if args.has("--wave-profile-motion"):
		caption.hide()
		var passed: bool = await LIVE.new().record(self)
		await release_bay()
		get_tree().quit(0 if passed else 1)
		return
	if not await find_visible_strip():
		fail("Found no visibly breaking incoming crest over the south bay sandbar.")
		return
	if args.has("--wave-profile-capture") or args.has("--wave-profile-timing"):
		caption.hide()
		var passed: bool
		if args.has("--wave-profile-timing"): passed = await REVIEW.new().time_bay(self)
		else: passed = await CAPTURE.new().record(self)
		await release_bay()
		get_tree().quit(0 if passed else 1)

func find_visible_strip() -> bool:
	var frame := 0
	while frame < SEARCH_FRAMES:
		await RenderingServer.frame_post_draw
		frame += 1
		if frame % SURVEY_STRIDE != 0:
			continue
		var index := incoming_breaker()
		if index < 0: continue
		freeze_strip(index)
		caption.hide()
		if await CAPTURE.new().visible_pair(self):
			caption.show()
			return true
		resume_search()
		for step in RETRY_WAVE_FRAMES: await RenderingServer.frame_post_draw
		frame += RETRY_WAVE_FRAMES
	return false

func incoming_breaker() -> int:
	var winner := -1
	var best := MIN_STRENGTH
	for i in fronts.multimesh.visible_instance_count:
		var tr := fronts.multimesh.get_instance_transform(i)
		var p := Vector2(tr.origin.x, tr.origin.z)
		var direction := Vector2(tr.basis.z.x, tr.basis.z.z).normalized()
		if not BAY.has_point(p) or direction.dot(SHOREWARD) < MIN_SHOREWARD: continue
		if tr.basis.x.length() < MIN_HALF_LENGTH_M: continue
		var strength := fronts.multimesh.get_instance_custom_data(i).r
		if strength > best and sandy_water_at(p):
			winner = i
			best = strength
	return winner

func resume_search() -> void:
	strip.hide()
	strip.queue_free()
	strip = null
	fronts.show()
	eye.look_at_from_position(PREVIEW_ORIGIN, SANDBAR)
	Engine.time_scale = 1.0
	get_tree().paused = false

func release_bay() -> void:
	animating = false
	Engine.time_scale = 1.0
	get_tree().paused = false
	for voice in station.find_children("*", "AudioStreamPlayer3D", true, false): voice.stop()
	for voice in station.find_children("*", "AudioStreamPlayer", true, false): voice.stop()
	station.queue_free()
	if is_instance_valid(strip): strip.queue_free()
	strip = null
	baseline = null
	profile = null
	await station.tree_exited
	# The audio server releases voices in real time; --fixed-fps advances the scene clock faster.
	var deadline := Time.get_ticks_msec() + AUDIO_DRAIN_MS
	while Time.get_ticks_msec() < deadline: await get_tree().process_frame

func sandy_water_at(point: Vector2) -> bool:
	var cell := Vector2i((point + Vector2(BED.get_size()) * 0.5).floor())
	return BED.get_pixelv(cell).g <= MAX_ROCK_FRACTION and sea.MeanDepthAt(point) >= MIN_BREAK_DEPTH_M

func freeze_strip(index: int) -> void:
	var tr := fronts.multimesh.get_instance_transform(index)
	var event := fronts.multimesh.get_instance_custom_data(index)
	baseline = fronts.material_override
	frozen_clock = baseline.get_shader_parameter("wave_clock")
	get_tree().paused = true
	Engine.time_scale = 0.0
	fronts.hide()
	strip = MultiMeshInstance3D.new()
	strip.multimesh = single_strip(tr, event)
	strip.layers = fronts.layers
	strip.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	strip.extra_cull_margin = fronts.extra_cull_margin
	add_child(strip)
	profile = make_profile_material()
	place_eye(tr)
	set_variant(Variant.PROFILE, FREEZE_PHASE)
	print("Testing south bay crest at ", tr.origin, " strength=", event.r, " half_length=", tr.basis.x.length(), " width=", tr.basis.z.length(), " wave_clock=", frozen_clock,
		" direction=", tr.basis.z.normalized(), " camera=", eye.global_position)

func single_strip(tr: Transform3D, event: Color) -> MultiMesh:
	var mesh := MultiMesh.new()
	mesh.transform_format = MultiMesh.TRANSFORM_3D
	mesh.use_custom_data = true
	mesh.mesh = fronts.multimesh.mesh
	mesh.instance_count = 1
	mesh.set_instance_transform(0, tr)
	mesh.set_instance_custom_data(0, event)
	return mesh

func make_profile_material() -> ShaderMaterial:
	var mat := material_from_shader(PROFILE)
	mat.set_shader_parameter("section_map", SECTION)
	mat.set_shader_parameter("section_slopes", SLOPES)
	mat.set_shader_parameter("shore_guide", SHORE)
	return mat

func material_from_shader(shader: Shader) -> ShaderMaterial:
	var mat := ShaderMaterial.new()
	mat.shader = shader
	mat.render_priority = baseline.render_priority
	var names := {}
	for uniform in shader.get_shader_uniform_list():
		names[uniform.name] = true
	for uniform in baseline.shader.get_shader_uniform_list():
		if names.has(uniform.name):
			var value: Variant = baseline.get_shader_parameter(uniform.name)
			if value != null: mat.set_shader_parameter(uniform.name, value)
	return mat

func place_eye(tr: Transform3D) -> void:
	var p := Vector2(tr.origin.x, tr.origin.z)
	var orbital: Vector3 = sea.get_node("FFTSea").SampleDisplacement(p, PROBE_GRID_SPAN_M)
	var chop: float = baseline.get_shader_parameter("orbital_steepness")
	var xz := p + chop * Vector2(orbital.x, orbital.z)
	var focus := Vector3(xz.x, sea.SampleHeight(xz) + 0.20 * tr.basis.z.length(), xz.y)
	var position_m := focus + CAMERA_ALONG_M * tr.basis.x.normalized() + CAMERA_SHOREWARD_M * tr.basis.z.normalized()
	position_m.y = maxf(focus.y + CAMERA_FREEBOARD_M, sea.SampleHeight(Vector2(position_m.x, position_m.z)) + 0.55)
	eye.look_at_from_position(position_m, focus)

func set_variant(variant: Variant, life: float) -> void:
	mode = variant
	phase = life
	strip.material_override = baseline if mode == Variant.EXISTING else profile
	strip.multimesh.mesh = fine_mesh if mode == Variant.EXISTING else profile_mesh
	profile.set_shader_parameter("life", life)
	caption.text = "%s    |    Tab  A/B     Space  cycle     ← / →  phase %.2f" % [
		"A   Existing lip" if mode == Variant.EXISTING else "B   Wave Profile", phase]

func _unhandled_key_input(event: InputEvent) -> void:
	if strip == null or event is not InputEventKey or not event.pressed or event.echo: return
	match event.keycode:
		KEY_TAB:
			set_variant(Variant.EXISTING if mode == Variant.PROFILE else Variant.PROFILE, phase)
		KEY_SPACE:
			animating = not animating
			last_tick = Time.get_ticks_msec()
		KEY_LEFT, KEY_RIGHT:
			animating = false
			set_variant(Variant.PROFILE, clampf(phase + (0.05 if event.keycode == KEY_RIGHT else -0.05), 0, 1))

func _process(_delta: float) -> void:
	if not animating: return
	var now := Time.get_ticks_msec()
	set_variant(mode, fposmod(phase + (now - last_tick) / (1000.0 * CYCLE_SEC), 1.0))
	last_tick = now

func fail(message: String) -> void:
	push_error(message)
	get_tree().quit(1)
