extends "res://tests/ShoreTallSpray.gd"

const RELEASE_AGE_S := 2.1
const DIM_EDGE := 8
const LIT_EDGE := 40
const PANEL_BIRTHS := [3.1667, 3.0667]

func run() -> void:
	var full := prepare_columns()
	field.size = Vector2i(560, 500)
	eye.set_orthogonal(15.0, 0.05, 100.0)
	var aim := Vector3(0, 4.5, 0)
	eye.look_at_from_position(aim + Vector3(24, 1, 0), aim)
	full.set_shader_parameter("u_TideLevel", 0.0)
	full.set_shader_parameter("fft_sea_gains", Vector2.RIGHT)
	full.set_shader_parameter("fft_sea_field", uniform_sea_height(-1.6))
	spray.hide()
	var empty := await capture()
	spray.show()
	for material: ShaderMaterial in [full, half_spray_material(full)]:
		spray.material_override = material
		for birth: float in PANEL_BIRTHS:
			if not await check_tail(birth, empty):
				push_error("Falling spray lost its soft underside, formed a level band, or changed abruptly.")
				quit(1)
				return
	quit()

func check_tail(birth: float, empty: Image) -> bool:
	bind_strike(birth, STRONG_DRIVE, STRONG_ENERGY)
	show_columns([TALL_PANEL])
	var clock := birth + RELEASE_AGE_S
	var frame := await surge_at(clock)
	var edge := lower_contour(frame, empty)
	var next := await surge_at(clock + 1.0 / 60.0)
	var change := 0.0
	var visible_light := 0.0
	for y in field.size.y:
		for x in field.size.x:
			var intensity := frame.get_pixel(x, y).get_luminance()
			change += absf(next.get_pixel(x, y).get_luminance() - intensity)
			visible_light += absf(intensity - empty.get_pixel(x, y).get_luminance())
	var fraction := change / maxf(1.0, visible_light)
	print("Released spray %.4f: %d lit columns, %.1f px median feather, %.1f%% in a five-row band, %.1f%% frame change."
			% [birth, roundi(edge.x), edge.y, 100 * edge.z, 100 * fraction])
	return edge.x >= 45 and edge.y >= 6.0 and edge.z < 0.40 and fraction < 0.25

func lower_contour(frame: Image, empty: Image) -> Vector3:
	var widths := PackedInt32Array()
	var rows := PackedInt32Array()
	rows.resize(frame.get_height())
	for x in frame.get_width():
		var dim := -1
		var lit := -1
		var peak := 0.0
		for y in frame.get_height():
			var diff := frame.get_pixel(x, y) - empty.get_pixel(x, y)
			var contrast := 255.0 * maxf(absf(diff.r), maxf(absf(diff.g), absf(diff.b)))
			peak = maxf(peak, contrast)
			if contrast >= DIM_EDGE: dim = y
			if contrast >= LIT_EDGE: lit = y
		if peak > 48.0:
			widths.append(dim - lit)
			rows[lit] += 1
	if widths.is_empty(): return Vector3.ZERO
	widths.sort()
	var band := 0
	var largest := 0
	for i in rows.size():
		band += rows[i]
		if i >= 5: band -= rows[i - 5]
		largest = maxi(largest, band)
	return Vector3(widths.size(), widths[widths.size() / 2], float(largest) / widths.size())
