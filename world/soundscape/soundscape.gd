extends Node3D

const MUFFLED_LEVEL := -12.0
const GAIN_RESPONSE := 1.1
const SURF_DB := [-13.0, -4.0, -54.0]
const WIND_DB := [-19.0, -4.0, -58.0]
const BELL_DB := [-9.0, -6.0, -60.0]

@export var buoy: Node3D
@export var engine_house: Node3D
@export var bell_mount := Vector3(0, 2.5, 0)
@export var motor_mount := Vector3(0, 1.5, 0)
var _state := WatchStation.SeaState.BLUE_HOUR
var _wall_loss := 0.0


func _ready() -> void:
	if DisplayServer.get_name() == "headless":
		set_process(false)
		return
	assert(buoy and engine_house, "The soundscape requires the buoy and engine house anchors.")
	_update_emitters()
	$Surf.play()
	$Wind.play()
	$BuoyBell.play()
	$Diesel.play()


func _update_emitters() -> void:
	$BuoyBell.global_position = buoy.to_global(bell_mount)
	$Diesel.global_position = engine_house.to_global(motor_mount)


func set_weather(state: WatchStation.SeaState) -> void:
	_state = state


func set_sheltered(inside: bool) -> void:
	_wall_loss = MUFFLED_LEVEL if inside else 0.0


func _process(delta: float) -> void:
	_update_emitters()
	var blend := 1.0 - exp(-GAIN_RESPONSE * delta)
	$Surf.volume_db = lerpf($Surf.volume_db, SURF_DB[_state] + _wall_loss, blend)
	$Wind.volume_db = lerpf($Wind.volume_db, WIND_DB[_state] + _wall_loss, blend)
	$BuoyBell.volume_db = lerpf($BuoyBell.volume_db, BELL_DB[_state] + _wall_loss, blend)
