extends SceneTree

const ROCKS := preload("res://prototypes/twin_review/erosion/window.glb")
const SKYLIGHT := preload("res://world/island/window_station/terrain_skylight.res")
const OUTPUT := "res://world/island/window_station/rock_sections.scn"
const CELL_METERS := Vector3(40, 32, 40)
const SECTION_MIN_TRIANGLES := 20000

func _initialize() -> void:
	var rocks := ROCKS.instantiate()
	var root := Node3D.new()
	root.name = "RockSections"
	for rock: MeshInstance3D in rocks.find_children("*", "MeshInstance3D"):
		assert(rock.transform.is_equal_approx(Transform3D.IDENTITY))
		assert(rock.mesh.get_surface_count() == 1)
		if rock.mesh.surface_get_array_index_len(0) / 3 < SECTION_MIN_TRIANGLES: continue
		var source: ArrayMesh = SKYLIGHT.UnwrappedMeshes.get(NodePath("Geology/" + str(rock.name)), rock.mesh)
		build_sections(root, rock.name, source)
	rocks.free()
	assert(root.get_child_count() > 0, "No large WATCH rocks were found.")
	var packed := PackedScene.new()
	var status := packed.pack(root)
	if status == OK: status = ResourceSaver.save(packed, OUTPUT, ResourceSaver.FLAG_COMPRESS)
	root.free()
	if status != OK: push_error("Could not bake WATCH rock sections: " + error_string(status))
	quit(status)

func build_sections(root: Node3D, label: StringName, source: ArrayMesh) -> void:
	var group := Node3D.new()
	group.name = label
	root.add_child(group)
	group.owner = root
	var arrays := source.surface_get_arrays(0)
	var cells := triangle_cells(arrays[Mesh.ARRAY_VERTEX], arrays[Mesh.ARRAY_INDEX])
	var keys := cells.keys()
	keys.sort()
	var lod_count := 0
	for key: Vector3i in keys:
		var vertices := extract_cell(arrays, cells[key])
		var lods := section_lods(vertices)
		var instance := MeshInstance3D.new()
		instance.name = "Section_%d_%d_%d" % [key.x, key.y, key.z]
		instance.mesh = ArrayMesh.new()
		instance.mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, vertices, [], lods)
		instance.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		group.add_child(instance)
		instance.owner = root
		lod_count += lods.size()
	print("WATCH rock %s: %d triangles, %d sections, %d LODs." % [label,
		arrays[Mesh.ARRAY_INDEX].size() / 3, keys.size(), lod_count])

func triangle_cells(positions: PackedVector3Array, indices: PackedInt32Array) -> Dictionary[Vector3i, Array]:
	var cells: Dictionary[Vector3i, Array] = {}
	for i in range(0, indices.size(), 3):
		var a := indices[i]
		var b := indices[i + 1]
		var c := indices[i + 2]
		var centroid := (positions[a] + positions[b] + positions[c]) / 3.0
		var cell := Vector3i((centroid / CELL_METERS).floor())
		if not cells.has(cell): cells[cell] = []
		cells[cell].append(a)
		cells[cell].append(b)
		cells[cell].append(c)
	return cells

func extract_cell(arrays: Array, source_indices: Array) -> Array:
	var compact: Dictionary[int, int] = {}
	var vertices := PackedInt32Array()
	var indices := PackedInt32Array()
	for prev: int in source_indices:
		if not compact.has(prev):
			compact[prev] = vertices.size()
			vertices.append(prev)
		indices.append(compact[prev])
	var result := []
	result.resize(Mesh.ARRAY_MAX)
	var count: int = arrays[Mesh.ARRAY_VERTEX].size()
	for channel in Mesh.ARRAY_INDEX:
		if arrays[channel] == null: continue
		result[channel] = copy_samples(arrays[channel], vertices, count)
	result[Mesh.ARRAY_INDEX] = indices
	return result

func copy_samples(data: Variant, vertices: PackedInt32Array, count: int) -> Variant:
	assert(data.size() % count == 0)
	var stride: int = data.size() / count
	var result: Variant = data.duplicate()
	result.resize(vertices.size() * stride)
	for i in vertices.size():
		for part in stride:
			result[i * stride + part] = data[vertices[i] * stride + part]
	return result

func section_lods(arrays: Array) -> Dictionary:
	var importer := ImporterMesh.new()
	importer.add_surface(Mesh.PRIMITIVE_TRIANGLES, arrays)
	importer.generate_lods(60.0, 0.0, [])
	var shared := position_ids(arrays[Mesh.ARRAY_VERTEX])
	var baseline := boundary_edges(arrays[Mesh.ARRAY_INDEX], shared)
	var result := {}
	for i in importer.get_surface_lod_count(0):
		var indices := importer.get_surface_lod_indices(0, i)
		# Preserve stitched edges even when the neighboring render section selects a different LOD.
		if boundary_edges(indices, shared) != baseline: break
		result[importer.get_surface_lod_size(0, i)] = indices
	return result

func position_ids(positions: PackedVector3Array) -> PackedInt32Array:
	var ids: Dictionary[Vector3, int] = {}
	var result := PackedInt32Array()
	for position in positions:
		if not ids.has(position): ids[position] = ids.size()
		result.append(ids[position])
	return result

func boundary_edges(indices: PackedInt32Array, shared: PackedInt32Array) -> Dictionary[Vector2i, bool]:
	var edges: Dictionary[Vector2i, bool] = {}
	for i in range(0, indices.size(), 3):
		var a := shared[indices[i]]
		var b := shared[indices[i + 1]]
		var c := shared[indices[i + 2]]
		for edge: Vector2i in [edge_key(a, b), edge_key(b, c), edge_key(c, a)]:
			if not edges.erase(edge): edges[edge] = true
	return edges

func edge_key(a: int, b: int) -> Vector2i:
	return Vector2i(mini(a, b), maxi(a, b))
