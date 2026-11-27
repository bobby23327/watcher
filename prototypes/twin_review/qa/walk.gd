extends RefCounted

const CameraReview := preload("res://prototypes/twin_review/qa/camera_review.gd")
const WALK_FORWARD := &"survey_forward"
const STANDARD_SPEED := 2.35
const RANGE_SECONDS := Vector2(105.0, 135.0)
const MAX_UNSUPPORTED_SECONDS := 0.65
const MAX_STALLED_SECONDS := 3.0
const PROGRESS_METERS := 0.18
const ARRIVAL_RADIUS := 0.32
const ELEVATION_TOLERANCE := 0.85

var tree: SceneTree
var actor: CharacterBody3D
var film: CameraReview
var total_ticks := 0
var airborne_ticks := 0
var longest_airborne := 0

func traverse(context: SceneTree, player: CharacterBody3D, route: PackedVector3Array,
		director: CameraReview = null) -> bool:
	tree = context
	actor = player
	film = director
	if not is_equal_approx(float(actor.get("WalkingSpeed")), STANDARD_SPEED):
		return fail("Unexpected formal patrol walking speed.")
	if route.size() < 2 or not arrived(route[0]) or not actor.is_on_floor():
		return fail("Start is unsupported or misplaced: %s" % actor.global_position)
	for i in range(1, route.size()):
		if not await reach(route[i], i): return false
	Input.action_release(WALK_FORWARD)
	var seconds := float(total_ticks) / Engine.physics_ticks_per_second
	print("WALK ticks=%d seconds=%.3f max_unsupported=%.3f endpoint=%s" %
			[total_ticks, seconds, float(longest_airborne) / Engine.physics_ticks_per_second, actor.global_position])
	if seconds < RANGE_SECONDS.x or seconds > RANGE_SECONDS.y:
		return fail("Walk should take %.0f–%.0f s; got %.2f s." % [RANGE_SECONDS.x, RANGE_SECONDS.y, seconds])
	return true

func reach(target: Vector3, leg: int) -> bool:
	var last_progress := total_ticks
	var best_distance := actor.global_position.distance_to(target)
	while not arrived(target):
		var offset := target - actor.global_position
		actor.global_rotation = Vector3.UP * atan2(-offset.x, -offset.z)
		Input.action_press(WALK_FORWARD)
		await tree.physics_frame
		total_ticks += 1
		airborne_ticks = 0 if actor.is_on_floor() else airborne_ticks + 1
		longest_airborne = maxi(airborne_ticks, longest_airborne)
		if airborne_ticks > MAX_UNSUPPORTED_SECONDS * Engine.physics_ticks_per_second:
			return blocked(leg, target, "lost floor")
		if total_ticks - last_progress > MAX_STALLED_SECONDS * Engine.physics_ticks_per_second:
			return blocked(leg, target, "no forward progress")
		if best_distance - actor.global_position.distance_to(target) >= PROGRESS_METERS:
			best_distance = actor.global_position.distance_to(target)
			last_progress = total_ticks
		if film != null and not await film.track_step(actor, target, total_ticks):
			return fail("Failed to save a walk frame.")
	print("WALK leg=%d tick=%d feet=%s" % [leg, total_ticks, actor.global_position])
	return true

func arrived(target: Vector3) -> bool:
	var offset := target - actor.global_position
	return Vector2(offset.x, offset.z).length() < ARRIVAL_RADIUS and absf(offset.y) < ELEVATION_TOLERANCE

func blocked(leg: int, target: Vector3, reason: String) -> bool:
	var contacts: Array[String] = []
	for i in actor.get_slide_collision_count():
		var hit := actor.get_slide_collision(i)
		contacts.append("%s %s" % [hit.get_collider().get_path(), hit.get_normal()])
	return fail("Leg %d %s; target %s; feet %s; contacts %s" %
			[leg, reason, target, actor.global_position, contacts])

func fail(message: String) -> bool:
	Input.action_release(WALK_FORWARD)
	push_error(message)
	return false
