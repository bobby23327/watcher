extends Node3D

@export_range(0.0, 35.0, 0.5) var storm_lamp_swing_degrees := 20.0
@export_range(0.2, 6.0, 0.1) var lamp_period_seconds := 2.3

@onready var _lamp := $LanternPivot as Node3D
@onready var _salt := $AnomalySalt as Node3D

var _swing_degrees := 3.0
var _phase := 0.0


func set_storm(storm: bool) -> void:
	_swing_degrees = storm_lamp_swing_degrees if storm else 3.0


func show_salt(active: bool) -> void:
	_salt.visible = active
	if active:
		_swing_degrees = 0.0


func _process(delta: float) -> void:
	_phase = fmod(_phase + delta * TAU / lamp_period_seconds, TAU)
	_lamp.rotation.z = deg_to_rad(_swing_degrees) * sin(_phase)
