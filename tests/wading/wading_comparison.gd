extends SceneTree

const LAB := preload("res://tests/wading/wading_lab.tscn")
const WARMUP_FRAMES := 180
const SAMPLE_FRAMES := 240
const EXTENT := Vector2i(1920, 1080)
const OUTPUT := "res://.godot/wading-comparison"
const SWE_WINDOW := &"wading_window"
var timing_start_unix: float
var timing_end_unix: float

func _initialize() -> void:
    run.call_deferred()

func run() -> void:
    if RenderingServer.get_rendering_device() == null:
        fail("Wading comparison requires a Forward+ rendering device.")
        return
    if DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(OUTPUT)) != OK:
        fail("Could not create the wading comparison output directory.")
        return
    root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
    root.size = EXTENT
    var lab := LAB.instantiate()
    root.add_child(lab)
    RenderingServer.viewport_set_measure_render_time(root.get_viewport_rid(), true)
    for frame in WARMUP_FRAMES: await RenderingServer.frame_post_draw
    var off := "--swe-off" in OS.get_cmdline_user_args()
    if not await measure(lab, off): return
    if not off and not await capture_pair(lab): return
    await release_lab(lab)
    quit()

func release_lab(lab: Node) -> void:
    for voice in lab.find_children("*", "AudioStreamPlayer3D", true, false): voice.stop()
    for voice in lab.find_children("*", "AudioStreamPlayer", true, false): voice.stop()
    lab.queue_free()
    await lab.tree_exited
    # The audio mixer finishes outstanding playback on wall time even in a fixed-FPS replay.
    var finish := Time.get_ticks_msec() + 400
    while Time.get_ticks_msec() < finish: await process_frame

func measure(lab: Node, off: bool) -> bool:
    var wall := PackedFloat64Array()
    var gpu := PackedFloat64Array()
    var steps_before: int = lab.SolveCount
    var wet_before: int = lab.SourceTicks
    timing_start_unix = Time.get_unix_time_from_system()
    var previous := Time.get_ticks_usec()
    for frame in SAMPLE_FRAMES:
        await RenderingServer.frame_post_draw
        var now := Time.get_ticks_usec()
        wall.append((now - previous) * 0.001)
        previous = now
        gpu.append(RenderingServer.viewport_get_measured_render_time_gpu(root.get_viewport_rid()))
    timing_end_unix = Time.get_unix_time_from_system()
    var steps: int = lab.SolveCount - steps_before
    var wet: int = lab.SourceTicks - wet_before
    return save_report(off, lab.ViewPosition, wall, gpu, steps, wet)

func save_report(off: bool, camera: Vector3, wall: PackedFloat64Array, gpu: PackedFloat64Array,
        steps: int, wet_ticks: int) -> bool:
    if wet_ticks <= 0 or (off and steps != 0) or (not off and steps == 0):
        return fail("The replay must wade and only the enabled solver may dispatch.")
    if Array(gpu).min() <= 0 or root.get_texture().get_size() != Vector2(EXTENT):
        return fail("Missing render timestamps or incorrect viewport resolution.")
    var mode := "off" if off else "on"
    var file := FileAccess.open(OUTPUT + "/" + mode + ".json", FileAccess.WRITE)
    if file == null: return fail("Cannot write timing samples.")
    var data := {"mode": mode, "camera": [camera.x, camera.y, camera.z], "extent": [EXTENT.x, EXTENT.y],
        "steps": steps, "wet_ticks": wet_ticks, "wall_ms": Array(wall), "viewport_gpu_ms": Array(gpu),
        "start_unix": timing_start_unix, "end_unix": timing_end_unix, "process_id": OS.get_process_id()}
    file.store_string(JSON.stringify(data))
    file.close()
    print("Wading ", mode, " camera=", camera, " wet ticks=", wet_ticks, " compute steps=", steps)
    return true

func capture_pair(lab: Node) -> bool:
    lab.process_mode = Node.PROCESS_MODE_DISABLED
    var water: ShaderMaterial = lab.get_node("Station/Weather/Sea").material_override
    var window: Vector4 = water.get_shader_parameter(SWE_WINDOW)
    if window.z <= 0: return fail("No active height field at capture time.")
    var active := await capture_frame("normal-on")
    water.set_shader_parameter(SWE_WINDOW, Vector4.ZERO)
    var control := await capture_frame("normal-off")
    var repeat := await capture_frame("normal-off-repeat")
    if active == null or control == null or repeat == null: return false
    var changed := difference_pixels(active, control)
    var noise := difference_pixels(control, repeat)
    print("Frozen ocean view: changed pixels=", changed, ", repeated control=", noise)
    if changed <= noise: return fail("The normal change did not exceed repeated-control noise.")
    return true

func capture_frame(label: String) -> Image:
    for frame in 3: await RenderingServer.frame_post_draw
    var image := root.get_texture().get_image()
    if image.save_png(OUTPUT + "/" + label + ".png") != OK:
        fail("Cannot save frozen wading frame.")
        return null
    return image

func difference_pixels(first: Image, second: Image) -> int:
    var changed := 0
    for y in range(0, EXTENT.y, 2):
        for x in range(0, EXTENT.x, 2):
            var rgb := first.get_pixel(x, y)
            var a := Vector3(rgb.r, rgb.g, rgb.b)
            var c := second.get_pixel(x, y)
            if (a - Vector3(c.r, c.g, c.b)).length_squared() > 0.0004: changed += 1
    return changed

func fail(message: String) -> bool:
    push_error(message)
    quit(1)
    return false
