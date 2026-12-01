extends RefCounted

const SIDES := 6
const BANDS := 8
const QUAD_INDICES := 6
const TRIANGLE_INDICES := 3
const WALL_INDICES := SIDES * BANDS * QUAD_INDICES
const CAP_INDICES := SIDES * TRIANGLE_INDICES
const COLUMN_INDICES := WALL_INDICES + CAP_INDICES
const FOOT_Y_METRES := -4.0
const CROWN_RADIUS_SCALE := 0.92
const JOINT_MARGIN_METRES := 0.28
const OUTLINE_QUANTIZATION_METRES := 0.02

var _vertices: PackedVector3Array
var _indices: PackedInt32Array
var _column_count := 0
var _edges: Dictionary[Vector2i, int] = {}
var _corner_heights: Dictionary[Vector2i, float] = {}


func _init(vertices: PackedVector3Array, indices: PackedInt32Array) -> void:
	_vertices = vertices
	_indices = indices
	# The archived Geology mesh emits each stack of side bands and its crown before the buried joints.
	while (_column_count + 1) * COLUMN_INDICES <= indices.size() and is_column(_column_count):
		register_outline(_column_count)
		_column_count += 1


func matches_archive() -> bool:
	return _column_count > 0 and _column_count * COLUMN_INDICES > _indices.size() * 0.8


func exterior_indices() -> PackedInt32Array:
	var exterior := PackedInt32Array()
	for column in _column_count:
		for side in SIDES:
			append_exposed_wall(exterior, column, side, buried_below(column, side))
		var crown := column * COLUMN_INDICES + WALL_INDICES
		exterior.append_array(_indices.slice(crown, crown + CAP_INDICES))
	exterior.append_array(_indices.slice(_column_count * COLUMN_INDICES))
	return exterior


func shadow_mesh() -> ArrayMesh:
	var faces := PackedVector3Array()
	for column in _column_count:
		for side in SIDES:
			append_shadow_wall(faces, column, side)
		var crown := column * COLUMN_INDICES + WALL_INDICES
		append_faces(faces, crown, crown + CAP_INDICES)
	append_faces(faces, _column_count * COLUMN_INDICES, _indices.size())
	var shadow := SurfaceTool.new()
	shadow.begin(Mesh.PRIMITIVE_TRIANGLES)
	for point in faces:
		shadow.add_vertex(point)
	shadow.index()
	return shadow.commit()


func is_column(column: int) -> bool:
	var begin := column * COLUMN_INDICES
	if not is_equal_approx(_vertices[_indices[begin]].y, FOOT_Y_METRES):
		return false
	var crown := begin + WALL_INDICES
	var peak := _vertices[_indices[crown]]
	for side in SIDES:
		if _vertices[_indices[crown + side * TRIANGLE_INDICES]] != peak:
			return false
	return true


func register_outline(column: int) -> void:
	for side in SIDES:
		var edge := edge_key(column, side)
		var corner := outline_key(outline_corner(column, side))
		var height := crown_corner(column, side).y
		_edges[edge] = _edges.get(edge, 0) + 1
		_corner_heights[corner] = minf(height, _corner_heights.get(corner, INF))


func buried_below(column: int, side: int) -> float:
	if _edges[edge_key(column, side)] != 2:
		return -INF
	var a := outline_key(outline_corner(column, side))
	var b := outline_key(outline_corner(column, (side + 1) % SIDES))
	return minf(_corner_heights[a], _corner_heights[b]) - JOINT_MARGIN_METRES


func append_exposed_wall(target: PackedInt32Array, column: int, side: int, cutoff: float) -> void:
	var start := column * COLUMN_INDICES + side * QUAD_INDICES
	for band in BANDS:
		var strip := start + band * SIDES * QUAD_INDICES
		for face in range(strip, strip + QUAD_INDICES, TRIANGLE_INDICES):
			var a := _vertices[_indices[face]].y
			var b := _vertices[_indices[face + 1]].y
			var c := _vertices[_indices[face + 2]].y
			if maxf(a, maxf(b, c)) >= cutoff:
				target.append_array(_indices.slice(face, face + TRIANGLE_INDICES))


func append_shadow_wall(target: PackedVector3Array, column: int, side: int) -> void:
	var foot := column * COLUMN_INDICES + side * QUAD_INDICES
	var a := _vertices[_indices[foot]]
	var b := _vertices[_indices[foot + 4]]
	var cap_a := crown_corner(column, side)
	var cap_b := crown_corner(column, (side + 1) % SIDES)
	var cutoff := buried_below(column, side)
	a = trim_shadow_foot(a, cap_a, cutoff)
	b = trim_shadow_foot(b, cap_b, cutoff)
	target.append_array(PackedVector3Array([a, cap_b, cap_a, a, b, cap_b]))


func trim_shadow_foot(foot: Vector3, crown: Vector3, cutoff: float) -> Vector3:
	if cutoff <= foot.y:
		return foot
	assert(cutoff < crown.y)
	return foot.lerp(crown, inverse_lerp(foot.y, crown.y, cutoff))


func append_faces(target: PackedVector3Array, begin: int, end: int) -> void:
	for i in range(begin, end):
		target.append(_vertices[_indices[i]])


func crown_corner(column: int, side: int) -> Vector3:
	var crown := column * COLUMN_INDICES + WALL_INDICES + side * TRIANGLE_INDICES
	return _vertices[_indices[crown + 1]]


func outline_corner(column: int, side: int) -> Vector3:
	var peak := _vertices[_indices[column * COLUMN_INDICES + WALL_INDICES]]
	return peak + (crown_corner(column, side) - peak) / CROWN_RADIUS_SCALE


func edge_key(column: int, side: int) -> Vector2i:
	return outline_key((outline_corner(column, side) + outline_corner(column, (side + 1) % SIDES)) * 0.5)


func outline_key(point: Vector3) -> Vector2i:
	return Vector2i(roundi(point.x / OUTLINE_QUANTIZATION_METRES), roundi(point.z / OUTLINE_QUANTIZATION_METRES))
