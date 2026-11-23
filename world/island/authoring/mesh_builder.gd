extends RefCounted

enum VertexData { RIGID, WIND_WEIGHTED }
const TUBE_SIDES := 7
var _surface := SurfaceTool.new()
var _vertex_data: VertexData

func _init(vertex_data: VertexData = VertexData.RIGID) -> void:
	_vertex_data = vertex_data
	_surface.begin(Mesh.PRIMITIVE_TRIANGLES)

func triangle(a: Vector3, b: Vector3, c: Vector3, tint: Color, weights := Vector3.ZERO) -> void:
	var normal := (b - a).cross(c - a)
	if normal.length_squared() < 0.0000000001:
		return
	normal = normal.normalized()
	add_point(a, normal, tint, weights.x)
	add_point(c, normal, tint, weights.z)
	add_point(b, normal, tint, weights.y)

func add_point(point: Vector3, normal: Vector3, tint: Color, flexibility: float) -> void:
	if _vertex_data == VertexData.WIND_WEIGHTED:
		_surface.set_uv2(Vector2(flexibility, 0.0))
	_surface.set_normal(normal)
	_surface.set_color(tint)
	_surface.add_vertex(point)

func quad(a: Vector3, b: Vector3, c: Vector3, d: Vector3, tint: Color, weights := Vector4.ZERO) -> void:
	triangle(a, b, c, tint, Vector3(weights.x, weights.y, weights.z))
	triangle(a, c, d, tint, Vector3(weights.x, weights.z, weights.w))

func tube(a: Vector3, b: Vector3, radius: float, tint: Color, sides: int = TUBE_SIDES, flex := Vector2.ZERO) -> void:
	assert(radius > 0 and sides >= 3)
	var axis := (b - a).normalized()
	assert(axis.length_squared() > 0.99)
	var reference := Vector3.RIGHT if absf(axis.y) > 0.8 else Vector3.UP
	var across := axis.cross(reference).normalized() * radius
	var along := axis.cross(across)
	var rim := PackedVector3Array()
	for i in sides:
		var angle := TAU * i / sides
		rim.push_back(across * cos(angle) + along * sin(angle))
	var side_weights := Vector4(flex.x, flex.x, flex.y, flex.y)
	for i in sides:
		var j := (i + 1) % sides
		quad(a + rim[i], a + rim[j], b + rim[j], b + rim[i], tint, side_weights)
		triangle(b, b + rim[i], b + rim[j], tint, Vector3.ONE * flex.y)
		triangle(a, a + rim[j], a + rim[i], tint, Vector3.ONE * flex.x)

func commit() -> ArrayMesh:
	_surface.index()
	var result := _surface.commit()
	assert(result != null and result.get_surface_count() == 1)
	return result
