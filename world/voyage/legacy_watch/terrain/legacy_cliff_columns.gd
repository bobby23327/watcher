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
const SHADOW_RISER_METRES := 0.6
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


func append_foot(target: PackedInt32Array, column: int) -> void:
	var start := column * COLUMN_INDICES
	var foot := PackedInt32Array()
	var polygon := PackedVector2Array()
	for side in SIDES:
		var index := _indices[start + side * QUAD_INDICES]
		foot.append(index)
		var p := _vertices[index]
		polygon.append(Vector2(p.x, p.z))
	var triangulated := Geometry2D.triangulate_polygon(polygon)
	assert(triangulated.size() == (SIDES - 2) * TRIANGLE_INDICES, "Invalid LEGACY rock foot %d." % column)
	for i in range(0, triangulated.size(), TRIANGLE_INDICES):
		var a := triangulated[i]
		var b := triangulated[i + 1]
		var c := triangulated[i + 2]
		if (polygon[b] - polygon[a]).cross(polygon[c] - polygon[a]) > 0.0:
			target.append_array(PackedInt32Array([foot[a], foot[c], foot[b]]))
		else:
			target.append_array(PackedInt32Array([foot[a], foot[b], foot[c]]))


func append_joints(target: PackedInt32Array) -> void:
	target.append_array(_indices.slice(_column_count * COLUMN_INDICES))


func shadow_mesh() -> ArrayMesh:
	var faces := PackedVector3Array()
	for column in _column_count:
		var crown := shadow_crown(column)
		var peak := _vertices[_indices[column * COLUMN_INDICES + WALL_INDICES]]
		for side in SIDES:
			var a := crown[side]
			var b := crown[(side + 1) % SIDES]
			faces.append_array(PackedVector3Array([peak, a, b]))
			append_shadow_wall(faces, column, side, a, b)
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
	if not has_closed_edge(column, side):
		return -INF
	var a := outline_key(outline_corner(column, side))
	var b := outline_key(outline_corner(column, (side + 1) % SIDES))
	return minf(_corner_heights[a], _corner_heights[b]) - JOINT_MARGIN_METRES


func shadow_crown(column: int) -> PackedVector3Array:
	# Fill the enclosed seams in the shadow map with the neighboring crowns, keeping the open rim intact.
	var crown := PackedVector3Array()
	for side in SIDES:
		var corner := crown_corner(column, side)
		if has_closed_edge(column, side) and has_closed_edge(column, (side + SIDES - 1) % SIDES):
			var outline := outline_corner(column, side)
			corner.x = outline.x
			corner.z = outline.z
		crown.append(corner)
	return crown


func append_shadow_wall(target: PackedVector3Array, column: int, side: int, cap_a: Vector3, cap_b: Vector3) -> void:
	var cutoff := buried_below(column, side)
	if maxf(cap_a.y, cap_b.y) - cutoff < SHADOW_RISER_METRES:
		return
	var foot := column * COLUMN_INDICES + side * QUAD_INDICES
	var a := _vertices[_indices[foot]]
	var b := _vertices[_indices[foot + 4]]
	a = trim_shadow_foot(a, cap_a, cutoff)
	b = trim_shadow_foot(b, cap_b, cutoff)
	target.append_array(PackedVector3Array([a, cap_b, cap_a, a, b, cap_b]))


func trim_shadow_foot(foot: Vector3, crown: Vector3, cutoff: float) -> Vector3:
	if cutoff <= foot.y:
		return foot
	assert(cutoff < crown.y)
	return foot.lerp(crown, inverse_lerp(foot.y, crown.y, cutoff))


func crown_corner(column: int, side: int) -> Vector3:
	var crown := column * COLUMN_INDICES + WALL_INDICES + side * TRIANGLE_INDICES
	return _vertices[_indices[crown + 1]]


func outline_corner(column: int, side: int) -> Vector3:
	var peak := _vertices[_indices[column * COLUMN_INDICES + WALL_INDICES]]
	return peak + (crown_corner(column, side) - peak) / CROWN_RADIUS_SCALE


func edge_key(column: int, side: int) -> Vector2i:
	return outline_key((outline_corner(column, side) + outline_corner(column, (side + 1) % SIDES)) * 0.5)


func has_closed_edge(column: int, side: int) -> bool:
	return _edges[edge_key(column, side)] == 2


func outline_key(point: Vector3) -> Vector2i:
	return Vector2i(roundi(point.x / OUTLINE_QUANTIZATION_METRES), roundi(point.z / OUTLINE_QUANTIZATION_METRES))
