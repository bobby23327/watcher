extends SceneTree

const Scan := preload("res://tests/SceneColorScan.gd")
const FRAMES_PER_VIEW := 120
const PATROL_SEED := 49392
enum SeaState { BLUE_HOUR, SQUALL }
const VIEWS := [
	[&"LensChamber", 0.0, SeaState.SQUALL], [&"Headland", 12.0, SeaState.BLUE_HOUR],
	[&"LanternApproach", 19.0, SeaState.BLUE_HOUR], [&"OpenWater", 17.0, SeaState.SQUALL],
]

var camera := Camera3D.new()
var points := preload("res://game/debug/camera/viewpoints.tscn").instantiate()
var compositor := Compositor.new()
var opaque := Scan.new(CompositorEffect.EFFECT_CALLBACK_TYPE_POST_OPAQUE)
var transparent := Scan.new(CompositorEffect.EFFECT_CALLBACK_TYPE_POST_TRANSPARENT)
var station
var beacon: Node3D
var results: Array[PackedInt32Array] = []

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		push_error("The MSAA radiance patrol requires a graphics device.")
		quit(1)
		return
	seed(PATROL_SEED)
	setup_patrol()
	var passed := true
	for view: Array in VIEWS:
		if not await scan_view(view):
			passed = false
			break
	compositor.compositor_effects = []
	RenderingServer.call_on_render_thread(collect)
	while results.is_empty(): await process_frame
	camera.compositor = null
	for i in results.size():
		var probe := [opaque, transparent][i] as Scan
		if probe.frames < VIEWS.size() * FRAMES_PER_VIEW or results[i] != PackedInt32Array([0, 0]):
			push_error("Stage %s scanned %d frames; [nonfinite, negative] = %s." %
					[probe.effect_callback_type, probe.frames, results[i]])
			passed = false
	if passed: print("MSAA patrol passed: opaque and transparent HDR scene colors across all four views.")
	quit(0 if passed else 1)

func setup_patrol() -> void:
	root.hdr_output_requested = false
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.size = Vector2i(1280, 720)
	root.msaa_3d = Viewport.MSAA_2X
	var visit = preload("res://game/island_visit.tscn").instantiate()
	root.add_child(visit)
	station = visit.Station
	root.add_child(camera)
	camera.near = 0.06
	camera.far = 8000.0
	camera.make_current()
	root.add_child(points)
	station.Clock.set_process(false)
	station.Ocean.TransitionSeconds = 0.1
	beacon = station.RequireFixture("lighthouse_beacon")
	beacon.WeatherTransitionSeconds = 0.1
	beacon.RotationsPerMinute = 0.0
	var stages: Array[CompositorEffect] = [opaque, transparent]
	stages.append_array(visit.BaseCompositor.compositor_effects)
	compositor.compositor_effects = stages
	camera.compositor = compositor

func scan_view(view: Array) -> bool:
	var point = points.get_node(NodePath(view[0]))
	point.Attach(station)
	var origin: Vector3 = point.EyePosition()
	var target: Vector3 = point.TargetPosition()
	camera.fov = point.FieldOfView
	if station.Clock.SetHour(view[1]) != OK or station.SetWeather(view[2]) != OK:
		push_error("Cannot set the patrol conditions for %s." % view[0])
		return false
	for frame in FRAMES_PER_VIEW:
		var phase := float(frame) / (FRAMES_PER_VIEW - 1)
		# A slow pan moves the same distant silhouette between MSAA sample locations.
		var offset := Vector3(0.12 * sin(12.0 * phase), 0.13 * sin(7.0 * phase), 0)
		camera.look_at_from_position(origin + offset, target)
		beacon.rotation.y = phase * TAU
		await RenderingServer.frame_post_draw
	return true

func collect() -> void:
	var totals: Array[PackedInt32Array] = [opaque.finish(), transparent.finish()]
	set_deferred("results", totals)
