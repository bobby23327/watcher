extends SceneTree

const Layout := preload("site_layout.gd")
const Geology := preload("geology.gd")
const Walkway := preload("walkway.gd")
const Court := preload("tower_court.gd")
const OUTPUT := "res://world/island/meshes/"

func _initialize() -> void:
	for profile in Layout.ROUTES:
		profile.validate()
	bake_geology()
	bake_court()
	for profile in Layout.ROUTES:
		bake_route(profile)
	quit()

func bake_geology() -> void:
	var cliff := Geology.new()
	cliff.build()
	write_resource("basalt_columns", cliff.rock.commit())
	write_resource("cliff_collision", cliff.ground.commit().create_trimesh_shape())
	write_resource("vegetation", cliff.dressing.flora.commit())

func bake_court() -> void:
	var court := Court.new()
	court.build()
	write_resource("tower_paving", court.paving.commit())
	write_resource("tower_paving_collision", court.collision.commit().create_trimesh_shape())

func bake_route(profile: Resource) -> void:
	var route := Walkway.new()
	route.build(profile.waypoints, profile.railing_side, profile.cable_count, profile.masonry_seed)
	var station := String(profile.station)
	write_resource(station + "_treads", route.stairs.commit())
	write_resource(station + "_ramp", route.ramp.commit().create_trimesh_shape())
	write_resource(station + "_chain", route.lines.rail.commit())
	write_resource(station + "_cables", route.lines.cables.commit())

func write_resource(label: String, value: Resource) -> void:
	assert(value != null)
	var status := ResourceSaver.save(value, OUTPUT + label + ".res", ResourceSaver.FLAG_COMPRESS)
	assert(status == OK, "Unable to bake %s: %s" % [label, error_string(status)])
