extends Node

const CATALOG := "res://world/materials/runtime_shader_programs.scn"
const SETTLE_FRAMES := 3

func _ready() -> void:
	_verify.call_deferred()

func _verify() -> void:
	if RenderingServer.get_rendering_device() == null:
		_fail("A graphics RenderingDevice is required.")
		return
	_prepare_renderer()
	await RenderingServer.frame_post_draw
	var catalog := load(CATALOG) as PackedScene
	var programs := catalog.instantiate() as ResourcePreloader if catalog != null else null
	if programs == null:
		_fail("The runtime shader catalog is missing or invalid.")
		return
	var names := programs.get_resource_list()
	var prepared := _prepare_programs(programs, names)
	for frame in range(SETTLE_FRAMES):
		await RenderingServer.frame_post_draw
	programs.free()
	RenderingServer.force_sync()
	if prepared:
		print("RuntimeShaderCoverage validated=%d" % names.size())
		get_tree().quit()

func _prepare_renderer() -> void:
	# Motion vectors enable the advanced spatial group before the catalog is loaded.
	get_tree().root.use_taa = true
	var camera := Camera3D.new()
	add_child(camera)
	camera.make_current()

func _prepare_programs(programs: ResourcePreloader, names: PackedStringArray) -> bool:
	if names.is_empty():
		_fail("The runtime shader catalog contains no programs.")
		return false
	for sample in names:
		print("RuntimeShaderCoverage preparing=%s" % sample)
		var material := programs.get_resource(sample) as ShaderMaterial
		if material == null or material.shader == null or material.shader.code.is_empty() or not material.get_rid().is_valid():
			_fail("Invalid rendering resource %s." % sample)
			return false
		RenderingServer.force_sync()
	return true

func _fail(message: String) -> void:
	push_error(message)
	get_tree().quit(1)
