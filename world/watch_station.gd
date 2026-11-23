class_name WatchStation
extends Node3D

enum SeaState { BLUE_HOUR, SQUALL, DEAD_CALM }

signal weather_changed(state: SeaState)
signal shelter_changed(sheltered: bool)

@export var initial_weather: SeaState = SeaState.BLUE_HOUR
@onready var ocean: Node3D = $Weather
@onready var shelter: TowerShelter = $LighthouseSite/Shelter
var weather: SeaState
var _listener_sheltered := false


func _ready() -> void:
	assert(ocean.has_method(&"sample_height"), "Weather must provide sea surface elevation.")
	$Harbour.configure_ocean(ocean)
	weather = initial_weather
	weather_changed.emit(weather)


func set_weather(state: SeaState) -> void:
	assert(state in SeaState.values(), "Unknown station sea state.")
	if state == weather:
		return
	weather = state
	weather_changed.emit(weather)


func sea_height_at(world_xz: Vector2) -> float:
	return ocean.call(&"sample_height", world_xz)


func _process(_delta: float) -> void:
	var listener := get_viewport().get_camera_3d()
	if not listener:
		return
	var sheltered := shelter.encloses(listener.global_position)
	if sheltered != _listener_sheltered:
		_listener_sheltered = sheltered
		shelter_changed.emit(sheltered)
