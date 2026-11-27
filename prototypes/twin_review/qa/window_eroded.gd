extends SceneTree

const Survey := preload("res://prototypes/twin_review/qa/summit_survey.gd")
const CameraReview := preload("res://prototypes/twin_review/qa/camera_review.gd")
const SCENE := "res://prototypes/twin_review/window.tscn"
const OUTPUT := "res://.godot/twin-review/window"
const BORE_CENTER := Vector3(-44.0, 39.0, 0.0)
const BORE_HALF_LENGTH := 46.0
const APERTURE_HALF_WIDTH := 2.0
const APERTURE_HALF_HEIGHT := 3.0
const THROAT_SECTIONS := [-2.0, 2.0]
const BOUNDARY_REACH := 42.0
const CLIFF_EYE := Vector3(-101.0, 14.0, 116.0)
const CLIFF_TARGET := Vector3(-42.0, 50.0, -1.0)
const CLIFF_FOV := 64.0

var island: Node3D

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 1 or args[0] not in ["aperture", "capture"]:
		fail("Expected -- (aperture|capture).")
		return
	root.hdr_output_requested = false
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	island = load(SCENE).instantiate()
	root.add_child(island)
	await physics_frame
	await physics_frame
	var survey := Survey.new(island)
	var passed := check_aperture(survey)
	if passed and args[0] == "capture": passed = await capture()
	island.queue_free()
	await process_frame
	print("WINDOW_EROSION %s %s" % [args[0], "PASS" if passed else "FAIL"])
	quit(0 if passed else 1)

func check_aperture(survey: Survey) -> bool:
	for x in [-APERTURE_HALF_WIDTH, 0.0, APERTURE_HALF_WIDTH]:
		for y in [-APERTURE_HALF_HEIGHT, 0.0, APERTURE_HALF_HEIGHT]:
			var middle := BORE_CENTER + Vector3(float(x), float(y), 0)
			if not check_bore(survey, middle): return false
	for depth: float in THROAT_SECTIONS:
		if not check_section(survey, BORE_CENTER + Vector3.BACK * depth): return false
	print("WINDOW through=9 bidirectional=true length=%.1fm clear_center=%.1fx%.1fm" %
			[BORE_HALF_LENGTH * 2.0, APERTURE_HALF_WIDTH * 2.0, APERTURE_HALF_HEIGHT * 2.0])
	return true

func check_bore(survey: Survey, middle: Vector3) -> bool:
	var end := Vector3.BACK * BORE_HALF_LENGTH
	for signum: float in [-1.0, 1.0]:
		var from := middle + signum * end
		var to := middle - signum * end
		var hit := survey.rock_hit(from, to)
		if not hit.is_empty():
			return fail("Solid rock %s covers window ray %s to %s at %s." %
					[hit.collider.get_parent().name, from, to, hit.position])
	return true

func check_section(survey: Survey, center: Vector3) -> bool:
	var limits := {}
	for edge: Vector3 in [Vector3.LEFT, Vector3.RIGHT, Vector3.UP, Vector3.DOWN]:
		var hit := survey.rock_hit(center, center + edge * BOUNDARY_REACH)
		if hit.is_empty(): return fail("Missing physical reveal from %s along %s." % [center, edge])
		limits[edge] = center.distance_to(hit.position)
		print("WINDOW section_z=%.1f heading=%s hit=%s rock=%s" %
				[center.z, edge, hit.position, hit.collider.get_parent().name])
	var width: float = limits[Vector3.LEFT] + limits[Vector3.RIGHT]
	var height: float = limits[Vector3.UP] + limits[Vector3.DOWN]
	print("WINDOW section_z=%.1f width=%.2fm height=%.2fm" % [center.z, width, height])
	return true

func capture() -> bool:
	if DisplayServer.get_name() == "headless": return fail("Cliff photography requires a rendering driver.")
	var output := ProjectSettings.globalize_path(OUTPUT)
	if DirAccess.make_dir_recursive_absolute(output) != OK: return fail("Cannot create " + output)
	var director := CameraReview.new()
	director.prepare(island, output)
	director.camera.fov = CLIFF_FOV
	return await director.photograph("cliff-oblique", CLIFF_EYE, CLIFF_TARGET)

func fail(reason: String) -> bool:
	push_error(reason)
	quit(1)
	return false
