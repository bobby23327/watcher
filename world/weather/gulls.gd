@tool
extends MultiMeshInstance3D

const FLOCK_SIZE := 32
const SEA_IVORY := Color(0.79, 0.82, 0.80)
const WING_GREY := Color(0.52, 0.59, 0.63)
const WINGTIP := Color(0.09, 0.12, 0.15)
const GULL_MATERIAL := preload("res://world/weather/gull.gdshader")
const MIGRATION_DISTANCE := 90.0

var _flight_time := 0.0
var _departure := 0.0


func _ready() -> void:
	var flock := MultiMesh.new()
	flock.transform_format = MultiMesh.TRANSFORM_3D
	flock.use_custom_data = true
	flock.mesh = _build_gull()
	flock.instance_count = FLOCK_SIZE
	for index in FLOCK_SIZE:
		flock.set_instance_custom_data(index, Color(fmod(index*0.618, 1.0), fmod(index*0.347, 1.0), 0.0))
	multimesh = flock
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	custom_aabb = AABB(Vector3(-60,-5,-45), Vector3(120,78,195))
	_update_flock()


func set_departure(weight: float) -> void:
	_departure = weight
	visible = weight < 0.99


func _process(delta: float) -> void:
	if visible:
		_flight_time += delta
		_update_flock()


func _update_flock() -> void:
	for index in FLOCK_SIZE:
		var phase := index*2.39996 + _flight_time*(0.09 + 0.045*sin(index*45.3))
		var radius := 18.0 + 12.0*sin(index*8.96)
		var orbit := Vector3(radius*cos(phase)-3.0, 0.0, radius*0.73*sin(phase)-8.0)
		orbit.y = 26.0 + 8.0*sin(index*21.7) + 2.2*sin(phase*2.0)
		orbit.z += _departure * MIGRATION_DISTANCE
		var heading := Basis(Vector3.UP, atan2(-sin(phase), 0.73*cos(phase)))
		var bank := Basis(Vector3.FORWARD, 0.22 + 0.16*sin(phase))
		multimesh.set_instance_transform(index, Transform3D(heading*bank, orbit))


func _build_gull() -> ArrayMesh:
	var surface := SurfaceTool.new()
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	for side: float in [-1.0, 1.0]:
		_add_wing(surface, side)
		_add_triangle(surface, Vector3(0,0,0.32), Vector3(0.11*side,0.035,0), Vector3(0,0.04,-0.30), SEA_IVORY)
		_add_triangle(surface, Vector3(0,0.04,-0.30), Vector3(0.11*side,0.035,0), Vector3(0.14*side,0.03,-0.42), WING_GREY)
	var material := ShaderMaterial.new()
	material.shader = GULL_MATERIAL
	surface.set_material(material)
	surface.generate_normals()
	return surface.commit()


func _add_wing(surface: SurfaceTool, side: float) -> void:
	var root := Vector3(0,0.04,0.13)
	var back := Vector3(0.05*side,0.015,-0.11)
	var wrist := Vector3(0.52*side,0.14,0.08)
	var elbow := Vector3(0.48*side,0.115,-0.20)
	var tip := Vector3(0.99*side,0.02,-0.27)
	_add_triangle(surface, root, back, wrist, SEA_IVORY)
	_add_triangle(surface, back, elbow, wrist, WING_GREY)
	_add_triangle(surface, elbow, tip, wrist, WINGTIP)


func _add_triangle(surface: SurfaceTool, a: Vector3, b: Vector3, c: Vector3, tint: Color) -> void:
	for point: Vector3 in [a,b,c]:
		surface.set_color(tint)
		surface.add_vertex(point)
