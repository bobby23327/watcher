extends SceneTree

const SIZE := Vector2i(64, 128)
const DIRECTORY := "res://prototypes/wave_profile/"
const SPAN := 1.10
const CREST_PHASE := 0.58
const REST_THICKNESS := 0.20
const TIP_THICKNESS := 0.025
# Cubic handles share tangent directions at the joins. The return stroke leaves air under the lip.
const SECTION := [
	Vector2(0, 0), Vector2(0.12, 0), Vector2(0.48, 0.60), Vector2(0.75, 0.62),
	Vector2(1.02, 0.64), Vector2(1.12, 0.48), Vector2(1.04, 0.34),
	Vector2(0.96, 0.20), Vector2(0.78, 0.39), Vector2(0.74, 0.27),
	Vector2(0.70, 0.15), Vector2(0.83, 0), Vector2(SPAN, 0)
]
const SEGMENTS := 4
const MESH_INTERVALS := 13
const MAX_DERIVATIVE_ERROR := 0.12

func _initialize() -> void:
	var shape := Image.create_empty(SIZE.x, SIZE.y, false, Image.FORMAT_RGBAH)
	var slopes := Image.create_empty(SIZE.x, SIZE.y, false, Image.FORMAT_RGH)
	for row in SIZE.y:
		var life := float(row) / (SIZE.y - 1)
		for col in SIZE.x:
			var u := float(col) / (SIZE.x - 1)
			var section := evaluate(u, life)
			var optics := whitewater_and_thickness(u, life)
			shape.set_pixel(col, row, Color(section.x, section.y, optics.x, optics.y))
			slopes.set_pixel(col, row, Color(section.z, section.w, 0, 1))
	if not validate_bake(shape, slopes):
		quit(1)
		return
	for pair in [[shape, "section.res"], [slopes, "section_slopes.res"]]:
		var error := ResourceSaver.save(ImageTexture.create_from_image(pair[0]), DIRECTORY + pair[1], ResourceSaver.FLAG_COMPRESS)
		if error != OK:
			push_error("Could not write %s (%s)" % [pair[1], error_string(error)])
			quit(error)
			return
	print("Baked 64 x 128 linear RGBAH section and RGH derivatives.")
	quit()

static func evaluate(u: float, life: float) -> Vector4:
	var segment := mini(floori(u * SEGMENTS), SEGMENTS - 1)
	var t := u * SEGMENTS - segment
	var i := 3 * segment
	var p: Vector2 = SECTION[i].bezier_interpolate(SECTION[i+1], SECTION[i+2], SECTION[i+3], t)
	var dp: Vector2 = SEGMENTS * SECTION[i].bezier_derivative(SECTION[i+1], SECTION[i+2], SECTION[i+3], t)
	var rise := smoothstep(0.0, 0.43, life) * (1.0 - smoothstep(0.70, 1.0, life))
	var curl := smoothstep(0.16, CREST_PHASE, life) * (1.0 - smoothstep(0.64, 0.94, life))
	return Vector4((p.x - SPAN * u) * curl, p.y * rise, (dp.x - SPAN) * curl, dp.y * rise)

static func whitewater_and_thickness(u: float, life: float) -> Vector2:
	var tip := smoothstep(0.22, 0.54, u) * (1.0 - smoothstep(0.76, 0.95, u))
	var crown := smoothstep(0.12, 0.32, u) * (1.0 - smoothstep(0.54, 0.83, u))
	var foam := crown * smoothstep(0.26, 0.62, life) * (1.0 - smoothstep(0.77, 1.0, life))
	var thin := tip * smoothstep(0.12, CREST_PHASE, life) * (1.0 - smoothstep(0.76, 1.0, life))
	return Vector2(foam, lerpf(REST_THICKNESS, TIP_THICKNESS, thin))

static func validate_bake(shape: Image, slopes: Image) -> bool:
	var row := roundi(CREST_PHASE * (SIZE.y - 1))
	var min_tangent := SPAN
	for col in range(1, SIZE.x - 1):
		var p := shape.get_pixel(col, row)
		var d := slopes.get_pixel(col, row)
		if not Vector4(p.r, p.g, d.r, d.g).is_finite() or p.a <= 0:
			push_error("Nonfinite section or invalid optical thickness")
			return false
		min_tangent = minf(min_tangent, SPAN + d.r)
	for y in SIZE.y:
		for x in [0, SIZE.x - 1]:
			var edge := shape.get_pixel(x, y)
			if absf(edge.r) + absf(edge.g) > 0.001:
				push_error("A profile root detached from the carrier wave")
				return false
	if min_tangent >= 0 or shape.get_pixel(SIZE.x / 2, 0) != shape.get_pixel(SIZE.x / 2, SIZE.y - 1):
		push_error("Missing overhang or discontinuous lifecycle")
		return false
	return check_stored_tangents(shape, slopes) and check_mesh_overhang(shape, row)

static func check_stored_tangents(shape: Image, slopes: Image) -> bool:
	for y in SIZE.y:
		for x in range(1, SIZE.x - 1):
			var left := shape.get_pixel(x - 1, y)
			var right := shape.get_pixel(x + 1, y)
			var slope := slopes.get_pixel(x, y)
			var measured := 0.5 * (SIZE.x - 1) * Vector2(right.r - left.r, right.g - left.g)
			if measured.distance_to(Vector2(slope.r, slope.g)) > MAX_DERIVATIVE_ERROR:
				push_error("Slope LUT disagrees with displacement at (%d, %d)" % [x, y])
				return false
	return true

static func check_mesh_overhang(shape: Image, row: int) -> bool:
	var previous_x := 0.0
	var minimum_step := SPAN
	for index in range(1, MESH_INTERVALS + 1):
		var u := float(index) / MESH_INTERVALS
		var texel := u * (SIZE.x - 1)
		var left := floori(texel)
		var dx := lerpf(shape.get_pixel(left, row).r, shape.get_pixel(mini(left + 1, SIZE.x - 1), row).r, texel - left)
		var x := SPAN * u + dx
		minimum_step = minf(minimum_step, x - previous_x)
		previous_x = x
	if minimum_step >= 0:
		push_error("The production mesh spacing misses the folded portion of the LUT")
		return false
	print("Full-strength crest row, minimum mesh step / instance width: ", minimum_step)
	return true
