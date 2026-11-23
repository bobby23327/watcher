extends RefCounted

const TUBE_SIDES := 7
var _surface := SurfaceTool.new()

func _init() -> void:
	_surface.begin(Mesh.PRIMITIVE_TRIANGLES)

func triangle(a: Vector3, b: Vector3, c: Vector3, tint: Color) -> void:
	var normal := (b - a).cross(c - a)
	if normal.length_squared() < 0.0000000001:
		return
	normal = normal.normalized()
	for point: Vector3 in [a, c, b]:
		_surface.set_normal(normal)
		_surface.set_color(tint)
		_surface.add_vertex(point)

func quad(a: Vector3, b: Vector3, c: Vector3, d: Vector3, tint: Color) -> void:
	triangle(a, b, c, tint)
	triangle(a, c, d, tint)

func tube(a: Vector3, b: Vector3, radius: float, tint: Color, sides: int = TUBE_SIDES) -> void:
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
	for i in sides:
		var j := (i + 1) % sides
		quad(a + rim[i], a + rim[j], b + rim[j], b + rim[i], tint)
		triangle(b, b + rim[i], b + rim[j], tint)
		triangle(a, a + rim[j], a + rim[i], tint)

func commit() -> ArrayMesh:
	_surface.index()
	var result := _surface.commit()
	assert(result != null and result.get_surface_count() == 1)
	return result
