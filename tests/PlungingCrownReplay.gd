extends "res://tests/BeachBreakerPatrol.gd"

const FRAME_STRIDE := 2
const REPEAT_STRIDE := 12
const SETTLE_FRAMES := 3
const MIN_STORM_SHARE := 0.001
const MAX_BREEZE_SHARE := 0.0001
const QUIET_FRACTION := 0.08
const MAX_STEP_FRACTION := 0.35
const MIN_RAMP_SAMPLES := 4
const MIN_IMPACT_SHARE := 0.0003
enum Measurement { COMPARISON, LIFECYCLE, IMPACT }
var rollers: MultiMeshInstance3D
var production_mesh: ArrayMesh
var previous_mesh: ArrayMesh
var production_material: ShaderMaterial
var previous_material: ShaderMaterial
var shared_uniforms: Array[StringName] = []
var reference_sea_uniforms: Array[StringName] = []
var peak_difference := 0.0
var measurement := Measurement.COMPARISON
var coverage: Array[float] = []

func run() -> void:
	if not configure() or not select_view(): return
	if run_kind != Run.REPLAY or RenderingServer.get_rendering_device() == null:
		fail("Crown comparison requires --mode=replay and a Forward+ device.")
		return
	if not set_beach_view(): return
	rollers = station.get_node("Weather/Sea/CrestFronts/BeachRollers")
	production_mesh = rollers.multimesh.mesh
	production_material = rollers.material_override
	if not select_measurement() or not prepare_reference(): return
	await draw_frames(warmup_frames)
	if not await record_comparison(): return
	await release_replay()
	print("Frozen crown comparison: peak stable changed share %.3f%%" % (100.0 * peak_difference))
	if measurement == Measurement.IMPACT:
		if check_impact(): quit()
	elif replay_sea == ReplaySea.STORM and peak_difference < MIN_STORM_SHARE:
		fail("The camera missed the plunging crest.")
	elif replay_sea == ReplaySea.BREEZE and peak_difference > MAX_BREEZE_SHARE:
		fail("Ordinary beach waves changed in the frozen comparison.")
	elif measurement == Measurement.LIFECYCLE and not check_lifecycle():
		return
	else:
		quit()

func select_measurement() -> bool:
	for option in OS.get_cmdline_user_args():
		if not option.begins_with("--measure="): continue
		match option.trim_prefix("--measure="):
			"lifecycle": measurement = Measurement.LIFECYCLE
			"impact": measurement = Measurement.IMPACT
			_: return fail("Unknown crown measurement: " + option)
	if measurement != Measurement.COMPARISON and replay_sea != ReplaySea.STORM:
		return fail("Crown and impact isolation require storm seas.")
	return true

func release_replay() -> void:
	await release_beach_scene()
	previous_material = null
	production_material = null
	previous_mesh = null
	production_mesh = null
	await draw_frames(12)

func prepare_reference() -> bool:
	for option in OS.get_cmdline_user_args():
		if option.begins_with("--reference="):
			if measurement != Measurement.COMPARISON: return fail("Layer isolation uses the current breaker material.")
			return load_reference(option.trim_prefix("--reference="))
	previous_material = production_material
	previous_mesh = without_layer(production_mesh, RollerLayer.IMPACT)
	if measurement != Measurement.IMPACT: previous_mesh = without_layer(previous_mesh, RollerLayer.CROWN)
	return true

func load_reference(directory: String) -> bool:
	var path := directory.path_join("before.gdshader")
	var mesh_path := directory.path_join("before.res")
	if not FileAccess.file_exists(path): return fail("Missing prior beach shader at " + path)
	if not ResourceLoader.exists(mesh_path): return fail("Missing prior beach mesh at " + mesh_path)
	var shader := Shader.new()
	shader.code = FileAccess.get_file_as_string(path)
	previous_mesh = load(mesh_path) as ArrayMesh
	if shader.code.is_empty() or previous_mesh == null: return fail("Could not read the prior breaker resources.")
	previous_material = ShaderMaterial.new()
	previous_material.shader = shader
	previous_material.render_priority = production_material.render_priority
	var lip_inputs := uniform_names(production_material.shader)
	var sea_inputs := uniform_names(water.shader)
	for uniform in shader.get_shader_uniform_list():
		if lip_inputs.has(uniform.name): shared_uniforms.append(uniform.name)
		elif sea_inputs.has(uniform.name): reference_sea_uniforms.append(uniform.name)
	return true

func uniform_names(surface: Shader) -> Dictionary:
	var names := {}
	for item in surface.get_shader_uniform_list(): names[item.name] = true
	return names

func record_comparison() -> bool:
	var report := FileAccess.open(output.path_join("samples.csv"), FileAccess.WRITE)
	if report == null: return fail("Could not write the frozen-crown sample report.")
	report.store_line("frame,wave_clock,ribbon_segments")
	for frame in shot_frames:
		await RenderingServer.frame_post_draw
		if frame % FRAME_STRIDE != 0: continue
		if root.get_camera_3d() != eye or not eye.global_transform.is_equal_approx(beach_pose):
			return fail("The camera left the requested shore position.")
		var wave_time: float = water.get_shader_parameter("wave_clock")
		if not await frozen_pair(frame): return false
		if wave_time != water.get_shader_parameter("wave_clock"): return fail("The wave advanced within a pair.")
		report.store_csv_line([str(frame), str(wave_time), str(rollers.multimesh.visible_instance_count)])
	report.close()
	return true

func frozen_pair(frame: int) -> bool:
	var rate := Engine.time_scale
	paused = true
	Engine.time_scale = 0.0
	if uses_profile_lens(): eye.fov = PROFILE_FOV_DEG
	for uniform in shared_uniforms:
		previous_material.set_shader_parameter(uniform, production_material.get_shader_parameter(uniform))
	for uniform in reference_sea_uniforms:
		previous_material.set_shader_parameter(uniform, water.get_shader_parameter(uniform))
	var prefix := output.path_join("%04d-" % frame)
	var ok := await capture_variant(previous_mesh, previous_material, prefix + "before.png")
	if ok: ok = await capture_variant(production_mesh, production_material, prefix + "after.png")
	if ok and (measurement != Measurement.COMPARISON or frame % REPEAT_STRIDE == 0):
		ok = await capture_variant(previous_mesh, previous_material, prefix + "repeat.png")
		if ok: measure_difference(prefix)
	rollers.multimesh.mesh = production_mesh
	rollers.material_override = production_material
	Engine.time_scale = rate
	paused = false
	return ok

func capture_variant(mesh: ArrayMesh, material: ShaderMaterial, path: String) -> bool:
	rollers.multimesh.mesh = mesh
	rollers.material_override = material
	await draw_frames(SETTLE_FRAMES)
	if uses_profile_lens() and not is_equal_approx(eye.fov, PROFILE_FOV_DEG):
		return fail("The shore lens changed its field of view during a frozen pair.")
	return sdr.WritePng(root, path) == OK or fail("Could not capture " + path)

func measure_difference(prefix: String) -> void:
	var before := Image.load_from_file(prefix + "before.png")
	var after := Image.load_from_file(prefix + "after.png")
	var repeat := Image.load_from_file(prefix + "repeat.png")
	var share := changed_share(before, after, repeat)
	peak_difference = maxf(peak_difference, share)
	if measurement != Measurement.COMPARISON: coverage.append(share)

func check_impact() -> bool:
	if peak_difference < MIN_IMPACT_SHARE: return fail("No repeatable landing foam resolved in the shot.")
	var quiet := peak_difference * QUIET_FRACTION
	if coverage.front() > quiet or coverage.back() > quiet: return fail("Capture both sides of the landing.")
	var longest := 0
	var run_length := 0
	for share in coverage:
		run_length = run_length + 1 if share > quiet else 0
		longest = maxi(longest, run_length)
	print("Landing foam: %.3f%% of view at peak, %d consecutive 30 Hz samples above the quiet threshold." % [
			100.0 * peak_difference, longest])
	return longest >= MIN_RAMP_SAMPLES or fail("The landing did not persist across consecutive samples.")

func check_lifecycle() -> bool:
	var quiet := peak_difference * QUIET_FRACTION
	if coverage.size() < 2 * MIN_RAMP_SAMPLES + 1 or coverage[0] > quiet or coverage[-1] > quiet:
		return fail("The replay must include water before the crest forms and after it settles.")
	var peak := coverage.find(coverage.max())
	var rise := 0
	var fall := 0
	var max_step := 0.0
	for i in range(1, coverage.size()):
		max_step = maxf(max_step, absf(coverage[i] - coverage[i - 1]))
		if coverage[i] <= quiet or coverage[i] >= 0.9 * peak_difference: continue
		if i < peak: rise += 1
		else: fall += 1
	print("Crown lifecycle at 30 Hz: rise %d, fall %d samples, largest coverage step %.1f%% of peak." % [
			rise, fall, 100.0 * max_step / peak_difference])
	if mini(rise, fall) < MIN_RAMP_SAMPLES: return fail("The crest skipped its build-up or its collapse.")
	if max_step > MAX_STEP_FRACTION * peak_difference: return fail("The crest appeared or disappeared too abruptly.")
	return true
