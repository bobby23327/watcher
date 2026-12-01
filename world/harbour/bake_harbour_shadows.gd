extends "res://world/quarters/bake_room_shadows.gd"

const HARBOUR_DIR := "res://world/harbour/"
const FIXTURES := {
	"diesel_station": {
		"PowerhouseShadows": ["Powerhouse"],
		"ServiceYardShadows": ["Clothesline/YardGeometry", "FuelStore", "ProvisionStack"],
	},
	"hydrophone_bridge": {
		"SteelworkShadows": ["Steelwork"],
		"WinchShadows": ["HydrophoneWinch"],
	},
	"supply_jetty": {
		"JettyShadows": ["MasonryAndPiles"],
	},
}

func _initialize() -> void:
	for fixture: String in FIXTURES:
		_bake_fixture(fixture, FIXTURES[fixture])
	quit()

func _bake_fixture(fixture: String, groups: Dictionary) -> void:
	var source_path := HARBOUR_DIR + fixture + ".tscn"
	var source := (load(source_path) as PackedScene).instantiate() as Node3D
	for group: String in groups:
		var paths: Array[NodePath] = []
		var surfaces := {}
		for branch: String in groups[group]:
			for mesh: MeshInstance3D in source.get_node(branch).find_children("*", "MeshInstance3D", true, false):
				assert(_is_opaque_caster(mesh), "Verify the shadow material in " + str(source.get_path_to(mesh)))
				paths.append(source.get_path_to(mesh))
				_append(mesh, _room_pose(mesh, source), surfaces)
		_save_batch(group, paths, _make_mesh(surfaces))
		print(fixture, "/", group, ": ", paths.size(), " fixed meshes, ", surfaces.size(), " shadow surfaces")
	source.free()

func _save_batch(batch_name: String, paths: Array[NodePath], geometry: ArrayMesh) -> void:
	assert(not paths.is_empty() and geometry.get_surface_count() > 0)
	var batch := MeshInstance3D.new()
	batch.name = batch_name
	batch.set_script(BATCH)
	batch.set("Sources", paths)
	batch.mesh = geometry
	batch.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
	batch.gi_mode = GeometryInstance3D.GI_MODE_DISABLED
	var packed := PackedScene.new()
	assert(packed.pack(batch) == OK)
	batch.free()
	var path := HARBOUR_DIR + "shadows/" + batch_name.to_snake_case() + ".scn"
	assert(ResourceSaver.save(packed, path, ResourceSaver.FLAG_COMPRESS) == OK, "Cannot save " + path)
