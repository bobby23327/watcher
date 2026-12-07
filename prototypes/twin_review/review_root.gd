extends Node3D

const LayoutReader = preload("res://world/island/window_station/ReviewLayout.cs")
const RockBuilder = preload("res://world/island/window_station/WindowGeology.cs")
const Structures = preload("res://prototypes/twin_review/structure_builder.gd")
const Patrol = preload("res://prototypes/twin_review/play/patrol.tscn")
const LOW_TIDE := -0.9
const HIGH_TIDE := 0.9

@export_file("*.json") var layout_file: String
@export var rock_material: Material = preload("res://prototypes/twin_review/stone.tres")
@export var trail_style: Structures.TrailStyle = Structures.TrailStyle.PAVED
var layout: Dictionary
var tide_meters := 0.0

func _ready() -> void:
	var survey = LayoutReader.new().Read(layout_file)
	if not survey is Dictionary or rock_material == null:
		push_error("Invalid coast layout or missing rock material for " + layout_file)
		get_tree().quit(1)
		return
	RockBuilder.new().Build($Geology, survey.rocks, rock_material)
	if $Geology.get_child_count() != survey.rocks.size():
		push_error("The review coast could not be assembled from " + layout_file)
		get_tree().quit(1)
		return
	layout = survey
	Structures.build($Structures, layout, trail_style, rock_material)
	var patrol := Patrol.instantiate()
	patrol.name = "Patrol"
	add_child(patrol)
	patrol.Configure(layout.route[0], layout.port_target, layout.berth, layout.boat_route[1])

func _unhandled_key_input(event: InputEvent) -> void:
	if event is InputEventKey and event.pressed and not event.echo and event.keycode == KEY_Y:
		set_tide(LOW_TIDE if tide_meters >= 0.0 else HIGH_TIDE)
		get_viewport().set_input_as_handled()

func set_tide(meters: float) -> void:
	if not is_finite(meters):
		push_error("The review tide must be finite.")
		return
	$Patrol.SetWaterLevel(meters)
	tide_meters = meters
	$Sea.position.y = meters
