class_name SurveyCamera
extends Node3D

enum Mode { OBSERVE, FLY, WALK }

signal mode_changed(mode: Mode)

const LOOK_SPEED := 0.004
const PITCH_LIMIT := deg_to_rad(86.0)
const FLY_SPEED := 9.0
const FAST_MULTIPLIER := 3.5
const MIN_ZOOM := 0.24
const MAX_ZOOM := 3.5
const ZOOM_STEP := 1.13
const RECOVERY_DEPTH := -7.0
const PORCH_EYE_OFFSET := Vector3(0, 1.95, 1.0)

@onready var camera: Camera3D = $Lens
@onready var walker: SurveyWalker = $Walker
var entrance: Node3D
var mode := Mode.OBSERVE
var stop: ObservationPoint
var _orbit_heading := 0.0
var _orbit_pitch := 0.0
var _zoom := 1.0
var _dragging := false


func frame(point: ObservationPoint) -> void:
	stop = point
	_set_mode(Mode.OBSERVE)
	var offset := point.eye_position() - point.target_position()
	_orbit_heading = atan2(offset.x, offset.z)
	_orbit_pitch = asin(offset.normalized().y)
	_zoom = 1.0
	camera.fov = point.field_of_view
	camera.look_at_from_position(point.eye_position(), point.target_position(), Vector3.UP)


func toggle_flight() -> void:
	if mode == Mode.FLY:
		frame(stop)
	else:
		_set_mode(Mode.FLY)


func toggle_walk() -> void:
	if mode == Mode.WALK:
		frame(stop)
		return
	if mode == Mode.OBSERVE and not stop.enclosed:
		var spawn_eye := entrance.to_global(PORCH_EYE_OFFSET)
		camera.look_at_from_position(spawn_eye, spawn_eye - entrance.global_basis.z, Vector3.UP)
	walker.place_eye(camera.global_position)
	camera.fov = 74.0
	_set_mode(Mode.WALK)


func _set_mode(next: Mode) -> void:
	mode = next
	_dragging = false
	Input.mouse_mode = Input.MOUSE_MODE_VISIBLE if mode == Mode.OBSERVE else Input.MOUSE_MODE_CAPTURED
	mode_changed.emit(mode)


func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventMouseButton and mode == Mode.OBSERVE:
		_handle_mouse_button(event)
	elif event is InputEventMouseMotion and (mode != Mode.OBSERVE or _dragging):
		_turn(event.relative)


func _handle_mouse_button(event: InputEventMouseButton) -> void:
	if event.button_index in [MOUSE_BUTTON_LEFT, MOUSE_BUTTON_RIGHT]:
		_dragging = event.pressed
	elif event.pressed and event.button_index in [MOUSE_BUTTON_WHEEL_UP, MOUSE_BUTTON_WHEEL_DOWN]:
		var factor := 1.0 / ZOOM_STEP if event.button_index == MOUSE_BUTTON_WHEEL_UP else ZOOM_STEP
		_zoom = clampf(_zoom * factor, MIN_ZOOM, MAX_ZOOM)
		if stop.enclosed:
			camera.fov = clampf(stop.field_of_view * _zoom, 28.0, 92.0)
		else:
			_orbit()


func _turn(motion: Vector2) -> void:
	if mode == Mode.OBSERVE and not stop.enclosed:
		_orbit_heading -= motion.x * LOOK_SPEED
		_orbit_pitch = clampf(_orbit_pitch + motion.y * LOOK_SPEED, -PITCH_LIMIT, PITCH_LIMIT)
		_orbit()
	else:
		camera.rotation.y -= motion.x * LOOK_SPEED
		camera.rotation.x = clampf(camera.rotation.x - motion.y * LOOK_SPEED, -PITCH_LIMIT, PITCH_LIMIT)


func _orbit() -> void:
	var center := stop.target_position()
	var radius := stop.eye_position().distance_to(center) * _zoom
	var offset := Vector3(sin(_orbit_heading) * cos(_orbit_pitch), sin(_orbit_pitch), cos(_orbit_heading) * cos(_orbit_pitch))
	camera.look_at_from_position(center + radius * offset, center, Vector3.UP)


func _physics_process(delta: float) -> void:
	if mode == Mode.OBSERVE:
		return
	var axis := Input.get_vector(&"survey_left", &"survey_right", &"survey_forward", &"survey_back")
	var fast := Input.is_action_pressed(&"survey_fast")
	if mode == Mode.WALK:
		walker.step(Basis(Vector3.UP, camera.rotation.y) * Vector3(axis.x, 0, axis.y), fast, delta)
		if walker.global_position.y < RECOVERY_DEPTH:
			walker.place_eye(entrance.to_global(PORCH_EYE_OFFSET))
		camera.global_position = walker.eye_position()
	else:
		var rise := Input.get_axis(&"survey_descend", &"survey_rise")
		var velocity := camera.basis * Vector3(axis.x, 0, axis.y) + Vector3.UP * rise
		var speed := FLY_SPEED * (FAST_MULTIPLIER if fast else 1.0)
		camera.global_position += velocity.limit_length(1.0) * speed * delta
