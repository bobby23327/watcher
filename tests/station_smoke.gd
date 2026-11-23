extends SceneTree

const SURVEY := preload("res://survey/island_survey.tscn")
const SURFACE_TOLERANCE := 0.02
const SAMPLE_FRAMES := 40

var _failures := 0


func _initialize() -> void:
	call_deferred(&"_run")


func _run() -> void:
	var survey := SURVEY.instantiate()
	root.add_child(survey)
	await physics_frame
	var station: WatchStation = survey.get_node("WatchStation")
	await _verify_buoy(station)
	await _verify_shelter(survey)
	await _verify_doorway(survey)
	_verify_weather_controls(survey)
	_verify_inputs()
	survey.queue_free()
	await process_frame
	print("Station smoke test finished with %d failure(s)." % _failures)
	quit(int(_failures > 0))


func _verify_buoy(station: WatchStation) -> void:
	var hull: Node3D = station.get_node("Harbour/WarningBuoy/FloatingHull")
	var coast := Vector2(hull.global_position.x, hull.global_position.z)
	var first := station.sea_height_at(coast)
	var travel := 0.0
	for frame in SAMPLE_FRAMES:
		await process_frame
		var height := station.sea_height_at(coast)
		travel = maxf(travel, absf(height - first))
		_check(absf(hull.global_position.y - height) < SURFACE_TOLERANCE, "Buoy detached from the wave surface.")
	_check(travel > SURFACE_TOLERANCE, "The blue-hour water surface must move over time.")


func _verify_shelter(survey: Node3D) -> void:
	var rig: SurveyCamera = survey.get_node("SurveyCamera")
	var station: WatchStation = survey.get_node("WatchStation")
	for point: ObservationPoint in survey.get_node("Viewpoints").get_children():
		rig.frame(point)
		_check(rig.camera.global_position.is_equal_approx(point.eye_position()), "Invalid camera mount for " + point.title)
		_check(station.shelter.encloses(point.eye_position()) == point.enclosed, "Unexpected shelter at " + point.title)
	await process_frame
	rig.toggle_walk()
	for step in 30:
		await physics_frame
	_check(rig.walker.is_on_floor(), "The walker must land on the lighthouse apron.")


func _verify_weather_controls(survey: Node3D) -> void:
	var station: WatchStation = survey.get_node("WatchStation")
	var hud: FieldDisplay = survey.get_node("FieldDisplay")
	for state: WatchStation.SeaState in [WatchStation.SeaState.SQUALL, WatchStation.SeaState.DEAD_CALM, WatchStation.SeaState.BLUE_HOUR]:
		hud.weather_requested.emit(state)
		_check(station.weather == state, "Weather selection did not reach the world.")
		for button: Button in hud.weather_buttons.get_children():
			_check(button.button_pressed == (button.get_index() == state), "Weather selector lost sync.")
	_check(station.call(&"set_weather", -1) == ERR_INVALID_PARAMETER, "Unknown weather must be rejected.")


func _verify_doorway(survey: Node3D) -> void:
	var rig: SurveyCamera = survey.get_node("SurveyCamera")
	var shelter: TowerShelter = survey.get_node("WatchStation/LighthouseSite/Shelter")
	Input.action_press(&"survey_forward")
	for step in 90:
		await physics_frame
	Input.action_release(&"survey_forward")
	_check(shelter.encloses(rig.camera.global_position), "A walker must be able to enter through the south door.")


func _verify_inputs() -> void:
	for action in [&"survey_forward", &"survey_back", &"survey_left", &"survey_right", &"survey_rise", &"survey_descend", &"survey_fast"]:
		_check(not InputMap.action_get_events(action).is_empty(), "Missing survey binding for " + action)


func _check(condition: bool, message: String) -> void:
	if not condition:
		_failures += 1
		push_error(message)
