extends "res://tests/ShoreColumnLayers.gd"

const TALL_PANEL := 4
const OLD_PANELS := [0, 1, 2, 3]
const ALL_PANELS := [0, 1, 2, 3, TALL_PANEL]
const STRONG_DRIVE := 5.2
const STRONG_ENERGY := 0.96
# Birth ticks at the center cell choose every production shape once, in layer order. Each value is in seconds.
const TEST_BIRTHS := [3.0, 3.1667, 3.4333, 3.1, 3.6667, 3.0333, 3.2, 3.0667]
const MIN_APEX_GAIN_PX := 30
const HALF_RESOLUTION := 1
const TEST_RATE := 10
const TEST_STEPS := 42
const TARGET := Vector3(0.0, 5.6, 0.0)
const DISTANCE := 34.0
const SIGNATURE_SIDE := 12
const TALL_CAPTURE := "--capture-tall-spray"
const TALL_FOLDER := "res://.godot/shore-tall-spray"

class Silhouette:
	var height := 0
	var width := 0
	var area := 0
	var signature := PackedFloat32Array()

const FOCUS_REGION := Rect2i(80, 2, 352, 266)
var bare := PackedByteArray()
var water_row := 0

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		push_error("The tall spray test requires a Forward+ device.")
		quit(1)
		return
	var full := prepare_columns()
	if not await prepare_measurement():
		quit(1)
		return
	var passed := true
	for material: ShaderMaterial in [full, half_spray_material(full)]:
		spray.material_override = material
		var weak := await check_weak()
		var heights := await check_strikes(material.shader.resource_path.get_file().get_basename())
		var walking := await check_walk()
		print("Tall spray %s, weak %s, silhouettes %s, moving %s." % [material.shader.resource_path, weak, heights, walking])
		passed = weak and heights and walking and passed
	var composited := await check_composited_half(full)
	passed = passed and composited
	if not passed: push_error("Strong shore impacts must add a taller, varied airborne crest with continuous phase.")
	quit(0 if passed else 1)

func prepare_measurement() -> bool:
	var cutout := spray.multimesh.mesh as ArrayMesh
	if cutout == null or cutout.surface_get_array_len(0) != 17:
		push_error("The fixture requires the production seventeen-vertex spray cutout.")
		return false
	field.size = Vector2i(512, 288)
	aim_at_shore(DISTANCE, 0.0)
	eye.set_perspective(38.0, 0.05, 140.0)
	spray.hide()
	bare = luma(await capture(), FOCUS_REGION)
	water_row = roundi(eye.unproject_position(Vector3.UP * WATER_Y).y) - FOCUS_REGION.position.y
	spray.show()
	return true

func check_composited_half(reference: ShaderMaterial) -> bool:
	var ordinary := spray
	ordinary.hide()
	var owner := preload("res://world/weather/surf.tscn").instantiate() as MultiMeshInstance3D
	owner.layers = 1
	owner.custom_aabb = AABB(Vector3(-10, -2, -10), Vector3(20, 20, 20))
	field.add_child(owner)
	owner.call(&"BindSea", Vector2.RIGHT)
	owner.multimesh = ordinary.multimesh
	spray = owner
	var source := owner.material_override as ShaderMaterial
	for input in reference.shader.get_shader_uniform_list():
		var value: Variant = reference.get_shader_parameter(input.name)
		if value != null: source.set_shader_parameter(input.name, value)
	bind_strike(TEST_BIRTHS[0], STRONG_DRIVE, STRONG_ENERGY)
	source.set_shader_parameter("impact_clock", TEST_BIRTHS[0] + 1.1)
	owner.set(&"Resolution", HALF_RESOLUTION)
	var result := await measure_resolved_sheets()
	owner.queue_free()
	await owner.tree_exited
	spray = ordinary
	return result

func measure_resolved_sheets() -> bool:
	aim_at_shore(DISTANCE, 0.0)
	show_columns(OLD_PANELS)
	var original := await capture()
	var half := field.get_node("ShoreSprayHalf") as SubViewport
	if half.size * 2 != field.size or eye.compositor == null:
		push_error("Expected the production half-resolution viewport and depth compositor.")
		return false
	show_columns(ALL_PANELS)
	var tall := await capture()
	var gain := shape(tall).height - shape(original).height
	save_frame(original, "resolved-original", TALL_FOLDER, TALL_CAPTURE)
	save_frame(tall, "resolved-tall", TALL_FOLDER, TALL_CAPTURE)
	print("Composited %s half view with overlapping full/side/tall spray: apex gain %d px." % [half.size, gain])
	return gain >= MIN_APEX_GAIN_PX

func aim_at_shore(distance_m: float, yaw: float) -> void:
	var direction := Vector3(cos(yaw), 0.0, sin(yaw))
	eye.look_at_from_position(TARGET + direction * distance_m, TARGET)
	eye.force_update_transform()

func bind_strike(birth: float, drive: float, energy: float) -> void:
	set_surge_history([Color(birth, 0.0, energy, drive)], [DEEP_HEAD_ON], [0])
	spray.multimesh.instance_count = ALL_PANELS.size()
	var facing := Transform3D(Basis(Vector3.UP, PI * 0.5), Vector3.ZERO)
	for index in ALL_PANELS.size(): spray.multimesh.set_instance_transform(index, facing)

func check_weak() -> bool:
	aim_at_shore(DISTANCE, 0.0)
	var most := 0
	for gates: Vector2 in [Vector2(1.05, STRONG_ENERGY), Vector2(STRONG_DRIVE, 0.31)]:
		bind_strike(TEST_BIRTHS[0], gates.x, gates.y)
		show_columns([TALL_PANEL])
		for age: float in [0.30, 0.75, 1.25, 1.85, 2.55]:
			var jet := shape(await surge_at(TEST_BIRTHS[0] + age))
			most = maxi(most, jet.area)
	print("Tall panel below the independent physical-drive and impact-energy gates: %d visible pixels." % most)
	return most == 0

func shape(frame: Image) -> Silhouette:
	var samples := luma(frame, FOCUS_REGION)
	var result := Silhouette.new()
	var rows := PackedInt32Array()
	rows.resize(water_row)
	var left := FOCUS_REGION.size.x
	var right := -1
	for y in water_row:
		for x in FOCUS_REGION.size.x:
			var i := y * FOCUS_REGION.size.x + x
			if absi(samples[i] - bare[i]) < VISIBLE_CODES: continue
			rows[y] += 1
			left = mini(left, x)
			right = maxi(right, x)
			result.area += 1
	var top := 0
	while top < water_row and rows[top] < 3: top += 1
	result.height = water_row - top
	result.width = maxi(0, right - left + 1)
	if result.height > 0: result.signature = normalized_profile(samples, left, top, result.width, result.height)
	return result

func normalized_profile(samples: PackedByteArray, left: int, top: int, w: int, h: int) -> PackedFloat32Array:
	var occupancy := PackedFloat32Array()
	occupancy.resize(SIGNATURE_SIDE * SIGNATURE_SIDE)
	for y in h:
		for x in w:
			var pixel := (top + y) * FOCUS_REGION.size.x + left + x
			if absi(samples[pixel] - bare[pixel]) < VISIBLE_CODES: continue
			var cell_x := floori(float(x * SIGNATURE_SIDE) / w)
			var cell_y := floori(float(y * SIGNATURE_SIDE) / h)
			occupancy[cell_y * SIGNATURE_SIDE + cell_x] += float(occupancy.size()) / (w * h)
	return occupancy

func profile_distance(a: PackedFloat32Array, b: PackedFloat32Array) -> float:
	var error := 0.0
	for i in a.size(): error += absf(a[i] - b[i])
	return error / a.size()

func check_strikes(pass_name: String) -> bool:
	var unique: Array[PackedFloat32Array] = []
	var widths: Array[int] = []
	var heights: Array[int] = []
	var passed := true
	for i in TEST_BIRTHS.size():
		bind_strike(TEST_BIRTHS[i], STRONG_DRIVE, STRONG_ENERGY)
		var crest := await trace_shape(TEST_BIRTHS[i])
		var apex: Silhouette = crest.apex
		if apex.height == 0: return false
		widths.append(apex.width)
		heights.append(apex.height)
		if unique.all(func(other: PackedFloat32Array) -> bool: return profile_distance(apex.signature, other) > 0.09):
			unique.append(apex.signature)
		var lift := await compare_apex(pass_name, i, TEST_BIRTHS[i] + crest.age)
		if i == 7 and OS.get_cmdline_user_args().has(TALL_CAPTURE):
			await save_rising_pair(pass_name, TEST_BIRTHS[i])
		if i == 0: passed = await check_drive_size(TEST_BIRTHS[i], crest.age, apex.height) and passed
		print("Tall spray seed %d: apex age %.2fs, %dx%d px, rise/fall %s, gain over old layers %d px." %
				[i, crest.age, apex.width, apex.height, crest.motion, lift])
		passed = passed and crest.motion and lift >= MIN_APEX_GAIN_PX
	print("%s: %d distinct normalized silhouettes, peak widths %s, heights %s." % [pass_name, unique.size(), widths, heights])
	return passed and unique.size() == TEST_BIRTHS.size() and widths.max() - widths.min() >= 4 and heights.max() - heights.min() >= 4

func save_rising_pair(pass_name: String, birth: float) -> void:
	for age: float in [0.66, 0.78, 0.90]:
		var tag := "%s-rising-%02d-" % [pass_name, roundi(age * 100)]
		show_columns(OLD_PANELS)
		save_frame(await surge_at(birth + age), tag + "original", TALL_FOLDER, TALL_CAPTURE)
		show_columns(ALL_PANELS)
		save_frame(await capture(), tag + "tall", TALL_FOLDER, TALL_CAPTURE)

func check_drive_size(birth: float, age: float, full_height: int) -> bool:
	bind_strike(birth, 2.65, STRONG_ENERGY)
	show_columns([TALL_PANEL])
	var medium := shape(await surge_at(birth + age))
	print("One shape at 2.65m and 5.20m physical drive: %d to %d px tall." % [medium.height, full_height])
	return medium.area >= 10 and medium.height >= 4 and full_height >= medium.height * 1.12

func trace_shape(birth: float) -> Dictionary:
	show_columns([TALL_PANEL])
	var apex := Silhouette.new()
	var at := -1
	var sizes: Array[int] = []
	for step in TEST_STEPS:
		var body := shape(await surge_at(birth + float(step) / TEST_RATE))
		sizes.append(body.height)
		if body.height > apex.height or (body.height == apex.height and body.area > apex.area):
			apex = body
			at = step
	var falling := false
	for i in range(at + 1, sizes.size()):
		if sizes[i] > 2 and sizes[i] < apex.height * 0.82: falling = true
	var rising := sizes.slice(0, maxi(at, 0)).any(func(h: int) -> bool: return h > 2 and h < apex.height * 0.82)
	return {"apex": apex, "age": float(at) / TEST_RATE, "motion": rising and falling and sizes.front() == 0 and sizes.back() == 0}

func compare_apex(pass_name: String, index: int, clock: float) -> int:
	show_columns([0])
	var main := shape(await surge_at(clock))
	show_columns(OLD_PANELS)
	var prior := await surge_at(clock)
	show_columns(ALL_PANELS)
	var current := await capture()
	var delta := shape(current).height - maxi(shape(prior).height, main.height)
	var name := "%s-%02d-" % [pass_name, index]
	save_frame(prior, name + "original", TALL_FOLDER, TALL_CAPTURE)
	save_frame(current, name + "tall", TALL_FOLDER, TALL_CAPTURE)
	return delta

func check_walk() -> bool:
	var birth: float = TEST_BIRTHS[0]
	bind_strike(birth, STRONG_DRIVE, STRONG_ENERGY)
	show_columns([TALL_PANEL])
	var controls: Array[PackedByteArray] = []
	controls.resize(22)
	for i in range(controls.size() - 1, -1, -1):
		walk_pose(i, birth)
		controls[i] = luma(await capture(), FOCUS_REGION)
	var peak := 0
	var error := 0.0
	for i in controls.size():
		walk_pose(i, birth)
		await RenderingServer.frame_post_draw
		var now := luma(field.get_texture().get_image(), FOCUS_REGION)
		var difference := 0
		var intensity := 0
		for p in now.size():
			difference += absi(now[p] - controls[i][p])
			intensity += absi(controls[i][p] - bare[p])
		peak = maxi(peak, intensity)
		error = maxf(error, float(difference) / maxi(1, intensity))
	aim_at_shore(DISTANCE, 0.0)
	print("Walking tall spray versus prewarmed same-age camera: %.3f%% at peak signal %d." % [error * 100.0, peak])
	return peak > 1000 and error < 0.03

func walk_pose(i: int, birth: float) -> void:
	var t := float(i) / 21.0
	aim_at_shore(lerpf(37.0, 30.0, t), lerpf(-0.10, 0.12, t))
	(spray.material_override as ShaderMaterial).set_shader_parameter("impact_clock", birth + lerpf(0.40, 1.25, t))
