@tool
extends Node3D

const OFFSHORE_PILLARS := 9
const ICE_FRONT_SECTIONS := 672
const WALL_ARC := Vector2(-1.98,2.67)
const FROZEN_CROSS_SECTION := [
	Vector2(-1.85,-0.22), Vector2(-1.36,0.015), Vector2(-0.98,0.075), Vector2(-0.70,0.16),
	Vector2(-0.43,0.24), Vector2(-0.22,0.33), Vector2(-0.055,0.45), Vector2(0.035,0.57),
	Vector2(0.065,0.67), Vector2(0.035,0.74), Vector2(-0.04,0.80), Vector2(-0.15,0.84),
	Vector2(-0.27,0.83), Vector2(-0.36,0.77), Vector2(-0.40,0.67), Vector2(-0.45,0.70),
	Vector2(-0.48,0.79), Vector2(-0.46,0.88), Vector2(-0.38,0.96), Vector2(-0.23,1.015),
	Vector2(-0.05,1.025), Vector2(0.12,0.98), Vector2(0.31,0.86), Vector2(0.56,0.62),
	Vector2(0.87,0.30), Vector2(1.20,0.08)
]
const BREAKER_HEADINGS := [-1.82,-1.17,-0.72,-0.25,0.22,0.98,1.48,2.01,2.42]
const PLUNGING_LIP := [
	Vector3(0.00,0.28,0.36), Vector3(0.13,0.43,0.35), Vector3(0.26,0.60,0.32),
	Vector3(0.40,0.76,0.275), Vector3(0.56,0.90,0.22), Vector3(0.73,1.015,0.15),
	Vector3(0.88,1.06,0.096), Vector3(0.995,1.045,0.065), Vector3(1.075,1.00,0.045),
	Vector3(1.14,0.93,0.030), Vector3(1.16,0.865,0.006)
]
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
	var last: PackedVector3Array = _ice_section(WALL_ARC.x)
	for section in range(1,ICE_FRONT_SECTIONS+1):
		var theta := lerpf(WALL_ARC.x,WALL_ARC.y,float(section)/ICE_FRONT_SECTIONS)
		var next := _ice_section(theta)
		_join_wave_sections(surface,last,next)
		last = next
	for breaker in BREAKER_HEADINGS.size():
		_add_plunging_lip(surface,BREAKER_HEADINGS[breaker],breaker)
	surface.generate_normals()
	return _finish(surface)


func _wall_height(theta: float) -> float:
	var swell := pow(0.5+0.5*sin(theta*10.6+0.65*sin(theta*3.3)),1.8)
	var broken_steps := 1.45*floorf(3.0*sin(theta*43.0+sin(theta*15.0)))+sin(theta*154.0)*1.3
	var trough := 14.5*exp(-pow((theta-0.65)/0.125,2.0))
	return 56.0+40.0*swell+13.0*cos(theta*3.8)+4.0*sin(theta*23.0)+broken_steps-trough


func _shelf_distance(theta: float) -> float:
	return 535.0+44.0*sin(theta*3.1)+19.0*sin(theta*7.7)


func _ice_section(theta: float) -> PackedVector3Array:
	var radial := Vector3(sin(theta),0,-cos(theta))
	var tangent := Vector3(cos(theta),0,sin(theta))
	var height := _wall_height(theta)
	var shelf := _shelf_distance(theta)
	var crest_shear := 18.0+13.0*sin(theta*14.2)
	var points := PackedVector3Array()
	for profile: Vector2 in FROZEN_CROSS_SECTION:
		var shelf_height := maxf(0.0,profile.y)
		var ribs := pow(0.5+0.5*cos(theta*116.0-5.0*shelf_height),3.0)
		var swell := sin(theta*61.0+3.5*shelf_height+sin(theta*9.0))
		var distance_m := shelf+profile.x*height - ribs*8.3 - swell*3.0
		var tilt := crest_shear*pow(shelf_height,2.7)
		var plate := 3.2*floorf(sin(theta*78.0)*1.8)/1.8+2.3*cos(theta*157.0)
		var rise := profile.y*height + plate*smoothstep(0.77,1.01,shelf_height)
		var point := radial*distance_m+tangent*tilt+Vector3.UP*rise
		points.append(point)
	return points


func _join_wave_sections(surface: SurfaceTool, left: PackedVector3Array, right: PackedVector3Array) -> void:
	for row in left.size()-1:
		var profile: Vector2 = FROZEN_CROSS_SECTION[row]
		var next_profile: Vector2 = FROZEN_CROSS_SECTION[row+1]
		var lip := smoothstep(0.69,1.02,profile.y)
		var next_lip := smoothstep(0.69,1.02,next_profile.y)
		_ice_vertex(surface,left[row],lip)
		_ice_vertex(surface,left[row+1],next_lip)
		_ice_vertex(surface,right[row],lip)
		_ice_vertex(surface,left[row+1],next_lip)
		_ice_vertex(surface,right[row+1],next_lip)
		_ice_vertex(surface,right[row],lip)


func _add_plunging_lip(surface: SurfaceTool, theta: float, index: int) -> void:
	var radial := Vector3(sin(theta),0,-cos(theta))
	var tangent := Vector3(cos(theta),0,sin(theta))
	var height := _wall_height(theta)
	var origin := radial*(_shelf_distance(theta)+height*0.18)
	var previous := PackedVector3Array()
	for step in PLUNGING_LIP.size():
		var profile: Vector3 = PLUNGING_LIP[step]
		var mid := origin+tangent*profile.x*height*(0.92+0.20*cos(index*1.7))+Vector3.UP*profile.y*height
		mid += radial*height*(0.70*(1.0-smoothstep(0.0,0.81,profile.x))-profile.x*(0.62+0.11*sin(index*1.73)))
		var ring := _cornice_ring(mid,radial,tangent,step,profile.z*height)
		if step > 0:
			_join_cornice(surface,previous,ring,float(step)/PLUNGING_LIP.size())
		previous = ring


func _cornice_ring(mid: Vector3, radial: Vector3, tangent: Vector3, step: int, radius: float) -> PackedVector3Array:
	var prior: Vector3 = PLUNGING_LIP[maxi(0,step-1)]
	var next: Vector3 = PLUNGING_LIP[mini(PLUNGING_LIP.size()-1,step+1)]
	var axis := (tangent*(next.x-prior.x)+Vector3.UP*(next.y-prior.y)-radial*0.14).normalized()
	var across := axis.cross(radial).normalized()
	var ring := PackedVector3Array()
	for corner in 7:
		var angle := TAU*corner/7.0
		ring.append(mid+(radial*cos(angle)*1.35+across*sin(angle))*radius)
	return ring


func _join_cornice(surface: SurfaceTool, previous: PackedVector3Array, next: PackedVector3Array, tip: float) -> void:
	for corner in previous.size():
		var adjacent := (corner+1)%previous.size()
		for point: Vector3 in [previous[corner],next[corner],next[adjacent],previous[corner],next[adjacent],previous[adjacent]]:
			_ice_vertex(surface,point,0.72+0.28*tip)


func _ice_vertex(surface: SurfaceTool, point: Vector3, crest: float) -> void:
	surface.set_color(Color(crest,0.0,0.0))
	surface.add_vertex(point)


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


func _join_rings(surface: SurfaceTool, lower: PackedVector3Array, upper: PackedVector3Array) -> void:
	for index in lower.size():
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
