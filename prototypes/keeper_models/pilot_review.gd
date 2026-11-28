extends Node3D

const SDR_CAPTURE := preload("res://tests/SdrReferenceCapture.cs")
const LIGHTING := [Vector3(-54, 20, 0), Vector3(-24, -57, 0)]
const KEY_ENERGY := [0.55, 1.25]
const AMBIENT_ENERGY := [0.72, 0.52]

@onready var glove: Node3D = $Glove
@onready var bail: Node3D = $LanternBail
@onready var key: DirectionalLight3D = $Key
@onready var lighting: WorldEnvironment = $Environment

var warm := false

func _ready() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() < 2 or args.size() > 3:
		_fail("Expected -- <right-glove.glb> <lantern-bail.glb> [capture-directory].")
		return
	if not _add_candidate(glove, args[0]) or not _add_candidate(bail, args[1]):
		get_tree().quit(1)
		return
	_set_lighting(false)
	print("1 front, 2 three-quarter, 3 profile, L overcast / warm side light")
	if args.size() == 3:
		await _capture(args[2])

func _add_candidate(anchor: Node3D, path: String) -> bool:
	var document := GLTFDocument.new()
	var state := GLTFState.new()
	var error := document.append_from_file(path, state)
	if error != OK:
		push_error("Could not load %s: %s" % [path, error_string(error)])
		return false
	var model := document.generate_scene(state)
	if model == null:
		push_error("Could not instantiate " + path)
		return false
	var meshes := model.find_children("*", "MeshInstance3D", true, false)
	if meshes.is_empty():
		model.free()
		push_error("Expected a mesh in " + path)
		return false
	anchor.add_child(model)
	_print_measurements(anchor, meshes)
	return true

func _print_measurements(anchor: Node3D, meshes: Array[Node]) -> void:
	var to_anchor := anchor.global_transform.affine_inverse()
	var bounds := AABB()
	var first := true
	var triangles := 0
	for node in meshes:
		var instance := node as MeshInstance3D
		var mesh_bounds := to_anchor * instance.global_transform * instance.get_aabb()
		bounds = mesh_bounds if first else bounds.merge(mesh_bounds)
		first = false
		for surface in instance.mesh.get_surface_count():
			var arrays := instance.mesh.surface_get_arrays(surface)
			var indices = arrays[Mesh.ARRAY_INDEX]
			var count: int = indices.size() if indices != null else arrays[Mesh.ARRAY_VERTEX].size()
			@warning_ignore("integer_division")
			triangles += count / 3
	print("%s min=%s max=%s size=%s triangles=%d" %
		[anchor.name, bounds.position, bounds.end, bounds.size, triangles])

func _unhandled_key_input(event: InputEvent) -> void:
	if not event.is_pressed() or event.is_echo():
		return
	match event.keycode:
		KEY_1: _set_angle(0.0)
		KEY_2: _set_angle(40.0)
		KEY_3: _set_angle(90.0)
		KEY_L: _set_lighting(not warm)

func _set_angle(degrees: float) -> void:
	glove.rotation_degrees.y = degrees
	bail.rotation_degrees.y = degrees

func _set_lighting(enable_warm: bool) -> void:
	warm = enable_warm
	var index := int(warm)
	key.rotation_degrees = LIGHTING[index]
	key.light_color = Color(1.0, 0.80, 0.64) if warm else Color(0.84, 0.90, 1.0)
	key.light_energy = KEY_ENERGY[index]
	lighting.environment.ambient_light_energy = AMBIENT_ENERGY[index]

func _capture(folder: String) -> void:
	if RenderingServer.get_rendering_device() == null:
		_fail("Pilot review captures require a Forward+ graphics device.")
		return
	var directory := ProjectSettings.globalize_path(folder)
	if DirAccess.make_dir_recursive_absolute(directory) != OK:
		_fail("Could not create " + directory)
		return
	for shot in ["overcast", "warm"]:
		_set_lighting(shot == "warm")
		_set_angle(40.0 if warm else 0.0)
		for frame in 4:
			await RenderingServer.frame_post_draw
		var path := directory.path_join(shot + ".png")
		if SDR_CAPTURE.new().WritePng(get_tree().root, path) != OK:
			_fail("Could not save " + path)
			return
	get_tree().quit()

func _fail(message: String) -> void:
	push_error(message)
	get_tree().quit(1)
