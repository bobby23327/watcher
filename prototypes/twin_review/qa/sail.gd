extends RefCounted

const FORWARD := &"survey_forward"
const REVERSE := &"survey_back"
const PORT := &"survey_left"
const STARBOARD := &"survey_right"
const WAYPOINT_RADIUS := 4.5
const MOORING_RADIUS := 2.3
const MOORING_SPEED := 0.65
const APPROACH_DISTANCE := 12.0
const MAX_LEG_SECONDS := 120.0
const BRAKE_SECONDS := 10.0

var tree: SceneTree
var controller: Node
var boat: RigidBody3D
var ticks := 0
var span_start: Vector2
var span_end: Vector2
var crossings := 0

func round_trip(context: SceneTree, patrol: Node, layout: Dictionary) -> bool:
	tree = context
	controller = patrol
	boat = patrol.get_node("Boat")
	var coast: PackedVector3Array = layout.boat_route
	var walk: PackedVector3Array = layout.route
	var bridge: int = layout.bridge_index
	span_start = xz(walk[bridge])
	span_end = xz(walk[bridge + 1])
	if coast.size() < 2 or not controller.call("IsTied"): return fail("Expected a tied boat at departure.")
	controller.call("Interact")
	if not controller.call("IsDriving"): return fail("Cannot board the helm from the landing.")
	controller.call("ToggleMooring")
	if controller.call("IsTied"): return fail("Cannot release mooring.")
	if not await follow(coast, false): return false
	if crossings == 0: return fail("Outbound route missed the bridge span.")
	var outbound_crossings := crossings
	coast = coast.duplicate()
	coast.reverse()
	if not await follow(coast, true): return false
	if crossings == outbound_crossings: return fail("Inbound route missed the bridge span.")
	return await tie_up(coast[-1])

func follow(points: PackedVector3Array, returning: bool) -> bool:
	for i in range(1, points.size()):
		var mooring := returning and i == points.size() - 1
		if not await reach(xz(points[i]), i, mooring): return false
	return true

func reach(target: Vector2, leg: int, mooring: bool) -> bool:
	var start := ticks
	var arrival := MOORING_RADIUS if mooring else WAYPOINT_RADIUS
	while xz(boat.global_position).distance_to(target) > arrival:
		if ticks - start > MAX_LEG_SECONDS * Engine.physics_ticks_per_second:
			return fail("Sailing leg %d timed out at %s, target %s, heading %.1f°, velocity %s." %
					[leg, boat.global_position, target, boat.rotation_degrees.y, boat.linear_velocity])
		steer(target, mooring)
		await step_boat()
	print("SAIL leg=%d tick=%d boat=%s" % [leg, ticks, boat.global_position])
	return true

func steer(target: Vector2, mooring: bool) -> void:
	var offset := target - xz(boat.global_position)
	var forward := xz(-boat.global_basis.z).normalized()
	var heading_error := forward.angle_to(offset)
	var rudder := clampf(heading_error * 3.0, -1.0, 1.0)
	var throttle := 0.90
	if absf(heading_error) > deg_to_rad(28): throttle = 0.68
	if mooring and offset.length() < APPROACH_DISTANCE:
		throttle = clampf((offset.length() - MOORING_RADIUS) * 0.06, 0.07, 0.45)
	# PatrolControls applies a radial deadzone to both axes; keep low-speed docking inputs above it.
	var demand := Vector2(rudder, throttle).limit_length(1.0)
	var deadzone := (InputMap.action_get_deadzone(PORT) + InputMap.action_get_deadzone(STARBOARD)
			+ InputMap.action_get_deadzone(FORWARD) + InputMap.action_get_deadzone(REVERSE)) / 4.0
	var stick := demand.normalized() * lerpf(deadzone, 1.0, demand.length())
	axis(PORT, STARBOARD, stick.x)
	axis(REVERSE, FORWARD, stick.y)

func step_boat() -> void:
	var before := xz(boat.global_position)
	await tree.physics_frame
	var after := xz(boat.global_position)
	if before != after and Geometry2D.segment_intersects_segment(before, after, span_start, span_end) != null:
		crossings += 1
	ticks += 1

func tie_up(dock: Vector3) -> bool:
	clear_inputs()
	for tick in roundi(BRAKE_SECONDS * Engine.physics_ticks_per_second):
		if xz(boat.linear_velocity).length() <= MOORING_SPEED: break
		await step_boat()
	controller.call("ToggleMooring")
	if not controller.call("IsTied"):
		return fail("Return berth failed at %s, dock %s, speed %.2f." %
				[boat.global_position, dock, xz(boat.linear_velocity).length()])
	controller.call("Interact")
	if controller.call("IsDriving"): return fail("Cannot leave the helm at the landing.")
	print("SAIL round_trip=%.2fs bridge_crossings=%d moored=true" %
			[float(ticks) / Engine.physics_ticks_per_second, crossings])
	return true

func axis(negative: StringName, positive: StringName, value: float) -> void:
	Input.action_release(negative)
	Input.action_release(positive)
	if value < 0.0: Input.action_press(negative, -value)
	if value > 0.0: Input.action_press(positive, value)

func clear_inputs() -> void:
	for action in [FORWARD, REVERSE, PORT, STARBOARD]:
		Input.action_release(action)

func fail(message: String) -> bool:
	clear_inputs()
	push_error(message)
	return false

func xz(value: Vector3) -> Vector2:
	return Vector2(value.x, value.z)
