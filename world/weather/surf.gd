@tool
extends MultiMeshInstance3D

const BREAKER_SITES := 26
const SPRAY_SHEETS_PER_IMPACT := 14
const SURF_SEED := 12349


func _ready() -> void:
	var mist := MultiMesh.new()
	mist.transform_format = MultiMesh.TRANSFORM_3D
	mist.use_custom_data = true
	mist.mesh = QuadMesh.new()
	mist.instance_count = BREAKER_SITES * SPRAY_SHEETS_PER_IMPACT
	var random := RandomNumberGenerator.new()
	random.seed = SURF_SEED
	for site in BREAKER_SITES:
		_place_breaker(mist, site, random)
	multimesh = mist


func set_spectrum(spectrum: PackedVector4Array) -> void:
	material_override.set_shader_parameter("swells",spectrum)


func update_sea_state(clock: float, scale_factor: float, blend: Vector2) -> void:
	material_override.set_shader_parameter("wave_clock",clock)
	material_override.set_shader_parameter("wave_scale",scale_factor)
	material_override.set_shader_parameter("squall",blend.x)
	material_override.set_shader_parameter("anomaly",blend.y)
	visible = blend.y < 0.99


func _place_breaker(mist: MultiMesh, site: int, random: RandomNumberGenerator) -> void:
	var site_angle := TAU * (site + random.randf_range(-0.2,0.2))/BREAKER_SITES
	var offset := random.randf()
	for sheet in SPRAY_SHEETS_PER_IMPACT:
		var angle := site_angle+random.randf_range(-0.055,0.055)
		var coast := 1.0+0.035*sin(5.0*angle+1.0)+0.052*sin(3.0*angle)
		var point := Vector3(32.5*cos(angle),0,22.5*sin(angle))*coast
		if point.x < -20.0:
			point.x += 5.5*exp(-pow((point.z-2.0)/4.2,2.0))
		point += point.normalized()*random.randf_range(0.0,1.5)
		var index := site*SPRAY_SHEETS_PER_IMPACT+sheet
		mist.set_instance_transform(index,Transform3D(Basis.IDENTITY,point))
		mist.set_instance_custom_data(index,Color(offset, float(site)/BREAKER_SITES, random.randf(), random.randf()))
