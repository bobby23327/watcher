@tool
extends Node3D

const OFFSHORE_PILLARS := 9
const CRYSTAL_LENGTH := 41
const CITY_WINDOWS := 94

@onready var _wall: MeshInstance3D = $CrystallizedSea


func _ready() -> void:
	$AbandonedBreakwaters.mesh = _build_pillars()
	_wall.mesh = _build_crystal_wall()
	$Mainland.multimesh = _build_city()


func set_visibility_blend(blend: Vector2) -> void:
	$Mainland.visible = blend.x + blend.y < 0.12
	_wall.visible = blend.y > 0.015
	_wall.material_override.set_shader_parameter("emergence", blend.y)


func _build_pillars() -> ArrayMesh:
	var surfaces := SurfaceTool.new()
	surfaces.begin(Mesh.PRIMITIVE_TRIANGLES)
	for index in OFFSHORE_PILLARS:
		var base := Vector3(-112.0 + 38.0*index, -7.0, -93.0 - index*15.5)
		var height := 30.0 + sin(index*7.9)*9.0 - 10.0*float(index == 3)
		_add_pier(surfaces, base, height, index)
	return _finish(surfaces)


func _add_pier(surface: SurfaceTool, base: Vector3, height: float, index: int) -> void:
	var rng := RandomNumberGenerator.new()
	rng.seed = 5187 + index
	var lower := PackedVector3Array()
	var waist := PackedVector3Array()
	var upper := PackedVector3Array()
	var rotation_axis := Basis(Vector3.UP, 0.29+sin(index*4.2)*0.24)
	var tilt := Vector3(rng.randf_range(-3.2,3.2),0,rng.randf_range(-2.8,2.8))
	for corner in 8:
		var theta := TAU*corner/8.0 + PI/8.0
		var edge := rotation_axis*Vector3(signf(cos(theta))*pow(absf(cos(theta)),0.32)*4.3,0,signf(sin(theta))*pow(absf(sin(theta)),0.32)*3.2)
		lower.append(base+edge*1.5)
		waist.append(base + edge + Vector3.UP*height*0.47 + tilt*0.28)
		upper.append(base + edge*0.91 + Vector3.UP*(height+rng.randf_range(-2.8,1.4)) + tilt)
	_join_rings(surface, lower, waist)
	_join_rings(surface, waist, upper)
	for corner in 8:
		_triangle(surface, upper[corner], upper[(corner+1)%8], base+tilt+Vector3.UP*(height-1.7))


func _build_crystal_wall() -> ArrayMesh:
	var surface := SurfaceTool.new()
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	var front := PackedVector3Array()
	var rim := PackedVector3Array()
	var ridge := PackedVector3Array()
	for index in CRYSTAL_LENGTH:
		var angle := lerpf(-1.98,2.67,float(index)/(CRYSTAL_LENGTH-1))
		var radial := Vector3(sin(angle),0,-cos(angle))
		var tangent := Vector3(cos(angle),0,sin(angle))
		var shelf := 530.0 + 65.0*sin(index*0.33)
		var peak := 128.0+34.0*sin(index*0.44)+18.0*cos(index*1.89)
		front.append(radial*(shelf-43.0)-Vector3.UP*25.0)
		rim.append(radial*(shelf-9.0)+Vector3.UP*peak*0.69 + tangent*14.0*sin(index))
		ridge.append(radial*(shelf+23.0)+Vector3.UP*peak - tangent*12.0*cos(index))
	_join_rings(surface, front, rim, false)
	_join_rings(surface, rim, ridge, false)
	return _finish(surface)


func _build_city() -> MultiMesh:
	var windows := MultiMesh.new()
	windows.transform_format = MultiMesh.TRANSFORM_3D
	windows.use_colors = true
	var material := StandardMaterial3D.new()
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	material.vertex_color_use_as_albedo = true
	material.disable_fog = true
	var glint := BoxMesh.new()
	glint.size = Vector3(0.71,0.32,0.32)
	glint.material = material
	windows.mesh = glint
	windows.instance_count = CITY_WINDOWS
	for index in CITY_WINDOWS:
		var phase := index*11.73
		var point := Vector3(-270+index*3.7+2.1*sin(phase), 1.1+0.6*cos(phase), 650.0+5.0*sin(phase))
		windows.set_instance_transform(index, Transform3D(Basis.IDENTITY, point))
		windows.set_instance_color(index,Color(0.79,0.55,0.33)*(0.66+0.18*sin(phase)))
	return windows


func _join_rings(surface: SurfaceTool, lower: PackedVector3Array, upper: PackedVector3Array, closed := true) -> void:
	var count := lower.size() if closed else lower.size()-1
	for index in count:
		var next := (index+1)%lower.size()
		_triangle(surface, lower[index], upper[index], upper[next])
		_triangle(surface, lower[index], upper[next], lower[next])


func _triangle(surface: SurfaceTool, a: Vector3, b: Vector3, c: Vector3) -> void:
	# Each broken facet catches the low sun at a different angle.
	var normal := (c-a).cross(b-a).normalized()
	for point: Vector3 in [a,b,c]:
		surface.set_normal(normal)
		surface.add_vertex(point)


func _finish(surface: SurfaceTool) -> ArrayMesh:
	surface.index()
	return surface.commit()
