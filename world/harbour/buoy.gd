extends Node3D

@export_range(0.1, 12.0, 0.1) var flash_period_seconds := 2.6
@export_range(0.02, 1.0, 0.01) var flash_duty := 0.20
@export_range(0.1, 2.0, 0.05) var hull_sample_radius := 0.9

@onready var _waterline := $FloatingHull as Node3D
@onready var _beacon := $FloatingHull/FlashingBeacon as Node3D

var _height_sampler: Callable
var _elapsed := 0.0


func _ready() -> void:
	if _height_sampler.is_valid():
		_follow_wave()


func bind_height_sampler(sampler: Callable) -> void:
	if not sampler.is_valid():
		push_error("Warning buoy received an invalid ocean height sampler.")
		return
	_height_sampler = sampler
	if is_node_ready():
		_follow_wave()


func _process(delta: float) -> void:
	_elapsed = fmod(_elapsed + delta, flash_period_seconds)
	_beacon.visible = _elapsed < flash_period_seconds * flash_duty
	if _height_sampler.is_valid():
		_follow_wave()


func _follow_wave() -> void:
	var point := Vector2(global_position.x, global_position.z)
	var height := float(_height_sampler.call(point))
	var x_height := float(_height_sampler.call(point + Vector2.RIGHT * hull_sample_radius))
	var z_height := float(_height_sampler.call(point + Vector2.DOWN * hull_sample_radius))
	_waterline.global_position.y = height
	_waterline.rotation.z = atan2(x_height - height, hull_sample_radius)
	_waterline.rotation.x = -atan2(z_height - height, hull_sample_radius)
