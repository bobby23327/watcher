extends SceneTree

const BOAT := "res://game/voyage/boat/survey_boat.tscn"
const OUTPUT := "res://game/voyage/boat/boat_deck_batches.scn"
const BATCHES := preload("res://game/voyage/boat/BoatDeckBatches.cs")
# These shaders retain the authored vertex positions and use back-face culling.
const OPAQUE_SHADERS := [
	"res://game/voyage/boat/boat_plating.gdshader",
	"res://game/voyage/boat/boat_deck_wet.gdshader",
	"res://game/voyage/boat/cabin_enamel.gdshader",
	"res://game/voyage/boat/painted_fitting.gdshader",
]
const FIXED_CASTERS: Array[NodePath] = [
	^"Launch/survey_launch", ^"Launch/Outboard",
	^"BoatHookRack/AftClip", ^"BoatHookRack/AftMount",
	^"BoatHookRack/ForwardClip", ^"BoatHookRack/ForwardMount",
	^"BilgeView/Hardware",
	^"DeckDevices/AimStand", ^"DeckDevices/Lamp/Pedestal", ^"DeckDevices/Horn/Pedestal",
	^"DeckDevices/StrungCord", ^"DeckDevices/HornPull/EyeGuide",
	^"IslandBearingReceiver/Housing/ReceiverCabinet",
	^"Throttle/Foot", ^"Throttle/Column", ^"Throttle/Gate",
	^"HelmPanel/Housing", ^"HelmPanel/Mount",
	^"HelmPanel/Searchlight", ^"HelmPanel/Sounding", ^"HelmPanel/Bearing",
	^"HelmPanel/Engine", ^"HelmPanel/Wiper", ^"HelmPanel/Defrost", ^"HelmPanel/Bilge",
	^"HelmPanel/LeaveHelm",
]

const MOVING_CASTERS := {
	"Wheel": [^"Launch/SteeringWheel", [^"."]],
	"Aim": [^"DeckDevices/AimPivot", [^"Yoke", ^"Axle", ^"Grip/CrankKnob"]],
	"Horn": [^"DeckDevices/Horn/Trumpet", [^"Diaphragm", ^"Bell", ^"Lining", ^"Lip"]],
	"HookShaft": [^"BoatHookRack/BoatHook", [^"AshShaft", ^"HandGrip"]],
	"HookHead": [^"BoatHookRack/BoatHook/SlidingHead", [
		^"ExtensionShaft", ^"Ferrule", ^"HookStem", ^"HookCrown", ^"HookBend", ^"HookShoulder", ^"HookPoint",
	]],
	"HydrophoneMount": [^"HydrophoneReel", [
		^"BedPlate", ^"ForwardStand", ^"AftStand", ^"Outrigger", ^"WireGuide", ^"Fairlead",
	]],
	"HydrophoneSpool": [^"HydrophoneReel/Spool", [
		^"Drum", ^"ForwardFlange", ^"AftFlange", ^"Axle", ^"Crank", ^"Grip",
	]],
	"HydrophoneProbe": [^"HydrophoneReel/Probe", [^"Housing", ^"Collar"]],
}

func _initialize() -> void:
	var boat := (load(BOAT) as PackedScene).instantiate()
	var deck := boat.get_node(^"Deck") as Node3D
	var casters := FIXED_CASTERS.duplicate()
	var batches := Node3D.new()
	batches.name = "DeckBatches"
	batches.set_script(BATCHES)
	_add_shadow_group(batches, "FixedShadows", deck, casters)
	batches.set("Attachments", _bake_moving_shadows(batches, deck, casters))
	batches.set("ShadowSources", casters)
	var scene := PackedScene.new()
	var error := scene.pack(batches)
	if error == OK:
		error = ResourceSaver.save(scene, OUTPUT, ResourceSaver.FLAG_COMPRESS)
	boat.free()
	batches.free()
	quit(error)

func _bake_moving_shadows(batches: Node3D, deck: Node3D, casters: Array[NodePath]) -> Dictionary[NodePath, NodePath]:
	var attachments: Dictionary[NodePath, NodePath] = {}
	for label: String in MOVING_CASTERS:
		var spec: Array = MOVING_CASTERS[label]
		var anchor := deck.get_node(spec[0]) as Node3D
		var paths: Array[NodePath] = []
		paths.assign(spec[1])
		var batch_name := label + "Shadows"
		_add_shadow_group(batches, batch_name, anchor, paths)
		attachments[NodePath(batch_name)] = spec[0]
		for path: NodePath in paths:
			casters.append(deck.get_path_to(anchor.get_node(path)))
	return attachments

func _add_shadow_group(batches: Node3D, label: String, anchor: Node3D, paths: Array[NodePath]) -> void:
	var batch := MeshInstance3D.new()
	batch.name = label
	batch.mesh = _bake_shadows(anchor, paths)
	batch.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
	batch.gi_mode = GeometryInstance3D.GI_MODE_DISABLED
	batches.add_child(batch)
	batch.owner = batches

func _bake_shadows(deck: Node3D, paths: Array[NodePath]) -> ArrayMesh:
	var surfaces: Dictionary[int, SurfaceTool] = {}
	for path: NodePath in paths:
		var source := _source(deck, path)
		var pose := _local_pose(deck, source)
		for index in source.mesh.get_surface_count():
			var cull := _shadow_cull(source.get_active_material(index))
			if not surfaces.has(cull):
				var surface := SurfaceTool.new()
				var material := StandardMaterial3D.new()
				material.cull_mode = cull
				surface.begin(Mesh.PRIMITIVE_TRIANGLES)
				surface.set_material(material)
				surfaces[cull] = surface
			_append_shadow(surfaces[cull], source.mesh.surface_get_arrays(index), pose)
	for surface: SurfaceTool in surfaces.values():
		surface.index()
	return _commit(surfaces.values())

func _append_shadow(surface: SurfaceTool, arrays: Array, pose: Transform3D) -> void:
	var vertices: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX] if arrays[Mesh.ARRAY_INDEX] != null else PackedInt32Array()
	var length := vertices.size() if indices.is_empty() else indices.size()
	var corners := [0, 2, 1] if pose.basis.determinant() < 0 else [0, 1, 2]
	for triangle in range(0, length, 3):
		for corner: int in corners:
			var index := triangle + corner
			var vertex := index if indices.is_empty() else indices[index]
			surface.add_vertex(pose * vertices[vertex])

func _shadow_cull(material: Material) -> int:
	assert(material != null and material.next_pass == null)
	if material is StandardMaterial3D:
		assert(material.transparency == BaseMaterial3D.TRANSPARENCY_DISABLED and not material.no_depth_test)
		return material.cull_mode
	assert(material is ShaderMaterial and material.shader.resource_path in OPAQUE_SHADERS, str(material))
	return BaseMaterial3D.CULL_BACK

func _source(deck: Node3D, path: NodePath) -> MeshInstance3D:
	var source := deck.get_node(path) as MeshInstance3D
	assert(source.skin == null and (source.mesh is ArrayMesh or source.mesh is PrimitiveMesh), String(path))
	assert(source.cast_shadow == GeometryInstance3D.SHADOW_CASTING_SETTING_ON and source.layers == 1)
	assert(source.material_overlay == null and source.transparency == 0.0)
	if source.mesh is ArrayMesh:
		assert(source.mesh.get_blend_shape_count() == 0, String(path))
		for index in source.mesh.get_surface_count():
			assert(source.mesh.surface_get_primitive_type(index) == Mesh.PRIMITIVE_TRIANGLES)
	return source

func _local_pose(anchor: Node3D, source: Node3D) -> Transform3D:
	var pose := Transform3D.IDENTITY
	var node := source
	while node != anchor:
		assert(node.visible and not node.top_level, String(source.name))
		pose = node.transform * pose
		node = node.get_parent_node_3d()
	return pose

func _commit(surfaces: Array) -> ArrayMesh:
	var mesh := ArrayMesh.new()
	for surface: SurfaceTool in surfaces:
		surface.commit(mesh)
	return mesh
