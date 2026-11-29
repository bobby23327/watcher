extends SceneTree

const SCRATCH := "res://.godot/buoy-bake/"
const OUTPUT := "res://world/voyage/marks/models/meshes/"
const LOD_NORMAL_MERGE_DEGREES := 25.0


func _initialize() -> void:
	var path := SCRATCH + "catalogue.json"
	var catalogue: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(path))
	assert(not catalogue.is_empty(), "Run build_buoys.mjs before packing the buoy meshes.")
	var materials: Dictionary[String, StandardMaterial3D] = {}
	for finish: String in catalogue.finishes:
		materials[finish] = make_material(finish, catalogue.finishes[finish], catalogue.textures)
	var directory_error := DirAccess.make_dir_recursive_absolute(OUTPUT)
	assert(directory_error == OK, "Cannot create the buoy mesh directory.")
	for mesh_name: String in catalogue.meshes:
		var mesh := make_mesh(mesh_name, catalogue.meshes[mesh_name], materials)
		save_resource(mesh_name, mesh)
	for shape_name: String in catalogue.collisions:
		var shape := ConvexPolygonShape3D.new()
		shape.points = vectors_3(catalogue.collisions[shape_name])
		save_resource(shape_name, shape)
	quit()


func make_material(finish: String, spec: Array, texture_sizes: Dictionary) -> StandardMaterial3D:
	var material := StandardMaterial3D.new()
	material.resource_name = finish
	material.albedo_color = Color.html(spec[0])
	material.metallic = float(spec[1])
	material.roughness = float(spec[2])
	if spec.size() >= 4 and not spec[3].is_empty():
		var path: String = spec[3]
		material.albedo_texture = make_texture(path, texture_sizes)
	if spec.size() >= 5 and spec[4]:
		material.cull_mode = BaseMaterial3D.CULL_DISABLED
	return material


func make_texture(path: String, sizes: Dictionary) -> Texture2D:
	if path.begins_with("res://"):
		var texture := load(path) as Texture2D
		assert(texture != null, "Import the shared dockyard tile before packing: " + path)
		return texture
	var size: Array = sizes[path]
	var bytes := FileAccess.get_file_as_bytes(SCRATCH + path + ".rgb")
	var image := Image.create_from_data(size[0], size[1], false, Image.FORMAT_RGB8, bytes)
	var mipmap_error := image.generate_mipmaps()
	assert(mipmap_error == OK, "Cannot generate mipmaps for " + path)
	return ImageTexture.create_from_image(image)


func make_mesh(mesh_name: String, surfaces: Dictionary, materials: Dictionary) -> ArrayMesh:
	var source_mesh := ImporterMesh.new()
	for finish: String in surfaces:
		var source: Dictionary = surfaces[finish]
		var arrays := []
		arrays.resize(Mesh.ARRAY_MAX)
		arrays[Mesh.ARRAY_VERTEX] = vectors_3(source.p)
		arrays[Mesh.ARRAY_NORMAL] = vectors_3(source.n)
		arrays[Mesh.ARRAY_TEX_UV] = vectors_2(source.uv)
		arrays[Mesh.ARRAY_INDEX] = clockwise(source.i)
		source_mesh.add_surface(Mesh.PRIMITIVE_TRIANGLES, arrays, [], {}, materials[finish], finish)
	source_mesh.generate_lods(LOD_NORMAL_MERGE_DEGREES, 0.0, [])
	var mesh := source_mesh.get_mesh()
	mesh.resource_name = mesh_name
	return mesh


func vectors_3(flat: Array) -> PackedVector3Array:
	var vectors := PackedVector3Array()
	vectors.resize(flat.size() / 3)
	for i in range(vectors.size()):
		var offset := i * 3
		vectors[i] = Vector3(flat[offset], flat[offset + 1], flat[offset + 2])
	return vectors


func vectors_2(flat: Array) -> PackedVector2Array:
	var vectors := PackedVector2Array()
	vectors.resize(flat.size() / 2)
	for i in range(vectors.size()):
		var offset := i * 2
		vectors[i] = Vector2(flat[offset], flat[offset + 1])
	return vectors


func clockwise(indices: Array) -> PackedInt32Array:
	var result := PackedInt32Array(indices)
	# The dockyard authoring helpers use glTF winding.
	for i in range(0, indices.size(), 3):
		result[i + 1] = indices[i + 2]
		result[i + 2] = indices[i + 1]
	return result


func save_resource(file_name: String, resource: Resource) -> void:
	var error := ResourceSaver.save(resource, OUTPUT + file_name + ".res", ResourceSaver.FLAG_COMPRESS)
	assert(error == OK, "Cannot save " + file_name)
