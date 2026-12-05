extends SceneTree

const TERRAIN := "res://world/voyage/legacy_watch/terrain/"
const BASALT := "res://world/voyage/legacy_watch/materials/basalt.tres"
const SEDIMENT := "res://world/voyage/legacy_watch/materials/sediment.tres"
const KELP := "res://world/voyage/legacy_watch/materials/kelp.tres"
const PROXY_DETAILS := preload("proxy_details_source.tscn")
const WOODLAND := preload("woodland.scn")
const MESH_LODS := preload("legacy_mesh_lods.gd")
const HABITAT_SURFACE := preload("legacy_habitat_surface.gd")
const CLIFF_COLUMNS := preload("res://world/voyage/island_hlod/authoring/legacy_wall_bands.gd")
const OCCLUDER := preload("legacy_occluder.gd")
const SHAFT := "res://world/lighthouse/models/Shaft.obj"
const PLANTS := "res://world/island/materials/fescue.tres"
const BED_LOD_BIAS := 0.045
const TURF_LOD_BIAS := 0.14
const KELP_DETAIL_METRES := 34.0
const KELP_MARGIN_METRES := 4.0
const SHALLOW_BED_METRES := 0.3
const CLIFF_RELIEF_ERROR_METRES := 0.052
const CLIFF_SHADOW_CELL_METRES := Vector3(20.0, 16.0, 20.0)
const CLIFF_SHADOW_LAYER := 1 << 8
const PEAT_BANK_DETAIL_METRES := 15.0
const PEAT_BANK_MARGIN_METRES := 2.0

func _initialize() -> void:
	if "--cliff-shadows-only" in OS.get_cmdline_user_args():
		for name in ["meshes/basalt_columns", "meshes/satellite_columns"]:
			var mesh := load(TERRAIN + name + ".res") as ArrayMesh
			if not bake_cliff_shadows(name, mesh.surface_get_arrays(0)):
				quit(1)
				return
		quit()
		return
	var sections := [
		["meshes/basalt_columns", BASALT, Vector2i(3, 3), 1.0],
		["meshes/satellite_columns", BASALT, Vector2i(3, 2), 1.0],
		["littoral/shelf", SEDIMENT, Vector2i(4, 4), BED_LOD_BIAS],
		["littoral/kelp", KELP, Vector2i(6, 5), 1.0],
		["meshes/vegetation", PLANTS, Vector2i(3, 3), TURF_LOD_BIAS],
	]
	for section: Array in sections:
		if not bake(section[0], section[1], section[2], section[3]):
			quit(1)
			return
	bake_meadow_turf()
	bake_proxy_details()
	var shaft := load(SHAFT) as Mesh
	assert(shaft != null, "Import the opaque lighthouse shaft before baking its occluder.")
	save_occluder("meshes/lighthouse_shaft", OCCLUDER.from_faces(shaft.get_faces()))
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


func bake_meadow_turf() -> void:
	var woodland := WOODLAND.instantiate()
	var turf := woodland.get_node("MeadowTurf") as MeshInstance3D
	var source := turf.mesh as ArrayMesh
	var material := turf.material_override as ShaderMaterial
	assert(source != null and material != null, "The LEGACY meadow archive needs its turf geometry and finish.")
	var arrays := source.surface_get_arrays(0)
	var vertices: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	var raw := RenderingServer.mesh_get_surface(source.get_rid(), 0)
	var turf_indices := separate_meadow_banks(indices, arrays[Mesh.ARRAY_TEX_UV2])
	var parts := partition(vertices, turf_indices[1], source.get_aabb(), Vector2i(4, 3))
	var sections := Node3D.new()
	sections.name = "MeadowTurf"
	var caps := section_mesh(raw, vertices, turf_indices[0])
	add_meadow_section(sections, "Caps", caps, material, 0.0)
	for i in parts.size():
		if parts[i].is_empty():
			continue
		var mesh := section_mesh(raw, vertices, parts[i])
		add_meadow_section(sections, "Banks%d" % i, mesh, material, PEAT_BANK_DETAIL_METRES)
	save_sections("meshes/meadow_turf", sections)
	sections.free()
	woodland.free()


func separate_meadow_banks(indices: PackedInt32Array, surface: PackedVector2Array) -> Array[PackedInt32Array]:
	var tops := PackedInt32Array()
	var banks := PackedInt32Array()
	for i in range(0, indices.size(), 3):
		# TurfMesh stores 1 on the grass tops and lower weights on the buried peat banks.
		if minf(surface[indices[i]].x, minf(surface[indices[i + 1]].x, surface[indices[i + 2]].x)) >= 0.999:
			tops.append_array(indices.slice(i, i + 3))
		else:
			banks.append_array(indices.slice(i, i + 3))
	assert(not tops.is_empty() and not banks.is_empty())
	return [tops, banks]


func add_meadow_section(sections: Node3D, label: String, mesh: ArrayMesh,
		material: ShaderMaterial, distance: float) -> void:
	var node := create_section(label, mesh, material, 1.0)
	node.visibility_range_end = distance
	node.visibility_range_end_margin = PEAT_BANK_MARGIN_METRES if distance > 0.0 else 0.0
	sections.add_child(node)
	node.owner = sections

func bake(name: String, material_path: String, grid: Vector2i, lod_bias: float) -> bool:
	var source := load(TERRAIN + name + ".res") as ArrayMesh
	var material := load(material_path) as ShaderMaterial
	assert(source != null and material != null, "Missing LEGACY section inputs for " + name)
	assert(source.get_surface_count() == 1 and source.surface_get_primitive_type(0) == Mesh.PRIMITIVE_TRIANGLES)
	var arrays := source.surface_get_arrays(0)
	var geometry := RenderingServer.mesh_get_surface(source.get_rid(), 0)
	var vertices: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	if material_path == KELP:
		indices = HABITAT_SURFACE.filter_fronds(arrays)
	if material_path == BASALT:
		var columns := CLIFF_COLUMNS.new(vertices, indices)
		if not columns.matches_archive():
			push_error("LEGACY cliff topology differs from the archived column layout: " + name)
			return false
		save_cliff_shadows(name, columns.shadow_mesh())
		indices = columns.coalesced_exterior_indices(CLIFF_RELIEF_ERROR_METRES)
	var sections := Node3D.new()
	sections.name = "Sections"
	var buckets := partition(vertices, indices, source.get_aabb(), grid)
	for tile in buckets.size():
		if buckets[tile].is_empty():
			continue
		var mesh := section_mesh(geometry, vertices, buckets[tile])
		var node := create_section("Section%d" % tile, mesh, material, lod_bias)
		sections.add_child(node)
		node.owner = sections
	save_sections(name, sections)
	if material_path == BASALT:
		save_occluder(name, OCCLUDER.from_cliff_sections(sections))
	print(name, ": ", sections.get_child_count(), " sections, ", indices.size() / 3, " triangles")
	sections.free()
	return true


func create_section(label: String, mesh: ArrayMesh, material: ShaderMaterial, lod_bias: float) -> MeshInstance3D:
	var section := MeshInstance3D.new()
	section.name = label
	section.material_override = material
	section.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	section.mesh = mesh
	section.lod_bias = lod_bias
	match material.resource_path:
		BASALT:
			section.mesh = cliff_foot_shading(mesh)
		SEDIMENT:
			section.mesh = MESH_LODS.stitched_heightfield(mesh, 0.55 if mesh.get_aabb().end.y < SHALLOW_BED_METRES else 1.0)
		PLANTS:
			section.mesh = MESH_LODS.make(mesh).get_mesh()
		KELP:
			section.visibility_range_end = KELP_DETAIL_METRES
			section.visibility_range_end_margin = KELP_MARGIN_METRES
	return section


func cliff_foot_shading(source: ArrayMesh) -> ArrayMesh:
	var arrays := source.surface_get_arrays(0)
	var points: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	var cap_vertices: Dictionary[int, int] = {}
	for i in range(0, indices.size(), 3):
		if not is_cliff_foot(points, indices[i], indices[i + 1], indices[i + 2]):
			continue
		for corner in range(i, i + 3):
			var vertex := indices[corner]
			if not cap_vertices.has(vertex):
				cap_vertices[vertex] = points.size() + cap_vertices.size()
			indices[corner] = cap_vertices[vertex]
	if cap_vertices.is_empty():
		return source
	for channel in Mesh.ARRAY_INDEX:
		if arrays[channel] != null and not arrays[channel].is_empty():
			arrays[channel] = append_foot_channel(arrays[channel], channel, cap_vertices, points.size())
	arrays[Mesh.ARRAY_INDEX] = indices
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh


func append_foot_channel(data: Variant, channel: int, vertices: Dictionary[int, int], count: int) -> Variant:
	assert(data.size() % count == 0)
	var stride: int = data.size() / count
	var packed: Variant = data.duplicate()
	for vertex: int in vertices:
		match channel:
			Mesh.ARRAY_NORMAL:
				packed.append(Vector3.DOWN)
			Mesh.ARRAY_TANGENT:
				packed.append_array(PackedFloat32Array([1.0, 0.0, 0.0, 1.0]))
			_:
				for part in stride:
					packed.append(data[vertex * stride + part])
	return packed


func is_cliff_foot(points: PackedVector3Array, a: int, b: int, c: int) -> bool:
	var floor_y := CLIFF_COLUMNS.FOOT_Y_METRES
	return points[a].y == floor_y and points[b].y == floor_y and points[c].y == floor_y


func bake_cliff_shadows(name: String, arrays: Array) -> bool:
	var columns := CLIFF_COLUMNS.new(arrays[Mesh.ARRAY_VERTEX], arrays[Mesh.ARRAY_INDEX])
	if not columns.matches_archive():
		push_error("LEGACY cliff topology differs from the archived column layout: " + name)
		return false
	save_cliff_shadows(name, columns.shadow_mesh())
	return true


func save_cliff_shadows(name: String, shadow: ArrayMesh) -> void:
	var faces := shadow.get_faces()
	var tiles := shadow_tiles(faces)
	var root := MeshInstance3D.new()
	root.name = "CliffShadows"
	var cells := tiles.keys()
	cells.sort()
	for cell: Vector3i in cells:
		var caster := root if root.mesh == null else MeshInstance3D.new()
		caster.layers = CLIFF_SHADOW_LAYER
		caster.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
		caster.mesh = shadow_cell(tiles[cell])
		if caster != root:
			caster.name = "Shadow_%d_%d_%d" % [cell.x, cell.y, cell.z]
			root.add_child(caster)
			caster.owner = root
	var scene := PackedScene.new()
	assert(scene.pack(root) == OK)
	var result := ResourceSaver.save(scene, TERRAIN + name + "_shadows.scn", ResourceSaver.FLAG_COMPRESS)
	assert(result == OK, "Cannot save LEGACY cliff shadows for " + name)
	print(name, ": ", cells.size(), " shadow cells, ", faces.size() / 3, " triangles")
	root.free()


func shadow_tiles(faces: PackedVector3Array) -> Dictionary[Vector3i, PackedVector3Array]:
	assert(not faces.is_empty() and faces.size() % 3 == 0)
	var tiles: Dictionary[Vector3i, PackedVector3Array] = {}
	for i in range(0, faces.size(), 3):
		var center := (faces[i] + faces[i + 1] + faces[i + 2]) / 3.0
		var cell := Vector3i((center / CLIFF_SHADOW_CELL_METRES).floor())
		if not tiles.has(cell):
			tiles[cell] = PackedVector3Array()
		for corner in 3:
			tiles[cell].append(faces[i + corner])
	return tiles


func shadow_cell(faces: PackedVector3Array) -> ArrayMesh:
	var surface := SurfaceTool.new()
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	for point in faces:
		surface.add_vertex(point)
	surface.index()
	return surface.commit()


func save_occluder(name: String, occluder: ArrayOccluder3D) -> void:
	var result := ResourceSaver.save(occluder, TERRAIN + name + "_occluder.res", ResourceSaver.FLAG_COMPRESS)
	assert(result == OK, "Cannot save LEGACY occluder for " + name)
	print(name, " occluder: ", occluder.indices.size() / 3, " triangles")

func save_sections(name: String, sections: Node3D) -> void:
	var packed := PackedScene.new()
	assert(packed.pack(sections) == OK, "Cannot pack LEGACY sections for " + name)
	var err := ResourceSaver.save(packed, TERRAIN + name + "_sections.scn", ResourceSaver.FLAG_COMPRESS)
	assert(err == OK, "Cannot save LEGACY sections for " + name + ": " + error_string(err))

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
