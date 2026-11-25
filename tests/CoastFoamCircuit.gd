extends "res://tests/BeachSwashReplay.gd"

const SURVEY := preload("res://tests/CoastCircuitSites.cs")
const RING_TICKS := 15
const MIN_PATROL_TICKS := 720
const DEFAULT_PATROL_TICKS := 960
const SCREEN_GRID := 4
const MIN_WATER_SAMPLES := 16
const DRY_LACE_THRESHOLD := 0.035
const SUDDEN_COVERAGE_STEP := 0.3
const REPORTABLE_FLASH_FRACTION := 0.40
const PATROL_FOV_DEGREES := 74.0
enum CircuitScope { ALL, STRIKES, PLAYER_FILM, VISIBILITY, STORM_ONSET }
const CIRCUIT_SCOPES := {"circuit": CircuitScope.ALL, "strikes": CircuitScope.STRIKES,
	"players": CircuitScope.PLAYER_FILM, "visibility": CircuitScope.VISIBILITY, "onset": CircuitScope.STORM_ONSET}
const STRIKE_SITES := [Vector2(-32.07, -8.37), Vector2(-37.17, -121.01), Vector2(-64.51, 36.36),
	Vector2(-22.30, 11.66), Vector2(-30.46, 15.15)]
const MIN_STRIKE_WINDOW_TICKS := 900
const NORMAL_OUTPUT := """
	uniform vec2 circuit_source;
	uniform int circuit_kind;
"""
const CONTACT_OUTPUT := """
	float span = distance(water_position.xz, circuit_source);
	CoastContact event = coast_impact(circuit_source, wave_clock);
	float survey_depth = water_position.y - coastal_bed_sample(water_position.xz).a;
	bool scope = span <= (circuit_kind == 0 ? 7.0 : 3.5);
	if (circuit_kind == 0) scope = scope && survey_depth >= 0.05 && survey_depth <= 0.40 && surveyed_sand(sounding.y) > 0.5;
	bool recent = event.energy >= 0.10 && event.age >= 0.0 && event.age <= 4.0;
	bool active = event.energy >= 0.25 && event.age >= 0.18 && event.age <= 1.10;
	float tag = active ? 0.19 : (recent ? 0.40 : 0.64);
	float distance_code = 0.10 * clamp(span / (circuit_kind == 0 ? 7.0 : 3.5), 0.0, 1.0);
	ALBEDO = !FRONT_FACING || !scope ? vec3(0.0) : vec3(1.0, 0.5 * foam * edge.opacity, tag + distance_code);
	EMISSION = vec3(0.0);
	ALPHA = 1.0;
"""
const LAND_OUTPUT := """
	bool sand = COLOR.r > 0.20;
	float column = caustic_parcel_depth.z;
	ALBEDO = sand && column < -0.45 ? vec3(0.02, lace, 0.96) : vec3(0.0);
	EMISSION = vec3(0.0);
"""

var coastal_night := false
var route: Array
var patrol_ticks := DEFAULT_PATROL_TICKS
var summaries: Array[Dictionary] = []
var previous := PackedByteArray()
var patrol_series: Dictionary = {}
var completed_kinds := {}
var case_name: String
var survey
var circuit_scope := CircuitScope.ALL
var focus_site_id := -1
var retake_sites := PackedInt32Array()
var coast_center := Vector2.ZERO

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("The coast circuit requires a real rendering device.")
		return
	if not configure() or not configure_circuit(): return
	if not set_up_station(): return
	if circuit_scope in [CircuitScope.STORM_ONSET, CircuitScope.VISIBILITY]:
		view.process_mode = Node.PROCESS_MODE_ALWAYS
		station.process_mode = Node.PROCESS_MODE_PAUSABLE
	survey = SURVEY.new()
	survey.SetCase(station, coastal_night)
	pose(SHOTS[0], 0)
	await draw_frames(warmup_frames)
	if not validate_observation_start(): return
	route = survey.Route(station.get_node("Weather/Sea"))
	set_geographic_sectors()
	if run_kind == Run.SOURCES and not prepare_contact_probe(): return
	if circuit_scope == CircuitScope.VISIBILITY:
		if not await retake_occluded_sites(): return
	elif circuit_scope in [CircuitScope.STRIKES, CircuitScope.STORM_ONSET]:
		if not await observe_strikes(): return
	else:
		if circuit_scope == CircuitScope.ALL and not await observe_circuit(): return
		if not await observe_patrols(): return
	if not write_report(): return
	await release_station()
	quit()

func configure_circuit() -> bool:
	if run_kind not in [Run.REPLAY, Run.SOURCES] or variant != "b":
		return fail("Use --mode=replay or --mode=sources with the production materials.")
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--case="):
			var choice := arg.trim_prefix("--case=")
			if choice not in ["day", "night"]: return fail("Choose --case=day or --case=night.")
			coastal_night = choice == "night"
		if arg.begins_with("--frames="): patrol_ticks = shot_frames
		if arg.begins_with("--scope="):
			if not CIRCUIT_SCOPES.has(arg.trim_prefix("--scope=")): return fail("Unknown coastal route.")
			circuit_scope = CIRCUIT_SCOPES[arg.trim_prefix("--scope=")]
		if arg.begins_with("--site-ids="):
			for item in arg.trim_prefix("--site-ids=").split(",", false):
				if not item.is_valid_int() or item.to_int() < 0: return fail("Invalid --site-ids.")
				retake_sites.append(item.to_int())
		if arg.begins_with("--site-id="):
			var site_id := arg.trim_prefix("--site-id=")
			if not site_id.is_valid_int() or site_id.to_int() < 0: return fail("Invalid --site-id for a strike observation.")
			focus_site_id = site_id.to_int()
	if patrol_ticks < MIN_PATROL_TICKS: return fail("Each moving patrol must be at least 12 seconds.")
	case_name = "night" if coastal_night else "day"
	return true

func validate_observation_start() -> bool:
	if circuit_scope != CircuitScope.STORM_ONSET: return validate_water()
	# A real impact can occur while scripted weather is still building toward the full storm.
	if focus_site_id < 0 or run_kind != Run.SOURCES: return fail("Storm onset requires --mode=sources and an explicit --site-id.")
	if view.get_camera_3d() != eye or view.get_texture().get_size() != Vector2(size): return fail("Unexpected onset camera or viewport.")
	for uniform in ["breakup", "foam_history", "coastal_impacts"]:
		if water.get_shader_parameter(uniform) is not Texture2D: return fail("Missing onset texture " + uniform)
	var storm: float = water.get_shader_parameter("squall")
	var clock: float = water.get_shader_parameter("wave_clock")
	return clock > 0.0 and storm > 0.0 or fail("The requested natural storm has not started.")

func retake_occluded_sites() -> bool:
	if retake_sites.is_empty(): return fail("Provide the unresolved camera sites in --site-ids.")
	for site_id in retake_sites:
		var matches := route.filter(func(s): return s.id == site_id)
		if matches.size() != 1: return fail("The unresolved site is missing: " + str(site_id))
		var site: Dictionary = matches[0]
		set_site(site)
		for bearing in 6:
			var axis := Vector2.from_angle(float(bearing) * TAU / 6.0)
			var p: Vector2 = site.p
			var target := Vector3(p.x, float(station.SeaHeightAt(p)), p.y)
			var place := p + axis * (1.5 if bearing % 2 else 4.0)
			var height := maxf(bed_y(place) + 1.7, target.y + (8.0 if bearing % 2 else 3.0))
			eye.look_at_from_position(Vector3(place.x, height, place.y), target)
			await draw_frames(24)
			var frame := view.get_texture().get_image()
			if not save_keyframe(frame, "alternate-%03d-%d" % [site_id, bearing]): return false
			var entry := site.duplicate()
			entry["bearing"] = bearing
			entry.merge(strike_at(site))
			if run_kind == Run.SOURCES: entry.merge(scan(frame))
			summaries.append(entry)
			if run_kind == Run.SOURCES and size.x >= 512 and entry.wet > 0 and entry.wet < MIN_WATER_SAMPLES:
				if not await magnify_wet_patch(site, entry, frame): return false
	return true

func magnify_wet_patch(site: Dictionary, entry: Dictionary, frame: Image) -> bool:
	const CLOSEUP_FOV := 20.0
	var pixel := closest_visible_water(frame)
	if pixel.x < 0: return true
	var direction := eye.project_ray_normal(Vector2(pixel))
	var original := eye.global_transform
	var angle := eye.fov
	paused = true
	eye.look_at(eye.global_position + direction)
	eye.fov = CLOSEUP_FOV
	await settle_frozen_camera()
	var magnified := view.get_texture().get_image()
	var sample := entry.duplicate()
	sample.merge(scan(magnified), true)
	sample["closeup_fov"] = CLOSEUP_FOV
	summaries.append(sample)
	eye.global_transform = original
	eye.fov = angle
	await settle_frozen_camera()
	paused = false
	return save_keyframe(magnified, "alternate-%03d-%d-close" % [site.id, entry.bearing])

func closest_visible_water(frame: Image) -> Vector2i:
	var closest := INF
	var pixel := Vector2i(-1, -1)
	for y in range(0, frame.get_height(), SCREEN_GRID):
		for x in range(0, frame.get_width(), SCREEN_GRID):
			var tag := frame.get_pixel(x, y).srgb_to_linear()
			if tag.r <= 0.95 or tag.g >= 0.53: continue
			if minf(absf(tag.b - 0.24), minf(absf(tag.b - 0.45), absf(tag.b - 0.69))) > 0.057: continue
			var distance := Vector2(x, y).distance_squared_to(0.5 * Vector2(frame.get_size()))
			if distance >= closest: continue
			closest = distance
			pixel = Vector2i(x, y)
	return pixel

func set_geographic_sectors() -> void:
	var inland := {}
	const SAMPLE_STEP_M := 2
	var rise: float = station.Ocean.OffshoreRiseMeters
	for z in range(0, BED.get_height(), SAMPLE_STEP_M):
		for x in range(0, BED.get_width(), SAMPLE_STEP_M):
			var tile := BED.get_pixel(x, z)
			if tile.a > rise * tile.b: inland[Vector2i(x, z)] = true
	var largest := 0
	while not inland.is_empty():
		var component := land_component(inland, SAMPLE_STEP_M)
		if component.z > largest:
			largest = roundi(component.z)
			coast_center = Vector2(component.x, component.y) / component.z - 0.5 * Vector2(BED.get_size() - Vector2i.ONE)
	for row in route:
		var d: Vector2 = row.p - coast_center
		row.sector = ("N" if d.y < 0 else "S") + ("W" if d.x < 0 else "E")

func land_component(cells: Dictionary, stride_m: int) -> Vector3:
	var first: Vector2i = cells.keys()[0]
	var stack: Array[Vector2i] = [first]
	cells.erase(first)
	var total := Vector3.ZERO
	while not stack.is_empty():
		var p: Vector2i = stack.pop_back()
		total += Vector3(p.x, p.y, 1.0)
		for direction: Vector2i in [Vector2i.LEFT, Vector2i.RIGHT, Vector2i.UP, Vector2i.DOWN]:
			var adjacent := p + direction * stride_m
			if cells.erase(adjacent): stack.append(adjacent)
	return total

func prepare_contact_probe() -> bool:
	if not prepare_mask_view(): return false
	var code := SURFACE.code
	if code.count(HISTORY_SAMPLE) != 1 or code.count(WINDROW_SAMPLE) != 1:
		return fail("The coast probe requires the production whitewater history and wind rows.")
	# Retain contact foam, impact history and the shoreline roller while excluding offshore whitecaps.
	code = code.replace(HISTORY_SAMPLE, HISTORY_SAMPLE + " breaker = 0.0; history.rg = vec2(0.0);")
	code = code.replace(WINDROW_SAMPLE, "0.0").replace("render_mode ", "render_mode unshaded, fog_disabled, ")
	code = code.insert(code.find(";", code.find("render_mode")) + 1, NORMAL_OUTPUT)
	var probe := Shader.new()
	probe.code = code.insert(code.rfind("\n}"), CONTACT_OUTPUT)
	if not select_surface(probe): return false
	var sand := sand_material().shader.code
	if not sand.contains("float lace ="): return fail("Missing production dry-sand coverage.")
	var checker := Shader.new()
	checker.code = sand.insert(sand.rfind("\n}"), LAND_OUTPUT).replace("render_mode ", "render_mode unshaded, fog_disabled, ")
	return select_sand_shader(checker)

func observe_circuit() -> bool:
	for site in route:
		completed_kinds[site.kind] = true
		set_site(site)
		position_camera(site, 0.0)
		await draw_frames(RING_TICKS)
		var frame := view.get_texture().get_image()
		if not save_keyframe(frame, "ring-%03d" % site.id): return false
		var entry: Dictionary = site.duplicate()
		entry.merge(strike_at(site))
		if run_kind == Run.SOURCES: entry.merge(scan(frame))
		summaries.append(entry)
	if completed_kinds.size() != 3: return fail("The island circuit did not cover the beach, rocks and harbour piles.")
	return true

func strike_at(site: Dictionary) -> Dictionary:
	var events: Texture2D = water.get_shader_parameter("coastal_impacts")
	var image := events.get_image()
	var p := Vector2i((site.p as Vector2).floor()) + image.get_size() / 2
	var event := image.get_pixelv(p)
	return {"event_age_s": float(water.get_shader_parameter("wave_clock")) - event.r, "event_energy": event.b,
		"squall": water.get_shader_parameter("squall")}

func named_strike(point: Vector2) -> Dictionary:
	var chosen := {}
	var shortest := 1.0
	for site in route:
		var d: float = site.p.distance_to(point)
		if site.kind == "rock" and d < shortest:
			chosen = site
			shortest = d
	return chosen

func observe_strikes() -> bool:
	var sites: Array = route.filter(func(s): return s.id == focus_site_id) if focus_site_id >= 0 else STRIKE_SITES.map(named_strike)
	if sites.is_empty(): return fail("The requested strike sites are outside the production survey.")
	var ticks := maxi(MIN_STRIKE_WINDOW_TICKS, patrol_ticks)
	for site in sites:
		if site.is_empty(): return fail("A historical strike location is missing.")
		set_site(site)
		if site.kind == "beach" and focus_site_id >= 0: aim_at_shallow_sand(site)
		else: position_camera(site, 0.0)
		await draw_frames(RING_TICKS)
		var samples: Array[Dictionary] = []
		var bearing := -1
		for tick in ticks:
			await RenderingServer.frame_post_draw
			if tick % 6 != 0: continue
			var row := strike_at(site)
			var frame := view.get_texture().get_image()
			if run_kind == Run.SOURCES: row.merge(scan(frame))
			row["tick"] = tick
			if circuit_scope == CircuitScope.STORM_ONSET: row["bearing"] = bearing
			samples.append(row)
			if active_event(row) or tick == 0:
				if not save_keyframe(frame, "strike-%03d-%04d" % [site.id, tick]): return false
			if circuit_scope == CircuitScope.STORM_ONSET and active_event(row):
				bearing = (bearing + 1) % 8
				move_to_onset_bearing(site, bearing)
		patrol_series[str(site.id)] = {"site": site, "ticks": ticks, "samples": samples}
	return true

func active_event(row: Dictionary) -> bool:
	return row.event_energy >= 0.25 and row.event_age_s >= 0.18 and row.event_age_s <= 1.10

func move_to_onset_bearing(site: Dictionary, bearing: int) -> void:
	const BEARINGS := 8
	var p: Vector2 = site.p
	var target := Vector3(p.x, float(station.SeaHeightAt(p)), p.y)
	var direction := Vector2.from_angle(float(bearing) * TAU / BEARINGS)
	var place := p + 4.0 * direction
	var height := maxf(bed_y(place), target.y) + (5.0 if bearing % 2 else 11.0)
	eye.look_at_from_position(Vector3(place.x, height, place.y), target)

func settle_frozen_camera() -> void:
	# SceneTree pause preserves the FFT step but also suspends Camera3D's automatic transform delivery.
	eye.force_update_transform()
	eye.reset_physics_interpolation()
	RenderingServer.camera_set_transform(eye.get_camera_rid(), eye.get_camera_transform())
	await draw_frames(4)

func aim_at_shallow_sand(site: Dictionary) -> void:
	const SEARCH_RADIUS_M := 6
	const LIP_MID_DEPTH := 0.22
	const SAND_MAX_ROCK := 0.475
	var origin: Vector2 = site.p
	var selected := origin
	var minimum_error := INF
	for z in range(-SEARCH_RADIUS_M, SEARCH_RADIUS_M + 1):
		for x in range(-SEARCH_RADIUS_M, SEARCH_RADIUS_M + 1):
			var p := origin + Vector2(x, z)
			if p.distance_to(origin) > SEARCH_RADIUS_M: continue
			var grid := Vector2i((p + 0.5 * Vector2(BED.get_size() - Vector2i.ONE)).round())
			if BED.get_pixelv(grid).g > SAND_MAX_ROCK: continue
			var error := absf(column(p) - LIP_MID_DEPTH)
			if error < minimum_error:
				minimum_error = error
				selected = p
	var target := Vector3(selected.x, bed_y(selected), selected.y)
	var camera_xz := selected + 1.8 * (site.outward as Vector2)
	var y := maxf(target.y, bed_y(camera_xz)) + 5.0
	eye.look_at_from_position(Vector3(camera_xz.x, y, camera_xz.y), target)

func observe_patrols() -> bool:
	var sand := closest_beach()
	var rock := exposed_rock()
	for site in [sand, rock]:
		if site.is_empty(): return fail("Missing a surveyed long-shot site.")
		set_site(site)
		position_camera(site, 0.0)
		await draw_frames(RING_TICKS)
		previous.clear()
		var rows: Array[Dictionary] = []
		for tick in patrol_ticks:
			position_camera(site, sin(tick * 2.0 * PI / (FIXED_FPS * 9.0)))
			await RenderingServer.frame_post_draw
			if not await patrol_sample(site, tick, rows): return false
		patrol_series[site.kind] = {"site": site, "ticks": patrol_ticks, "samples": rows}
	return true

func patrol_sample(site: Dictionary, tick: int, rows: Array[Dictionary]) -> bool:
	var stride := 2 if circuit_scope == CircuitScope.PLAYER_FILM else 12
	var keyframe := tick % stride == 0
	if run_kind != Run.SOURCES and not keyframe: return true
	var frame := view.get_texture().get_image()
	if keyframe and not save_keyframe(frame, "player-%s-%04d" % [site.kind, tick]): return false
	if run_kind == Run.SOURCES:
		var entry := scan(frame)
		entry["tick"] = tick
		rows.append(entry)
	return true

func closest_beach() -> Dictionary:
	var best := {}
	var shortest := INF
	for site in route:
		if site.kind != "beach": continue
		var d: float = site.p.distance_to(Vector2(BEACH_X, 35.0))
		if d < shortest:
			shortest = d
			best = site
	return best

func exposed_rock() -> Dictionary:
	var best := {}
	var maximum := -INF
	for site in route:
		if site.kind != "rock" or site.islet: continue
		var weight: float = site.transmission * (1.0 + site.swell_incidence)
		if weight > maximum:
			maximum = weight
			best = site
	return best

func set_site(site: Dictionary) -> void:
	previous.clear()
	if run_kind == Run.SOURCES:
		water.set_shader_parameter("circuit_source", site.p)
		water.set_shader_parameter("circuit_kind", 0 if site.kind == "beach" else 1)

func position_camera(site: Dictionary, glide: float) -> void:
	var p: Vector2 = site.p
	var facing: Vector2 = site.outward
	var along := Vector2(-facing.y, facing.x)
	var shore := p + along * (0.8 * glide)
	var stance := shore + facing * (-1.75 if site.kind == "beach" else 4.3) + along * (0.45 * glide)
	var level: float = station.SeaHeightAt(shore)
	var foot := bed_y(stance) if site.kind == "beach" else maxf(bed_y(stance), station.SeaHeightAt(stance))
	eye.fov = PATROL_FOV_DEGREES
	eye.look_at_from_position(Vector3(stance.x, foot + PATROL_EYE_HEIGHT_M, stance.y), Vector3(shore.x, level, shore.y))

func save_keyframe(image: Image, label: String) -> bool:
	var path := "%s/%s-%s.png" % [output, case_name, label]
	return image.save_png(path) == OK or fail("Cannot save coast-circuit keyframe at " + path)

func scan(image: Image) -> Dictionary:
	var counts := {"wet": 0, "foam": 0, "active": 0, "active_foam": 0, "dry": 0, "dry_white": 0,
		"persistent": 0, "large_step": 0, "strength": 0.0, "recent": 0, "recent_foam": 0,
		"nearest_fraction": 1.0, "furthest_fraction": 0.0}
	var current := PackedByteArray()
	current.resize(ceili(float(image.get_width()) / SCREEN_GRID) * ceili(float(image.get_height()) / SCREEN_GRID))
	var i := 0
	for y in range(0, image.get_height(), SCREEN_GRID):
		for x in range(0, image.get_width(), SCREEN_GRID):
			var pixel := image.get_pixel(x, y).srgb_to_linear()
			if absf(pixel.b - 0.96) < 0.02 and absf(pixel.r - 0.02) < 0.006:
				counts.dry += 1
				counts.dry_white += int(pixel.g > DRY_LACE_THRESHOLD)
			elif pixel.r > 0.95 and pixel.g < 0.53:
				current[i] = measure_water_pixel(pixel, counts)
				if current[i] > 0 and previous.size() == current.size() and previous[i] > 0:
					counts.persistent += 1
					counts.large_step += int(current[i] - previous[i] > 254.0 * SUDDEN_COVERAGE_STEP)
			i += 1
	previous = current
	return counts

func measure_water_pixel(pixel: Color, counts: Dictionary) -> int:
	var active := absf(pixel.b - 0.24) < 0.057
	var recent := absf(pixel.b - 0.45) < 0.057
	if not active and not recent and absf(pixel.b - 0.69) >= 0.06: return 0
	var tag := 0.19 if active else (0.40 if recent else 0.64)
	var radius := clampf((pixel.b - tag) / 0.10, 0.0, 1.0)
	var foamy := pixel.g > 0.045
	counts.nearest_fraction = minf(counts.nearest_fraction, radius)
	counts.furthest_fraction = maxf(counts.furthest_fraction, radius)
	counts.wet += 1
	counts.foam += int(foamy)
	counts.active += int(active)
	counts.active_foam += int(active and foamy)
	counts.recent += int(active or recent)
	counts.recent_foam += int((active or recent) and foamy)
	counts.strength += 2.0 * pixel.g
	return 1 + roundi(254.0 * clampf(2.0 * pixel.g, 0.0, 1.0))

func anomalies() -> Array[String]:
	var warnings: Array[String] = []
	for row in summaries:
		var exposed: bool = row.transmission > 0.42 and row.swell_incidence > 0.0
		if row.active >= MIN_WATER_SAMPLES and row.active_foam == 0 and exposed:
			warnings.append("%s %s-%d has visible exposed struck water with zero contact foam." % [case_name, row.kind, row.id])
		if row.dry_white > 2: warnings.append("%s %s-%d has foam on deeply exposed sand." % [case_name, row.kind, row.id])
	for kind in patrol_series:
		var struck_samples := 0
		var foamy_samples := 0
		for row in patrol_series[kind].samples:
			if row.active >= MIN_WATER_SAMPLES:
				struck_samples += 1
				foamy_samples += int(row.active_foam > 0)
			if circuit_scope in [CircuitScope.ALL, CircuitScope.PLAYER_FILM] and row.persistent >= MIN_WATER_SAMPLES and float(row.large_step) / row.persistent > REPORTABLE_FLASH_FRACTION:
				warnings.append("%s %s tick %d: inspect large positive motion on the persistent wet pixels." % [case_name, kind, row.tick])
			if row.dry_white > 2: warnings.append("%s %s tick %d: inspect bright dry sand." % [case_name, kind, row.tick])
		if struck_samples >= 4 and foamy_samples == 0:
			warnings.append("%s site %s: all %d visible samples in the active strike window lacked contact foam." % [case_name, kind, struck_samples])
	return warnings

func write_report() -> bool:
	var warnings: Array = anomalies() if run_kind == Run.SOURCES else []
	var report := FileAccess.open(output + "/circuit-" + case_name + ".json", FileAccess.WRITE)
	if report == null: return fail("Cannot write the coastal circuit report.")
	report.store_string(JSON.stringify({"case": case_name, "mainland_center_xz": coast_center, "ring": summaries, "players": patrol_series, "review": warnings}))
	report.close()
	print("Coastal circuit %s: %d snapshots, %d observation tracks, %d candidates for visual review." %
		[case_name, summaries.size(), patrol_series.size(), warnings.size()])
	return true
