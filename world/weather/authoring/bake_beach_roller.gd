extends SceneTree

const OUTPUT := "res://world/weather/beach_roller_mesh.res"
const ALONG_INTERVALS := 6
const SPRAY_INTERVALS := 3
const CROWN_ALONG_INTERVALS := 8
const CROWN_PROFILE_INTERVALS := 12
const IMPACT_PROFILE_INTERVALS := 5
enum Layer { SPRAY = 1, CROWN = 2, IMPACT = 3 }

func _initialize() -> void:
	var positions := PackedVector3Array()
	var indices := PackedInt32Array()
	append_strip(positions, indices, SPRAY_INTERVALS, ALONG_INTERVALS, Layer.SPRAY)
	# Shared end sections let a contour enter a survey triangle at zero area.
	append_strip(positions, indices, CROWN_PROFILE_INTERVALS, CROWN_ALONG_INTERVALS, Layer.CROWN)
	append_strip(positions, indices, IMPACT_PROFILE_INTERVALS, CROWN_ALONG_INTERVALS, Layer.IMPACT)
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = positions
	arrays[Mesh.ARRAY_INDEX] = indices
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	var error := ResourceSaver.save(mesh, OUTPUT, ResourceSaver.FLAG_COMPRESS)
	if error != OK: push_error("Cannot save the beach roller mesh: " + error_string(error))
	quit(0 if error == OK else 1)

func append_strip(positions: PackedVector3Array, indices: PackedInt32Array, intervals: int, along_intervals: int, layer: Layer) -> void:
	var first := positions.size()
	var stride := along_intervals + 1
	for row in range(intervals + 1):
		for column in stride:
			var along := 2.0 * float(column) / along_intervals - 1.0
			positions.append(Vector3(along, float(layer), float(row) / intervals - 0.5))
			if row == intervals or column == along_intervals: continue
			var a := first + row * stride + column
			indices.append_array(PackedInt32Array([a, a + 1, a + stride, a + 1, a + stride + 1, a + stride]))
