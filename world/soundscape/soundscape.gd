extends Node3D

const MUFFLED_LEVEL := -12.0
const GAIN_RESPONSE := 1.1
const SURF_DB := [-13.0, -4.0, -54.0]
const WIND_DB := [-19.0, -4.0, -58.0]
const BELL_DB := [-9.0, -6.0, -60.0]

var _bell_mount: Node3D
var _motor_mount: Node3D
var _state := WatchStation.SeaState.BLUE_HOUR
var _wall_loss := 0.0


func _ready() -> void:
	set_process(false)


func listen_to(bell_mount: Node3D, motor_mount: Node3D) -> void:
	assert(bell_mount and motor_mount, "The soundscape requires bell and motor anchors.")
	_bell_mount = bell_mount
	_motor_mount = motor_mount
	if DisplayServer.get_name() == "headless":
		return
	set_process(true)
	_update_emitters()
	$Surf.play()
	$Wind.play()
	$BuoyBell.play()
	$Diesel.play()


func _update_emitters() -> void:
	$BuoyBell.global_position = _bell_mount.global_position
	$Diesel.global_position = _motor_mount.global_position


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
