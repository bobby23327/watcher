extends SceneTree

const COUNTERS := preload("res://tests/PatrolAuditCounters.cs")
const SKY := preload("res://world/weather/sky.tscn")
const CLOUD_STARTUP := preload("res://world/weather/cloud_rendering/CloudStartupWarmup.cs")
const CLOUD_STARTUP_ARGUMENT := "--cloud-warmup"
const CLOUD_CANCEL_ARGUMENT := "--cancel-cloud-warmup"
const WARMUP := 32
const SAMPLES := 120
const READBACK_FRAMES := 8
const MIN_CLOUD_DELTA := 2.0 / 255.0
const MIN_CLOUD_COVERAGE := 0.01

var air: WorldEnvironment
var camera := Camera3D.new()
var sky: ShaderMaterial

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		push_error("Cloud binding replay requires a rendering device.")
		quit(1)
		return
	var arguments := OS.get_cmdline_user_args()
	if arguments.has(CLOUD_CANCEL_ARGUMENT) or arguments.has(CLOUD_STARTUP_ARGUMENT):
		if not await prepare_cloud_pipelines(arguments.has(CLOUD_CANCEL_ARGUMENT)):
			return
	await prepare_sky()
	await measure_allocations()
	await capture("initial", 0)
	root.size = Vector2i(395, 217)
	await capture("resized", 10)
	root.msaa_3d = Viewport.MSAA_DISABLED
	await capture("single_sample", 20)
	root.msaa_3d = Viewport.MSAA_2X
	await capture("restored_msaa", 30)
	root.remove_child(air)
	await frames(2)
	root.add_child(air)
	var reentered := await capture("reentered", 40)
	if not await clouds_visible(reentered):
		push_error("Re-entering the scene must restore visible composited clouds.")
		quit(1)
		return
	quit()

func prepare_cloud_pipelines(cancel: bool) -> bool:
	var startup := CLOUD_STARTUP.new() as Node
	if startup.GetStatus() != ERR_BUSY:
		startup.free()
		push_error("Cloud pipeline preparation must wait until the startup node enters the tree.")
		quit(1)
		return false
	root.add_child(startup)
	if cancel:
		quit()
		return false
	while startup.GetStatus() == ERR_BUSY:
		await process_frame
	if startup.GetStatus() != OK:
		push_error("Cloud pipeline preparation failed.")
		quit(1)
		return false
	print("cloud_warmup_ready_us=", Time.get_ticks_usec())
	return true

func prepare_sky() -> void:
	root.size = Vector2i(384, 216)
	root.add_child(camera)
	air = SKY.instantiate()
	root.add_child(air)
	air.environment.fog_enabled = false
	sky = air.environment.sky.sky_material
	var vapor: Texture2D = sky.get_shader_parameter(&"vapor")
	if vapor.get_image() == null:
		await vapor.changed
	camera.look_at_from_position(Vector3(0, 25, 0), Vector3(0.2, 25.85, -1), Vector3.UP)
	await frames(WARMUP)

func measure_allocations() -> void:
	var counters := COUNTERS.new()
	var before: int = counters.ProcessBytes(true)
	for i in SAMPLES:
		await RenderingServer.frame_post_draw
	var allocated: int = counters.ProcessBytes(true) - before
	print("cloud_allocated_bytes_per_frame=", float(allocated) / SAMPLES)

func capture(label: String, clock: float) -> Image:
	sky.set_shader_parameter(&"cloud_clock", clock - 5.0)
	await frames(2)
	sky.set_shader_parameter(&"cloud_clock", clock)
	await frames(READBACK_FRAMES)
	var image := root.get_texture().get_image()
	var digest := HashingContext.new()
	digest.start(HashingContext.HASH_SHA256)
	digest.update(image.get_data())
	print("cloud_pixels ", label, " ", image.get_size(), " ", digest.finish().hex_encode())
	return image

func clouds_visible(cloudy: Image) -> bool:
	air.compositor = Compositor.new()
	await frames(READBACK_FRAMES)
	var clear := root.get_texture().get_image()
	var changed := 0
	for y in clear.get_height():
		for x in clear.get_width():
			var delta := cloudy.get_pixel(x, y) - clear.get_pixel(x, y)
			if maxf(absf(delta.r), maxf(absf(delta.g), absf(delta.b))) > MIN_CLOUD_DELTA:
				changed += 1
	var coverage := float(changed) / (clear.get_width() * clear.get_height())
	print("reentered_visible_cloud_fraction=", coverage)
	return coverage >= MIN_CLOUD_COVERAGE

func frames(count: int) -> void:
	for i in count:
		await RenderingServer.frame_post_draw
