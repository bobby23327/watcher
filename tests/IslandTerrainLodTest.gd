extends SceneTree

const TOPOLOGY := preload("res://world/island/authoring/terrain_lod_edges.gd")
const SHELF_LODS := preload("res://world/voyage/legacy_watch/terrain/legacy_mesh_lods.gd")
const WATCH := "res://world/island/window_station/rock_sections.scn"
const LEGACY := "res://world/voyage/legacy_watch/terrain/littoral/shelf_sections.scn"


func _initialize() -> void:
	var rocks := (load(WATCH) as PackedScene).instantiate()
	var shelf := (load(LEGACY) as PackedScene).instantiate()
	var levels := 0
	for rock: Node3D in rocks.get_children():
		var count := check_sections(rock)
		if count < 0 or not is_closed_rock(rock):
			quit(1)
			return
		levels += count
	var count := check_sections(shelf, true)
	if levels <= 0 or count <= 0:
		push_error("Both WATCH rock and LEGACY shelf must supply geometry LODs.")
		quit(1)
		return
	levels += count
	print("WATCH rock and LEGACY shelf: verified ", levels, " seam-preserving LODs.")
	rocks.free()
	shelf.free()
	quit()


func check_sections(root: Node, heightfield := false) -> int:
	var levels := 0
	for section: MeshInstance3D in root.get_children():
		var mesh := section.mesh
		var arrays := mesh.surface_get_arrays(0)
		var positions := TOPOLOGY.position_ids(arrays[Mesh.ARRAY_VERTEX])
		var boundary := TOPOLOGY.seams(arrays[Mesh.ARRAY_INDEX], positions)
		if heightfield and not SHELF_LODS.is_heightfield(arrays[Mesh.ARRAY_VERTEX], arrays[Mesh.ARRAY_INDEX]):
			push_error("Folded base triangles in %s/%s." % [root.name, section.name])
			return -1
		var lods := ImporterMesh.from_mesh(mesh)
		levels += lods.get_surface_lod_count(0)
		for i in lods.get_surface_lod_count(0):
			var candidate := lods.get_surface_lod_indices(0, i)
			if TOPOLOGY.seams(candidate, positions) != boundary:
				push_error("%s/%s LOD %d breaks a terrain edge." % [root.name, section.name, i])
				return -1
			if heightfield and not SHELF_LODS.is_heightfield(arrays[Mesh.ARRAY_VERTEX], candidate):
				push_error("%s/%s LOD %d folds the shelf." % [root.name, section.name, i])
				return -1
	return levels


func is_closed_rock(rock: Node3D) -> bool:
	var positions := PackedVector3Array()
	var indices := PackedInt32Array()
	for section: MeshInstance3D in rock.get_children():
		var arrays := section.mesh.surface_get_arrays(0)
		for index: int in arrays[Mesh.ARRAY_INDEX]:
			indices.append(positions.size() + index)
		for point: Vector3 in arrays[Mesh.ARRAY_VERTEX]:
			positions.append(section.transform * point)
	if TOPOLOGY.seams(indices, TOPOLOGY.position_ids(positions)).is_empty():
		return true
	push_error("WATCH rock %s has open edges across its combined sections." % rock.name)
	return false
