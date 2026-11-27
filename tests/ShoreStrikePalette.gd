extends "res://tests/ShoreVolumeRender.gd"

const PALETTE_BIRTHS_S := [2.0, 15.0, 13.0]
const STRONG_ENERGY := 0.84
const STRONG_DRIVE_M := 3.25
const WEAK_ENERGY := 0.12
const WEAK_DRIVE_M := 0.28
const SAMPLE_STEP_S := 0.10
const LAST_SAMPLE := 29
const COLUMN_LANE := 0
const FOCUS := Vector3(0.0, 2.60, 0.0)
const CAPTURE_FOLDER := "res://.godot/shore-strike-palette"


class StrikeTrace:
	var peak_extent := Vector2.ZERO
	var peak_age := 0.0
	var peak_signal := 0.0
	var last_visible_s := 0.0


func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		push_error("The strike palette requires Forward+ GPU readback.")
		quit(1)
		return
	set_up_field()
	set_up_spray()
	field.size = Vector2i(256, 256)
	eye.set_orthogonal(6.5, 0.05, 30.0)
	eye.look_at_from_position(FOCUS + Vector3.BACK * 7.5, FOCUS)
	eye.environment.background_color = Color(0.09, 0.15, 0.18)
	sun.look_at_from_position(FOCUS + Vector3(-3, 5, 3), FOCUS)
	plate.hide()
	spray.hide()
	var bare := await capture()
	spray.show()
	var full := spray.material_override as ShaderMaterial
	set_surge_environment(full)
	var passed := true
	for material: ShaderMaterial in [full, half_spray_material(full)]:
		spray.material_override = material
		var result := await check_palette(bare)
		passed = passed and result
	if not passed: push_error("The recorded splashes lost their scale, silhouette, duration or near-field detail.")
	quit(0 if passed else 1)


func check_palette(bare: Image) -> bool:
	var weak := await trace_column(PALETTE_BIRTHS_S[0], WEAK_ENERGY, WEAK_DRIVE_M, bare)
	var strong: Array[StrikeTrace] = []
	for birth: float in PALETTE_BIRTHS_S:
		strong.append(await trace_column(birth, STRONG_ENERGY, STRONG_DRIVE_M, bare))
	var shortest := INF
	var longest := 0.0
	var slimmest := 0.0
	var widest := INF
	for strike in strong:
		var slenderness := strike.peak_extent.y / maxf(0.01, strike.peak_extent.x)
		shortest = minf(shortest, strike.last_visible_s)
		longest = maxf(longest, strike.last_visible_s)
		slimmest = maxf(slimmest, slenderness)
		widest = minf(widest, slenderness)
	var detail := await near_filament_contrast(bare, strong.back().peak_age + PALETTE_BIRTHS_S.back())
	print("Column palette: height/width %.2f..%.2f, strong durations %.2f..%.2fs, close filament contrast %.4f." %
			[widest, slimmest, shortest, longest, detail])
	return weak.peak_extent.y > 0.10 and weak.peak_extent.y < 1.20 and weak.peak_extent.x < 1.50 \
			and weak.last_visible_s < 1.0 and shortest > weak.last_visible_s + 0.40 \
			and stronger_footprints(weak, strong) and widest < 0.90 and slimmest > 1.25 and longest - shortest >= 0.25 and detail > 0.008


func stronger_footprints(weak: StrikeTrace, strong: Array[StrikeTrace]) -> bool:
	# A low fan spends its water laterally. Compare the integrated visible signal for every strong form.
	var minimum_signal_gain := INF
	var heights: Array[float] = []
	for strike in strong:
		minimum_signal_gain = minf(minimum_signal_gain, strike.peak_signal / maxf(weak.peak_signal, 0.001))
		heights.append(strike.peak_extent.y)
	print("Weak strike peak signal %.2f, minimum strong / weak %.2fx, strong heights %.2f..%.2fm." %
			[weak.peak_signal, minimum_signal_gain, heights.min(), heights.max()])
	return minimum_signal_gain >= 3.0 and heights.min() > weak.peak_extent.y and heights.max() >= 2.0 * weak.peak_extent.y


func trace_column(birth: float, energy: float, drive: float, bare: Image) -> StrikeTrace:
	# Only the birth field changes between strong strikes. The incoming wave direction, light and camera stay fixed.
	set_surge_history([Color(birth, 0.0, energy, drive)], [DEEP_HEAD_ON], [COLUMN_LANE])
	var result := StrikeTrace.new()
	for sample in range(1, LAST_SAMPLE + 1):
		var age := sample * SAMPLE_STEP_S
		var frame := await surge_at(birth + age)
		var measured := measure_surge(frame, bare)
		if measured.bounds.size.x < 3 or measured.bounds.size.y < 3: continue
		result.last_visible_s = age
		result.peak_signal = maxf(result.peak_signal, measured.mass)
		if measured.extent_m.y > result.peak_extent.y:
			result.peak_extent = measured.extent_m
			result.peak_age = age
	var pass_name := (spray.material_override as ShaderMaterial).shader.resource_path.get_file().get_basename()
	var label := "%s-%.2f-%.0f" % [pass_name, energy, birth]
	print("%s: highest visible plume %s m at %.2fs, last visible at %.2fs." %
			[label, result.peak_extent, result.peak_age, result.last_visible_s])
	if OS.get_cmdline_user_args().has("--capture-palette"):
		save_frame(await surge_at(birth + result.peak_age), label, CAPTURE_FOLDER, "--capture-palette")
	return result


func near_filament_contrast(bare: Image, clock: float) -> float:
	var material := spray.material_override as ShaderMaterial
	var detailed := await surge_at(clock)
	material.set_shader_parameter(FILAMENT_SHADER_INPUT, false)
	var smooth_sheet := await capture()
	material.set_shader_parameter(FILAMENT_SHADER_INPUT, true)
	var high_frequency := 0.0
	var visible_energy := 0.0
	for y in range(1, detailed.get_height() - 1):
		for x in range(1, detailed.get_width() - 1):
			var center := smooth_sheet.get_pixel(x, y).get_luminance() - bare.get_pixel(x, y).get_luminance()
			if absf(center) < SURGE_SIGNAL: continue
			# Neighbor differences of the detail residual reject a broad change in brightness.
			var delta := detailed.get_pixel(x, y).get_luminance() - smooth_sheet.get_pixel(x, y).get_luminance()
			var dx := detailed.get_pixel(x + 1, y).get_luminance() - smooth_sheet.get_pixel(x + 1, y).get_luminance()
			var dy := detailed.get_pixel(x, y + 1).get_luminance() - smooth_sheet.get_pixel(x, y + 1).get_luminance()
			high_frequency += absf(delta - dx) + absf(delta - dy)
			visible_energy += 2.0 * absf(center)
	return high_frequency / maxf(visible_energy, 1.0)
