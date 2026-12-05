extends RefCounted

const EXPOSURE := preload("res://world/ecology/HabitatExposure.cs")
const LANDFORM := "res://world/voyage/legacy_watch/terrain/landform.tscn"
const FROND_INDICES := 30
const ROOT_END_INDEX := 2


static func build():
	var exposure = EXPOSURE.new()
	var land := (load(LANDFORM) as PackedScene).instantiate()
	for path in ["ColumnarBasalt", "Satellite/ShatteredBasalt", "Littoral/ContinentalShelf/Sections"]:
		var group := land.get_node(path) as Node3D
		var packed: PackedScene = group.get("Source")
		var sections := packed.instantiate()
		for section: MeshInstance3D in sections.get_children():
			exposure.AddMesh(section.mesh, relative_pose(group, land) * section.transform)
		sections.free()
	var talus := land.get_node("Littoral/BasaltTalus") as MeshInstance3D
	exposure.AddMesh(talus.mesh, relative_pose(talus, land))
	land.free()
	return exposure


static func filter_fronds(arrays: Array) -> PackedInt32Array:
	var exposure = build()
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	var positions: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var flex: PackedVector2Array = arrays[Mesh.ARRAY_TEX_UV2]
	assert(indices.size() % FROND_INDICES == 0, "Unexpected LEGACY kelp archive length.")
	var result := PackedInt32Array()
	for first in range(0, indices.size(), FROND_INDICES):
		var a := indices[first]
		var b := indices[first + ROOT_END_INDEX]
		assert(flex[a].x == 0.0 and flex[b].x == 0.0, "A LEGACY frond must begin at its fixed foot.")
		var root := (positions[a] + positions[b]) * 0.5
		if exposure.IsExposed(root, Vector3.UP):
			result.append_array(indices.slice(first, first + FROND_INDICES))
	print("LEGACY kelp: discarded ", (indices.size() - result.size()) / FROND_INDICES, " buried fronds.")
	return result


static func relative_pose(node: Node3D, root: Node) -> Transform3D:
	var pose := Transform3D.IDENTITY
	while node != root:
		pose = node.transform * pose
		node = node.get_parent() as Node3D
	return pose
