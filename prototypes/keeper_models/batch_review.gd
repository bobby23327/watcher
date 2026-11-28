extends Node3D

const SDR_CAPTURE := preload("res://tests/SdrReferenceCapture.cs")
const FRONT := 0.0
const OBLIQUE := 38.0

@onready var assemblies: Array[Node3D] = [$Keeper, $Radio, $Lantern, $Keys, $ChestHook]
@onready var camera: Camera3D = $Camera

var assembly_bounds: Array[AABB] = []
var current_assembly := 0
var angle := OBLIQUE

func _ready() -> void:
	var clay := _material(Color(0.55, 0.57, 0.58))
	var glass := _material(Color(0.70, 0.85, 0.87, 0.23))
	glass.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	var amber := _material(Color(0.78, 0.44, 0.19))
	for assembly in assemblies:
		var parts := assembly.find_children("*", "MeshInstance3D", true, false)
		assert(not parts.is_empty(), "Expected meshes in " + str(assembly.name))
		var bounds := _mesh_bounds(parts[0])
		for part in parts:
			var mesh := part as MeshInstance3D
			bounds = bounds.merge(_mesh_bounds(mesh))
			mesh.material_override = clay
			if _in_part(mesh, $Lantern/Glass):
				mesh.material_override = glass
			elif _in_part(mesh, $Radio/Indicator) or _in_part(mesh, $Lantern/Wick):
				mesh.material_override = amber
		assembly_bounds.append(bounds)
	_focus()
	print("1–5 choose assembly, F front, R oblique, B back")
	var args := OS.get_cmdline_user_args()
	if not args.is_empty():
		await _capture(args[0])

func _material(color: Color) -> StandardMaterial3D:
	var result := StandardMaterial3D.new()
	result.albedo_color = color
	result.roughness = 0.8
	return result

func _mesh_bounds(node: MeshInstance3D) -> AABB:
	return node.global_transform * node.get_aabb()

func _in_part(mesh: Node, part: Node) -> bool:
	return mesh == part or part.is_ancestor_of(mesh)

func _unhandled_key_input(event: InputEvent) -> void:
	if not event is InputEventKey or not event.is_pressed() or event.is_echo():
		return
	var key: Key = event.keycode
	if key >= KEY_1 and key <= KEY_5:
		current_assembly = key - KEY_1
	elif key == KEY_F:
		angle = FRONT
	elif key == KEY_R:
		angle = OBLIQUE
	elif key == KEY_B:
		angle = 180.0
	else:
		return
	_focus()

func _focus() -> void:
	for i in assemblies.size():
		assemblies[i].visible = i == current_assembly
	var bounds := assembly_bounds[current_assembly]
	var largest := maxf(bounds.size.x, maxf(bounds.size.y, bounds.size.z))
	var center := bounds.get_center()
	var radians := deg_to_rad(angle)
	var rise := 0.16 if angle == OBLIQUE else 0.0
	var direction := Vector3(sin(radians), rise, cos(radians))
	camera.size = largest * 1.18
	camera.look_at_from_position(center + direction * maxf(0.06, largest * 2.4), center)

func _capture(path: String) -> void:
	var folder := ProjectSettings.globalize_path(path)
	if DirAccess.make_dir_recursive_absolute(folder) != OK:
		push_error("Could not create " + folder)
		get_tree().quit(1)
		return
	for i in assemblies.size():
		current_assembly = i
		for mode in ["front", "oblique"]:
			angle = FRONT if mode == "front" else OBLIQUE
			_focus()
			for frame in 4:
				await RenderingServer.frame_post_draw
			var name := "%s_%s.png" % [str(assemblies[i].name).to_snake_case(), mode]
			if SDR_CAPTURE.new().WritePng(get_tree().root, folder.path_join(name)) != OK:
				push_error("Could not capture " + name)
				get_tree().quit(1)
				return
	get_tree().quit()
