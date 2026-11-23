@tool
extends Node3D

enum MarineWeather { BLUE_HOUR, SQUALL, DEAD_CALM }

const FLASH_PERIOD_SECONDS := 22.7
const CLOUD_UPDATE_INTERVAL := 1.4
const WARM_SUN := Color(1.0, 0.77, 0.58)
const OVERCAST_SUN := Color(0.62, 0.75, 0.90)
const STILL_SUN := Color(0.73, 0.71, 0.88)
const DUSK_HAZE := Color(0.30, 0.35, 0.41)
const STORM_HAZE := Color(0.15, 0.22, 0.26)
const STILL_HAZE := Color(0.26, 0.32, 0.40)

@export_group("Weather transitions")
@export_range(0.1, 40.0, 0.1, "suffix:s") var transition_seconds := 5.5

@onready var _sea: MeshInstance3D = $Sea
@onready var _environment: Environment = $MaritimeAir.environment
@onready var _clouds: ShaderMaterial = _environment.sky.sky_material
@onready var _sun: DirectionalLight3D = $MaritimeAir/EveningSun
@onready var _rain: GPUParticles3D = $Rain
@onready var _gulls: MultiMeshInstance3D = $Gulls

var current_weather := MarineWeather.BLUE_HOUR
var _weather_blend := Vector2.ZERO
var _weather_clock := 0.0
var _cloud_clock := 0.0
var _last_cloud_update := -CLOUD_UPDATE_INTERVAL
var _transition: Tween


func _ready() -> void:
	_apply_weather(Vector2.ZERO)


func set_weather(mode: int) -> void:
	if not MarineWeather.values().has(mode):
		push_error("Unsupported marine weather mode %d" % mode)
		return
	current_weather = mode as MarineWeather
	var target := Vector2(float(mode == MarineWeather.SQUALL), float(mode == MarineWeather.DEAD_CALM))
	if _transition:
		_transition.kill()
	_transition = create_tween().set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	_transition.tween_method(_apply_weather, _weather_blend, target, transition_seconds)


func set_sheltered(inside: bool) -> void:
	var streaks: ShaderMaterial = _rain.draw_pass_1.material
	streaks.set_shader_parameter("sheltered",inside)
	$SuspendedRain.material_override.set_shader_parameter("sheltered",inside)


func sample_height(world_xz: Vector2) -> float:
	return _sea.sample_height(world_xz)


func _process(delta: float) -> void:
	_weather_clock += delta
	_cloud_clock += delta * (1.0 + _weather_blend.x)
	if _cloud_clock - _last_cloud_update >= CLOUD_UPDATE_INTERVAL:
		_clouds.set_shader_parameter("cloud_clock", _cloud_clock)
		_last_cloud_update = _cloud_clock
	_update_rain_anchor()
	_update_lightning()


func _apply_weather(blend: Vector2) -> void:
	_weather_blend = blend
	_sea.set_sea_state(blend)
	_clouds.set_shader_parameter("squall", blend.x)
	_clouds.set_shader_parameter("anomaly", blend.y)
	_environment.fog_light_color = DUSK_HAZE.lerp(STORM_HAZE, blend.x).lerp(STILL_HAZE, blend.y)
	_environment.fog_density = 0.00095 + 0.0026 * blend.x + 0.0009 * blend.y
	_environment.ambient_light_energy = 0.70 - 0.32 * blend.x - 0.13 * blend.y
	_sun.light_color = WARM_SUN.lerp(OVERCAST_SUN, blend.x).lerp(STILL_SUN, blend.y)
	_gulls.set_departure(maxf(blend.x, blend.y))
	$Horizon.set_visibility_blend(blend)
	$SuspendedRain.visible = blend.y > 0.08
	$SuspendedRain.emitting = $SuspendedRain.visible
	$SuspendedRain.material_override.set_shader_parameter("anomaly",blend.y)
	_rain.amount_ratio = blend.x
	_rain.emitting = blend.x > 0.015


func _update_rain_anchor() -> void:
	if not _rain.emitting:
		return
	var camera := get_viewport().get_camera_3d()
	if is_instance_valid(camera):
		_rain.global_position = camera.global_position + Vector3(-12, 18, -4)


func _update_lightning() -> void:
	var pulse := fmod(_weather_clock, FLASH_PERIOD_SECONDS)
	var flash := exp(-absf(pulse - 13.2) * 20.0) + exp(-absf(pulse - 13.54) * 10.0)
	_sun.light_energy = 1.27 - 0.80 * _weather_blend.x - 0.57 * _weather_blend.y + flash * _weather_blend.x * 3.9
