extends SceneTree

const SHORE := preload("res://prototypes/wave_profile/bake_shore.gd")
const SIZE := Vector2i(64, 128)
const DIRECTORY := "res://world/weather/"
const SPAN := 1.10
const CREST_PHASE := 0.56
const DERIVATIVE_RANGE := 4.0
const REST_THICKNESS := 0.20
const TIP_THICKNESS := 0.018
const SEGMENTS := 4
const MESH_INTERVALS := 13
const MAX_DERIVATIVE_ERROR := 0.16
# The leading end is free until impact. The underlying sea already supplies the foot of the wave.
const SECTION := [
	Vector2(0, 0), Vector2(0.13, 0), Vector2(0.40, 0.085), Vector2(0.52, 0.17),
	Vector2(0.64, 0.255), Vector2(0.81, 0.605), Vector2(0.87, 0.62),
	Vector2(0.93, 0.635), Vector2(1.18, 0.56), Vector2(1.20, 0.335),
	Vector2(1.22, 0.11), Vector2(1.10, 0.055), Vector2(1.015, 0.070)
]

func _initialize() -> void:
	var positions := Image.create_empty(SIZE.x, SIZE.y, false, Image.FORMAT_RGH)
	var shading := Image.create_empty(SIZE.x, SIZE.y, false, Image.FORMAT_RGBA8)
	for row in SIZE.y:
		var life := float(row) / (SIZE.y - 1)
		for col in SIZE.x:
			var u := float(col) / (SIZE.x - 1)
			var section := evaluate(u, life)
			var optics := whitewater_and_thickness(u, life)
			if not section.is_finite() or maxf(absf(section.z), absf(section.w)) >= DERIVATIVE_RANGE:
				push_error("Nonfinite section or derivative outside the encoded range.")
				quit(1)
				return
			positions.set_pixel(col, row, Color(section.x, section.y, 0, 1))
			shading.set_pixel(col, row, Color(0.5 + section.z / (2 * DERIVATIVE_RANGE),
				0.5 + section.w / (2 * DERIVATIVE_RANGE), optics.x, optics.y / REST_THICKNESS))
	if not validate_bake(positions, shading):
		quit(1)
		return
	var error := save_bake(positions, shading)
	if error != OK: push_error("Could not bake the south bay profile: " + error_string(error))
	quit(0 if error == OK else 1)

static func save_bake(positions: Image, shading: Image) -> Error:
	for pair in [[positions, "breaker_section.res"], [shading, "breaker_section_slopes.res"]]:
		var error := ResourceSaver.save(ImageTexture.create_from_image(pair[0]), DIRECTORY + pair[1], ResourceSaver.FLAG_COMPRESS)
		if error != OK: return error
	return SHORE.bake()

static func evaluate(u: float, life: float) -> Vector4:
	var i := mini(floori(u * SEGMENTS), SEGMENTS - 1) * 3
	var t := u * SEGMENTS - float(i) / 3.0
	var p: Vector2 = SECTION[i].bezier_interpolate(SECTION[i+1], SECTION[i+2], SECTION[i+3], t)
	var dp: Vector2 = SEGMENTS * SECTION[i].bezier_derivative(SECTION[i+1], SECTION[i+2], SECTION[i+3], t)
	var rise := smoothstep(0.0, 0.45, life) * (1.0 - smoothstep(0.64, 0.93, life))
	var pitch := smoothstep(0.13, CREST_PHASE, life) * (1.0 - smoothstep(0.67, 1.0, life))
	var fall := smoothstep(0.50, 0.74, life) * (1.0 - smoothstep(0.83, 1.0, life))
	var runout := smoothstep(0.58, 0.84, life) * (1.0 - smoothstep(0.86, 1.0, life))
	var toe := u * u * u
	var dtoe := 3.0 * u * u
	# Once the lip spills, the leading toe returns to the receiving water as well as the trailing root.
	var roller := 0.06 * u * (1.0 - u) + 0.14 * pow(sin(PI * u), 2)
	var droller := 0.06 * (1.0 - 2.0 * u) + 0.14 * PI * sin(TAU * u)
	return Vector4((p.x - SPAN * u) * pitch + runout * 0.32 * toe,
		p.y * rise - fall * 0.32 * toe + runout * roller,
		(dp.x - SPAN) * pitch + runout * 0.32 * dtoe,
		dp.y * rise - fall * 0.32 * dtoe + runout * droller)

static func whitewater_and_thickness(u: float, life: float) -> Vector2:
	var impact := smoothstep(0.45, 0.74, life)
	var center := lerpf(0.69, 0.90, impact)
	var ribbon := 1.0 - smoothstep(0.035, lerpf(0.18, 0.46, impact), absf(u - center))
	var foam := ribbon * smoothstep(0.18, 0.58, life) * (1.0 - smoothstep(0.79, 1.0, life))
	var thin := smoothstep(0.22, 0.86, u) * smoothstep(0.12, 0.46, life) * (1.0 - smoothstep(0.66, 0.89, life))
	return Vector2(foam, lerpf(REST_THICKNESS, TIP_THICKNESS, thin))

static func validate_bake(positions: Image, shading: Image) -> bool:
	var folded := false
	var row := roundi(CREST_PHASE * (SIZE.y - 1))
	var last := 0.0
	for i in range(1, MESH_INTERVALS + 1):
		var u := float(i) / MESH_INTERVALS
		var texel := u * (SIZE.x - 1)
		var k := floori(texel)
		var dx := lerpf(positions.get_pixel(k, row).r, positions.get_pixel(mini(k + 1, SIZE.x - 1), row).r, texel - k)
		var x := u * SPAN + dx
		folded = folded or x < last
		last = x
	if not folded or positions.get_pixel(SIZE.x - 1, row).g <= 0:
		push_error("Missing overhang or exposed lip at the mesh sampling interval.")
		return false
	for y in SIZE.y:
		if positions.get_pixel(0, y).r != 0 or positions.get_pixel(0, y).g != 0: return false
	for x in SIZE.x:
		if positions.get_pixel(x, 0) != positions.get_pixel(x, SIZE.y - 1): return false
	return validate_derivatives(positions, shading)

static func validate_derivatives(positions: Image, shading: Image) -> bool:
	for y in SIZE.y:
		for x in range(1, SIZE.x - 1):
			var a := positions.get_pixel(x - 1, y)
			var b := positions.get_pixel(x + 1, y)
			var s := shading.get_pixel(x, y)
			var measured := 0.5 * (SIZE.x - 1) * Vector2(b.r - a.r, b.g - a.g)
			var decoded := (Vector2(s.r, s.g) * 2.0 - Vector2.ONE) * DERIVATIVE_RANGE
			if measured.distance_to(decoded) > MAX_DERIVATIVE_ERROR:
				push_error("Packed tangent disagrees with displacement at (%d, %d)" % [x, y])
				return false
	return true
