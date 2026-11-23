class_name FieldDisplay
extends CanvasLayer

signal stop_requested(step: int)
signal stop_selected(index: int)
signal weather_requested(state: WatchStation.SeaState)
signal mode_requested(mode: SurveyCamera.Mode)

const WEATHER_LABELS := ["蓝调黄昏", "狂风暴雨", "异常静海"]
const CAMERA_LABELS := ["观测", "飞行", "步行"]
@onready var weather_buttons: HBoxContainer = %WeatherButtons
@onready var title: Label = %StationTitle
@onready var index_menu: MenuButton = %PositionIndex
@onready var controls: PanelContainer = %Controls


func _ready() -> void:
	%Previous.pressed.connect(func() -> void: stop_requested.emit(-1))
	%Next.pressed.connect(func() -> void: stop_requested.emit(1))
	index_menu.get_popup().id_pressed.connect(stop_selected.emit)
	%Help.pressed.connect(toggle_help)
	%Flight.pressed.connect(func() -> void: mode_requested.emit(SurveyCamera.Mode.FLY))
	%Walk.pressed.connect(func() -> void: mode_requested.emit(SurveyCamera.Mode.WALK))
	var choices := ButtonGroup.new()
	for i in WEATHER_LABELS.size():
		var button := Button.new()
		button.text = WEATHER_LABELS[i]
		button.toggle_mode = true
		button.focus_mode = Control.FOCUS_NONE
		button.button_group = choices
		button.pressed.connect(weather_requested.emit.bind(i))
		weather_buttons.add_child(button)


func populate(points: Array[ObservationPoint]) -> void:
	for i in points.size():
		index_menu.get_popup().add_radio_check_item(points[i].title, i)


func show_stop(point: ObservationPoint, index: int, count: int) -> void:
	title.text = point.title
	index_menu.text = "%02d / %02d" % [index + 1, count]
	for i in count:
		index_menu.get_popup().set_item_checked(i, i == index)


func show_weather(state: WatchStation.SeaState) -> void:
	for button: Button in weather_buttons.get_children():
		button.set_pressed_no_signal(button.get_index() == state)


func show_mode(mode: SurveyCamera.Mode) -> void:
	%CameraMode.text = CAMERA_LABELS[mode]


func toggle_help() -> void:
	controls.visible = not controls.visible
