extends RefCounted


static func position_ids(positions: PackedVector3Array) -> PackedInt32Array:
	var ids: Dictionary[Vector3, int] = {}
	var result := PackedInt32Array()
	for position in positions:
		if not ids.has(position):
			ids[position] = ids.size()
		result.append(ids[position])
	return result


static func seams(indices: PackedInt32Array, positions: PackedInt32Array) -> Dictionary:
	assert(indices.size() % 3 == 0)
	var edges: Dictionary[Vector2i, Vector2i] = {}
	for i in range(0, indices.size(), 3):
		var a := positions[indices[i]]
		var b := positions[indices[i + 1]]
		var c := positions[indices[i + 2]]
		if a == b or b == c or c == a:
			continue
		count_edge(edges, a, b)
		count_edge(edges, b, c)
		count_edge(edges, c, a)
	var seams: Dictionary[Vector2i, Vector2i] = {}
	for edge: Vector2i in edges:
		if edges[edge] != Vector2i.ONE:
			seams[edge] = edges[edge]
	return seams


static func count_edge(edges: Dictionary[Vector2i, Vector2i], a: int, b: int) -> void:
	var key := Vector2i(mini(a, b), maxi(a, b))
	var count: Vector2i = edges.get(key, Vector2i.ZERO)
	edges[key] = count + (Vector2i.RIGHT if a < b else Vector2i.DOWN)
