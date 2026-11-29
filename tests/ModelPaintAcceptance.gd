extends Node3D

const SWATCHES := preload("res://tests/ModelPaintSwatches.gd")
const SDR := preload("res://tests/SdrReferenceCapture.cs")
const OUTPUT := "res://.godot/model-paint/"
const FRAME := Vector2i(960, 540)
const FOCUS := Vector3(0.0, 0.88, 0.0)
const BASE_EYE := Vector3(0.0, 2.40, 7.0)
const LEFT_LIGHT := Vector3(-4.5, 4.0, 3.6)
const RIGHT_LIGHT := Vector3(4.5, 4.0, 3.6)

@onready var lens: Camera3D = $Lens
@onready var sun: DirectionalLight3D = $Sun
@onready var lamp: OmniLight3D = $Lamp
var vessel: Node3D
var porcelain: MeshInstance3D
var terracotta: MeshInstance3D
var service: Node
var sdr := SDR.new()

func _ready() -> void:
	run.call_deferred()

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("Model paint acceptance needs Forward+.")
		return
	if DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(OUTPUT)) != OK:
		fail("Cannot create " + OUTPUT)
		return
	set_up()
	service = get_node_or_null("/root/ModelPaint")
	if "--native-only" in OS.get_cmdline_user_args():
		if service: service.SetEnabled(false)
		await shot("native")
		get_tree().quit()
		return
	if not service or not service.has_method("SetEnabled"):
		fail("The project's automatic ModelPaint entry point must be enabled.")
		return
	await compare_surface_light()

func compare_surface_light() -> void:
	var automatic := await shot("")
	service.SetEnabled(false)
	var native := await shot("native")
	vessel.rotate_y(PI / 2)
	var native_turned := await shot("")
	vessel.rotate_y(-PI / 2)
	service.SetEnabled(true)
	var painted := await shot("sun-left")
	if difference(automatic, painted, patch(Vector3(0, 0.92, 0.61), 28)) > 0.002:
		fail("A new model did not receive paint before the first switch.")
		return
	if not check_swatches(native, painted): return
	if not await check_motion(native, native_turned, painted): return
	if not await check_live_edits(painted): return
	if not await check_lights(painted): return
	if not await check_reparented_surface(): return
	lens.look_at_from_position(Vector3(2.0, 2.65, 6.7), FOCUS)
	await shot("orbit")
	print("Model paint acceptance passed. Output ", ProjectSettings.globalize_path(OUTPUT))
	get_tree().quit()

func check_reparented_surface() -> bool:
	var holder := Node3D.new()
	add_child(holder)
	var surface := SurfaceTool.new()
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	for vertex in [Vector3.ZERO, Vector3.RIGHT, Vector3.FORWARD]: surface.add_vertex(vertex)
	var mesh := surface.commit()
	var item := MeshInstance3D.new()
	item.mesh = mesh
	item.hide()
	add_child(item)
	await RenderingServer.frame_post_draw
	var painted := RenderingServer.mesh_surface_get_material(mesh.get_rid(), 0)
	item.reparent(holder)
	if not painted.is_valid() or RenderingServer.mesh_surface_get_material(mesh.get_rid(), 0) != painted:
		fail("Moving a mesh inside the scene removed its paint binding.")
		return false
	holder.remove_child(item)
	await RenderingServer.frame_post_draw
	item.free()
	holder.queue_free()
	if RenderingServer.mesh_surface_get_material(mesh.get_rid(), 0).is_valid():
		fail("A mesh leaving the scene kept its paint binding.")
		return false
	return true

func set_up() -> void:
	var window := get_window()
	window.hdr_output_requested = false
	window.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	window.size = FRAME
	window.msaa_3d = Viewport.MSAA_2X
	lens.look_at_from_position(BASE_EYE, FOCUS)
	sun.look_at_from_position(LEFT_LIGHT, Vector3.ZERO)
	SWATCHES.floor_mesh(self)
	porcelain = SWATCHES.unglazed(self)
	terracotta = SWATCHES.terracotta_jar(self)
	SWATCHES.samples(self)
	vessel = SWATCHES.gltf_bottle()
	add_child(vessel)

func shot(label: String) -> Image:
	for frame in 8: await RenderingServer.frame_post_draw
	var image: Image = sdr.Read(get_window())
	if not label.is_empty():
		var path := OUTPUT.path_join(label + ".png")
		if image.save_png(path) != OK: fail("Cannot save " + path)
	return image

func patch(point: Vector3, half_size := 13) -> Rect2i:
	var middle := Vector2i(lens.unproject_position(to_global(point)).round())
	return Rect2i(middle - Vector2i(half_size, half_size), Vector2i.ONE * (2 * half_size + 1))

func difference(a: Image, b: Image, area: Rect2i) -> float:
	var total := 0.0
	for y in range(area.position.y, area.end.y):
		for x in range(area.position.x, area.end.x):
			var delta := a.get_pixel(x,y) - b.get_pixel(x,y)
			total += absf(delta.r) + absf(delta.g) + absf(delta.b)
	return total / (3.0 * area.get_area())

func mean_light(frame: Image, area: Rect2i) -> float:
	var total := 0.0
	for y in range(area.position.y, area.end.y):
		for x in range(area.position.x, area.end.x):
			total += frame.get_pixel(x,y).get_luminance()
	return total / area.get_area()

func check_swatches(native: Image, painted: Image) -> bool:
	var surfaces := {
		"default porcelain": patch(Vector3(-1.68, 0.67, 0.63), 25),
		"glTF textured glaze": patch(Vector3(0, 0.92, 0.61), 28),
		"glTF brass rim": patch(Vector3(0, 1.85, 0.22), 5),
		"custom diffuse": patch(Vector3(1.70, 0.61, 0.32), 23),
		"instanced stones": patch(Vector3(1.40, 0.16, 1.11), 7),
		"material override": patch(Vector3(-1.55, 0, 1.3), 13)
	}
	for label: String in surfaces:
		var change := difference(native, painted, surfaces[label])
		print("Model paint ", label, " mean RGB change=", change)
		if change < 0.0015: return fail(label + " did not pick up surface paint.")
	return true

func check_motion(native: Image, native_turned: Image, painted: Image) -> bool:
	var body := patch(Vector3(0, 0.91, 0.55), 31)
	vessel.rotate_y(PI / 2)
	var turned := await shot("model-turned")
	var native_change := difference(native, native_turned, body)
	var painted_change := difference(painted, turned, body)
	if painted_change < native_change + 0.0015:
		return fail("Turning the rotationally symmetric pot did not turn its brush marks.")
	vessel.rotate_y(-PI / 2)
	# Translate the light, geometry and camera together so the projected surface point stays identical.
	position = Vector3(8.25, 0.0, -5.75)
	var translated := await shot("")
	var moved := difference(painted, translated, body)
	position = Vector3.ZERO
	print("Model paint pot: native turn=", native_change, ", painted turn=", painted_change, ", rigid translation=", moved)
	return moved < 0.004 or fail("Pigment drifted as camera and model translated together.")

func check_live_edits(painted: Image) -> bool:
	var original := terracotta.get_active_material(0) as ShaderMaterial
	if not original: return fail("The author must still be able to change the shader material.")
	var colour: Variant = original.get_shader_parameter("fired_clay")
	original.set_shader_parameter("fired_clay", Color("#477aae"))
	var blue := await shot("")
	original.set_shader_parameter("fired_clay", colour)
	if difference(painted, blue, patch(Vector3(1.70, 0.61, 0.32))) < 0.07:
		return fail("A live edit of the original shader uniform did not reach the painted surface.")
	return await check_replacement()

func check_replacement() -> bool:
	var replacement := SWATCHES.standard(Color("#4a609b"), 0.88)
	porcelain.material_override = replacement
	var plain := await shot("")
	replacement.albedo_color = Color("#a45137")
	var repainted := await shot("")
	var bowl := patch(Vector3(-1.68, 0.67, 0.63), 25)
	if difference(plain, repainted, bowl) < 0.07: return fail("The source albedo stopped updating.")
	var normal := Image.create_empty(4, 4, false, Image.FORMAT_RGB8)
	normal.fill(Color(0.86, 0.44, 0.84))
	replacement.normal_texture = ImageTexture.create_from_image(normal)
	replacement.normal_enabled = true
	var new_paint := await shot("")
	if difference(repainted, new_paint, bowl) < 0.024:
		return fail("A new normal map did not change the painted light response.")
	service.SetEnabled(false)
	var new_native := await shot("")
	service.SetEnabled(true)
	porcelain.material_override = null
	await shot("")
	return difference(new_paint, new_native, patch(Vector3(-1.68, 0.67, 0.63), 25)) > 0.0015 or fail("A replacement material missed automatic paint.")

func check_lights(painted: Image) -> bool:
	var left := patch(Vector3(-1.99, 0.67, 0.58), 12)
	var right := patch(Vector3(-1.37, 0.67, 0.58), 12)
	sun.look_at_from_position(RIGHT_LIGHT, Vector3.ZERO)
	var relit := await shot("sun-right")
	var first := mean_light(painted,left) - mean_light(painted,right)
	var second := mean_light(relit,left) - mean_light(relit,right)
	if first < 0.04 or second > -0.04: return fail("Turning the sun did not reverse the shaded hemisphere.")
	sun.hide()
	var ambient := await shot("")
	lamp.show()
	var warm := await shot("local-lamp")
	var gain := difference(warm, ambient, patch(Vector3(1.70, 0.61, 0.32), 23))
	print("Model paint hemisphere difference=", first, " / ", second, "; point lamp change=", gain)
	lamp.hide()
	sun.show()
	return gain > 0.025 or fail("The painted clay lost local light response.")

func fail(message: String) -> bool:
	push_error(message)
	get_tree().quit(1)
	return false
