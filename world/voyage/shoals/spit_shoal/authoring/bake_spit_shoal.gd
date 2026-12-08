extends SceneTree

# Island 1: Spit Shoal ("浅潮沙嘴" / SPIT)
# Delicate crescent tidal sandbar 0.87 km east of WATCH harbour, sculpted for +/-0.9 m
# semidiurnal tides: slender silver spine at high tide, gleaming wet flats and buried
# buoy wreckage at low tide.

const ShoalBuilder := preload("res://world/voyage/shoals/authoring/shoal_island_builder.gd")
const ShoalEcology := preload("res://world/voyage/shoals/authoring/shoal_dune_ecology.gd")

const ISLAND_ID := "spit_shoal"
const DISPLAY_NAME := "浅潮沙嘴"
const CALLSIGN := "SPIT"
const ISLAND_CENTER := Vector2(860.0, 140.0)
const GRID_SIZE := 440
const MESH_STEP := 2.2
const SKIRT_OUTER_RADIUS_M := 400.0
const SKIRT_DEPTH_M := 185.0
const OUT_DIR := "res://world/voyage/shoals/spit_shoal"
const SKYLIGHT_TEXEL_M := 1.25

const SOUND_BEACH := 0
const SOUND_TIMBER := 2

# Crescent frame: concave landing bay opens WSW (20 deg south of west) to embrace
# vessels sailing east from WATCH harbour.
const OUT_AXIS := Vector2(0.93969262, -0.34202014)
const TAN_AXIS := Vector2(0.34202014, 0.93969262)
const ARC_CENTER := Vector2(-57.0, 20.5)
const ARC_BASE_RADIUS := 62.0

const LANDING_THETA := 0.06
const LANDING_S := -20.8
const MOORING_LOCAL_XZ := Vector2(-50.0, 18.0)
const BAY_EXIT_DIR := Vector2(-0.98480775, 0.17364818)

const MIN_LANDING_Y := 0.95
const MAX_LANDING_Y := 1.38
const MIN_LANDING_CLEARANCE_M := 6.0
const MIN_MOORING_DEPTH_M := 3.0
const MAX_MOORING_DEPTH_M := 4.8
const MOORING_SWING_RADIUS_M := 8.0
const MAX_SAFE_PROP_EXTENT := 162.0

# Piling cluster post 0 (tallest post) upper shaft point in local space for net_flag_shred lashing.
const PILING_FLAG_LOCAL_ANCHOR := Vector3(-0.46, 2.48, -0.30)
const PILING_SPAN_M := 4.30
const KNUCKLE_NET_SPAN_M := 6.10
const SLOPED_NET_OFFSET_M := 1.48


func _initialize() -> void:
	var builder := ShoalBuilder.new()
	builder.load_manifests()
	var spec := _build_island_spec()
	if not _validate_spec(spec, builder):
		quit(1)
		return
	builder.build_island(spec, Callable(self, "_sample_terrain"))
	quit(0)


func _build_island_spec() -> Dictionary:
	var landing_xz := _bar_point(LANDING_THETA, LANDING_S)
	var landing_local := Vector3(landing_xz.x, _height_at(landing_xz.x, landing_xz.y), landing_xz.y)
	var mooring_local := Vector3(MOORING_LOCAL_XZ.x, 0.0, MOORING_LOCAL_XZ.y)
	# BoatDrive.Forward(yaw) = Vector2(-sin(yaw), -cos(yaw)); face cleanly out of bay toward WATCH.
	var heading := atan2(-BAY_EXIT_DIR.x, -BAY_EXIT_DIR.y)
	return {
		"id": ISLAND_ID, "display_name": DISPLAY_NAME, "callsign": CALLSIGN,
		"center": ISLAND_CENTER, "grid_size": GRID_SIZE, "mesh_step": MESH_STEP,
		"skirt_outer_radius": SKIRT_OUTER_RADIUS_M, "skirt_depth_m": SKIRT_DEPTH_M,
		"out_dir": OUT_DIR, "shore_rays": 72, "skylight_texel_m": SKYLIGHT_TEXEL_M,
		"props": _build_all_props(),
		"micro_specs": _build_micro_specs(),
		"ecology_config": _build_ecology_config(),
		"sound_markers": _build_sound_markers(),
		"landing_local": landing_local, "mooring_local": mooring_local, "heading": heading,
		"gull_soar_count": 4, "gull_soar_radius": 58.0,
		"gull_height_min": 11.0, "gull_height_max": 22.0, "colony_seed": 1011,
	}


# ---------------------------------------------------------------------------
# Analytical Crescent Landform & Tidal Vertex Color Field
# ---------------------------------------------------------------------------

func _r_spine(theta: float) -> float:
	var knuckle := 4.2 * exp(-pow((theta + 0.42) / 0.30, 2.0))
	var south_belly := 2.4 * exp(-pow((theta - 0.40) / 0.38, 2.0))
	var nw_hook := 3.4 * smoothstep(0.78, 1.45, -theta)
	var south_hook := 3.2 * smoothstep(0.92, 1.55, theta)
	var meander := 1.35 * sin(theta * 2.8 + 0.35) + 0.60 * cos(theta * 5.3 - 0.7)
	return ARC_BASE_RADIUS + knuckle + south_belly - nw_hook - south_hook + meander


func _bar_outward(theta: float) -> Vector2:
	return OUT_AXIS * cos(theta) + TAN_AXIS * sin(theta)


func _bar_tangent(theta: float) -> Vector2:
	return -OUT_AXIS * sin(theta) + TAN_AXIS * cos(theta)


func _bar_point(theta: float, s: float) -> Vector2:
	return ARC_CENTER + _bar_outward(theta) * (_r_spine(theta) + s)


func _ambient_bed(x: float, z: float, r: float, u: float) -> float:
	# Drop smoothly from the crescent's actual outer flank (r from ARC_CENTER) with organic warp so the
	# 10-24 m pelagic boundary never forms a circular halo centered at (0, 0).
	var warp := 22.0 * sin(x * 0.015 + z * 0.012) + 14.0 * cos(x * 0.021 - z * 0.017)
	var d_origin := Vector2(x, z).length()
	var d_arc := maxf(r - 48.0, d_origin - 34.0)
	var shelf_t := clampf((d_arc + warp * smoothstep(32.0, 72.0, d_arc)) / 142.0, 0.0, 1.0)
	var outer_bed := lerpf(-8.6, -48.0, pow(shelf_t, 1.08))
	var mouth_open := 1.0 - smoothstep(-54.0, -2.0, u)
	var bay_shelter := exp(-pow(r / 56.0, 2.2))
	var bay_bed := lerpf(-3.65, -13.0, 1.0 - smoothstep(-55.0, 18.0, u))
	return lerpf(outer_bed, bay_bed, bay_shelter * (1.0 - 0.45 * mouth_open))


func _crest_height(theta: float) -> float:
	var spine_core := 4.62 * exp(-pow(absf(theta - 0.02) / 0.94, 2.30))
	var nw_spit := 0.78 * exp(-pow((theta + 1.12) / 0.38, 2.0))
	var south_spit := 0.88 * exp(-pow((theta - 1.18) / 0.34, 2.0))
	# Shallow wash channel near south tip floods at +0.9 m high tide, walkable at mean/low tide.
	var wash_cut := 0.78 * exp(-pow((theta - 0.91) / 0.14, 2.0))
	var dune_wave := (0.12 * sin(theta * 5.4 + 0.5) + 0.07 * cos(theta * 9.2 - 0.9))
	dune_wave *= exp(-pow(theta / 0.78, 2.0))
	return -1.02 + spine_core + nw_spit + south_spit - wash_cut + dune_wave


func _runnel_masks(theta: float, s: float) -> Vector2:
	# Runnel 1: curved northern inner flat drainage trough (avoids central landing beach).
	var r1_t := clampf((theta + 0.72) / 0.54, 0.0, 1.0)
	var r1_s := -14.5 - 20.5 * r1_t + 2.2 * sin(r1_t * TAU)
	var r1_end := smoothstep(-0.78, -0.65, theta) * (1.0 - smoothstep(-0.24, -0.14, theta))
	var r1_mask := exp(-pow((s - r1_s) / 3.1, 2.0)) * r1_end

	# Runnel 2: south wash saddle draining smoothly across the southern inner tidal flat.
	var wash_r := exp(-pow((theta - (0.91 + 0.007 * s)) / 0.115, 2.0))
	wash_r *= smoothstep(-16.0, -7.0, s) * (1.0 - smoothstep(5.5, 13.0, s))
	var r2_t := clampf((0.92 - theta) / 0.60, 0.0, 1.0)
	var r2_s := -10.0 - 22.0 * r2_t + 2.4 * sin(r2_t * PI * 1.8)
	var r2_end := smoothstep(0.28, 0.38, theta) * (1.0 - smoothstep(0.86, 0.96, theta))
	var r2_flat := exp(-pow((s - r2_s) / 3.3, 2.0)) * r2_end
	return Vector2(r1_mask, maxf(wash_r, r2_flat))


func _bar_elevation(theta: float, s: float, knuckle: float, amb_bed: float) -> float:
	var h_crest := _crest_height(theta)
	var body := exp(-pow(theta / 1.08, 2.0))
	var w_out := lerpf(8.0, 12.6, body) + 4.0 * knuckle
	var w_in := lerpf(13.5, 25.5, body)
	var cross := 0.0
	var s_fade := 0.0
	if s >= 0.0:
		cross = exp(-pow(s / w_out, 1.90))
		s_fade = 1.0 - smoothstep(w_out * 1.20, w_out * 2.65, s)
	else:
		cross = exp(-pow((-s) / w_in, 1.62))
		s_fade = 1.0 - smoothstep(w_in * 1.38, w_in * 2.02, -s)

	var bar_elev := -1.55 + (h_crest + 1.55) * cross
	var flat_shoulder := exp(-pow((s + 26.0) / 8.5, 2.0)) * exp(-pow(theta / 1.18, 2.0))
	bar_elev += 0.26 * flat_shoulder
	var arc_mask := 1.0 - smoothstep(1.52, 2.05, absf(theta))
	return lerpf(amb_bed, bar_elev, arc_mask * s_fade)


func _sample_color(y: float, theta: float, s: float, knuckle_toe: float,
		runnels: Vector2, n1: float, n2: float) -> Color:
	var rock_r := clampf(knuckle_toe * (0.14 + 0.04 * (0.5 + 0.5 * n2)), 0.0, 0.18)
	var dune_t := clampf((y - 2.1) / 1.60, 0.0, 1.0)
	var dune_g := smoothstep(1.75, 2.12, y) * clampf(lerpf(0.50, 0.88, dune_t) + 0.06 * n1, 0.0, 0.90)
	var flat_film := smoothstep(-0.95, -0.35, y) * (1.0 - smoothstep(0.05, 0.55, y))
	flat_film *= smoothstep(0.20, 0.85, 0.5 + 0.5 * n1) * (1.0 if s < -12.0 else 0.0)
	var runnel_raw := maxf(maxf(runnels.x * 0.96, runnels.y * 0.98), flat_film * 0.36)
	var runnel_b := clampf(runnel_raw * (1.0 - smoothstep(0.85, 1.45, y)), 0.0, 1.0)
	var strand_c := 1.24 + 0.14 * sin(theta * 4.5 + 0.8) + 0.07 * n1
	var landing_clean := 1.0 - 0.45 * exp(-pow((theta - LANDING_THETA) / 0.16, 2.0)) * (1.0 if s < 0.0 else 0.0)
	var wrack_a := clampf(exp(-pow((y - strand_c) / 0.56, 2.0)) * landing_clean * (0.76 + 0.24 * (0.5 + 0.5 * n2)), 0.0, 0.96)
	return Color(rock_r, dune_g, runnel_b, wrack_a)


func _sample_terrain(x: float, z: float) -> Dictionary:
	var rel := Vector2(x, z) - ARC_CENTER
	var u := rel.dot(OUT_AXIS)
	var v := rel.dot(TAN_AXIS)
	var r := rel.length()
	var theta := atan2(v, u)
	var s := r - _r_spine(theta)

	var knuckle := exp(-pow((theta + 0.42) / 0.28, 2.0))
	var amb_bed := _ambient_bed(x, z, r, u)
	var y := _bar_elevation(theta, s, knuckle, amb_bed)

	var n1 := sin(x * 0.075 + z * 0.062) * cos(x * 0.048 - z * 0.081)
	var n2 := 0.5 * sin(x * 0.19 - z * 0.15 + 1.1) + 0.5 * cos(x * 0.23 + z * 0.17)
	y += (0.09 * n1 + 0.04 * n2) * smoothstep(0.25, 2.2, y) + 0.025 * n1 * smoothstep(-1.4, 0.2, y)

	var knuckle_toe := knuckle * exp(-pow((s - 12.2) / 4.4, 2.0))
	y += 0.18 * knuckle_toe

	var runnels := _runnel_masks(theta, s)
	var carve_env := smoothstep(-1.1, -0.25, y) * (1.0 - smoothstep(1.1, 1.75, y))
	y -= (0.17 * runnels.x + 0.16 * runnels.y) * carve_env
	var col := _sample_color(y, theta, s, knuckle_toe, runnels, n1, n2)
	return { "y": y, "color": col }


func _height_at(x: float, z: float) -> float:
	var s: Dictionary = _sample_terrain(x, z)
	return float(s["y"])


# ---------------------------------------------------------------------------
# Orientation & Prop Helpers
# ---------------------------------------------------------------------------

# In Godot Basis(Vector3.UP, yaw) maps local +X (1,0,0) to (cos(yaw), 0, -sin(yaw)).
func _yaw_along(dir: Vector2) -> float:
	var d := dir.normalized()
	return atan2(-d.y, d.x)


func _yaw_for_local_x(from_pt: Vector2, to_pt: Vector2) -> float:
	return _yaw_along(to_pt - from_pt)


# ShoalIslandBuilder computes pos3.y = ground_y - burial + y_offset, so burial is positive to sink.
func _prop(kit: String, pos: Vector2, yaw: float, scale_v: Vector3, burial: float,
		slope_align: float, allow_perch: bool = false, y_offset: float = 0.0,
		tilt: Vector3 = Vector3.ZERO, tint: Color = Color.WHITE) -> Dictionary:
	return {
		"kit": kit,
		"pos": pos,
		"yaw": yaw,
		"scale": scale_v,
		"burial": burial,
		"y_offset": y_offset,
		"slope_align": slope_align,
		"tilt": tilt,
		"tint": tint,
		"allow_perch": allow_perch,
	}


func _sloped_net_from(anchor: Vector2, down_dir: Vector2, scale_v: Vector3 = Vector3.ONE,
		y_offset: float = 0.0) -> Dictionary:
	var dir := down_dir.normalized()
	var pos := anchor + dir * (SLOPED_NET_OFFSET_M * scale_v.x)
	return _prop("net_drape_sloped", pos, _yaw_along(dir), scale_v, 0.0, 0.15, false, y_offset)


func _append_bar_props(props: Array, specs: Array, burial: float, slope_align: float) -> void:
	for row_item in specs:
		var row: Array = row_item
		var kit: String = String(row[0])
		var th: float = float(row[1])
		var s: float = float(row[2])
		var dyaw: float = float(row[3])
		var sc: float = float(row[4])
		props.append(_prop(kit, _bar_point(th, s), _yaw_along(_bar_tangent(th)) + dyaw, Vector3(sc, sc, sc), burial, slope_align))


func _build_all_props() -> Array:
	var props: Array = []
	props.append_array(_build_vignette_nw_horn())
	props.append_array(_build_vignette_reef_knuckle())
	props.append_array(_build_vignette_wrack_line())
	props.append_array(_build_vignette_south_spit())
	return props


# ---------------------------------------------------------------------------
# Vignette 1: North-West Horn Anchor Point (11 props)
# ---------------------------------------------------------------------------

func _build_vignette_nw_horn() -> Array:
	var props: Array = []
	var p1 := _bar_point(-0.98, -2.0)
	var p2_dir := (_bar_point(-1.07, -2.2) - p1).normalized()
	var p2 := p1 + p2_dir * PILING_SPAN_M
	var p1_yaw := _yaw_along(_bar_tangent(-0.98)) + 0.25
	var p1_scale := Vector3(1.06, 1.08, 1.06)
	var p1_burial := 0.18
	var mid := (p1 + p2) * 0.5
	var inward := -_bar_outward(-0.98)
	var tang := _bar_tangent(-0.98)

	# Keep slope_align = 0.0 on Piling #1 (posts already lean in mesh) so flag lashing is exact.
	props.append(_prop("drift_piling_cluster", p1, p1_yaw, p1_scale, p1_burial, 0.0, true))
	props.append(_prop("drift_piling_cluster", p2, p1_yaw - 0.58, Vector3(0.95, 0.92, 0.95), 0.18, 0.10))
	props.append(_prop("net_drape_arch", mid, _yaw_for_local_x(p1, p2), Vector3.ONE, 0.0, 0.15, false, 0.05))
	props.append(_sloped_net_from(p1, inward + tang * 0.35, Vector3(1.0, 0.96, 1.0)))

	# Lash net_flag_shred directly onto Piling #1's tallest post shaft so it never floats.
	var shaft_rel := Basis(Vector3.UP, p1_yaw) * (PILING_FLAG_LOCAL_ANCHOR * p1_scale)
	var flag_pos := p1 + Vector2(shaft_rel.x, shaft_rel.z)
	var flag_y_off := (_height_at(p1.x, p1.y) - p1_burial + shaft_rel.y) - _height_at(flag_pos.x, flag_pos.y)
	props.append(_prop("net_flag_shred", flag_pos, _yaw_along(Vector2(0.92, -0.38)), Vector3(1.08, 1.05, 1.08), 0.0, 0.0, false, flag_y_off))

	props.append(_prop("rope_coil_anchor", p1 + inward * 1.65 - tang * 0.85, p1_yaw + 1.1, Vector3(1.02, 1.0, 1.02), 0.03, 0.80))
	props.append(_prop("wreck_drum_tire_loose", p2 + inward * 1.55 - tang * 0.90, p1_yaw - 0.8, Vector3(1.0, 1.0, 1.0), 0.08, 0.75))
	props.append(_prop("net_mound_b", mid + inward * 2.05, p1_yaw + 0.45, Vector3(1.04, 1.0, 1.04), 0.05, 0.72))
	props.append(_prop("drift_plank_pile_a", _bar_point(-0.88, -4.0), _yaw_along(_bar_tangent(-0.88)) + 0.18, Vector3(1.05, 1.0, 1.05), 0.06, 0.65))
	props.append(_prop("drift_trunk_bent_b", _bar_point(-1.18, 0.6), _yaw_along(_bar_tangent(-1.18)) - 0.14, Vector3(0.96, 0.94, 0.96), 0.09, 0.65))
	props.append(_prop("net_ground_snag", _bar_point(-1.14, -7.2), _yaw_along(_bar_tangent(-1.14)) + 0.32, Vector3(1.02, 1.0, 1.02), 0.02, 0.88))
	return props


# ---------------------------------------------------------------------------
# Vignette 2: Outer Reef Knuckle Wreck Cluster (10 props)
# ---------------------------------------------------------------------------

func _build_vignette_reef_knuckle() -> Array:
	var props: Array = []
	var p_spar := _bar_point(-0.42, 15.8)
	var p_bell := _bar_point(-0.33, 11.8)
	var root_dir := (_bar_point(-0.22, 8.2) - p_bell).normalized()
	var p_root := p_bell + root_dir * KNUCKLE_NET_SPAN_M
	var p_drum := _bar_point(-0.50, 11.4)

	# Tall 4.2 m leaning spar buoy stands dramatically on the outer reef knuckle (visible from WATCH).
	props.append(_prop("wreck_spar_upright_lean", p_spar, _yaw_along(_bar_tangent(-0.42)) - 0.18, Vector3(1.06, 1.08, 1.06), 0.16, 0.12, true))
	props.append(_prop("wreck_bell_tilted_red", p_bell, _yaw_along(_bar_tangent(-0.33)) - 0.55, Vector3(1.02, 1.02, 1.02), 0.16, 0.30))
	# Orient rootball local -X (tall root mass) toward bell buoy so net_drape_wide bridges both peaks.
	props.append(_prop("drift_rootball_a", p_root, _yaw_for_local_x(p_bell, p_root), Vector3(1.04, 1.04, 1.04), 0.12, 0.50))
	props.append(_prop("net_drape_wide", (p_bell + p_root) * 0.5, _yaw_for_local_x(p_bell, p_root), Vector3.ONE, 0.0, 0.18, false, 0.08))
	props.append(_prop("wreck_drum_crushed", p_drum, _yaw_along(_bar_tangent(-0.50)) + 0.42, Vector3(1.0, 1.0, 1.0), 0.18, 0.40))
	props.append(_prop("wreck_chain_drag", _bar_point(-0.43, 18.8), _yaw_along(_bar_outward(-0.43)) + 0.22, Vector3(1.05, 1.0, 1.05), 0.03, 0.90))
	props.append(_prop("wreck_chain_drag", _bar_point(-0.34, 15.4), _yaw_along(_bar_outward(-0.34)) - 0.18, Vector3(1.0, 1.0, 1.0), 0.03, 0.90))
	props.append(_prop("wreck_harbour_cluster", _bar_point(-0.34, 6.4), _yaw_along(_bar_tangent(-0.34)) + 0.65, Vector3(1.02, 1.02, 1.02), 0.09, 0.60))
	props.append(_prop("net_mound_a", _bar_point(-0.49, 8.2), _yaw_along(_bar_tangent(-0.49)) - 0.35, Vector3(1.05, 1.0, 1.05), 0.05, 0.70))
	props.append(_prop("drift_plank_pile_b", _bar_point(-0.27, 13.0), _yaw_along(_bar_tangent(-0.27)) + 0.24, Vector3(1.0, 1.0, 1.0), 0.05, 0.65))
	return props


# ---------------------------------------------------------------------------
# Vignette 3: Central High-Tide Driftwood Wrack Line (32 props)
# Keeps central inner landing beach (theta in [-0.14, +0.28], s < -10) completely clear.
# ---------------------------------------------------------------------------

func _build_vignette_wrack_line() -> Array:
	var props: Array = []
	props.append_array(_build_wrack_rootballs_and_nets())
	props.append_array(_build_wrack_trunks())
	props.append_array(_build_wrack_branches())
	props.append_array(_build_wrack_planks())
	props.append_array(_build_wrack_net_mounds())
	return props


func _build_wrack_rootballs_and_nets() -> Array:
	var props: Array = []
	var rb_north := _bar_point(-0.56, -11.2)
	var rb_south := _bar_point(0.46, -12.0)
	var rb_east := _bar_point(0.22, 8.8)

	props.append(_prop("drift_rootball_b", rb_north, _yaw_along(_bar_tangent(-0.56)) + 0.18, Vector3(1.04, 1.04, 1.04), 0.10, 0.45))
	props.append(_sloped_net_from(rb_north - _bar_tangent(-0.56) * 1.4, -_bar_outward(-0.56) - _bar_tangent(-0.56) * 0.25, Vector3(0.96, 0.94, 0.96)))

	props.append(_prop("drift_rootball_b", rb_south, _yaw_along(-_bar_tangent(0.46)) - 0.20, Vector3(1.02, 1.02, 1.02), 0.10, 0.45))
	props.append(_sloped_net_from(rb_south + _bar_tangent(0.46) * 1.35, -_bar_outward(0.46) + _bar_tangent(0.46) * 0.20, Vector3(0.95, 0.94, 0.95)))

	props.append(_prop("drift_rootball_a", rb_east, _yaw_along(_bar_tangent(0.22)) - 0.28, Vector3(1.0, 1.0, 1.0), 0.11, 0.45))
	props.append(_sloped_net_from(rb_east - _bar_tangent(0.22) * 1.5, _bar_outward(0.22) + _bar_tangent(0.22) * 0.15, Vector3(0.94, 0.90, 0.94)))
	return props


func _build_wrack_trunks() -> Array:
	var props: Array = []
	# 4 bent_a + 3 bent_b following the curved high-tide strandline arc.
	props.append(_prop("drift_trunk_bent_a", _bar_point(-0.34, -14.0), _yaw_along(_bar_tangent(-0.34)) + 0.14, Vector3(1.05, 1.0, 1.05), 0.08, 0.60))
	props.append(_prop("drift_trunk_bent_a", _bar_point(0.02, -8.4), _yaw_along(_bar_tangent(0.02)) - 0.10, Vector3(1.08, 1.04, 1.08), 0.09, 0.55, true))
	props.append(_prop("drift_trunk_bent_a", _bar_point(0.34, -14.2), _yaw_along(_bar_tangent(0.34)) - 0.16, Vector3(1.02, 1.0, 1.02), 0.08, 0.60))
	props.append(_prop("drift_trunk_bent_a", _bar_point(0.52, 7.6), _yaw_along(_bar_tangent(0.52)) + 0.22, Vector3(0.98, 0.96, 0.98), 0.09, 0.62))

	props.append(_prop("drift_trunk_bent_b", _bar_point(-0.69, -7.8), _yaw_along(_bar_tangent(-0.69)) - 0.20, Vector3(1.0, 0.98, 1.0), 0.08, 0.65))
	props.append(_prop("drift_trunk_bent_b", _bar_point(-0.04, 9.6), _yaw_along(_bar_tangent(-0.04)) + 0.18, Vector3(1.04, 1.0, 1.04), 0.08, 0.65))
	props.append(_prop("drift_trunk_bent_b", _bar_point(0.64, -9.8), _yaw_along(_bar_tangent(0.64)) + 0.12, Vector3(0.96, 0.95, 0.96), 0.08, 0.65))
	return props


func _build_wrack_branches() -> Array:
	var props: Array = []
	var specs: Array = [
		["drift_fork_branch_a", -0.45, -13.0, 0.34, 1.02],
		["drift_fork_branch_b", -0.24, -13.4, -0.42, 0.96],
		["drift_fork_branch_a", 0.54, -11.4, 0.28, 1.00],
		["drift_fork_branch_b", 0.72, -8.2, -0.30, 0.94],
		["drift_fork_branch_a", -0.11, 10.6, 0.45, 0.98],
		["drift_fork_branch_b", 0.10, 9.8, -0.22, 0.95],
		["drift_fork_branch_a", 0.37, 8.8, 0.19, 1.04],
		["drift_fork_branch_b", 0.63, 6.4, -0.48, 0.92],
	]
	_append_bar_props(props, specs, 0.06, 0.70)
	return props


func _build_wrack_planks() -> Array:
	var props: Array = []
	var specs: Array = [
		["drift_plank_pile_a", -0.62, -9.6, 0.24, 1.02],
		["drift_plank_pile_b", -0.27, -11.2, -0.31, 0.98],
		["drift_plank_pile_a", 0.38, -11.6, 0.15, 1.04],
		["drift_plank_pile_b", 0.69, -6.2, -0.25, 0.96],
		["drift_plank_pile_a", 0.06, 10.8, 0.38, 1.00],
		["drift_plank_pile_b", 0.44, 8.2, -0.18, 0.98],
	]
	_append_bar_props(props, specs, 0.05, 0.68)
	return props


func _build_wrack_net_mounds() -> Array:
	var props: Array = []
	var specs: Array = [
		["net_mound_a", -0.50, -14.2, 0.42, 1.04],
		["net_mound_b", -0.21, -15.4, -0.55, 0.98],
		["net_mound_a", 0.41, -14.8, 0.28, 1.02],
		["net_mound_b", 0.59, -11.8, -0.36, 0.96],
		["net_mound_a", 0.16, 10.6, 0.64, 1.00],
	]
	_append_bar_props(props, specs, 0.05, 0.74)
	return props


# ---------------------------------------------------------------------------
# Vignette 4: South Spit Low-Tide Reveal (12 props)
# Exposed dramatically at -0.9 m low tide; flooded/awash at +0.9 m high tide.
# ---------------------------------------------------------------------------

func _build_vignette_south_spit() -> Array:
	var props: Array = []
	var p_hull := _bar_point(1.31, -6.4)
	var p_truss := _bar_point(1.16, -5.2)
	var p_ribs := _bar_point(0.86, -13.5)
	var p_can := _bar_point(1.19, 3.2)

	props.append(_prop("wreck_bell_hull_buried", p_hull, _yaw_along(_bar_tangent(1.31)) + 0.52, Vector3(1.04, 1.04, 1.04), 0.16, 0.35))
	props.append(_prop("wreck_bell_truss_snapped", p_truss, _yaw_for_local_x(p_hull, p_truss) + 0.28, Vector3(1.0, 1.0, 1.0), 0.10, 0.55))
	props.append(_prop("drift_boat_ribs", p_ribs, _yaw_along(_bar_tangent(0.86)) - 0.38, Vector3(1.06, 1.04, 1.06), 0.22, 0.60))
	props.append(_prop("wreck_warning_can", p_can, _yaw_along(_bar_tangent(1.19)) - 0.24, Vector3(1.02, 1.04, 1.02), 0.18, 0.18, true))

	props.append(_prop("wreck_chain_drag", _bar_point(1.34, -9.8), _yaw_along(-_bar_outward(1.34)) + 0.26, Vector3(1.04, 1.0, 1.04), 0.03, 0.92))
	props.append(_prop("wreck_chain_drag", _bar_point(1.22, 6.4), _yaw_along(_bar_outward(1.22)) - 0.20, Vector3(0.98, 1.0, 0.98), 0.03, 0.90))

	# 3 flat ground-snagged nets sprawled over southern wet runnels and low-tide sand flats.
	props.append(_prop("net_ground_snag", _bar_point(0.70, -20.5), _yaw_along(_bar_tangent(0.70)) + 0.44, Vector3(1.06, 1.0, 1.06), 0.02, 0.92))
	props.append(_prop("net_ground_snag", _bar_point(0.92, -5.2), _yaw_along(_bar_outward(0.92)) + 0.30, Vector3(1.0, 1.0, 1.0), 0.02, 0.90))
	props.append(_prop("net_ground_snag", _bar_point(1.40, -1.8), _yaw_along(_bar_tangent(1.40)) - 0.35, Vector3(1.04, 1.0, 1.04), 0.02, 0.92))

	props.append(_prop("rope_coil_anchor", _bar_point(0.80, -10.4), _yaw_along(_bar_tangent(0.80)) + 0.90, Vector3(1.0, 1.0, 1.0), 0.05, 0.85))
	props.append(_prop("drift_trunk_bent_b", _bar_point(0.98, 4.0), _yaw_along(_bar_tangent(0.98)) - 0.22, Vector3(0.94, 0.92, 0.94), 0.12, 0.70))
	props.append(_prop("wreck_drum_tire_loose", _bar_point(1.06, -5.6), _yaw_along(_bar_tangent(1.06)) + 0.60, Vector3(0.98, 0.98, 0.98), 0.10, 0.80))
	return props


# ---------------------------------------------------------------------------
# Micro-Debris, Dune Vegetation & Coastal Sound Markers
# ---------------------------------------------------------------------------

func _build_micro_specs() -> Array:
	return [
		{ "kit": "micro_twig_a", "count": 180, "seed": 10111, "min_y": 0.45, "max_y": 2.85, "min_scale": 0.75, "max_scale": 1.45, "max_slope": 0.35, "wrack_bias": 0.20, "vis_end": 36.0 },
		{ "kit": "micro_twig_b", "count": 160, "seed": 10112, "min_y": 0.40, "max_y": 2.75, "min_scale": 0.75, "max_scale": 1.40, "max_slope": 0.35, "wrack_bias": 0.18, "vis_end": 36.0 },
		{ "kit": "micro_shell_cluster", "count": 220, "seed": 10113, "min_y": -0.55, "max_y": 2.25, "min_scale": 0.75, "max_scale": 1.40, "max_slope": 0.32, "wrack_bias": 0.10, "vis_end": 34.0 },
		{ "kit": "micro_pebble_cluster", "count": 160, "seed": 10114, "min_y": -0.60, "max_y": 1.85, "min_scale": 0.75, "max_scale": 1.35, "max_slope": 0.35, "wrack_bias": 0.05, "vis_end": 34.0 },
		{ "kit": "micro_kelp_wrack", "count": 190, "seed": 10115, "min_y": 0.35, "max_y": 2.15, "min_scale": 0.80, "max_scale": 1.45, "max_slope": 0.35, "wrack_bias": 0.45, "vis_end": 42.0 },
		{ "kit": "micro_net_float", "count": 65, "seed": 10116, "min_y": 0.55, "max_y": 2.25, "min_scale": 0.85, "max_scale": 1.30, "max_slope": 0.35, "wrack_bias": 0.55, "vis_end": 38.0 },
	]


func _build_ecology_config() -> Dictionary:
	var cfg := ShoalEcology.new().default_biome_preset(ISLAND_ID)
	cfg["landing_clear_radius"] = 9.0
	return cfg


func _build_sound_markers() -> Array:
	var p_inner := _bar_point(LANDING_THETA, -29.0)
	var p_outer := _bar_point(0.08, 15.2)
	var p_south := _bar_point(0.98, 6.2)
	var p_pile := _bar_point(-1.02, -2.1)
	return [
		{ "name": "InnerCoveBeach", "pos": Vector3(p_inner.x, _height_at(p_inner.x, p_inner.y), p_inner.y), "material": SOUND_BEACH },
		{ "name": "OuterSurfBar", "pos": Vector3(p_outer.x, _height_at(p_outer.x, p_outer.y), p_outer.y), "material": SOUND_BEACH },
		{ "name": "SouthSpitWash", "pos": Vector3(p_south.x, _height_at(p_south.x, p_south.y), p_south.y), "material": SOUND_BEACH },
		{ "name": "NwHornPilings", "pos": Vector3(p_pile.x, _height_at(p_pile.x, p_pile.y), p_pile.y), "material": SOUND_TIMBER },
	]


# ---------------------------------------------------------------------------
# Fail-Fast Pre-Bake Validation
# ---------------------------------------------------------------------------

func _validate_spec(spec: Dictionary, builder: ShoalBuilder) -> bool:
	var landing: Vector3 = spec["landing_local"]
	var mooring: Vector3 = spec["mooring_local"]
	var props: Array = spec["props"]

	if not _validate_berth(landing, mooring):
		return false
	if not _validate_props(props, Vector2(landing.x, landing.z), builder):
		return false

	var mooring_depth := -_height_at(mooring.x, mooring.z)
	print("Validated spit_shoal: landing=%s (Y=%.2f m) | mooring=%s (depth=%.2f m) | props=%d" % [
		str(landing), landing.y, str(mooring), mooring_depth, props.size()
	])
	return true


func _validate_berth(landing: Vector3, mooring: Vector3) -> bool:
	assert(landing.y >= MIN_LANDING_Y and landing.y <= MAX_LANDING_Y,
		"Landing elevation out of safe beach band: %.2f m" % landing.y)
	var mooring_depth := -_height_at(mooring.x, mooring.z)
	assert(mooring_depth >= MIN_MOORING_DEPTH_M and mooring_depth <= MAX_MOORING_DEPTH_M,
		"Mooring depth out of sheltered anchorage range [%.1f, %.1f]: %.2f m" % [
			MIN_MOORING_DEPTH_M, MAX_MOORING_DEPTH_M, mooring_depth
		])
	for i in range(12):
		var a := TAU * float(i) / 12.0
		var sx := mooring.x + cos(a) * MOORING_SWING_RADIUS_M
		var sz := mooring.z + sin(a) * MOORING_SWING_RADIUS_M
		var swing_depth := -_height_at(sx, sz)
		assert(swing_depth >= MIN_MOORING_DEPTH_M,
			"Mooring swing circle too shallow at (%.1f, %.1f): %.2f m" % [sx, sz, swing_depth])
	return true


func _validate_props(props: Array, landing_xz: Vector2, builder: ShoalBuilder) -> bool:
	var min_clear := INF
	for item in props:
		var entry: Dictionary = item
		var kit: String = String(entry["kit"])
		var pos: Vector2 = entry["pos"]
		var info: Dictionary = builder.get_manifest(kit)
		assert(not info.is_empty(), "Unknown shoal kit piece in spit_shoal: " + kit)
		assert(absf(pos.x) <= MAX_SAFE_PROP_EXTENT and absf(pos.y) <= MAX_SAFE_PROP_EXTENT,
			"Prop '%s' outside safe island extent: %s" % [kit, str(pos)])
		var dist := pos.distance_to(landing_xz)
		min_clear = minf(min_clear, dist)
		assert(dist >= MIN_LANDING_CLEARANCE_M,
			"Prop '%s' at %s intrudes on landing beach (%.2f m < %.1f m)" % [kit, str(pos), dist, MIN_LANDING_CLEARANCE_M])
	print("  -> Landing beach nearest prop clearance: %.2f m" % min_clear)
	return true
