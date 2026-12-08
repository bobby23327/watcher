extends SceneTree

const Reader = preload("res://world/island/window_station/ReviewLayout.cs")
const SHELF = preload("res://world/weather/window_coast/continental_shelf.res")
const PIECES = preload("res://world/island/littoral/baked/strandline.res")
const LAYOUT := "res://world/island/window_station/window_layout.json"
const OUTPUT := "res://world/island/window_station/strandline.scn"
const SAND_STRIPS := [Rect2(-79, 31, 28, 20), Rect2(-35, 38, 28, 20)]
const SPLASH_ZONE := Vector2(-0.65, 0.40)
const MAX_ATTEMPTS := 2000
const SURVEY_SEED := 873499
var _rng := RandomNumberGenerator.new()
var _facets: Array[PackedVector3Array] = []
var _cliffs: Array[Dictionary] = []
var _occupied := PackedVector4Array()


func _initialize() -> void:
	_rng.seed = SURVEY_SEED
	for rock: Dictionary in Reader.new().Read(LAYOUT).rocks:
		var mesh: Mesh = rock.baked_rock_mesh
		_cliffs.append({"bounds": mesh.get_aabb(), "surface": mesh.generate_triangle_mesh()})
	_find_sand()
	var strand: Skeleton3D = PIECES.instantiate()
	var shifts := _place_pieces(strand)
	if shifts.size() != strand.get_bone_count():
		strand.free()
		push_error("Insufficient exposed sand on %d shoreline facets for the tidal deposits." % _facets.size())
		quit(1)
		return
	_move_skin(strand.get_node("Deposits"), shifts)
	var scene := PackedScene.new()
	var error := scene.pack(strand)
	if error == OK:
		error = ResourceSaver.save(scene, OUTPUT, ResourceSaver.FLAG_COMPRESS)
	print("Surveyed ", shifts.size(), " tidal deposits on ", _facets.size(), " sediment facets. Save result ", error)
	strand.free()
	quit(error)


func _find_sand() -> void:
	var vertices: PackedVector3Array = SHELF.get_faces()
	for i in range(0, vertices.size(), 3):
		var face := vertices.slice(i, i + 3)
		var point := (face[0] + face[1] + face[2]) / 3.0
		var within_berm := SAND_STRIPS.any(func(area: Rect2) -> bool: return area.has_point(Vector2(point.x, point.z)))
		if within_berm and point.y >= SPLASH_ZONE.x and point.y <= SPLASH_ZONE.y and _exposed(point):
			_facets.append(face)


func _exposed(point: Vector3) -> bool:
	for cliff: Dictionary in _cliffs:
		var bounds: AABB = cliff.bounds
		if point.x < bounds.position.x or point.x > bounds.end.x or point.z < bounds.position.z or point.z > bounds.end.z:
			continue
		var high := Vector3(point.x, bounds.end.y + 1.0, point.z)
		if not (cliff.surface as TriangleMesh).intersect_segment(high, point).is_empty():
			return false
	return true


func _place_pieces(strand: Skeleton3D) -> PackedVector3Array:
	var shifts := PackedVector3Array()
	shifts.resize(strand.get_bone_count())
	var lengths := PackedFloat32Array()
	var largest_first := range(strand.get_bone_count())
	for i in largest_first:
		var size: Vector3 = strand.get_node(NodePath(strand.get_bone_name(i))).get("HalfSize")
		lengths.append(maxf(size.x, size.z))
	largest_first.sort_custom(func(a: int, b: int) -> bool: return lengths[a] > lengths[b])
	for i: int in largest_first:
		var body := strand.get_node(NodePath(strand.get_bone_name(i))) as RigidBody3D
		var half_size: Vector3 = body.get("HalfSize")
		var ground := _find_ground(lengths[i])
		if ground == Vector3.INF:
			push_error("Could not seat %s with radius %s after %s placements." % [body.name, lengths[i], _occupied.size()])
			return PackedVector3Array()
		var previous := body.position
		body.position = ground + Vector3.UP * half_size.y
		shifts[i] = body.position - previous
		strand.set_bone_rest(i, body.transform)
		strand.reset_bone_pose(i)
	return shifts


func _find_ground(radius: float) -> Vector3:
	for attempt in MAX_ATTEMPTS:
		if _facets.is_empty():
			break
		var face := _facets[_rng.randi_range(0, _facets.size() - 1)]
		var v := Vector2(_rng.randf(), _rng.randf())
		if v.x + v.y > 1:
			v = Vector2.ONE - v
		var point := face[0] + (face[1] - face[0]) * v.x + (face[2] - face[0]) * v.y
		if _exposed(point) and _spaced(point, radius):
			_occupied.append(Vector4(point.x, point.y, point.z, radius))
			return point
	return Vector3.INF


func _spaced(point: Vector3, radius: float) -> bool:
	for piece in _occupied:
		if Vector2(point.x - piece.x, point.z - piece.z).length_squared() < (radius + piece.w) ** 2:
			return false
	return true


func _move_skin(deposits: MeshInstance3D, shifts: PackedVector3Array) -> void:
	var arrays := deposits.mesh.surface_get_arrays(0)
	var vertices: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var bones: PackedInt32Array = arrays[Mesh.ARRAY_BONES]
	for i in vertices.size():
		vertices[i] += shifts[bones[4 * i]]
	arrays[Mesh.ARRAY_VERTEX] = vertices
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	deposits.mesh = mesh
	deposits.skin = null
