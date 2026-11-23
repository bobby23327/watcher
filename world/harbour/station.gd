extends Node3D

@export_range(0.0, 30.0, 0.5) var oilskin_storm_twist_degrees := 12.0
@export_range(0.1, 5.0, 0.1) var gust_period_seconds := 1.9

@onready var _coat := $Clothesline/Oilskin as Node3D
@onready var _exhaust := $ExhaustOutlet/Steam as GPUParticles3D

var _twist_degrees := 4.0
var _phase := 0.0


func set_storm(storm: bool) -> void:
	_twist_degrees = oilskin_storm_twist_degrees if storm else 4.0


func set_dead_calm(calm: bool) -> void:
	_exhaust.speed_scale = 0.25 if calm else 1.0
	if calm:
		_twist_degrees = 0.0


func _process(delta: float) -> void:
	_phase = fmod(_phase + delta * TAU / gust_period_seconds, TAU)
	_coat.rotation.x = deg_to_rad(_twist_degrees) * sin(_phase)
