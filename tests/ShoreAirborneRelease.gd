extends "res://tests/ShoreTallSpray.gd"

const ALL_AIR := [5, 0, 1, 2, 3, 4]
const FIXED_BIRTH := 3.0
const VIEW_CENTER := Vector3(0, 4, 0)
const CONTACT_CONTRAST := 24

var empty_view: PackedByteArray

func run() -> void:
	var full := prepare_columns()
	field.size = Vector2i(512, 432)
	eye.set_orthogonal(10.8, 0.05, 70.0)
	eye.look_at_from_position(VIEW_CENTER + Vector3(17.0, 0.6, 3.0), VIEW_CENTER)
	spray.custom_aabb = AABB(Vector3(-10, -4, -10), Vector3(20, 25, 20))
	full.set_shader_parameter("u_TideLevel", 0.0)
	spray.hide()
	empty_view = rgb(await capture())
	spray.show()
	var passed := true
	for material: ShaderMaterial in [full, half_spray_material(full)]:
		spray.material_override = material
		material.set_shader_parameter("fft_sea_gains", Vector2.RIGHT)
		var released := await check_airborne_crowns(material)
		var handoff := await check_medium_spray(material)
		passed = passed and released and handoff
	if not passed: push_error("A released shore plume rose again with a passing wave or the delayed mist.")
	quit(0 if passed else 1)

func rgb(frame: Image) -> PackedByteArray:
	frame.convert(Image.FORMAT_RGB8)
	return frame.get_data()

func crest_height(image: Image, contrast: int) -> int:
	var pixels := rgb(image)
	for y in field.size.y:
		var visible := 0
		for x in field.size.x:
			var i := 3 * (y * field.size.x + x)
			for channel in 3:
				if absi(pixels[i + channel] - empty_view[i + channel]) > contrast:
					visible += 1
					break
			if visible >= 3: return field.size.y - y
	return 0

func set_rock_hit(height_m: float) -> void:
	bind_strike(FIXED_BIRTH, height_m, 1.0 - exp(-height_m / 1.1))
	spray.multimesh.instance_count = ALL_AIR.size()
	var facing := Transform3D(Basis(Vector3.UP, PI * 0.5), Vector3.ZERO)
	for i in ALL_AIR.size(): spray.multimesh.set_instance_transform(i, facing)

func check_airborne_crowns(material: ShaderMaterial) -> bool:
	set_rock_hit(2.2)
	var passed := true
	for panel: int in [0, 1, TALL_PANEL, 5]:
		show_columns([panel])
		material.set_shader_parameter("fft_sea_field", uniform_sea_height(0))
		var still := crest_height(await surge_at(FIXED_BIRTH + 1.0), 16)
		material.set_shader_parameter("fft_sea_field", uniform_sea_height(-1.0))
		var trough := crest_height(await capture(), 16)
		material.set_shader_parameter("fft_sea_field", uniform_sea_height(0.35))
		var next_wave := crest_height(await capture(), 16)
		var shift := maxi(absi(still - trough), absi(still - next_wave))
		print("Frozen airborne panel %d, maximum crest shift across three water levels: %d px." % [panel, shift])
		passed = passed and still > 0 and shift <= 3
	return passed

func check_medium_spray(material: ShaderMaterial) -> bool:
	material.set_shader_parameter("fft_sea_field", uniform_sea_height(0))
	set_rock_hit(1.10)
	show_columns(ALL_AIR)
	var heights: Array[int] = []
	for i in range(3, 22):
		heights.append(crest_height(await surge_at(FIXED_BIRTH + 0.10 * i), CONTACT_CONTRAST))
	var bounce := 0
	for i in range(1, heights.size() - 1):
		var crest_before: int = heights.slice(0, i).max()
		var crest_after: int = heights.slice(i + 1).max()
		bounce = maxi(bounce, mini(crest_before, crest_after) - heights[i])
	print("Single 1.10 m rock strike on flat water, renewed rise after descent: %d px." % bounce)
	return heights.max() > 0 and bounce <= 5
