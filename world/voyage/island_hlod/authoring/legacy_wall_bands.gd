extends "res://world/voyage/legacy_watch/terrain/legacy_cliff_columns.gd"

const NO_RUN := -1
const LOWER_LEFT := 0
const UPPER_RIGHT := 1
const UPPER_LEFT := 2
const LOWER_RIGHT := 4


func _init(vertices: PackedVector3Array, indices: PackedInt32Array) -> void:
	super(vertices, indices)


func coalesced_exterior_indices() -> PackedInt32Array:
	assert(matches_archive(), "The LEGACY archive no longer uses the surveyed wall bands.")
	var target := PackedInt32Array()
	for column in _column_count:
		for side in SIDES:
			_append_side(target, column, side)
		var crown := column * COLUMN_INDICES + WALL_INDICES
		target.append_array(_indices.slice(crown, crown + CAP_INDICES))
	target.append_array(_indices.slice(_column_count * COLUMN_INDICES))
	return target


func _append_side(target: PackedInt32Array, column: int, side: int) -> void:
	var displayed := PackedInt32Array()
	append_exposed_wall(displayed, column, side, buried_below(column, side))
	var start := column * COLUMN_INDICES + side * QUAD_INDICES
	var run := NO_RUN
	var cursor := 0
	for band in BANDS:
		var offset := _strip_offset(start, band)
		var first := _matches_face(displayed, cursor, offset)
		cursor += TRIANGLE_INDICES if first else 0
		var second := _matches_face(displayed, cursor, offset + TRIANGLE_INDICES)
		cursor += TRIANGLE_INDICES if second else 0
		if first and second:
			if run == NO_RUN:
				run = band
			continue
		if run != NO_RUN:
			_append_run(target, start, run, band - 1)
			run = NO_RUN
		if first:
			_append_face(target, offset)
		if second:
			_append_face(target, offset + TRIANGLE_INDICES)
	if run != NO_RUN:
		_append_run(target, start, run, BANDS - 1)
	assert(cursor == displayed.size(), "Every retained wall face must be accounted for.")


func _matches_face(displayed: PackedInt32Array, cursor: int, offset: int) -> bool:
	if cursor + TRIANGLE_INDICES > displayed.size():
		return false
	for corner in TRIANGLE_INDICES:
		if displayed[cursor + corner] != _indices[offset + corner]:
			return false
	return true


func _append_run(target: PackedInt32Array, start: int, first: int, last: int) -> void:
	var bottom := _strip_offset(start, first)
	var top := _strip_offset(start, last)
	var a := _indices[bottom + LOWER_LEFT]
	var b := _indices[top + UPPER_LEFT]
	var c := _indices[top + UPPER_RIGHT]
	var d := _indices[bottom + LOWER_RIGHT]
	# The wall bands have shared cross sections. The first and last keep the display cut and crown attachment.
	target.append_array(PackedInt32Array([a, c, b, a, d, c]))


func _append_face(target: PackedInt32Array, start: int) -> void:
	target.append_array(_indices.slice(start, start + TRIANGLE_INDICES))


func _strip_offset(start: int, band: int) -> int:
	return start + band * SIDES * QUAD_INDICES
