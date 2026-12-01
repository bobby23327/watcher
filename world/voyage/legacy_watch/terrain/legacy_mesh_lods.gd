extends RefCounted

const NORMAL_MERGE_DEGREES := 25.0


static func make(source: ArrayMesh) -> ImporterMesh:
	var importer := ImporterMesh.from_mesh(source)
	importer.generate_lods(NORMAL_MERGE_DEGREES, 0.0, [])
	return importer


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
