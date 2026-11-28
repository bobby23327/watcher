extends "res://tests/ShoreVolumeRender.gd"

const BIRTH_S := 3.0
const DRIVE_M := 1.35
const ENERGY := 0.65
const WATER_Y := 0.25
const FOCUS := Vector3(0.0, 1.05, 0.0)
const RANGES_M := [8.0, 30.0, 80.0]
const STEP_S := 0.08
const SAMPLES := 25
const VISIBLE_CODES := 7
const CAPTURE_COLUMNS := "--capture-column-layers"
const COLUMN_OUTPUT := "res://.godot/shore-column-layers"

class Jet:
	var peak := 0
	var peak_age := 0.0
	var foot_pixels := 0
	var foot_x := 0.0

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		push_error("Coastal column LOD requires a Forward+ device.")
		quit(1)
		return
	var full := prepare_columns()
	var passed := true
	for material: ShaderMaterial in [full, half_spray_material(full)]:
		spray.material_override = material
		for distance_m: float in RANGES_M:
			var result := await check_distance(material, distance_m)
			passed = passed and result
	if not passed: push_error("Airborne shore columns lost their distinct roots, timing or distance LOD.")
	quit(0 if passed else 1)

func prepare_columns() -> ShaderMaterial:
	set_up_field()
	set_up_spray()
	field.size = Vector2i(384, 216)
	plate.hide()
	eye.set_perspective(48.0, 0.05, 100.0)
	eye.environment.background_color = Color(0.08, 0.15, 0.18)
	sun.look_at_from_position(FOCUS + Vector3(-2, 6, 4), FOCUS)
	var full := spray.material_override as ShaderMaterial
	set_surge_environment(full)
	bind_mock_cliff(full, -0.35)
	full.set_shader_parameter("u_TideLevel", WATER_Y)
	set_surge_history([Color(BIRTH_S, 0.0, ENERGY, DRIVE_M)], [DEEP_HEAD_ON], [0])
	spray.multimesh.instance_count = 4
	var cliff_facing := Transform3D(Basis(Vector3.UP, PI * 0.5), Vector3.ZERO)
	for i in 4: spray.multimesh.set_instance_transform(i, cliff_facing)
	return full

func check_distance(material: ShaderMaterial, distance_m: float) -> bool:
	eye.look_at_from_position(FOCUS + Vector3.RIGHT * distance_m, FOCUS)
	spray.hide()
	var background := await capture()
	var roi := airborne_region()
	var bare := luma(background, roi)
	spray.show()
	var jets: Array[Jet] = [Jet.new(), Jet.new(), Jet.new(), Jet.new()]
	var peak_extension := 0
	for step in range(1, SAMPLES + 1):
		var age := step * STEP_S
		var extra := await sample_columns(age, roi, bare, jets, distance_m)
		peak_extension = maxi(peak_extension, extra)
	return assess(material.shader.resource_path.get_file(), distance_m, jets, peak_extension)

func airborne_region() -> Rect2i:
	var bounds := Rect2i(Vector2i.ZERO, field.size)
	var right := eye.global_basis.x * 6.5
	var high := eye.unproject_position(Vector3.UP * (WATER_Y + 4.0) - right)
	# Screen rows below this height include the root at the waterline and never count as airborne spray.
	var low := eye.unproject_position(Vector3.UP * (WATER_Y + 0.12) + right)
	return Rect2i(Vector2i(high.floor()), Vector2i((low - high).ceil())).intersection(bounds)

func sample_columns(age: float, roi: Rect2i, bare: PackedByteArray, jets: Array[Jet], distance_m: float) -> int:
	var main := PackedByteArray()
	for layer in 4:
		show_columns([layer])
		var frame := await surge_at(BIRTH_S + age)
		if layer == 0: save_layer_view(frame, age, distance_m, "primary")
		var pixels := luma(frame, roi)
		record_jet(jets[layer], age, roi, pixels, bare)
		if layer == 0: main = pixels
	show_columns([0, 1, 2, 3])
	var all_layers := await capture()
	save_layer_view(all_layers, age, distance_m, "combined")
	var combined := luma(all_layers, roi)
	var added := 0
	for i in bare.size():
		if absi(combined[i] - bare[i]) >= VISIBLE_CODES and absi(main[i] - bare[i]) < VISIBLE_CODES:
			added += 1
	return added

func save_layer_view(frame: Image, age: float, meters: float, group: String) -> void:
	if not OS.get_cmdline_user_args().has(CAPTURE_COLUMNS): return
	var pass_name := (spray.material_override as ShaderMaterial).shader.resource_path.get_file().get_basename()
	save_frame(frame, "%s-%02d-%02d-%s" % [pass_name, roundi(meters), roundi(age / STEP_S), group],
			COLUMN_OUTPUT, CAPTURE_COLUMNS)

func show_columns(ids: Array) -> void:
	for i in ids.size():
		spray.multimesh.set_instance_custom_data(i, Color(0.0, 0.0, 0.0, float(ids[i])))
	spray.multimesh.visible_instance_count = ids.size()

func luma(frame: Image, roi: Rect2i) -> PackedByteArray:
	var patch := frame.get_region(roi)
	patch.convert(Image.FORMAT_L8)
	return patch.get_data()

func record_jet(jet: Jet, age: float, roi: Rect2i, frame: PackedByteArray, bare: PackedByteArray) -> void:
	var lit := 0
	var first_row := roi.size.y
	var last_row := -1
	for i in bare.size():
		if absi(frame[i] - bare[i]) < VISIBLE_CODES: continue
		var row := floori(float(i) / roi.size.x)
		first_row = mini(first_row, row)
		last_row = maxi(last_row, row)
		lit += 1
	if lit == 0: return
	if lit > jet.peak:
		jet.peak = lit
		jet.peak_age = age
	# At thirty metres the fixed 12 cm above-water cutoff can leave less than one root texel.
	# Follow the bottom quarter of the actually visible jet at each age.
	var start := (last_row - floori((last_row - first_row) * 0.25)) * roi.size.x
	for i in range(start, (last_row + 1) * roi.size.x):
		if absi(frame[i] - bare[i]) >= VISIBLE_CODES:
			jet.foot_x += roi.position.x + i % roi.size.x
			jet.foot_pixels += 1

func assess(pass_name: String, meters: float, jets: Array[Jet], extension: int) -> bool:
	var peaks := PackedInt32Array()
	var ages: Array[float] = []
	var roots: Array[float] = []
	for jet in jets:
		peaks.append(jet.peak)
		ages.append(jet.peak_age)
		roots.append(jet.foot_x / maxi(1, jet.foot_pixels))
	print("%s %.0fm airborne pixels %s, peak ages %s, foot x %s, external silhouette %dpx." %
			[pass_name, meters, peaks, ages, roots, extension])
	if peaks[0] < 2: return false
	if meters == RANGES_M[2]:
		return peaks[1] == 0 and peaks[2] == 0 and peaks[3] == 0 and extension == 0
	var expected := 4 if meters == RANGES_M[0] else 3
	for i in expected:
		if peaks[i] < 2 or jets[i].foot_pixels == 0: return false
	var root_span := roots.slice(0, expected)
	var active_ages := ages.slice(0, expected)
	return extension >= (8 if expected == 4 else 2) and root_span.max() - root_span.min() > 2.0 \
			and active_ages.max() - active_ages.min() >= STEP_S * 0.9
