extends Node3D

const NeedleMotion := preload("needle_motion.gd")

const AcousticMirror := preload("acoustic_mirror.gd")

@onready var mirror: AcousticMirror = $AcousticMirror
@onready var needle: NeedleMotion = $CalibrationNeedle
var current_weather: NeedleMotion.Weather = NeedleMotion.Weather.TWILIGHT


func _ready() -> void:
	apply_weather()


func set_weather(mode: int) -> Error:
	if not NeedleMotion.Weather.values().has(mode):
		return ERR_INVALID_PARAMETER
	current_weather = mode as NeedleMotion.Weather
	if is_node_ready():
		apply_weather()
	return OK


func apply_weather() -> void:
	needle.set_weather(current_weather)
	mirror.set_salt_bloom(current_weather == NeedleMotion.Weather.ANOMALY)
