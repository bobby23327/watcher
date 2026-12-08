extends RefCounted

const NORMAL_MERGE_DEGREES := 25.0
const PROJECTED_AREA_TOLERANCE_M2 := 0.0001
const TOPOLOGY := preload("res://world/island/authoring/terrain_lod_edges.gd")


static func make(source: ArrayMesh) -> ImporterMesh:
	var importer := ImporterMesh.from_mesh(source)
	importer.generate_lods(NORMAL_MERGE_DEGREES, 0.0, [])
	return importer


static func stitched_heightfield(source: ArrayMesh, base_fraction: float) -> ArrayMesh:
	var arrays := source.surface_get_arrays(0)
	var base_indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	var positions: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	assert(is_heightfield(positions, base_indices), "The surveyed shelf must face up.")
	var position_ids := TOPOLOGY.position_ids(positions)
	var boundary := TOPOLOGY.seams(base_indices, position_ids)
	var importer := make(source)
	var lods := {}
	for level in importer.get_surface_lod_count(0):
		var candidate := importer.get_surface_lod_indices(0, level)
		if is_heightfield(positions, candidate) and TOPOLOGY.seams(candidate, position_ids) == boundary:
			lods[importer.get_surface_lod_size(0, level)] = candidate
	for error: float in lods.keys():
		if lods[error].size() > base_indices.size() * base_fraction:
			continue
		arrays[Mesh.ARRAY_INDEX] = lods[error]
		for obsolete: float in lods.keys():
			if obsolete <= error:
				lods.erase(obsolete)
		break
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays, [], lods)
	return mesh


static func is_heightfield(positions: PackedVector3Array, indices: PackedInt32Array) -> bool:
	for i in range(0, indices.size(), 3):
		var a := positions[indices[i]]
		var ab := positions[indices[i + 1]] - a
		var ac := positions[indices[i + 2]] - a
		# The projected orientation must not allow a reduced face to fold underneath its neighbors.
		if ab.cross(ac).y * 0.5 > PROJECTED_AREA_TOLERANCE_M2:
			return false
	return true


static func reduced(source: ArrayMesh, fraction: float) -> ArrayMesh:
	# Keep explicit base meshes for MultiMesh batches. The Forward+ LOD counters omit instance multiplicity.
	assert(source.get_surface_count() == 1)
	var importer := make(source)
	var arrays := source.surface_get_arrays(0)
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	for level in importer.get_surface_lod_count(0):
		var candidate := importer.get_surface_lod_indices(0, level)
		if candidate.size() > indices.size() * fraction:
			continue
		arrays[Mesh.ARRAY_INDEX] = candidate
		var mesh := ArrayMesh.new()
		mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
		mesh.surface_set_material(0, source.surface_get_material(0))
		return mesh
	return source
