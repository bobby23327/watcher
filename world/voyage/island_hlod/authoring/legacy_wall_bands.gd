extends "res://world/voyage/legacy_watch/terrain/legacy_cliff_columns.gd"

const TOPOLOGY := preload("res://world/island/authoring/terrain_lod_edges.gd")
const LOWER_LEFT := 0
const LOWER_RIGHT := 4
const UPPER_LEFT := 2
const UPPER_RIGHT := 1


func coalesced_exterior_indices(maximum_error: float) -> PackedInt32Array:
	assert(matches_archive(), "The LEGACY archive no longer uses the surveyed wall bands.")
	var target := PackedInt32Array()
	var welded := TOPOLOGY.position_ids(_vertices)
	for column in _column_count:
		var shell := PackedInt32Array()
		append_column(shell, column, maximum_error * maximum_error)
		assert(TOPOLOGY.seams(shell, welded).is_empty(), "Open LEGACY rock column %d." % column)
		target.append_array(shell)
	append_joints(target)
	return target


func append_column(target: PackedInt32Array, column: int, error_squared: float) -> void:
	var start := column * COLUMN_INDICES
	var first := 0
	while first < BANDS:
		var last := BANDS - 1
		while last > first and not fits(start, first, last, error_squared):
			last -= 1
		# Every side of a column uses the same ring levels, including at a sharp corner.
		for side in SIDES:
			target.append_array(wall_run(start, side, first, last))
		first = last + 1
	var crown := start + WALL_INDICES
	target.append_array(_indices.slice(crown, crown + CAP_INDICES))
	append_foot(target, column)


func fits(start: int, first: int, last: int, error_squared: float) -> bool:
	for side in SIDES:
		var corners := wall_run(start, side, first, last)
		var a := _vertices[corners[0]]
		var c := _vertices[corners[1]]
		var b := _vertices[corners[2]]
		var d := _vertices[corners[4]]
		for band in range(first + 1, last + 1):
			var offset := strip_offset(start, side, band)
			for vertex in [LOWER_LEFT, LOWER_RIGHT]:
				var point := _vertices[_indices[offset + vertex]]
				if minf(distance_squared(point, a, c, b), distance_squared(point, a, d, c)) > error_squared:
					return false
	return true


func wall_run(start: int, side: int, first: int, last: int) -> PackedInt32Array:
	var bottom := strip_offset(start, side, first)
	if first == last:
		return _indices.slice(bottom, bottom + QUAD_INDICES)
	var top := strip_offset(start, side, last)
	var a := _indices[bottom + LOWER_LEFT]
	var b := _indices[top + UPPER_LEFT]
	var c := _indices[top + UPPER_RIGHT]
	var d := _indices[bottom + LOWER_RIGHT]
	return PackedInt32Array([a, c, b, a, d, c])


func strip_offset(start: int, side: int, band: int) -> int:
	return start + (band * SIDES + side) * QUAD_INDICES


func distance_squared(p: Vector3, a: Vector3, b: Vector3, c: Vector3) -> float:
	var ab := b - a
	var ac := c - a
	var normal := ab.cross(ac)
	var length_sq := normal.length_squared()
	var height := (p - a).dot(normal)
	if (length_sq > 0.0 and ab.cross(p - a).dot(normal) >= 0.0
			and (c - b).cross(p - b).dot(normal) >= 0.0 and (a - c).cross(p - c).dot(normal) >= 0.0):
		return height * height / length_sq
	return minf(p.distance_squared_to(Geometry3D.get_closest_point_to_segment(p, a, b)),
		minf(p.distance_squared_to(Geometry3D.get_closest_point_to_segment(p, b, c)),
			p.distance_squared_to(Geometry3D.get_closest_point_to_segment(p, c, a))))
