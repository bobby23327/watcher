extends SceneTree

const TERRAIN := "res://world/voyage/legacy_watch/terrain/"
const ECOLOGY := "res://world/voyage/legacy_watch/ecology/"
const MESH_LODS := preload("legacy_mesh_lods.gd")
const HABITAT_ANCHORS := preload("legacy_habitat_anchors.gd")
const HABITAT_SURFACE := preload("legacy_habitat_surface.gd")
const GRASS_CELL_METRES := 14.0
const GRASS_FINE_METRES := 12.0
const GRASS_VISIBLE_METRES := 45.0
const PINE_FINE_METRES := 9.0
const PINE_SHADOW_METRES := 52.0
const COAST_SPECIMEN_MARGIN_METRES := 4.0
const ROCK_SPECIES := ["Barnacle", "Mussel", "Kelp"]
const COAST_SPECIMEN_DISTANCE := {
	"Barnacle": 22.0, "Mussel": 22.0, "Kelp": 31.0,
	"Pebble": 20.0, "Sand": 22.0, "Shell": 18.0, "Starfish": 18.0, "Urchin": 18.0,
}


func _initialize() -> void:
	assert(DisplayServer.get_name() != "headless", "Use Forward+ to persist the instance buffers.")
	var woodland := instantiate(TERRAIN + "woodland.scn")
	bake_woodland(woodland)
	save_scene(woodland, TERRAIN + "woodland_render.scn")
	var habitat := instantiate(ECOLOGY + "dressing.scn")
	filter_buried_specimens(habitat)
	bake_specimens(habitat)
	save_scene(habitat, ECOLOGY + "dressing_render.scn")
	quit()


func instantiate(path: String) -> Node3D:
	var scene := load(path) as PackedScene
	assert(scene != null, "Missing LEGACY ecology archive " + path)
	return scene.instantiate() as Node3D


func bake_woodland(woodland: Node3D) -> void:
	var grasses := woodland.get_node("Grasses")
	for source: MultiMeshInstance3D in grasses.get_children():
		repack_grass(source, woodland)
		source.free()
	var terrain := woodland.get_node("MeadowTurf") as MeshInstance3D
	terrain.mesh = MESH_LODS.make(terrain.mesh).get_mesh()
	terrain.lod_bias = 0.22
	terrain.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var roots := woodland.get_node("ExposedRoots") as MeshInstance3D
	roots.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var crowns: Dictionary[Mesh, ArrayMesh] = {}
	for site: Node3D in woodland.get_node("PineSites").get_children():
		var crown := site.get_node("Pine/Crown") as MeshInstance3D
		if not crowns.has(crown.mesh):
			crowns[crown.mesh] = pine_mesh(crown.mesh)
		set_pine_detail(crown, crowns[crown.mesh], woodland)


func pine_mesh(source: ArrayMesh) -> ArrayMesh:
	if source.resource_path.get_file() == "hollow_pine.res":
		# The hollow tree is built from broad fans. Keep its first reduction rather than pruning entire clusters.
		return MESH_LODS.reduced(source, 0.52)
	var low := load(source.resource_path.get_basename() + "_lod.res") as ArrayMesh
	assert(low != null, "Bake the card crowns with BakeSpecies --pine-lods first.")
	return low


func set_pine_detail(crown: MeshInstance3D, low: ArrayMesh, woodland: Node3D) -> void:
	var distant := crown.duplicate(0) as MeshInstance3D
	distant.name = "CrownDistant"
	distant.mesh = low
	distant.custom_aabb = crown.get_aabb()
	distant.visibility_range_begin = PINE_FINE_METRES
	distant.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var shadow := crown.duplicate(0) as MeshInstance3D
	shadow.name = "CrownShadows"
	shadow.mesh = low
	shadow.visibility_range_end = PINE_SHADOW_METRES
	shadow.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
	crown.visibility_range_end = PINE_FINE_METRES
	crown.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	for node: MeshInstance3D in [distant, shadow]:
		crown.get_parent().add_child(node)
		node.owner = woodland


func repack_grass(source: MultiMeshInstance3D, woodland: Node3D) -> void:
	var mesh := source.multimesh.mesh as ArrayMesh
	var reduced := MESH_LODS.reduced(mesh, 0.5)
	var cells := grass_cells(source.multimesh)
	for cell: Vector2i in cells:
		var poses: Array[Transform3D] = cells[cell]
		var origin := Vector3((cell.x + 0.5) * GRASS_CELL_METRES, 0, (cell.y + 0.5) * GRASS_CELL_METRES)
		var bounds := grass_bounds(mesh.get_aabb(), poses, origin)
		var label := "%s_%d_%d" % [source.name, cell.x, cell.y]
		if reduced == mesh:
			grass_batch(source, woodland, label, mesh, poses, origin, bounds, 0.0, GRASS_VISIBLE_METRES)
			continue
		grass_batch(source, woodland, label + "_Near", mesh, poses, origin, bounds, 0.0, GRASS_FINE_METRES)
		grass_batch(source, woodland, label, reduced, poses, origin, bounds, GRASS_FINE_METRES, GRASS_VISIBLE_METRES)


func grass_cells(batch: MultiMesh) -> Dictionary:
	var cells := {}
	assert(batch.transform_format == MultiMesh.TRANSFORM_3D and not batch.use_colors and not batch.use_custom_data)
	for i in batch.instance_count:
		var pose := batch.get_instance_transform(i)
		var cell := Vector2i(floori(pose.origin.x / GRASS_CELL_METRES), floori(pose.origin.z / GRASS_CELL_METRES))
		if not cells.has(cell):
			cells[cell] = [] as Array[Transform3D]
		cells[cell].append(pose)
	return cells


func grass_bounds(bounds: AABB, poses: Array[Transform3D], origin: Vector3) -> AABB:
	var first := poses[0]
	first.origin -= origin
	var cell_bounds := first * bounds
	for i in range(1, poses.size()):
		var pose := poses[i]
		pose.origin -= origin
		cell_bounds = cell_bounds.merge(pose * bounds)
	return cell_bounds


func grass_batch(source: MultiMeshInstance3D, woodland: Node3D, label: String, mesh: ArrayMesh,
		poses: Array[Transform3D], origin: Vector3, bounds: AABB, near: float, far: float) -> void:
	var node := source.duplicate(0) as MultiMeshInstance3D
	var batch := MultiMesh.new()
	batch.mesh = mesh
	batch.transform_format = MultiMesh.TRANSFORM_3D
	batch.instance_count = poses.size()
	batch.custom_aabb = bounds
	for i in poses.size():
		var pose := poses[i]
		pose.origin -= origin
		batch.set_instance_transform(i, pose)
	node.name = label
	node.position += source.basis * origin
	node.multimesh = batch
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.visibility_range_begin = near
	node.visibility_range_end = far
	source.get_parent().add_child(node)
	node.owner = woodland


func bake_specimens(habitat: Node3D) -> void:
	var anchors := HABITAT_ANCHORS.new()
	var removed := 0
	for specimen: MultiMeshInstance3D in habitat.get_children():
		var species := String(specimen.name).get_slice("_", 0)
		if species in ROCK_SPECIES:
			removed += keep_specimens(specimen, anchors.has_rock_contact)
			if not is_instance_valid(specimen):
				continue
		if COAST_SPECIMEN_DISTANCE.has(species):
			specimen.visibility_range_end = COAST_SPECIMEN_DISTANCE[species]
			specimen.visibility_range_end_margin = COAST_SPECIMEN_MARGIN_METRES
	print("LEGACY habitat: discarded ", removed, " specimens without rock contact.")


func filter_buried_specimens(habitat: Node3D) -> void:
	var exposure = HABITAT_SURFACE.build()
	var removed := 0
	for specimen: MultiMeshInstance3D in habitat.get_children():
		var species := String(specimen.name).get_slice("_", 0)
		if species in ["Barnacle", "Mussel", "Kelp", "Shell", "Starfish", "Urchin"]:
			removed += keep_specimens(specimen, func(pose: Transform3D) -> bool:
				return exposure.IsExposed(pose.origin, pose.basis.y.normalized()))
	print("LEGACY habitat: discarded ", removed, " buried specimens.")


func keep_specimens(specimen: MultiMeshInstance3D, keep: Callable) -> int:
	var source := specimen.multimesh
	var kept := PackedInt32Array()
	for i in source.instance_count:
		var pose := specimen.transform * source.get_instance_transform(i)
		if keep.call(pose):
			kept.append(i)
	var removed := source.instance_count - kept.size()
	if removed == 0:
		return 0
	if kept.is_empty():
		specimen.free()
		return removed
	var batch := source.duplicate() as MultiMesh
	batch.instance_count = kept.size()
	batch.custom_aabb = AABB()
	for i in kept.size():
		batch.set_instance_transform(i, source.get_instance_transform(kept[i]))
		if source.use_custom_data:
			batch.set_instance_custom_data(i, source.get_instance_custom_data(kept[i]))
		if source.use_colors:
			batch.set_instance_color(i, source.get_instance_color(kept[i]))
	specimen.multimesh = batch
	return removed


func save_scene(source: Node3D, path: String) -> void:
	var scene := PackedScene.new()
	assert(scene.pack(source) == OK, "Cannot pack " + path)
	var error := ResourceSaver.save(scene, path, ResourceSaver.FLAG_COMPRESS)
	assert(error == OK, "Cannot save " + path + ": " + error_string(error))
	source.free()
