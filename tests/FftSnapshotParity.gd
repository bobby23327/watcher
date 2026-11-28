extends SceneTree

const SEA = preload("res://world/weather/FftSea.cs")
const WATER = preload("res://world/weather/ocean.gdshader")
const WIND := Vector2(0.101, -0.073)
const SIDE := 64
const SNAPSHOT_HZ := 12.0
const LAYERS := 3
const ATLAS_TILES := 8
const ATLAS_SIZE := Vector2i(SIDE, (SIDE + 1) * LAYERS * ATLAS_TILES)
const STORM_SCALE := 2.75
const CALM_SCALE := 0.009
enum Mode { RECORD, VERIFY }
var mode: Mode
var directory: String
var checks := 0
var compared := 0
var sea: Node
var water := ShaderMaterial.new()

func _initialize() -> void: run.call_deferred()

func run() -> void:
	if not configure(): return
	water.shader = WATER
	sea = SEA.new()
	root.add_child(sea)
	sea.Setup(WIND)
	if not await capture("setup", 0.0): return
	if not await verify_instance_isolation(): return
	if not await schedule(): return
	if not await wind_and_reset(): return
	root.remove_child(sea)
	sea.free()
	print("FFT_PARITY ", Mode.keys()[mode], " captures=", checks, " bytes=", compared,
		" atlas=", ATLAS_SIZE, " format=RGBAF Hz=", SNAPSHOT_HZ)
	quit()

func configure() -> bool:
	var args := OS.get_cmdline_user_args()
	if RenderingServer.get_rendering_device() == null: return reject("A real GPU is required.")
	if args.size() != 2 or args[0] not in ["record", "verify"]: return reject("Supply record|verify and a directory.")
	mode = Mode.RECORD if args[0] == "record" else Mode.VERIFY
	directory = args[1]
	if mode == Mode.RECORD and DirAccess.dir_exists_absolute(directory): return reject("Reference directory already exists.")
	if mode == Mode.RECORD and DirAccess.make_dir_recursive_absolute(directory) != OK: return reject("Cannot create reference.")
	if not DirAccess.dir_exists_absolute(directory): return reject("Missing reference.")
	return true

func schedule() -> bool:
	var previous := 0.0
	for fraction in [0.25, 0.875, 1.125, 2.5, 4.25, 8.375, 12.0, 12.0, 16.125, 13.75, 1.375, 2.25]:
		var clock: float = fraction / SNAPSHOT_HZ
		sea.AdvanceField(clock, maxf(0.0, clock - previous), Vector2.RIGHT, STORM_SCALE, CALM_SCALE)
		if not await capture("advance", clock): return false
		previous = clock
	return true

func wind_and_reset() -> bool:
	sea.SetAirVelocity(Vector2(-11.0, 19.0))
	var clock := 4.0
	for i in 12:
		sea.AdvanceField(clock, 1.0 / 3.0, Vector2.RIGHT, STORM_SCALE, CALM_SCALE)
		if not await capture("wind", clock): return false
		clock += 1.0 / 3.0
	sea.UpdateField(clock, Vector2.DOWN, CALM_SCALE)
	if not await capture("calm", clock): return false
	sea.UpdateField(clock, Vector2.ZERO, 1.0)
	if not await capture("refresh", clock): return false
	sea.Setup(WIND.rotated(0.8))
	return await capture("setup-again", 0.0)

func verify_instance_isolation() -> bool:
	var other: Node = SEA.new()
	root.add_child(other)
	var texture: Texture2D = water.get_shader_parameter("fft_sea_field")
	var original_atlas := texture.get_image().get_data()
	var original_phase := sample_phase()
	other.Setup(WIND.rotated(1.1))
	for tick: int in [1, 2, 14, 20, 5, 8, 2]:
		other.UpdateField(tick / SNAPSHOT_HZ, Vector2.RIGHT, STORM_SCALE)
	other.Setup(WIND.rotated(-0.7))
	root.remove_child(other)
	other.free()
	await RenderingServer.frame_post_draw
	if original_atlas != texture.get_image().get_data() or original_phase != sample_phase():
		return reject("A second sea modified the published atlas or CPU phase of the first sea.")
	print("FFT_INSTANCE_ISOLATION passed")
	return true

func phase_positions() -> PackedVector2Array:
	var domain: Vector2 = water.get_shader_parameter("fft_domain_m")
	return PackedVector2Array([Vector2(-77, 2), Vector2(-domain.x - 0.01, domain.y),
		Vector2(0.01, -0.01), Vector2(14.3, 6.7)])

func sample_phase() -> PackedByteArray:
	var phase := PackedFloat32Array()
	for position: Vector2 in phase_positions():
		var point: Vector3 = sea.SampleDisplacement(position, 1.1)
		phase.append_array(PackedFloat32Array([point.x, point.y, point.z]))
	return phase.to_byte_array()

func capture(label: String, clock: float) -> bool:
	sea.BindTo(water)
	await RenderingServer.frame_post_draw
	var image: Image = water.get_shader_parameter("fft_sea_field").get_image()
	if image.get_size() != ATLAS_SIZE or image.get_format() != Image.FORMAT_RGBAF: return reject("Atlas layout mismatch.")
	var times: Vector2 = water.get_shader_parameter("fft_sea_times")
	var wave_clock := PackedFloat32Array([clock])[0]
	var lower := floori(PackedFloat32Array([wave_clock * SNAPSHOT_HZ])[0])
	if not is_equal_approx(times.x, lower / SNAPSHOT_HZ) or not is_equal_approx(times.y, (lower + 1) / SNAPSHOT_HZ):
		return reject("Snapshot interval mismatch at " + str(clock))
	var bytes := image.get_data()
	var phase := PackedFloat32Array([clock, times.x, times.y])
	for position: Vector2 in phase_positions():
		var point: Vector3 = sea.SampleDisplacement(position, 1.1)
		if not point.is_finite(): return reject("Nonfinite interpolation.")
		phase.append_array(PackedFloat32Array([point.x, point.y, point.z]))
	bytes.append_array(phase.to_byte_array())
	var file_name := directory.path_join("%02d-%s.bin" % [checks, label])
	if not compare_or_record(file_name, bytes): return false
	checks += 1
	compared += bytes.size()
	return true

func compare_or_record(file_name: String, bytes: PackedByteArray) -> bool:
	if mode == Mode.VERIFY:
		var expected := FileAccess.get_file_as_bytes(file_name)
		if expected != bytes: return reject("Byte mismatch at " + file_name)
	else:
		var file := FileAccess.open(file_name, FileAccess.WRITE)
		if file == null or not file.store_buffer(bytes): return reject("Cannot write " + file_name)
	return true

func reject(message: String) -> bool:
	push_error(message)
	quit(1)
	return false
