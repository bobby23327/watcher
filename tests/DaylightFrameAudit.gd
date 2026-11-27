extends "res://tests/PatrolFrameAudit.gd"

const DAYLIGHT_VIEW_ROOTS := [&"SeaCloudShadows", &"SeaSkyReflection", &"SkyDiffuseIrradiance", &"MaritimeAir"]
const PROFILES := preload("res://tests/DaylightAuditProfile.cs")

var lightning: DirectionalLight3D
var flash_was_visible := false
var profile := "reference"

func configure_patrol(patrol: Node3D) -> bool:
	if not super.configure_patrol(patrol): return false
	for argument: String in OS.get_cmdline_user_args():
		if argument.begins_with("--daylight="):
			profile = argument.trim_prefix("--daylight=")
	if profile not in ["reference", "reflectance", "lightning"]:
		return fail("Choose --daylight=reference, reflectance or lightning.")
	patrol.set("EnableVoyage", false)
	var setting := PROFILES.new()
	setting.Configure(patrol.get_node("WatchStation/Weather"), profile)
	setting.free()
	return true

func install_spans() -> void:
	super.install_spans()
	var weather := station.get_node("Weather")
	lightning = weather.get_node("MaritimeAir/SheetLightning")
	for viewport: SubViewport in weather.find_children("*", "SubViewport", true, false):
		register_view(weather.get_path_to(viewport), viewport)
	header.append("sheet_lightning")
	RenderingServer.frame_pre_draw.connect(read_flash)

func register_view(path: NodePath, viewport: SubViewport) -> void:
	if path.get_name(0) not in DAYLIGHT_VIEW_ROOTS: return
	var rid := viewport.get_viewport_rid()
	viewport_names[str(rid.get_id())] = str(path)
	RenderingServer.viewport_set_measure_render_time(rid, true)

func read_flash() -> void:
	flash_was_visible = lightning.visible

func record_frame(i: int, wall: float, drawn_usec: int) -> void:
	super.record_frame(i, wall, drawn_usec)
	var row := records[i]
	row.append(float(flash_was_visible))
	records[i] = row
	if wall > 0.0:
		RenderingServer.call_on_render_thread(read_gpu_frame)

func write_capture(end_totals: Dictionary) -> bool:
	if not super.write_capture(end_totals): return false
	stamp_mutex.lock()
	var captured := gpu_frames.duplicate(true)
	stamp_mutex.unlock()
	var file := FileAccess.open(output + "/daylight-viewports.json", FileAccess.WRITE)
	if file == null: return fail("Cannot write daylight viewport timings.")
	file.store_string(JSON.stringify({"profile": profile, "viewport_gpu_ms": captured}))
	return true

func release_patrol() -> void:
	RenderingServer.frame_pre_draw.disconnect(read_flash)
	await super.release_patrol()
