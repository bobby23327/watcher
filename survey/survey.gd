extends Node3D

@onready var station: WatchStation = $WatchStation
@onready var rig: SurveyCamera = $SurveyCamera
@onready var display: FieldDisplay = $FieldDisplay
var _points: Array[ObservationPoint] = []
var _selected := 0


func _ready() -> void:
	rig.entrance = station.require_fixture(&"lighthouse_entrance")
	for child in $Viewpoints.get_children():
		assert(child is ObservationPoint, "Each tour stop must be an ObservationPoint.")
		child.attach(station)
		_points.append(child)
	assert(not _points.is_empty(), "The island survey requires a starting viewpoint.")
	display.populate(_points)
	display.stop_requested.connect(_change_stop)
	display.stop_selected.connect(_select_stop)
	display.weather_requested.connect(station.set_weather)
	display.mode_requested.connect(_change_mode)
	rig.mode_changed.connect(display.show_mode)
	station.weather_changed.connect(display.show_weather)
	display.show_weather(station.weather)
	_change_stop(0)


func _change_stop(step: int) -> void:
	_select_stop(posmod(_selected + step, _points.size()))


func _select_stop(index: int) -> void:
	assert(index >= 0 and index < _points.size(), "Unknown survey viewpoint.")
	_selected = index
	rig.frame(_points[_selected])
	display.show_stop(_points[_selected], _selected, _points.size())


func _change_mode(mode: SurveyCamera.Mode) -> void:
	match mode:
		SurveyCamera.Mode.FLY: rig.toggle_flight()
		SurveyCamera.Mode.WALK: rig.toggle_walk()
		SurveyCamera.Mode.OBSERVE: rig.frame(_points[_selected])


func _unhandled_key_input(event: InputEvent) -> void:
	if not event is InputEventKey or not event.pressed or event.echo:
		return
	match event.physical_keycode:
		KEY_1: station.set_weather(WatchStation.SeaState.BLUE_HOUR)
		KEY_2: station.set_weather(WatchStation.SeaState.SQUALL)
		KEY_3: station.set_weather(WatchStation.SeaState.DEAD_CALM)
		KEY_BRACKETLEFT, KEY_LEFT: _change_stop(-1)
		KEY_BRACKETRIGHT, KEY_RIGHT: _change_stop(1)
		KEY_TAB: rig.toggle_flight()
		KEY_G: rig.toggle_walk()
		KEY_ESCAPE: rig.frame(_points[_selected])
		KEY_H: display.visible = not display.visible
		KEY_F1: display.toggle_help()
		_: return
	get_viewport().set_input_as_handled()
