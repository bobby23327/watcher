extends SceneTree

const Walk := preload("res://prototypes/twin_review/qa/walk.gd")
const Summit := preload("res://prototypes/twin_review/qa/summit_survey.gd")
const CANDIDATES := ["blades", "window", "fold"]
const LOW_TIDE := -0.9
const HIGH_TIDE := 0.9
const EYE_HEIGHT := 1.58
const CAPSULE_HEIGHT := 1.72
const ROOF_SEARCH := 100.0
const START_LEAD := 1.8
const SETTLE_TICKS := 24
const DRY_MARGIN := 0.04
const FLOOR_SEARCH := 0.45
const LANTERN_INTERIOR_RADIUS := 2.58
const MAX_TEST_SECONDS := 600.0

var scene: Node3D
var actor: CharacterBody3D
var station: Node3D
var layout: Dictionary
var candidate: String
var branch: String
var swimming_ticks := 0
var wettest_feet := 0.0

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 2 or args[0] not in CANDIDATES or args[1] not in ["tower", "cave"]:
		fail("Expected -- (blades|window|fold) (tower|cave)")
		quit(1)
		return
	candidate = args[0]
	branch = args[1]
	create_timer(MAX_TEST_SECONDS).timeout.connect(timeout)
	var packed := load("res://prototypes/twin_review/%s.tscn" % candidate) as PackedScene
	scene = packed.instantiate()
	root.add_child(scene)
	for tick in SETTLE_TICKS: await physics_frame
	actor = scene.get_node("Patrol/Player")
	station = scene.get_node("Structures/StationStructures")
	layout = scene.get("layout")
	var passed := await tower() if branch == "tower" else await cave()
	Input.action_release(Walk.WALK_FORWARD)
	print("TWIN_BRANCH %s %s %s" % [candidate, branch, "PASS" if passed else "FAIL"])
	scene.queue_free()
	await physics_frame
	quit(0 if passed else 1)

func tower() -> bool:
	var survey := Summit.new(scene)
	if not survey.validate_base(layout.tower): return false
	if not station.has_meta("lighthouse_route"): return fail("Missing authored lighthouse route.")
	var route: PackedVector3Array = station.get_meta("lighthouse_route")
	var mountain: PackedVector3Array = layout.summit_route
	if not contains_summit_route(route, mountain): return false
	if not await begin_at_junction(route[0]): return false
	var guide := new_guide()
	if not await guide.reach(route[0], 0): return false
	var fork_tick := guide.total_ticks
	for i in range(1, route.size()):
		if not await guide.reach(route[i], i): return false
	var gallery := station.get_node("LanternGallery") as Marker3D
	if absf(actor.global_position.y - gallery.global_position.y) > Walk.ELEVATION_TOLERANCE:
		return fail("Actual player did not reach gallery elevation.")
	var offset: Vector3 = actor.global_position - layout.tower
	if not actor.is_on_floor() or Vector2(offset.x, offset.z).length() > LANTERN_INTERIOR_RADIUS:
		return fail("Player did not enter the lantern room on foot.")
	print("TOWER base_y=%.2f highest_y=%.2f actual_rise=%.2fm elapsed=%.2fs floor=%s" %
		[layout.tower.y, survey.summit.y, actor.global_position.y - route[0].y,
		seconds(guide.total_ticks - fork_tick), actor.global_position])
	return true

func contains_summit_route(entrance: PackedVector3Array, mountain: PackedVector3Array) -> bool:
	if mountain.size() < 2 or entrance.size() <= mountain.size():
		return fail("Expected the full summit route followed by a climb into the lantern.")
	for i in mountain.size():
		if not entrance[i].is_equal_approx(mountain[i]):
			return fail("Lighthouse route skipped summit waypoint %d at %s." % [i, mountain[i]])
	return true

func cave() -> bool:
	var route: PackedVector3Array = layout.cave_route
	scene.call("set_tide", LOW_TIDE)
	if not await begin_at_junction(route[0]): return false
	var guide := new_guide()
	for i in route.size():
		if not await guide.reach(route[i], i): return false
		if float(actor.get("WaterDepth")) > DRY_MARGIN:
			return fail("Low-tide approach was wet at %s." % actor.global_position)
	Input.action_release(Walk.WALK_FORWARD)
	for tick in SETTLE_TICKS: await physics_frame
	var refuge := station.get_node("TidalRefuge") as Marker3D
	var roof := check_roof(refuge.global_position)
	if roof.is_empty(): return false
	scene.call("set_tide", HIGH_TIDE)
	for tick in SETTLE_TICKS: await physics_frame
	if not actor.is_on_floor() or actor.global_position.y < HIGH_TIDE + DRY_MARGIN:
		return fail("The refuge is underwater or unsupported at high tide.")
	var threshold := sill_elevation(route)
	if not is_finite(threshold): return false
	var leave := route.duplicate()
	leave.reverse()
	if not await return_to_high_ground(leave): return false
	print("CAVE low_walk=%.2fs sill=%.2fm refuge=%.2fm headroom=%.2fm roof=%s high_wet_depth=%.2fm swimming=%.2fs" %
		[seconds(guide.total_ticks), threshold, refuge.global_position.y, roof.headroom, roof.rock, wettest_feet, seconds(swimming_ticks)])
	return true

func check_roof(refuge: Vector3) -> Dictionary:
	var feet := actor.global_position
	if not actor.is_on_floor() or feet.distance_to(refuge) > Walk.ELEVATION_TOLERANCE:
		fail("Low-tide player did not reach the refuge.")
		return {}
	var hit := ray(feet + Vector3.UP * CAPSULE_HEIGHT, feet + Vector3.UP * ROOF_SEARCH)
	if hit.is_empty() or not scene.get_node("Geology").is_ancestor_of(hit.collider):
		fail("Refuge at %s lacks a physical rock ceiling." % feet)
		return {}
	return {"headroom": hit.position.y - feet.y, "rock": hit.collider.get_parent().name}

func sill_elevation(route: PackedVector3Array) -> float:
	var low := route[0]
	for point in route:
		if point.y < low.y: low = point
	var hit := ray(low + Vector3.UP * FLOOR_SEARCH, low - Vector3.UP * FLOOR_SEARCH)
	if hit.is_empty() or hit.position.y <= LOW_TIDE + DRY_MARGIN or hit.position.y >= HIGH_TIDE - DRY_MARGIN:
		fail("The actual floor at the tidal sill must emerge and flood: %s." % low)
		return NAN
	return hit.position.y

func ray(start: Vector3, end: Vector3) -> Dictionary:
	var query := PhysicsRayQueryParameters3D.create(start, end, actor.collision_mask)
	return actor.get_world_3d().direct_space_state.intersect_ray(query)

func begin_at_junction(junction: Vector3) -> bool:
	var route: PackedVector3Array = layout.route
	var nearest := Vector3.ZERO
	var best := INF
	var lead := Vector3.ZERO
	for i in range(1, route.size()):
		var on_main := Geometry3D.get_closest_point_to_segment(junction, route[i - 1], route[i])
		var gap := on_main.distance_to(junction)
		if gap >= best: continue
		best = gap
		nearest = on_main
		var source := route[i - 1] if on_main.distance_to(route[i - 1]) > START_LEAD else route[i]
		lead = on_main.move_toward(source, START_LEAD)
	if best > Walk.ARRIVAL_RADIUS: return fail("Branch start is off the main walking route at %s." % nearest)
	actor.PlaceEye(lead + Vector3.UP * (EYE_HEIGHT + DRY_MARGIN))
	for tick in SETTLE_TICKS: await physics_frame
	return actor.is_on_floor() or fail("Player has no support on main route at %s." % lead)

func new_guide() -> Walk:
	var guide := Walk.new()
	guide.tree = self
	guide.actor = actor
	return guide

func return_to_high_ground(path: PackedVector3Array) -> bool:
	var guide := new_guide()
	for point in path:
		if not await traverse_flooded_leg(point, guide): return false
	Input.action_release(Walk.WALK_FORWARD)
	for tick in SETTLE_TICKS: await physics_frame
	if wettest_feet <= DRY_MARGIN: return fail("Player never entered water on the flooded return.")
	if not actor.is_on_floor() or actor.global_position.y <= HIGH_TIDE + DRY_MARGIN:
		return fail("The return route did not regain dry high ground.")
	return true

func traverse_flooded_leg(target: Vector3, guide: Walk) -> bool:
	var best := actor.global_position.distance_to(target)
	var tick := 0
	var last_gain := 0
	while not guide.arrived(target):
		var offset := target - actor.global_position
		actor.global_rotation = Vector3.UP * atan2(-offset.x, -offset.z)
		Input.action_press(Walk.WALK_FORWARD)
		await physics_frame
		tick += 1
		wettest_feet = maxf(wettest_feet, float(actor.get("WaterDepth")))
		if int(actor.get("CurrentMedium")) != 0: swimming_ticks += 1
		if tick - last_gain > Walk.MAX_STALLED_SECONDS * Engine.physics_ticks_per_second:
			return fail("Tidal return stalled at %s toward %s." % [actor.global_position, target])
		var remaining := actor.global_position.distance_to(target)
		if best - remaining < Walk.PROGRESS_METERS: continue
		best = remaining
		last_gain = tick
	return true

func seconds(ticks: int) -> float:
	return float(ticks) / Engine.physics_ticks_per_second

func timeout() -> void:
	fail("Branch validation timed out.")
	quit(1)

func fail(reason: String) -> bool:
	push_error("%s %s: %s" % [candidate, branch, reason])
	return false
