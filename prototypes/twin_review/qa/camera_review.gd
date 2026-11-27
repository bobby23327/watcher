extends RefCounted

const EYE_HEIGHT := 1.62
const NEEDLE_FOCUS_HEIGHT := 7.0
const REVIEW_FOV := 74.0
const FILM_FPS := 12
const FILM_MANIFEST := "film.json"
const CAMERA_TURN_RATE := 5.0
const AIM_AHEAD_METERS := 10.0
const STATIC_WARMUP := 4
const JPEG_QUALITY := 0.84
const OPENING_HOLD_SECONDS := 2.0
const OPENING_PAN_SECONDS := 3.0
const SDR_CAPTURE := preload("res://tests/SdrReferenceCapture.cs")
const SummitSurvey := preload("res://prototypes/twin_review/qa/summit_survey.gd")
const SUMMIT_OBLIQUE := deg_to_rad(48.0)
const SUMMIT_RANGE := Vector2(64.0, 90.0)
const PEAK_VIEW_ELEVATION := 0.48
const PEAK_VIEW_OFFSET := 0.15
const PEAK_VIEW_HEIGHT := 9.0

var island: Node3D
var camera := Camera3D.new()
var directory: String
var frame_count := 0
var port_focus: Vector3

func prepare(scene: Node3D, output: String) -> void:
	island = scene
	directory = output
	island.add_child(camera)
	camera.fov = REVIEW_FOV
	camera.far = 2500.0
	camera.make_current()
	for layer in island.find_children("*", "CanvasLayer", true, false):
		layer.hide()

func contacts(layout: Dictionary) -> bool:
	var route: PackedVector3Array = layout.route
	var bridge: int = layout.bridge_index
	var bridge_eye := route[bridge].lerp(route[bridge + 1], 0.5) + Vector3.UP * EYE_HEIGHT
	var needle_focus: Vector3 = layout.needle + Vector3.UP * NEEDLE_FOCUS_HEIGHT
	var survey := SummitSurvey.new(island)
	if not await landmark("sea", layout.sea_eye, layout.sea_target, survey): return false
	if not await landmark("port", route[0] + Vector3.UP * EYE_HEIGHT, layout.port_target, survey): return false
	if not await landmark("bridge", bridge_eye, layout.bridge_target, survey): return false
	if not await photograph("bridge-needle", bridge_eye, needle_focus): return false
	if not await summit_view(layout, survey): return false
	set_silhouette()
	return await photograph("silhouette", layout.sea_eye, layout.sea_target)

func summit_view(layout: Dictionary, survey: SummitSurvey) -> bool:
	var tower: Vector3 = layout.tower
	var span: Vector3 = (layout.needle - tower).slide(Vector3.UP)
	var sea: Vector3 = (layout.sea_eye - tower).slide(Vector3.UP)
	var across := span.normalized()
	var side := across.cross(Vector3.UP)
	if side.dot(sea) < 0.0: side = -side
	var outward := -across * cos(SUMMIT_OBLIQUE) + side * sin(SUMMIT_OBLIQUE)
	var distance := clampf(span.length() * 0.5, SUMMIT_RANGE.x, SUMMIT_RANGE.y)
	var eye := tower + distance * (outward + Vector3.UP * PEAK_VIEW_ELEVATION)
	var subject := tower + across * distance * PEAK_VIEW_OFFSET + Vector3.UP * PEAK_VIEW_HEIGHT
	return await landmark("summit", eye, subject, survey)

func landmark(label: String, eye: Vector3, subject: Vector3, survey: SummitSurvey) -> bool:
	var station := island.get_node("Structures/StationStructures")
	var lamp := station.get_node("LanternOptic") as MeshInstance3D
	var tower := station.get_node("GreatStoneLighthouse") as MeshInstance3D
	await island.get_tree().physics_frame
	camera.look_at_from_position(eye, subject)
	if not survey.check_sightline(camera, lamp, tower, label): return false
	return await photograph(label, eye, subject)

func photograph(label: String, eye: Vector3, subject: Vector3) -> bool:
	camera.look_at_from_position(eye, subject)
	camera.make_current()
	for frame in STATIC_WARMUP: await RenderingServer.frame_post_draw
	var path := directory.path_join(label + ".png")
	var result: int = SDR_CAPTURE.new().WritePng(island.get_tree().root, path)
	if result != OK: push_error("Could not save " + path)
	return result == OK

func set_silhouette() -> void:
	for group in ["Structures", "Sea", "Patrol"]:
		island.get_node(group).hide()
	var environment := Environment.new()
	environment.background_mode = Environment.BG_COLOR
	environment.background_color = Color.WHITE
	camera.environment = environment
	var shader := Shader.new()
	shader.code = """shader_type spatial;
render_mode unshaded, cull_disabled, fog_disabled;
varying float sea_level_height;
void vertex() { sea_level_height = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y; }
void fragment() {
	if (sea_level_height < 0.0) discard;
	ALBEDO = vec3(0.0);
}"""
	var ink := ShaderMaterial.new()
	ink.shader = shader
	for surface in island.get_node("Geology").find_children("*", "GeometryInstance3D", true, false):
		surface.material_override = ink

func prepare_film(layout: Dictionary) -> bool:
	port_focus = layout.port_target
	if Engine.physics_ticks_per_second % FILM_FPS != 0:
		push_error("Physics frequency must divide evenly into film frames.")
		return false
	return DirAccess.make_dir_recursive_absolute(directory.path_join("frames")) == OK

static func invalidate_film(output: String) -> Error:
	var manifest := output.path_join(FILM_MANIFEST)
	if not FileAccess.file_exists(manifest): return OK
	return DirAccess.remove_absolute(manifest)

func publish_film() -> Error:
	if frame_count <= 0: return ERR_INVALID_DATA
	var manifest := directory.path_join(FILM_MANIFEST)
	var pending := "%s.%d.tmp" % [manifest, OS.get_process_id()]
	var file := FileAccess.open(pending, FileAccess.WRITE)
	if file == null: return FileAccess.get_open_error()
	file.store_string(JSON.stringify({"frames": frame_count, "fps": FILM_FPS}) + "\n")
	file.flush()
	var error := file.get_error()
	file.close()
	if error != OK: return error
	return DirAccess.rename_absolute(pending, manifest)

func track_step(player: CharacterBody3D, target: Vector3, tick: int) -> bool:
	var lens := player.get_node("Lens") as Camera3D
	var eye := lens.global_position
	var forward := target - player.global_position
	forward.y = clampf(forward.y, -forward.length() * 0.25, forward.length() * 0.40)
	var elapsed := float(tick) / Engine.physics_ticks_per_second
	var pan := smoothstep(OPENING_HOLD_SECONDS, OPENING_HOLD_SECONDS + OPENING_PAN_SECONDS, elapsed)
	var aim := (port_focus - eye).normalized().slerp(forward.normalized(), pan)
	var wanted := Transform3D(Basis.IDENTITY, eye).looking_at(eye + aim * AIM_AHEAD_METERS)
	if tick == 1:
		camera.global_transform = wanted
	else:
		var blend := 1.0 - exp(-CAMERA_TURN_RATE / Engine.physics_ticks_per_second)
		camera.global_transform = Transform3D(camera.global_basis.slerp(wanted.basis, blend), eye)
	var ticks_per_image := roundi(float(Engine.physics_ticks_per_second) / FILM_FPS)
	if (tick - 1) % ticks_per_image != 0: return true
	camera.make_current()
	await RenderingServer.frame_post_draw
	return write_frame()

func write_frame() -> bool:
	var path := directory.path_join("frames/%05d.jpg" % frame_count)
	var image := island.get_viewport().get_texture().get_image()
	if image.get_format() in [Image.FORMAT_RGBH, Image.FORMAT_RGBAH]:
		image.convert(Image.FORMAT_RGB8)
		image.linear_to_srgb()
	if image.save_jpg(path, JPEG_QUALITY) != OK:
		push_error("Could not save " + path)
		return false
	frame_count += 1
	return true
