extends SceneTree

const TERRAIN := "res://world/voyage/legacy_watch/terrain/"
const BASALT := "res://world/voyage/legacy_watch/materials/basalt.tres"
const SEDIMENT := "res://world/voyage/legacy_watch/materials/sediment.tres"
const PROXY_DETAILS := preload("proxy_details_source.tscn")

func _initialize() -> void:
	bake("meshes/basalt_columns", BASALT, Vector2i(3, 2))
	bake("meshes/satellite_columns", BASALT, Vector2i(2, 2))
	bake("littoral/shelf", SEDIMENT, Vector2i(4, 4))
	bake_proxy_details()
	quit()

func bake_proxy_details() -> void:
	var source := PROXY_DETAILS.instantiate()
	var materials: Dictionary[Material, SurfaceTool] = {}
	for part: MeshInstance3D in source.get_children():
		var material := part.mesh.surface_get_material(0)
		assert(material != null and part.mesh.get_surface_count() == 1)
		if not materials.has(material):
			var surface := SurfaceTool.new()
			surface.begin(Mesh.PRIMITIVE_TRIANGLES)
			surface.set_material(material)
			materials[material] = surface
		materials[material].append_from(part.mesh, 0, part.transform)
	var mesh := ArrayMesh.new()
	for surface: SurfaceTool in materials.values():
		surface.commit(mesh)
	var err := ResourceSaver.save(mesh, TERRAIN + "proxy_details.res", ResourceSaver.FLAG_COMPRESS)
	assert(err == OK, "Cannot save LEGACY proxy details: " + error_string(err))
	print("Proxy details: ", mesh.get_surface_count(), " material surfaces")
	source.free()

func bake(name: String, material_path: String, grid: Vector2i) -> void:
	var source := load(TERRAIN + name + ".res") as ArrayMesh
	var material := load(material_path) as ShaderMaterial
	assert(source != null and material != null, "Missing LEGACY section inputs for " + name)
	assert(source.get_surface_count() == 1 and source.surface_get_primitive_type(0) == Mesh.PRIMITIVE_TRIANGLES)
	var sections := Node3D.new()
	sections.name = "Sections"
	var arrays := source.surface_get_arrays(0)
	var geometry := RenderingServer.mesh_get_surface(source.get_rid(), 0)
	var vertices: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	var buckets := partition(vertices, indices, source.get_aabb(), grid)
	for tile in buckets.size():
		if buckets[tile].is_empty():
			continue
		var node := MeshInstance3D.new()
		node.name = "Section%d" % tile
		node.mesh = section_mesh(geometry, vertices, buckets[tile])
		node.material_override = material
		sections.add_child(node)
		node.owner = sections
	var packed := PackedScene.new()
	assert(packed.pack(sections) == OK, "Cannot pack LEGACY sections for " + name)
	var err := ResourceSaver.save(packed, TERRAIN + name + "_sections.scn", ResourceSaver.FLAG_COMPRESS)
	assert(err == OK, "Cannot save LEGACY sections for " + name + ": " + error_string(err))
	print(name, ": ", sections.get_child_count(), " sections, ", indices.size() / 3, " triangles")
	sections.free()

func partition(vertices: PackedVector3Array, indices: PackedInt32Array, bounds: AABB,
		grid: Vector2i) -> Array[PackedInt32Array]:
	assert(indices.size() > 0 and indices.size() % 3 == 0)
	var buckets: Array[PackedInt32Array] = []
	buckets.resize(grid.x * grid.y)
	for i in range(0, indices.size(), 3):
		var point := (vertices[indices[i]] + vertices[indices[i + 1]] + vertices[indices[i + 2]]) / 3.0
		var relative := (point - bounds.position) / bounds.size
		var x := clampi(floori(relative.x * grid.x), 0, grid.x - 1)
		var z := clampi(floori(relative.z * grid.y), 0, grid.y - 1)
		var tile := x + z * grid.x
		buckets[tile].append(indices[i])
		buckets[tile].append(indices[i + 1])
		buckets[tile].append(indices[i + 2])
	return buckets

func section_mesh(source: Dictionary, vertices: PackedVector3Array, triangles: PackedInt32Array) -> ArrayMesh:
	var unique := PackedInt32Array()
	var indices := PackedInt32Array()
	indices.resize(triangles.size())
	var remap := {}
	var bounds := AABB(vertices[triangles[0]], Vector3.ZERO)
	for i in triangles.size():
		var vertex := triangles[i]
		if not remap.has(vertex):
			remap[vertex] = unique.size()
			unique.append(vertex)
			bounds = bounds.expand(vertices[vertex])
		indices[i] = remap[vertex]
	var data := section_buffers(source, unique, indices, bounds)
	var mesh := ArrayMesh.new()
	# Use the resource's serialized surface to avoid quantizing the normals and tangents again.
	mesh.set("_surfaces", [data])
	assert(mesh.get_surface_count() == 1)
	return mesh

func section_buffers(source: Dictionary, vertices: PackedInt32Array, indices: PackedInt32Array, bounds: AABB) -> Dictionary:
	var format: int = source.format
	var count: int = source.vertex_count
	assert(not source.has("lods") and not source.has("skin_data") and not source.has("blend_shapes"))
	assert((format & Mesh.ARRAY_FLAG_COMPRESS_ATTRIBUTES) == 0, "Partitioning requires mesh-local positions")
	var vertex_stride := RenderingServer.mesh_surface_get_format_vertex_stride(format, count)
	var normal_stride := RenderingServer.mesh_surface_get_format_normal_tangent_stride(format, count)
	var attribute_stride := RenderingServer.mesh_surface_get_format_attribute_stride(format, count)
	var normal_offset := vertex_stride * count
	assert(source.vertex_data.size() == (vertex_stride + normal_stride) * count)
	assert(source.attribute_data.size() == attribute_stride * count)
	var vertex_data := select_records(source.vertex_data, vertices, 0, vertex_stride)
	vertex_data.append_array(select_records(source.vertex_data, vertices, normal_offset, normal_stride))
	var data := source.duplicate()
	data.vertex_count = vertices.size()
	data.vertex_data = vertex_data
	data.attribute_data = select_records(source.attribute_data, vertices, 0, attribute_stride)
	data.index_count = indices.size()
	data.index_data = encode_indices(indices, RenderingServer.mesh_surface_get_format_index_stride(format, vertices.size()))
	data.aabb = bounds
	return data

func select_records(source: PackedByteArray, records: PackedInt32Array, start: int, stride: int) -> PackedByteArray:
	var selected := PackedByteArray()
	selected.resize(records.size() * stride)
	for i in records.size():
		for byte in stride:
			selected[i * stride + byte] = source[start + records[i] * stride + byte]
	return selected

func encode_indices(indices: PackedInt32Array, stride: int) -> PackedByteArray:
	if stride == 4:
		return indices.to_byte_array()
	assert(stride == 2)
	var data := PackedByteArray()
	data.resize(indices.size() * stride)
	for i in indices.size():
		data.encode_u16(i * stride, indices[i])
	return data
