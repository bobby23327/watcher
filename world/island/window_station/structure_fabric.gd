extends RefCounted

const IRON := Color("#495654")
const STEEL := Color("#74827c")
const OXIDE := Color("#8e644b")
const STONE := Color("#cbc2a6")
const CORNICE := Color("#aca791")
const SLATE := Color("#777e7b")
const TIMBER := Color("#9b8871")

var _vertices := PackedVector3Array()
var _normals := PackedVector3Array()
var _colors := PackedColorArray()
var _solid := PackedVector3Array()


func triangle(a: Vector3, b: Vector3, c: Vector3, outward: Vector3, tint: Color, solid: bool) -> void:
	var normal := (c - a).cross(b - a)
	if normal.is_zero_approx():
		return
	if normal.dot(outward) < 0:
		var previous := b
		b = c
		c = previous
		normal = -normal
	normal = normal.normalized()
	var points := PackedVector3Array([a, b, c])
	_vertices.append_array(points)
	_normals.append_array(PackedVector3Array([normal, normal, normal]))
	_colors.append_array(PackedColorArray([tint, tint, tint]))
	if solid:
		_solid.append_array(points)


func quad(a: Vector3, b: Vector3, c: Vector3, d: Vector3, outward: Vector3, tint: Color, solid := false) -> void:
	triangle(a, b, c, outward, tint, solid)
	triangle(a, c, d, outward, tint, solid)


func box(center: Vector3, half_x: Vector3, half_y: Vector3, half_z: Vector3, tint: Color, solid := false) -> void:
	var axes := [half_x, half_y, half_z]
	for i in 3:
		var x: Vector3 = axes[(i + 1) % 3]
		var y: Vector3 = axes[(i + 2) % 3]
		for direction: float in [-1.0, 1.0]:
			var outward: Vector3 = axes[i] * direction
			var p := center + outward
			quad(p - x - y, p + x - y, p + x + y, p - x + y, outward, tint, solid)


func beam(start: Vector3, end: Vector3, width: float, depth: float, tint: Color, solid := false) -> void:
	var axis := end - start
	assert(axis.length_squared() > 0.000001, "A structural beam requires distinct endpoints.")
	var cross_axis := axis.cross(Vector3.UP)
	if cross_axis.is_zero_approx():
		cross_axis = Vector3.RIGHT
	cross_axis = cross_axis.normalized()
	var up_axis := cross_axis.cross(axis).normalized()
	box((start + end) * 0.5, cross_axis * width * 0.5, up_axis * depth * 0.5, axis * 0.5, tint, solid)


func frustum(origin: Vector3, height: float, lower: float, upper: float, sides: int, tint: Color, solid := false) -> void:
	assert(sides >= 3 and height > 0.0 and lower > 0.0 and upper >= 0.0)
	var top := origin + Vector3.UP * height
	for i in sides:
		var a := horizontal(TAU * i / sides)
		var b := horizontal(TAU * (i + 1) / sides)
		quad(origin + a * lower, origin + b * lower, top + b * upper, top + a * upper, a + b, tint, solid)
		triangle(top, top + a * upper, top + b * upper, Vector3.UP, tint, solid)
		triangle(origin, origin + a * lower, origin + b * lower, Vector3.DOWN, tint, solid)


static func horizontal(angle: float) -> Vector3:
	return Vector3(cos(angle), 0, sin(angle))


func publish(parent: Node3D, label: String, glow := false) -> void:
	assert(not _vertices.is_empty(), "An empty building cannot be published.")
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = _vertices
	arrays[Mesh.ARRAY_NORMAL] = _normals
	arrays[Mesh.ARRAY_COLOR] = _colors
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	var material := StandardMaterial3D.new()
	material.vertex_color_use_as_albedo = true
	material.vertex_color_is_srgb = true
	material.roughness = 0.84
	if glow:
		material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mesh.surface_set_material(0, material)
	var instance := MeshInstance3D.new()
	instance.name = label
	instance.mesh = mesh
	parent.add_child(instance)
	if not _solid.is_empty():
		_publish_collision(instance)


func _publish_collision(host: MeshInstance3D) -> void:
	var body := StaticBody3D.new()
	body.name = "StructureBody"
	body.add_to_group("island_walkable")
	var shape := ConcavePolygonShape3D.new()
	shape.backface_collision = true
	shape.set_faces(_solid)
	var collision := CollisionShape3D.new()
	collision.shape = shape
	body.add_child(collision)
	host.add_child(body)
