extends SceneTree

const ROOT := "res://world/voyage/"
const SURVEYS := {
	"island/kittiwake": 384,
	"shoals/spit_shoal/spit_shoal": 360,
	"shoals/wrack_cove/wrack_cove": 480,
	"shoals/shoal_atoll/shoal_atoll": 560,
}
const CELL_METERS := 1.0
const OFFSHORE_ELEVATION := -48.0
const SEAM_TOLERANCE := 0.00001


func _initialize() -> void:
	var check := "--check" in OS.get_cmdline_user_args()
	for survey: String in SURVEYS:
		_bake(ROOT + survey, SURVEYS[survey], check)
	quit()


func _bake(stem: String, side: int, check: bool) -> void:
	var source := load(stem + "_collision.tres") as ConcavePolygonShape3D
	assert(source != null and not source.data.is_empty(), stem + " needs baked coastal terrain.")
	var points := source.data
	assert(points.size() % 3 == 0, stem + " needs complete coastal terrain triangles.")
	var ground := Image.create_empty(side, side, false, Image.FORMAT_RH)
	ground.fill(Color(OFFSHORE_ELEVATION, 0.0, 0.0))
	var first_texel := Vector2.ONE * (0.5 - float(side) / 2.0) * CELL_METERS
	for i in range(0, points.size(), 3):
		_rasterize(ground, first_texel, points[i], points[i + 1], points[i + 2])
	var output := stem + "_waterline.res"
	if check:
		var baked := load(output) as Image
		assert(baked != null and baked.get_size() == ground.get_size() and baked.get_format() == ground.get_format(),
			output + " has an invalid survey layout.")
		assert(baked.get_data() == ground.get_data(), "Rebake " + output + " after changing the terrain.")
	else:
		var error := ResourceSaver.save(ground, output, ResourceSaver.FLAG_COMPRESS)
		assert(error == OK, "Cannot save " + output + ": " + error_string(error))
	print(output, ": ", side, " x ", side, " at ", CELL_METERS, " m/texel")


func _rasterize(ground: Image, first_texel: Vector2, a: Vector3, b: Vector3, c: Vector3) -> void:
	var origin := Vector2(a.x, a.z)
	var edge_b := Vector2(b.x, b.z) - origin
	var edge_c := Vector2(c.x, c.z) - origin
	var determinant := edge_b.cross(edge_c)
	if is_zero_approx(determinant):
		return
	var low := (origin + Vector2.ZERO.min(edge_b).min(edge_c) - first_texel) / CELL_METERS
	var high := (origin + Vector2.ZERO.max(edge_b).max(edge_c) - first_texel) / CELL_METERS
	var first := Vector2i(low.floor()).max(Vector2i.ZERO)
	var last := Vector2i(high.ceil()).min(ground.get_size() - Vector2i.ONE)
	for z in range(first.y, last.y + 1):
		for x in range(first.x, last.x + 1):
			var offset := first_texel + Vector2(x, z) * CELL_METERS - origin
			var u := offset.cross(edge_c) / determinant
			var v := edge_b.cross(offset) / determinant
			if u >= -SEAM_TOLERANCE and v >= -SEAM_TOLERANCE and u + v <= 1.0 + SEAM_TOLERANCE:
				var height := a.y + u * (b.y - a.y) + v * (c.y - a.y)
				if height > ground.get_pixel(x, z).r:
					ground.set_pixel(x, z, Color(height, 0.0, 0.0))
