@tool
extends MeshInstance3D

const SWELL_COUNT := 6
const INVERSE_MAPPING_STEPS := 5
const SECOND_HARMONIC := 0.14

@export_group("Sea state")
@export_range(1.0, 3.2, 0.05) var storm_wave_scale := 2.75
@export_range(0.0, 0.08, 0.001) var dead_calm_wave_scale := 0.009

@onready var _water: ShaderMaterial = material_override
var _spectrum: PackedVector4Array
var _orbital_steepness := 0.0
var _wave_clock := 0.0
var _wave_scale := 1.0
var _weather_blend := Vector2.ZERO


func _ready() -> void:
	_spectrum = _water.get_shader_parameter("swells")
	assert(_spectrum.size() == SWELL_COUNT, "Ocean wave spectrum must contain six directional swells.")
	for wave in _spectrum:
		assert(Vector2(wave.x,wave.y).length_squared() > 0.0, "A swell must have a direction.")
	_orbital_steepness = _water.get_shader_parameter("orbital_steepness")
	$Surf.set_spectrum(_spectrum)
	set_sea_state(Vector2.ZERO)


func set_sea_state(blend: Vector2) -> void:
	_weather_blend = blend
	_wave_scale = lerpf(lerpf(1.0, storm_wave_scale, blend.x), dead_calm_wave_scale, blend.y)
	_water.set_shader_parameter("wave_scale", _wave_scale)
	_water.set_shader_parameter("squall", blend.x)
	_water.set_shader_parameter("anomaly", blend.y)


func _process(delta: float) -> void:
	_wave_clock += delta * lerpf(1.0 + 0.35 * _weather_blend.x, 0.1, _weather_blend.y)
	_water.set_shader_parameter("wave_clock", _wave_clock)
	$Surf.update_sea_state(_wave_clock, _wave_scale, _weather_blend)
	$PlanarReflection.update_from(get_viewport().get_camera_3d(), _water, _weather_blend.y)


func sample_height(world_xz: Vector2) -> float:
	# GPU swells move horizontally, so the buoy needs the inverse mapping at its world position.
	var source := world_xz
	var span := _grid_interval(maxf(absf(world_xz.x),absf(world_xz.y)))
	for iteration in INVERSE_MAPPING_STEPS:
		source = world_xz - _orbital_displacement(source, span)
	var height := 0.0
	for band in _spectrum.size():
		var wave := _spectrum[band]
		var phase := _swell_phase(source, wave, band)
		height += _resolved_amplitude(wave,span) * (sin(phase) - SECOND_HARMONIC * cos(2.0 * phase))
	return height * _wave_scale


func _orbital_displacement(source: Vector2, span: float) -> Vector2:
	var offset := Vector2.ZERO
	for band in _spectrum.size():
		var wave := _spectrum[band]
		var vector := Vector2(wave.x,wave.y)
		var phase := _swell_phase(source, wave, band)
		offset += vector.normalized() * (_resolved_amplitude(wave,span)*cos(phase))
	return offset * _wave_scale * _orbital_steepness


func _swell_phase(source: Vector2, band: Vector4, index: int) -> float:
	var crosswind := Vector2(band.y*0.11,-band.x*0.12)
	var bend := source.dot(crosswind)+index*1.7+_wave_clock*0.075
	return source.dot(Vector2(band.x,band.y))-_wave_clock*band.z+0.76*sin(bend)


func _resolved_amplitude(wave: Vector4, span: float) -> float:
	return wave.w * (1.0-smoothstep(1.2,2.8,span*Vector2(wave.x,wave.y).length()))


func _grid_interval(radius: float) -> float:
	var lower := 0.0
	var upper := 1.0
	for step in 12:
		var u := (upper+lower)*0.5
		if u*(85.0+190.0*u*u+8000.0*pow(u,8)) < radius:
			lower = u
		else:
			upper = u
	return (85.0+570.0*upper*upper+72000.0*pow(upper,8))/135.5
