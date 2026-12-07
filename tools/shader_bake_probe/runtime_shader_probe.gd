extends Node

const CATALOG := "res://world/materials/runtime_shader_programs.scn"
const VOYAGE_CATALOG := "res://world/voyage/pipeline_preparation/voyage_shader_programs.scn"
const MODEL_PAINT_SOURCE := "res://world/voyage/island/jetty_pile.gdshader"
const MODEL_PAINT_PROBE := "res://tools/shader_bake_probe/RuntimeModelPaintProbe.cs"
const SETTLE_FRAMES := 3

func _ready() -> void:
	_verify.call_deferred()

func _verify() -> void:
	if RenderingServer.get_rendering_device() == null:
		_fail("A graphics RenderingDevice is required.")
		return
	_prepare_renderer()
	await RenderingServer.frame_post_draw
	var live := _prepare_live_model_paint()
	if live == null:
		_fail("The live ModelPaint sample could not be composed.")
		return
	var programs := _load_catalog(CATALOG)
	if programs == null:
		_fail("The runtime shader catalog is missing or invalid.")
		return
	var names := programs.get_resource_list()
	var prepared := _verify_model_paint(live, programs) and _prepare_programs(programs, names)
	for frame in range(SETTLE_FRAMES):
		await RenderingServer.frame_post_draw
	programs.free()
	RenderingServer.force_sync()
	if prepared:
		print("RuntimeShaderCoverage validated=%d" % names.size())
		get_tree().quit()

func _load_catalog(path: String) -> ResourcePreloader:
	var catalog := load(path) as PackedScene
	return catalog.instantiate() as ResourcePreloader if catalog != null else null

func _prepare_live_model_paint() -> ShaderMaterial:
	var probe_script := load(MODEL_PAINT_PROBE) as Script
	var source := load(MODEL_PAINT_SOURCE) as Shader
	if probe_script == null or source == null or not probe_script.can_instantiate():
		return null
	var probe: Node = probe_script.new()
	add_child(probe)
	var live := probe.call("Compose", source) as ShaderMaterial
	if live == null or live.shader == null or not live.get_rid().is_valid():
		return null
	var sample := MeshInstance3D.new()
	sample.mesh = BoxMesh.new()
	sample.position.z = -2.5
	sample.material_override = live
	probe.add_child(sample)
	RenderingServer.force_sync()
	return live

func _verify_model_paint(live: ShaderMaterial, runtime: ResourcePreloader) -> bool:
	var voyage := _load_catalog(VOYAGE_CATALOG)
	if voyage == null:
		_fail("The voyage shader catalog is missing or invalid.")
		return false
	var matched := _matches_model_paint(runtime, MODEL_PAINT_SOURCE + "/ModelPaint", live) \
		and _matches_model_paint(voyage, "jetty_pile", live)
	voyage.free()
	if not matched:
		_fail("The baked ModelPaint sample differs from the live program for " + MODEL_PAINT_SOURCE)
		return false
	print("RuntimeShaderCoverage live_model_paint=%s" % MODEL_PAINT_SOURCE)
	return true

func _matches_model_paint(catalog: ResourcePreloader, key: StringName, live: ShaderMaterial) -> bool:
	if not catalog.has_resource(key):
		return false
	var baked := catalog.get_resource(key) as ShaderMaterial
	return baked != null and baked.shader != null and baked.shader.code == live.shader.code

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
