extends SceneTree

const BATCH := preload("res://world/quarters/RoomShadowBatch.cs")
const ROOM_DIR := "res://world/quarters/"
const ROOMS := {
	"service_room": [
		"MasonryLining/ServiceRoomMasonry/ServiceRoomMasonry2",
		"ElectricalMountingBoard/SwitchboardBacking/SwitchboardBacking2",
		"EmergencyCutoff/EmergencyCutoff/EmergencyCutoff2",
		"CeramicFusePanel/FuseCabinet/FuseCabinet2",
		"SpeakingTube/BrassVoicePipe/BrassVoicePipe2",
		"InspectionLamp/BulkheadLamp/BulkheadLamp2",
		"OilskinRack/OilskinAndBoots/OilskinAndBoots2",
		"SpareCable/SpareCableDrum/SpareCableDrum2",
		"FlareLocker/SignalLocker/SignalLocker2",
	],
	"watch_room": [
		"WallLining/LivingWallLining/LivingWallLining2",
		"WindowSpecimens/WindowSaltSpecimens/WindowSaltSpecimens2",
		"ObservationDesk/ObservationDesk/ObservationDesk2",
		"ObservationDesk/ChartAndOpenManual/SoundingsAndFieldManual/SoundingsAndFieldManual2",
		"ObservationDesk/Telegraph/Telegraph/Telegraph2",
		"ObservationDesk/Receiver/ValveReceiver/ValveReceiver2",
		"ObservationDesk/DeskLamp/PleatedWatchLamp/PleatedWatchLamp2",
		"IronBed/IronCot/IronCot2",
		"CoalStove/PotbellyStove/PotbellyStove2",
		"Gramophone/Gramophone/Gramophone2",
		"PushedBackChair/DeskChair/DeskChair2",
		"DutyBoard/DutyBoard/DutyBoard2",
		"Logbooks/LogbookShelf/LogbookShelf2",
	],
}

func _initialize() -> void:
	for room: String in ROOMS:
		var error := _bake(room, ROOMS[room])
		if error != OK:
			push_error("Could not bake static shadows in %s (error %s)." % [room, error])
			quit(error)
			return
	quit()

func _bake(room_name: String, fixtures: Array) -> Error:
	var room := (load(ROOM_DIR + room_name + ".tscn") as PackedScene).instantiate() as Node3D
	var paths: Array[NodePath] = []
	var surfaces := {}
	for path: String in fixtures:
		var source := room.get_node(NodePath(path)) as MeshInstance3D
		if source == null or not _is_opaque_caster(source):
			push_error("Invalid static shadow caster in %s: %s" % [room_name, path])
			room.free()
			return ERR_INVALID_DATA
		paths.append(NodePath(path))
		_append(source, _room_pose(source, room), surfaces)
	room.free()
	var batch := MeshInstance3D.new()
	batch.name = "RoomShadows"
	batch.set_script(BATCH)
	batch.set("Sources", paths)
	batch.mesh = _make_mesh(surfaces)
	batch.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
	batch.gi_mode = GeometryInstance3D.GI_MODE_DISABLED
	var scene := PackedScene.new()
	var error := scene.pack(batch)
	batch.free()
	if error != OK: return error
	print(room_name, ": baked ", paths.size(), " opaque shadow sources.")
	return ResourceSaver.save(scene, ROOM_DIR + room_name + "_shadows.scn", ResourceSaver.FLAG_COMPRESS)

func _room_pose(source: MeshInstance3D, room: Node3D) -> Transform3D:
	var pose := Transform3D.IDENTITY
	var node: Node3D = source
	while node != room:
		assert(node.visible and not node.top_level, "Shadow source must be fixed and visible within its room.")
		pose = node.transform * pose
		node = node.get_parent_node_3d()
	return pose

func _is_opaque_caster(source: MeshInstance3D) -> bool:
	if source.mesh == null or source.cast_shadow != GeometryInstance3D.SHADOW_CASTING_SETTING_ON or source.layers != 1:
		return false
	if source.mesh.get_blend_shape_count() > 0 or source.skin != null or source.material_overlay != null:
		return false
	for i in source.mesh.get_surface_count():
		var material := source.get_active_material(i) as StandardMaterial3D
		if source.mesh.surface_get_primitive_type(i) != Mesh.PRIMITIVE_TRIANGLES:
			return false
		if material == null or material.transparency != BaseMaterial3D.TRANSPARENCY_DISABLED:
			return false
		if material.no_depth_test or material.next_pass != null:
			return false
	return true

func _append(source: MeshInstance3D, pose: Transform3D, surfaces: Dictionary) -> void:
	for i in source.mesh.get_surface_count():
		var material := source.get_active_material(i) as StandardMaterial3D
		var arrays := source.mesh.surface_get_arrays(i)
		var vertices: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
		var indices := PackedInt32Array()
		if arrays[Mesh.ARRAY_INDEX] != null: indices = arrays[Mesh.ARRAY_INDEX]
		var key := material.cull_mode
		if not surfaces.has(key): surfaces[key] = PackedVector3Array()
		var group: PackedVector3Array = surfaces[key]
		var mirrored := pose.basis.determinant() < 0
		var length := vertices.size() if indices.is_empty() else indices.size()
		for corner in range(0, length, 3):
			var a := corner
			var b := corner + (2 if mirrored else 1)
			var c := corner + (1 if mirrored else 2)
			group.append(pose * vertices[a if indices.is_empty() else indices[a]])
			group.append(pose * vertices[b if indices.is_empty() else indices[b]])
			group.append(pose * vertices[c if indices.is_empty() else indices[c]])
		surfaces[key] = group

func _make_mesh(surfaces: Dictionary) -> ArrayMesh:
	var mesh := ArrayMesh.new()
	for key: int in surfaces:
		var material := StandardMaterial3D.new()
		material.cull_mode = key
		var vertices: PackedVector3Array = surfaces[key]
		var surface := SurfaceTool.new()
		surface.begin(Mesh.PRIMITIVE_TRIANGLES)
		for vertex in vertices: surface.add_vertex(vertex)
		surface.index()
		surface.set_material(material)
		surface.commit(mesh)
	return mesh
