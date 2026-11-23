class_name WatchStation
extends Node3D

enum SeaState { BLUE_HOUR, SQUALL, DEAD_CALM }

signal weather_changed(state: SeaState)
signal shelter_changed(sheltered: bool)

const FIXTURE_KEY := &"fixture_id"

@export var initial_weather: SeaState = SeaState.BLUE_HOUR
@onready var ocean: Node3D = $Weather
@onready var shelter: TowerShelter = $LighthouseSite/Shelter
var weather: SeaState
var _listener_sheltered := false
var _fixtures: Dictionary[StringName, Node3D] = {}


func _ready() -> void:
	assert(ocean.has_method(&"sample_height"), "Weather must provide sea surface elevation.")
	var failure := index_fixtures()
	if failure != OK:
		push_error("Cannot initialize the station fixture catalog: " + error_string(failure))
		get_tree().quit(failure)
		return
	$Soundscape.listen_to(require_fixture(&"buoy_bell"), require_fixture(&"diesel_engine"))
	$Harbour.configure_ocean(ocean)
	weather = initial_weather
	weather_changed.emit(weather)


func index_fixtures() -> Error:
	var found: Dictionary[StringName, Node3D] = {}
	for part: Node3D in find_children("*", "Node3D", true, false):
		if not part.has_meta(FIXTURE_KEY):
			continue
		var id: StringName = part.get_meta(FIXTURE_KEY)
		if id.is_empty() or found.has(id):
			push_error("Empty or repeated fixture_id at " + str(part.get_path()) + ": " + str(id))
			return ERR_INVALID_DATA
		found[id] = part
	_fixtures = found
	return OK


func require_fixture(id: StringName) -> Node3D:
	assert(_fixtures.has(id), "Station has no fixture with id '%s'." % id)
	return _fixtures[id]


func set_weather(state: SeaState) -> Error:
	if state not in SeaState.values():
		return ERR_INVALID_PARAMETER
	if not is_node_ready():
		initial_weather = state
		return OK
	if state == weather:
		return OK
	weather = state
	weather_changed.emit(weather)
	return OK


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
