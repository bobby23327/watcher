extends RefCounted

const MIN_CLIFF_FACE_AREA_M2 := 0.12
const COLUMN_FOOT_METRES := -4.0


static func from_cliff_sections(sections: Node3D) -> ArrayOccluder3D:
	var faces := PackedVector3Array()
	for section: MeshInstance3D in sections.get_children():
		append_cliff_faces(faces, section.mesh.get_faces(), section.transform)
	return from_faces(faces)


static func append_cliff_faces(target: PackedVector3Array, source: PackedVector3Array, pose: Transform3D) -> void:
	assert(source.size() % 3 == 0)
	for i in range(0, source.size(), 3):
		var a := pose * source[i]
		var b := pose * source[i + 1]
		var c := pose * source[i + 2]
		if maxf(a.y, maxf(b.y, c.y)) <= COLUMN_FOOT_METRES:
			continue
		if (b - a).cross(c - a).length() * 0.5 <= MIN_CLIFF_FACE_AREA_M2:
			continue
		target.append_array(PackedVector3Array([a, b, c]))


static func from_faces(faces: PackedVector3Array) -> ArrayOccluder3D:
	assert(not faces.is_empty() and faces.size() % 3 == 0)
	var vertices := PackedVector3Array()
	var indices := PackedInt32Array()
	var seen: Dictionary[Vector3, int] = {}
	for position in faces:
		if not seen.has(position):
			seen[position] = vertices.size()
			vertices.append(position)
		indices.append(seen[position])
	var occluder := ArrayOccluder3D.new()
	occluder.set_arrays(vertices, indices)
	return occluder
