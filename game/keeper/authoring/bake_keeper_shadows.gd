extends SceneTree
# Run with tools/godot.ps1 --headless --script res://game/keeper/authoring/bake_keeper_shadows.gd after importing.

const KEEPER := "res://game/keeper/"
const LANTERN_FRAME := preload("res://game/keeper/keeper_finish.tres")
const UNIFORM_ERROR_M := 0.0085
const GLOVE_ERROR_M := 0.0018
const HEAD_ERROR_M := 0.0021
const HAT_ERROR_M := 0.0015
const LANTERN_ERROR_M := 0.0011
const NORMAL_MERGE_ANGLE := 25.0
const INFLUENCES_PER_VERTEX := 4


func _initialize() -> void:
	for bake in [_bake_body, _bake_head, _bake_lantern]:
		var error: Error = bake.call()
		if error != OK:
			push_error("Could not %s (error %s)." % [bake.get_method(), error])
			quit(error)
			return
	quit()


func _bake_body() -> Error:
	var model := _instantiate("keeper_skin")
	var rig := model.get_node("Skeleton3D")
	var uniform := rig.get_node("Uniform") as MeshInstance3D
	var left := rig.get_node("LeftGlove") as MeshInstance3D
	var right := rig.get_node("RightGlove") as MeshInstance3D
	if uniform.skin == null or uniform.skin != left.skin or uniform.skin != right.skin:
		model.free()
		return ERR_INVALID_DATA
	var surface := _surface()
	_simplify(surface, uniform.mesh, UNIFORM_ERROR_M)
	_simplify(surface, left.mesh, GLOVE_ERROR_M)
	_simplify(surface, right.mesh, GLOVE_ERROR_M)
	var caster := _caster("BodyShadow", surface)
	# Keep the original named binds because the shadow follows the same animated skeleton.
	caster.skin = uniform.skin.duplicate()
	caster.skeleton = NodePath("..")
	model.free()
	return _save(caster, "keeper_body_shadow")


func _bake_head() -> Error:
	var head := _instantiate("keeper_head")
	var hat := _instantiate("keeper_hat")
	var surface := _surface()
	_simplify(surface, (head.get_node("keeper_head") as MeshInstance3D).mesh, HEAD_ERROR_M)
	_simplify(surface, (hat.get_node("keeper_hat") as MeshInstance3D).mesh, HAT_ERROR_M)
	# The patrol lens culls the display meshes' layer before collecting shadow casters.
	var caster := _caster("HeadShadow", surface)
	head.free()
	hat.free()
	return _save(caster, "keeper_head_shadow")


func _bake_lantern() -> Error:
	var lantern := _instantiate("items/lantern")
	var housing := lantern.get_node("Housing") as MeshInstance3D
	var surface := _surface()
	if housing.mesh.surface_get_material(0) != LANTERN_FRAME:
		lantern.free()
		return ERR_INVALID_DATA
	# The clear globe transmits light, and the flame sits at the light's origin.
	_simplify(surface, housing.mesh, LANTERN_ERROR_M)
	lantern.free()
	return _save(_caster("LanternShadow", surface), "items/lantern_shadow")


func _instantiate(source: String) -> Node3D:
	return (load(KEEPER + source + ".glb") as PackedScene).instantiate() as Node3D


func _surface() -> SurfaceTool:
	var surface := SurfaceTool.new()
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	return surface


func _simplify(target: SurfaceTool, mesh: Mesh, error_m: float) -> void:
	var arrays := mesh.surface_get_arrays(0)
	# Shadow silhouettes only depend on position. Flat attributes keep shading from steering simplification.
	var normals := PackedVector3Array()
	normals.resize(arrays[Mesh.ARRAY_VERTEX].size())
	normals.fill(Vector3.UP)
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_COLOR] = null
	var importer := ImporterMesh.new()
	importer.add_surface(Mesh.PRIMITIVE_TRIANGLES, arrays)
	importer.generate_lods(NORMAL_MERGE_ANGLE, 0.0, [])
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	var original_count := indices.size()
	for lod in importer.get_surface_lod_count(0):
		if importer.get_surface_lod_size(0, lod) > error_m:
			break
		indices = importer.get_surface_lod_indices(0, lod)
	_append(target, arrays, indices)
	print("Shadow triangles: %d → %d" % [original_count / 3, indices.size() / 3])


func _append(target: SurfaceTool, arrays: Array, indices: PackedInt32Array) -> void:
	for vertex in indices:
		if arrays[Mesh.ARRAY_BONES] != null:
			var offset := vertex * INFLUENCES_PER_VERTEX
			target.set_bones(arrays[Mesh.ARRAY_BONES].slice(offset, offset + INFLUENCES_PER_VERTEX))
			target.set_weights(arrays[Mesh.ARRAY_WEIGHTS].slice(offset, offset + INFLUENCES_PER_VERTEX))
		target.add_vertex(arrays[Mesh.ARRAY_VERTEX][vertex])


func _caster(caster_name: String, surface: SurfaceTool) -> MeshInstance3D:
	var caster := MeshInstance3D.new()
	caster.name = caster_name
	surface.index()
	caster.mesh = surface.commit()
	caster.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
	caster.gi_mode = GeometryInstance3D.GI_MODE_DISABLED
	return caster


func _save(caster: MeshInstance3D, file_name: String) -> Error:
	var scene := PackedScene.new()
	var error := scene.pack(caster)
	caster.free()
	if error != OK:
		return error
	return ResourceSaver.save(scene, KEEPER + file_name + ".scn", ResourceSaver.FLAG_COMPRESS)
