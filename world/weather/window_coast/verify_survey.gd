extends SceneTree

const ROCKS := preload("res://world/island/window_station/window.glb")
const SHELF := preload("res://world/weather/window_coast/continental_shelf.res")
const SECTIONS := preload("res://world/weather/window_coast/continental_shelf_sections.scn")
const SOURCE := "res://world/island/window_station/window_layout.json"
const SURVEY := preload("res://world/weather/island_survey.tres")
const NAVIGATION_HALF_WIDTH_M := 2.4
const SAMPLE_SPACING_M := 0.5
const LOADED_CLEARANCE_M := 3.5
const GROTTO_POOL := Vector2(42, -114)
const GROTTO_REFUGE := Vector2(27, -109)
const MEAN_WATER := 0.0
const WIND_SURVEY := preload("res://world/station_coast.tres")
const SAND_BEACH := Vector2(-63.5, 46.5)
const SWIMMING_WATER := Vector2(-63.5, 61.5)

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	var geology := ROCKS.instantiate()
	root.add_child(geology)
	for model: MeshInstance3D in geology.find_children("*", "MeshInstance3D", true, false):
		model.create_trimesh_collision()
	var sediment := MeshInstance3D.new()
	sediment.mesh = SHELF
	geology.add_child(sediment)
	sediment.create_trimesh_collision()
	await physics_frame
	await physics_frame
	var world := sediment.get_world_3d().direct_space_state
	var layout: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(SOURCE))
	var route: Array = layout.boat_route
	var minimum := route_clearance(route)
	var valid := minimum > LOADED_CLEARANCE_M and verify_cave(world)
	valid = verify_wet_heights(world, route) and verify_sand(world) and verify_wind(layout) and valid
	valid = verify_render_sections() and valid
	print("WATCH window survey: fairway minimum %.2f m, width %.1f m" % [minimum, 2 * NAVIGATION_HALF_WIDTH_M])
	geology.free()
	quit(0 if valid else 1)

func verify_render_sections() -> bool:
	var sections := SECTIONS.instantiate()
	var survey := SHELF.surface_get_arrays(0)
	var min_corner := SHELF.get_aabb().position
	var cells := int(SHELF.get_aabb().size.x)
	var edges: Dictionary[Vector2i, int] = {}
	var area_twice := 0
	var triangles := 0
	for section: MeshInstance3D in sections.get_children():
		var arrays := section.mesh.surface_get_arrays(0)
		var samples := shelf_samples(arrays, survey, min_corner, cells + 1)
		var section_area := section_coverage(arrays[Mesh.ARRAY_INDEX], samples, edges, cells + 1)
		if section_area == 0:
			push_error("Invalid shelf samples or triangles on %s." % section.name)
			sections.free()
			return false
		area_twice += section_area
		triangles += arrays[Mesh.ARRAY_INDEX].size() / 3
	sections.free()
	for edge: Vector2i in edges:
		var a := shelf_point(edge.x, cells + 1)
		var b := shelf_point(edge.y, cells + 1)
		var exterior := (a.x == b.x and a.x in [0, cells]) or (a.y == b.y and a.y in [0, cells])
		if edges[edge] != (1 if exterior else 2):
			push_error("Open or overlapping shelf edge between %s and %s." % [a, b])
			return false
	print("WATCH render sections: %d triangles across the %d m shelf." % [triangles, cells])
	return area_twice == 2 * cells * cells and triangles < survey[Mesh.ARRAY_INDEX].size() / 3

func shelf_samples(section: Array, survey: Array, origin: Vector3, side: int) -> PackedInt32Array:
	var samples := PackedInt32Array()
	for i in section[Mesh.ARRAY_VERTEX].size():
		var p: Vector3 = section[Mesh.ARRAY_VERTEX][i] - origin
		var sample := roundi(p.z) * side + roundi(p.x)
		if sample < 0 or sample >= side * side:
			return PackedInt32Array()
		for channel in [Mesh.ARRAY_VERTEX, Mesh.ARRAY_NORMAL, Mesh.ARRAY_COLOR]:
			if section[channel][i] != survey[channel][sample]:
				return PackedInt32Array()
		samples.append(sample)
	return samples

func section_coverage(indices: PackedInt32Array, samples: PackedInt32Array, edges: Dictionary, side: int) -> int:
	if samples.is_empty(): return 0
	var area := 0
	for i in range(0, indices.size(), 3):
		var a := samples[indices[i]]
		var b := samples[indices[i + 1]]
		var c := samples[indices[i + 2]]
		var ab := shelf_point(b, side) - shelf_point(a, side)
		var ac := shelf_point(c, side) - shelf_point(a, side)
		var triangle := ab.x * ac.y - ab.y * ac.x
		if triangle <= 0: return 0
		area += triangle
		for edge: Vector2i in [shelf_edge(a, b), shelf_edge(b, c), shelf_edge(c, a)]:
			edges[edge] = edges.get(edge, 0) + 1
	return area

func shelf_point(sample: int, side: int) -> Vector2i:
	return Vector2i(sample % side, sample / side)

func shelf_edge(a: int, b: int) -> Vector2i:
	return Vector2i(mini(a, b), maxi(a, b))

func route_clearance(route: Array) -> float:
	var minimum := INF
	for i in range(1, route.size()):
		var a := Vector2(route[i - 1][0], route[i - 1][2])
		var b := Vector2(route[i][0], route[i][2])
		var intervals := ceili(a.distance_to(b) / SAMPLE_SPACING_M)
		var width := a.direction_to(b).orthogonal() * NAVIGATION_HALF_WIDTH_M
		for j in intervals + 1:
			var center := a.lerp(b, float(j) / intervals)
			for offset: Vector2 in [Vector2.ZERO, width, -width]:
				minimum = minf(minimum, MEAN_WATER - chart_height(center + offset))
	return minimum

func chart_height(p: Vector2) -> float:
	return sample_grid(p, SURVEY.Grid, SURVEY.Soundings).a

func sample_grid(p: Vector2, grid: Resource, survey: Image) -> Color:
	var index: Vector2 = (p - grid.CenterMeters) / grid.CellMeters + (Vector2(grid.Size) - Vector2.ONE) / 2
	var low := Vector2i(index.floor()).clamp(Vector2i.ZERO, grid.Size - Vector2i(2, 2))
	var f := (index - Vector2(low)).clamp(Vector2.ZERO, Vector2.ONE)
	var near_row := survey.get_pixelv(low).lerp(survey.get_pixelv(low + Vector2i.RIGHT), f.x)
	var far_row := survey.get_pixelv(low + Vector2i.DOWN).lerp(survey.get_pixelv(low + Vector2i.ONE), f.x)
	return near_row.lerp(far_row, f.y)

func verify_cave(space: PhysicsDirectSpaceState3D) -> bool:
	var floor_hit := vertical_ray(space, GROTTO_POOL, MEAN_WATER, -50)
	var roof_hit := vertical_ray(space, GROTTO_POOL, MEAN_WATER, 25)
	var bed := sample_grid(GROTTO_POOL, SURVEY.TidalGrid, SURVEY.TidalTerrain).r
	var sill := sample_grid(GROTTO_POOL, SURVEY.TidalGrid, SURVEY.TidalBarriers)
	var refuge := sample_grid(GROTTO_REFUGE, SURVEY.TidalGrid, SURVEY.TidalTerrain).r
	print("WATCH tide cave: bed %.2f m, sill %.2f m, retained water %.2f m, roof %.2f m, refuge %.2f m" %
		[bed, sill.r, sill.g, roof_hit, refuge])
	return (is_finite(floor_hit) and absf(bed - floor_hit) < 0.12 and roof_hit > 3 and roof_hit < 14
		and sill.r > bed and sill.g > 0.05 and refuge > 0.7)

func verify_wet_heights(space: PhysicsDirectSpaceState3D, route: Array) -> bool:
	for xyz: Array in route:
		var p := Vector2(xyz[0], xyz[2])
		var physical := vertical_ray(space, p, MEAN_WATER, -60)
		if not is_finite(physical) or absf(chart_height(p) - physical) > 0.25:
			push_error("Sounding disagrees with navigable seabed at " + str(p))
			return false
	return true

func verify_sand(space: PhysicsDirectSpaceState3D) -> bool:
	var shore := sample_grid(SAND_BEACH, SURVEY.Grid, SURVEY.Soundings)
	var offshore := sample_grid(SWIMMING_WATER, SURVEY.Grid, SURVEY.Soundings)
	var sand_height := vertical_ray(space, SAND_BEACH, 10, -10)
	return shore.g < 0.01 and shore.a > 1.3 and absf(shore.a - sand_height) < 0.1 and offshore.a < -3

func verify_wind(layout: Dictionary) -> bool:
	var image := load(WIND_SURVEY.HeightsPath) as Image
	var expected := Vector2i.ONE * int(WIND_SURVEY.GridSide)
	if image.get_size() != expected or image.get_format() != Image.FORMAT_RH:
		return false
	var axis := Vector2(layout.tower[0], layout.tower[2])
	var berth := Vector2(layout.berth[0], layout.berth[2])
	var tower_height := wind_height(image, axis)
	print("WATCH wind: lantern %.2f m, tide cave roof %.2f m" % [tower_height, wind_height(image, GROTTO_POOL)])
	return (tower_height > layout.tower[1] + 19 and tower_height < WIND_SURVEY.ElevationRange.y
		and wind_height(image, berth) < 0.2 and wind_height(image, GROTTO_POOL) > 7)

func wind_height(image: Image, p: Vector2) -> float:
	var cell := Vector2i((p / WIND_SURVEY.CellMeters + Vector2(image.get_size()) / 2).floor())
	return image.get_pixelv(cell).r

func vertical_ray(space: PhysicsDirectSpaceState3D, p: Vector2, from_y: float, to_y: float) -> float:
	var query := PhysicsRayQueryParameters3D.create(Vector3(p.x, from_y, p.y), Vector3(p.x, to_y, p.y))
	var hit := space.intersect_ray(query)
	return INF if hit.is_empty() else hit.position.y
