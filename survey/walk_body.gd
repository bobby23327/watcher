class_name SurveyWalker
extends CharacterBody3D

const EYE_HEIGHT := 1.58
const WALK_SPEED := 3.4
const FAST_SPEED := 6.0
const JUMP_SPEED := 4.5


func place_eye(eye: Vector3) -> void:
	global_position = eye - Vector3.UP * EYE_HEIGHT
	velocity = Vector3.ZERO


func eye_position() -> Vector3:
	return global_position + Vector3.UP * EYE_HEIGHT


func step(direction: Vector3, fast: bool, delta: float) -> void:
	var horizontal := Vector3(direction.x, 0, direction.z).normalized()
	var speed := FAST_SPEED if fast else WALK_SPEED
	velocity.x = horizontal.x * speed
	velocity.z = horizontal.z * speed
	if is_on_floor() and Input.is_action_just_pressed(&"survey_rise"):
		velocity.y = JUMP_SPEED
	else:
		velocity += get_gravity() * delta
	move_and_slide()
