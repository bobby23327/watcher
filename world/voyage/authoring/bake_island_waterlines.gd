extends SceneTree

const ROOT := "res://world/voyage/"
const SURVEYS := {
	"island/kittiwake": 384,
	"shoals/spit_shoal/spit_shoal": 440,
	"shoals/wrack_cove/wrack_cove": 560,
	"shoals/shoal_atoll/shoal_atoll": 640,
}
const CELL_METERS := 1.0
const LEGACY_CELL_METERS := 0.25
const LEGACY_SIDE := 640
const LEGACY_ROOT := ROOT + "legacy_watch/terrain/"
const LEGACY_GROUND := [
	"CliffCollision/CliffFacesAndCaps",
	"Satellite/RockCollision/JointedCliffs",
	"Littoral/ContinentalShelf/WalkableBed/Bathymetry",
	"Littoral/BasaltTalus/BoulderBody/RockFaces",
]
const OFFSHORE_ELEVATION := -48.0
const SEAM_TOLERANCE := 0.00001
const WRECK_SOLIDS := &"wreck_solids"


func _initialize() -> void:
	var check := "--check" in OS.get_cmdline_user_args()
	var shoals_only := "--shoals-only" in OS.get_cmdline_user_args()
	for survey: String in SURVEYS:
		if shoals_only and not survey.begins_with("shoals/"):
			continue
		_bake(ROOT + survey, SURVEYS[survey], check)
	if not shoals_only:
		_bake_legacy(check)
	quit()


func _bake(stem: String, side: int, check: bool) -> void:
	var source := load(stem + "_collision.tres") as ConcavePolygonShape3D
	var ground := _new_ground(side)
	_paint(ground, CELL_METERS, source, Transform3D.IDENTITY)
	if stem.begins_with(ROOT + "shoals/"):
		# Wrecks need a solid section at the sampled tide, with open water below elevated pieces.
		ground.set_meta(WRECK_SOLIDS, _wreck_solids(stem + "_coast.tscn", source))
	_publish(stem + "_waterline.res", ground, CELL_METERS, check)


func _wreck_solids(path: String, terrain: ConcavePolygonShape3D) -> Dictionary:
	var coast := (load(path) as PackedScene).instantiate() as Node3D
	var solids := {}
	for body: StaticBody3D in coast.find_children("*", "StaticBody3D", true, false):
		if not body.is_in_group("wave_barrier") or not body.is_in_group("coastal_impact"):
			continue
		for child: Node in body.get_children():
			var collider := child as CollisionShape3D
			if collider == null or collider.disabled or collider.shape == terrain:
				continue
			solids[String(coast.get_path_to(collider))] = _encode_solid(collider, _relative_pose(coast, collider))
	coast.free()
	return solids


func _encode_solid(collider: CollisionShape3D, pose: Transform3D) -> Dictionary:
	var shape := collider.shape
	if shape is BoxShape3D:
		return {"pose": pose, "size": shape.size}
	if shape is CapsuleShape3D:
		return {"pose": pose, "radius": shape.radius, "height": shape.height}
	assert(false, "Unsupported waterline solid at " + str(collider.name))
	return {}


func _relative_pose(root: Node3D, spatial: Node3D) -> Transform3D:
	var pose := Transform3D.IDENTITY
	while spatial != root:
		pose = spatial.transform * pose
		spatial = spatial.get_parent() as Node3D
	return pose


func _bake_legacy(check: bool) -> void:
	var landform := (load(LEGACY_ROOT + "landform.tscn") as PackedScene).instantiate() as Node3D
	var ground := _new_ground(LEGACY_SIDE)
	for path: String in LEGACY_GROUND:
		var collider := landform.get_node(path) as CollisionShape3D
		_paint(ground, LEGACY_CELL_METERS, collider.shape as ConcavePolygonShape3D, _relative_pose(landform, collider))
	landform.free()
	_publish(LEGACY_ROOT + "legacy_waterline.res", ground, LEGACY_CELL_METERS, check)


func _new_ground(side: int) -> Image:
	var ground := Image.create_empty(side, side, false, Image.FORMAT_RH)
	ground.fill(Color(OFFSHORE_ELEVATION, 0.0, 0.0))
	return ground


func _paint(ground: Image, cell: float, source: ConcavePolygonShape3D, pose: Transform3D) -> void:
	assert(source != null and not source.data.is_empty(), "The waterline survey needs baked coastal terrain.")
	var points := source.data
	assert(points.size() % 3 == 0, source.resource_path + " needs complete triangles.")
	var first_texel := (Vector2.ONE - Vector2(ground.get_size())) * (0.5 * cell)
	for i in range(0, points.size(), 3):
		_rasterize(ground, cell, first_texel, pose * points[i], pose * points[i + 1], pose * points[i + 2])


func _publish(output: String, ground: Image, cell: float, check: bool) -> void:
	if check:
		var baked := load(output) as Image
		assert(baked != null and baked.get_size() == ground.get_size() and baked.get_format() == ground.get_format(),
			output + " has an invalid survey layout.")
		assert(baked.get_data() == ground.get_data(), "Rebake " + output + " after changing the terrain.")
		if ground.has_meta(WRECK_SOLIDS):
			assert(baked.has_meta(WRECK_SOLIDS) and baked.get_meta(WRECK_SOLIDS) == ground.get_meta(WRECK_SOLIDS),
				"Rebake " + output + " after changing the wreckage.")
	else:
		var error := ResourceSaver.save(ground, output, ResourceSaver.FLAG_COMPRESS)
		assert(error == OK, "Cannot save " + output + ": " + error_string(error))
	print(output, ": ", ground.get_size(), " at ", cell, " m/texel")


func _rasterize(ground: Image, cell: float, first_texel: Vector2, a: Vector3, b: Vector3, c: Vector3) -> void:
	var origin := Vector2(a.x, a.z)
	var edge_b := Vector2(b.x, b.z) - origin
	var edge_c := Vector2(c.x, c.z) - origin
	var determinant := edge_b.cross(edge_c)
	if is_zero_approx(determinant):
		return
	var low := (origin + Vector2.ZERO.min(edge_b).min(edge_c) - first_texel) / cell
	var high := (origin + Vector2.ZERO.max(edge_b).max(edge_c) - first_texel) / cell
	var first := Vector2i(low.floor()).max(Vector2i.ZERO)
	var last := Vector2i(high.ceil()).min(ground.get_size() - Vector2i.ONE)
	for z in range(first.y, last.y + 1):
		for x in range(first.x, last.x + 1):
			var offset := first_texel + Vector2(x, z) * cell - origin
			var u := offset.cross(edge_c) / determinant
			var v := edge_b.cross(offset) / determinant
			if u >= -SEAM_TOLERANCE and v >= -SEAM_TOLERANCE and u + v <= 1.0 + SEAM_TOLERANCE:
				var height := a.y + u * (b.y - a.y) + v * (c.y - a.y)
				if height > ground.get_pixel(x, z).r:
					ground.set_pixel(x, z, Color(height, 0.0, 0.0))
