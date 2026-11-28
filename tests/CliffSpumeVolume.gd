extends "res://tests/ShoreTallSpray.gd"

const SPUME_PANEL := 5
# The three births select the cleft, twin-shoulder and leaning volumes at the center rock texel.
const SPUME_BIRTHS := [3.0666667, 3.1, 3.0]

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		push_error("Cliff spray requires a Forward+ device.")
		quit(1)
		return
	var full := prepare_columns()
	if not await prepare_measurement():
		quit(1)
		return
	var ok := true
	for material: ShaderMaterial in [full, half_spray_material(full)]:
		spray.material_override = material
		material.set_shader_parameter("has_coastal_wind", false)
		material.set_shader_parameter("spray_wind_mps", Vector2.ZERO)
		var phases := await check_spume_phases()
		var motion := await check_crown_drift(material)
		var shores := await check_local_shore()
		ok = ok and phases and motion and shores
	if not ok: push_error("Cliff mist lost its impact threshold, ascending core, suspended crown, wind or frame interpolation.")
	quit(0 if ok else 1)

func check_spume_phases() -> bool:
	bind_strike(SPUME_BIRTHS[0], 0.90, STRONG_ENERGY)
	show_columns([SPUME_PANEL])
	var weak := shape(await surge_at(SPUME_BIRTHS[0] + 1.4))
	var ok := weak.area == 0
	for birth: float in SPUME_BIRTHS:
		bind_strike(birth, STRONG_DRIVE, STRONG_ENERGY)
		show_columns([SPUME_PANEL])
		var first := shape(await surge_at(birth))
		var rising := shape(await surge_at(birth + 0.65))
		var crest := shape(await surge_at(birth + 1.65))
		var suspended := shape(await surge_at(birth + 3.25))
		var end := shape(await surge_at(birth + 4.45))
		print("Cliff spray birth %.3f, areas %s, heights %s." % [birth,
			[first.area, rising.area, crest.area, suspended.area, end.area], [rising.height, crest.height, suspended.height]])
		ok = ok and first.area == 0 and end.area == 0 and crest.height > rising.height + 5
		ok = ok and crest.area > 100 and suspended.area > 12 and suspended.height > 8
	return ok

func crown_center(frame: Image) -> float:
	var pixels := luma(frame, FOCUS_REGION)
	var mass := 0
	var moment := 0
	for y in range(water_row - 12):
		for x in FOCUS_REGION.size.x:
			var i := y * FOCUS_REGION.size.x + x
			var density := maxi(absi(pixels[i] - bare[i]) - VISIBLE_CODES, 0)
			mass += density
			moment += x * density
	return float(moment) / maxi(1, mass)

func check_crown_drift(material: ShaderMaterial) -> bool:
	var birth: float = SPUME_BIRTHS[0]
	bind_strike(birth, STRONG_DRIVE, STRONG_ENERGY)
	show_columns([SPUME_PANEL])
	material.set_shader_parameter("spray_wind_mps", Vector2(0, 15))
	var left := crown_center(await surge_at(birth + 2.8))
	material.set_shader_parameter("spray_wind_mps", Vector2(0, -15))
	var right := crown_center(await capture())
	material.set_shader_parameter("spray_wind_mps", Vector2.ZERO)
	var earlier := luma(await surge_at(birth + 1.40), FOCUS_REGION)
	var between := luma(await surge_at(birth + 1.45), FOCUS_REGION)
	var later := luma(await surge_at(birth + 1.50), FOCUS_REGION)
	print("Cliff spray across opposite winds: %.1f → %.1f px." % [left, right])
	return absf(left - right) > 5.0 and between != earlier and between != later

func check_local_shore() -> bool:
	var birth: float = SPUME_BIRTHS[1]
	bind_strike(birth, STRONG_DRIVE, STRONG_ENERGY)
	show_columns([SPUME_PANEL])
	var wall := shape(await surge_at(birth + 1.7))
	# Hold the seed, clock and pressure. Only the approach and the small-rock survey flag differ.
	set_surge_history([Color(birth, 0, STRONG_ENERGY, STRONG_DRIVE)], [Color(0.83, 0.48, 0.9, 1.0)], [0])
	spray.multimesh.set_instance_transform(0, Transform3D(Basis(Vector3.UP, PI * 0.5), Vector3.ZERO))
	show_columns([SPUME_PANEL])
	var reef := shape(await surge_at(birth + 1.7))
	print("Same wave against a deep wall / glancing small reef: %d / %d airborne pixels high." % [wall.height, reef.height])
	return reef.area > 50 and wall.height > reef.height * 1.15
