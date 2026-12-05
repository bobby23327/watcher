extends SceneTree
## Authoring baker for Island 2: Wrack Cove (`wrack_cove` / `WRACK` / `浮木礁湾`).
## Sweeping ~245 m maritime crescent opening SW/SSW into a ~115 m sheltered sandy cove,
## backed along the exposed E/NE shoulder by stepped wave-break limestone/basalt shelves
## and dressed with five cohesive North Sea driftwood, buoy-wreck, and trawl-net vignettes.

const ShoalEcology := preload("res://world/voyage/shoals/authoring/shoal_dune_ecology.gd")

const ISLAND_ID := "wrack_cove"
const DISPLAY_NAME := "浮木礁湾"
const CALLSIGN := "WRACK"
const ISLAND_CENTER := Vector2(1580.0, -340.0)
const GRID_SIZE := 560
const MESH_STEP := 2.8
const SKIRT_OUTER_RADIUS_M := 455.0
const SKIRT_DEPTH_M := 185.0
const OUT_DIR := "res://world/voyage/shoals/wrack_cove"
const SHORE_RAYS := 96
const SKYLIGHT_TEXEL_M := 1.25

# Crescent polar frame: cove opens SW/SSW (~212 deg), windward back faces NNE (~32 deg).
const COVE_CENTER := Vector2(-22.0, 35.0)
const BACK_DIR := Vector2(0.530, -0.848)
const RIGHT_DIR := Vector2(0.848, 0.530)

const OFFSHORE_FLOOR_M := -48.0
const COVE_ANCHORAGE_FLOOR_M := -5.2
const LANDING_PHI := -0.15
const LANDING_TARGET_Y := 1.25
const LANDING_CLEARANCE_M := 7.5
const MOORING_RADIUS_M := 16.0
const MOORING_MIN_Y := -5.5
const MOORING_MAX_Y := -3.5

const NET_WIDE_SPAN_M := 6.44
const NET_ARCH_SPAN_M := 4.46
const PILING_TALL_TIP_LOCAL := Vector3(-0.354, 2.728, -0.320)
const SPAR_COLLAR_LOCAL := Vector3(1.240, 2.320, 0.360)

const SOUND_MAT_BEACH := 0
const SOUND_MAT_ROCK := 1
const SOUND_MAT_TIMBER := 2

var _piling_one_pos := Vector2.ZERO
var _bell_red_pos := Vector2.ZERO
var _bell_green_pos := Vector2.ZERO
var _hull_buried_pos := Vector2.ZERO
var _truss_snapped_pos := Vector2.ZERO
var _west_gap_pos := Vector2.ZERO
var _east_gap_pos := Vector2.ZERO


func _initialize() -> void:
	var builder := ShoalIslandBuilder.new()
	builder.load_manifests()
	var spec := _build_spec()
	_verify_spec(spec, builder)
	builder.build_island(spec, Callable(self, "_sample_point"))
	quit(0)


func _build_spec() -> Dictionary:
	var props := _build_props()
	var landing_xz := _find_elevation_point(LANDING_PHI, LANDING_TARGET_Y, 34.0, 58.0)
	var landing_y := _height_at(landing_xz.x, landing_xz.y)
	var mooring_xz := _polar(MOORING_RADIUS_M, LANDING_PHI)
	var open_dir := -BACK_DIR
	var boat_heading := atan2(-open_dir.x, -open_dir.y)
	return {
		"id": ISLAND_ID,
		"display_name": DISPLAY_NAME,
		"callsign": CALLSIGN,
		"center": ISLAND_CENTER,
		"grid_size": GRID_SIZE,
		"mesh_step": MESH_STEP,
		"skirt_outer_radius": SKIRT_OUTER_RADIUS_M,
		"skirt_depth_m": SKIRT_DEPTH_M,
		"shore_rays": SHORE_RAYS,
		"skylight_texel_m": SKYLIGHT_TEXEL_M,
		"out_dir": OUT_DIR,
		"props": props,
		"micro_specs": _build_micro_specs(),
		"ecology_config": _build_ecology_config(),
		"pine_specs": _build_pine_specs(),
		"sound_markers": _build_sound_markers(),
		"landing_local": Vector3(landing_xz.x, landing_y, landing_xz.y),
		"mooring_local": Vector3(mooring_xz.x, 0.0, mooring_xz.y),
		"heading": boat_heading,
		"gull_soar_count": 5,
		"gull_soar_radius": 82.0,
		"gull_height_min": 15.0,
		"gull_height_max": 28.0,
		"colony_seed": 2022,
	}


# ---------------------------------------------------------------------------
# Deterministic Noise & Landform Sampling
# ---------------------------------------------------------------------------

func _hash2(ix: int, iz: int, seed_val: int) -> float:
	var h: int = (ix * 374761393) ^ (iz * 668265263) ^ (seed_val * 1274126177)
	h = (h ^ (h >> 13)) * 1274126177
	h = h ^ (h >> 16)
	return float(h & 0x7fffffff) / 2147483647.0


func _vnoise(x: float, z: float, seed_val: int) -> float:
	var ix: int = int(floorf(x))
	var iz: int = int(floorf(z))
	var fx: float = x - float(ix)
	var fz: float = z - float(iz)
	var ux: float = fx * fx * (3.0 - 2.0 * fx)
	var uz: float = fz * fz * (3.0 - 2.0 * fz)
	var c00 := _hash2(ix, iz, seed_val)
	var c10 := _hash2(ix + 1, iz, seed_val)
	var c01 := _hash2(ix, iz + 1, seed_val)
	var c11 := _hash2(ix + 1, iz + 1, seed_val)
	return lerpf(lerpf(c00, c10, ux), lerpf(c01, c11, ux), uz)


func _fbm2(x: float, z: float, seed_val: int, octaves: int = 3) -> float:
	var total := 0.0
	var amp := 0.5
	var freq := 1.0
	var norm := 0.0
	for o in range(octaves):
		total += (_vnoise(x * freq, z * freq, seed_val + o * 97) * 2.0 - 1.0) * amp
		norm += amp
		freq *= 2.07
		amp *= 0.5
	return total / norm


func _polar(radius: float, phi: float) -> Vector2:
	var u := radius * sin(phi)
	var v := radius * cos(phi)
	return COVE_CENTER + RIGHT_DIR * u + BACK_DIR * v


func _height_at(x: float, z: float) -> float:
	return float(_sample_point(x, z).y)


func _sample_normal(x: float, z: float) -> Vector3:
	const EPS := 0.55
	var y_xp := _height_at(x + EPS, z)
	var y_xm := _height_at(x - EPS, z)
	var y_zp := _height_at(x, z + EPS)
	var y_zm := _height_at(x, z - EPS)
	return Vector3(y_xm - y_xp, 2.0 * EPS, y_zm - y_zp).normalized()


func _sample_point(x: float, z: float) -> Dictionary:
	var frame := _eval_spine_frame(x, z)
	var r: float = frame.x
	var phi_w: float = frame.y
	var s: float = frame.z
	var spit_t: float = frame.w

	var body_env := (1.0 - smoothstep(1.02, 1.54, -phi_w)) * (1.0 - smoothstep(1.06, 1.58, phi_w))
	var spit_presence := (1.0 - smoothstep(2.26, 2.60, -phi_w)) * (1.0 - smoothstep(2.32, 2.66, phi_w))
	var w_in := lerpf(24.0, 52.0, 1.0 - smoothstep(0.0, 0.78, spit_t))
	var w_out := lerpf(18.0, 40.0, 1.0 - smoothstep(0.0, 0.75, spit_t))

	var base_floor := _eval_base_floor(x, z, r, s, phi_w, w_in, w_out, spit_presence)
	var y := _eval_sand_elevation(x, z, s, phi_w, spit_t, body_env, spit_presence, w_in, w_out, base_floor)

	var reef := _eval_reef_shelf(x, z, phi_w, s)
	var y_reef := maxf(y, reef.x - 0.15 + reef.z * 0.85)
	y = lerpf(y, minf(y_reef, 7.68), maxf(reef.y, reef.z * 0.55))

	var apron_arc := (1.0 - smoothstep(1.36, 1.82, -phi_w)) * (1.0 - smoothstep(1.42, 1.88, phi_w))
	var runnel_info := _eval_runnels(x, z, r, phi_w, s, w_in, y, apron_arc)
	y -= runnel_info.x

	var col := _eval_vertex_color(x, z, y, s, reef.y, reef.z, runnel_info.y)
	return { "y": y, "color": col }


func _eval_spine_frame(x: float, z: float) -> Vector4:
	var rel := Vector2(x, z) - COVE_CENTER
	var u := rel.dot(RIGHT_DIR)
	var v := rel.dot(BACK_DIR)
	var r := sqrt(u * u + v * v)
	var phi := atan2(u, v)

	var warp_r := _fbm2(x * 0.012, z * 0.012, 301, 2) * 4.2
	var warp_p := _fbm2(x * 0.014, z * 0.014, 419, 2) * 0.042
	var phi_w := phi + warp_p
	var tip_curl := smoothstep(1.36, 2.34, absf(phi_w))
	var sin_p := sin(phi_w)
	var r_spine := 83.0 + 9.5 * sin_p * sin_p + 2.2 * sin(phi_w * 1.3 - 0.25) - 6.5 * tip_curl + warp_r
	var spit_t := maxf(smoothstep(1.18, 2.34, -phi_w), smoothstep(1.22, 2.40, phi_w))
	return Vector4(r, phi_w, r - r_spine, spit_t)


func _eval_dune_peak(x: float, z: float, phi_w: float) -> float:
	var c_nw := 2.15 * exp(-pow((phi_w + 0.80) / 0.38, 2.0))
	var c_n := 2.65 * exp(-pow((phi_w + 0.16) / 0.36, 2.0))
	var c_ne := 2.95 * exp(-pow((phi_w - 0.38) / 0.38, 2.0))
	var c_e := 2.15 * exp(-pow((phi_w - 0.92) / 0.36, 2.0))
	# Walkable wind-cut saddle aligned uphill behind the SW landing beach.
	var saddle := -1.25 * exp(-pow((phi_w + 0.15) / 0.19, 2.0))
	var detail := _fbm2(x * 0.038, z * 0.038, 521, 3) * 0.55 + _fbm2(x * 0.085, z * 0.085, 613, 2) * 0.20
	var primary := maxf(maxf(c_nw, c_n), maxf(c_ne, c_e))
	return 6.08 + primary + 0.0875 * (c_nw + c_e) + saddle + detail


func _eval_dune_profile(s: float, w_in: float, w_out: float) -> float:
	if s >= 0.0:
		var t_out := clampf(s / w_out, 0.0, 1.0)
		if t_out < 0.48:
			var k := t_out / 0.48
			return lerpf(1.0, 0.56, k * k)
		return lerpf(0.56, 0.0, smoothstep(0.0, 1.0, (t_out - 0.48) / 0.52))
	var t_in := clampf(-s / w_in, 0.0, 1.0)
	if t_in < 0.40:
		var k := t_in / 0.40
		return lerpf(1.0, 0.40, k * k * (3.0 - 2.0 * k))
	if t_in < 0.72:
		return lerpf(0.40, 0.145, (t_in - 0.40) / 0.32)
	var k_flat := (t_in - 0.72) / 0.28
	return lerpf(0.145, 0.0, k_flat * k_flat * (2.0 - k_flat))


func _eval_base_floor(x: float, z: float, r: float, s: float, phi_w: float,
		w_in: float, w_out: float, spit_presence: float) -> float:
	# Keep the open SW/SSW cove mouth deep and navigable with no shoaling sill, while tapering organically to -48 m.
	var shelf_warp := _fbm2(x * 0.0085, z * 0.0085, 1307, 2) * 20.0
	var mouth_open := smoothstep(1.90, 2.48, absf(phi_w))
	var inner_toe_r := maxf(24.0, r - s - w_in + 8.0)
	var cove_shoal := lerpf(COVE_ANCHORAGE_FLOOR_M, -0.85,
		smoothstep(20.0, inner_toe_r, r) * (1.0 - mouth_open))
	var mouth_deep := lerpf(cove_shoal, OFFSHORE_FLOOR_M,
		smoothstep(68.0, 202.0, r + shelf_warp * smoothstep(55.0, 105.0, r) * 0.65))
	var outer_t := smoothstep(0.0, 122.0, maxf(0.0, s - w_out) + shelf_warp * 0.55)
	var outer_floor := lerpf(-1.2, OFFSHORE_FLOOR_M, pow(outer_t, 1.15))
	var in_cove := 1.0 - smoothstep(-w_in * 0.55, w_out * 0.55, s)
	var floor_y := lerpf(outer_floor, mouth_deep, maxf(in_cove, 1.0 - spit_presence))
	var edge_r := sqrt(x * x + z * z)
	return lerpf(floor_y, OFFSHORE_FLOOR_M, smoothstep(192.0, 256.0, edge_r + shelf_warp))


func _eval_sand_elevation(x: float, z: float, s: float, phi_w: float, spit_t: float,
		body_env: float, spit_presence: float, w_in: float, w_out: float, base_floor: float) -> float:
	var dune_y := _eval_dune_peak(x, z, phi_w) * body_env * _eval_dune_profile(s, w_in, w_out)
	var dune_foot := smoothstep(-w_in - 8.0, -w_in + 6.0, s) * (1.0 - smoothstep(w_out - 4.0, w_out + 14.0, s)) * body_env
	var y_body := lerpf(base_floor, dune_y, clampf(dune_foot * 1.15, 0.0, 1.0))

	# Twin spits taper smoothly from +2.45 m down to -0.95 m submerged bars.
	var spit_crest := lerpf(2.45, -0.95, smoothstep(0.0, 1.0, spit_t)) + _fbm2(x * 0.055, z * 0.055, 709, 2) * 0.16
	var spit_w := lerpf(31.0, 18.0, spit_t) if s < 0.0 else lerpf(25.0, 15.0, spit_t)
	var spit_xsec := 1.0 - smoothstep(0.24, 1.05, absf(s) / spit_w)
	var y := maxf(y_body, lerpf(base_floor, spit_crest, spit_xsec * spit_presence))

	# Broad flat inner intertidal wet sand apron (0.0 to -0.82 m) inside sheltered bay.
	var apron_arc := (1.0 - smoothstep(1.36, 1.82, -phi_w)) * (1.0 - smoothstep(1.42, 1.88, phi_w))
	var apron_target := lerpf(-0.82, 0.14, smoothstep(-w_in - 16.0, -w_in + 10.0, s)) + _fbm2(x * 0.055, z * 0.055, 853, 2) * 0.09
	var apron_w := apron_arc * smoothstep(-w_in - 20.0, -w_in - 2.0, s) * (1.0 - smoothstep(-w_in + 8.0, -w_in + 22.0, s))
	return lerpf(y, maxf(y, apron_target), apron_w * 0.80)


func _eval_reef_shelf(x: float, z: float, phi_w: float, s: float) -> Vector3:
	var reef_arc := smoothstep(0.10, 0.30, phi_w) * (1.0 - smoothstep(1.14, 1.40, phi_w))
	if reef_arc <= 0.001 or s <= 6.0:
		return Vector3(-99.0, 0.0, 0.0)
	var k1 := 0.65 * exp(-pow((phi_w - 0.38) / 0.16, 2.0))
	var k2 := 1.00 * exp(-pow((phi_w - 0.72) / 0.21, 2.0))
	var k3 := 0.62 * exp(-pow((phi_w - 1.08) / 0.18, 2.0))
	var knuckle := clampf(k1 + k2 + k3 + 0.26 * reef_arc, 0.0, 1.10)
	var reef_xsec := smoothstep(8.0, 18.0, s) * (1.0 - smoothstep(26.0, 48.0, s))
	var seaward_step := lerpf(1.0, 0.42, smoothstep(18.0, 40.0, s))
	var noise := _fbm2(x * 0.068, z * 0.068, 907, 3) * 0.72
	var raw := (2.6 + 4.9 * knuckle * seaward_step + noise) * reef_arc * reef_xsec
	var stepped := minf(raw + 0.38 * sin(raw * 2.55) / 2.55, 7.60)
	var mask := smoothstep(0.15, 0.48, reef_arc * reef_xsec * (0.58 + 0.62 * knuckle))
	var apron := reef_arc * smoothstep(28.0, 38.0, s) * (1.0 - smoothstep(46.0, 58.0, s))
	return Vector3(stepped, mask, apron)


func _eval_runnels(x: float, z: float, r: float, phi_w: float, s: float,
		w_in: float, y_pre: float, apron_arc: float) -> Vector2:
	var runnel := 0.0
	var band := smoothstep(-w_in - 16.0, -w_in + 4.0, s) * (1.0 - smoothstep(-22.0, -9.0, s))
	if band > 0.001:
		var runnel_phis := PackedFloat32Array([-0.72, 0.18, 0.84])
		var w_ang := 5.8 / maxf(r, 26.0)
		for idx in range(runnel_phis.size()):
			var meander := 0.055 * sin(s * 0.11 + float(idx) * 2.1) + 0.025 * cos(s * 0.23 - float(idx))
			var ch := (1.0 - smoothstep(0.0, w_ang, absf(phi_w - (runnel_phis[idx] + meander)))) * band
			runnel = maxf(runnel, ch)
	var inner_only := 1.0 - smoothstep(-22.0, -8.0, s)
	var pool_n := _fbm2(x * 0.072, z * 0.072, 977, 2)
	var pool := smoothstep(0.14, 0.48, pool_n) * smoothstep(-0.80, -0.35, y_pre) \
		* (1.0 - smoothstep(0.05, 0.45, y_pre)) * apron_arc * inner_only
	return Vector2(runnel * 0.24, clampf(maxf(runnel, pool * 0.88), 0.0, 1.0))


func _eval_vertex_color(x: float, z: float, y: float, s: float,
		reef_mask: float, reef_apron: float, runnel_col: float) -> Color:
	var rock := 0.0
	if s >= 8.0 and (reef_mask > 0.001 or reef_apron > 0.001):
		var rock_var := 0.72 + 0.28 * smoothstep(-0.2, 0.5, _fbm2(x * 0.09, z * 0.09, 1021, 2))
		rock = clampf(maxf(reef_mask * rock_var, reef_apron * 0.78), 0.0, 1.0)
	var dune_var := 0.86 + 0.14 * smoothstep(-0.4, 0.5, _fbm2(x * 0.06, z * 0.06, 1103, 2))
	var upland := smoothstep(1.70, 2.65, y) * (1.0 - rock) * dune_var
	var inner_only := 1.0 - smoothstep(-22.0, -8.0, s)
	var runnel := runnel_col * (1.0 - rock) * inner_only * (1.0 - smoothstep(1.35, 2.05, y))
	var wrack_core := smoothstep(0.70, 1.05, y) * (1.0 - smoothstep(2.15, 2.65, y))
	var wrack_fringe := 0.48 * smoothstep(0.10, 0.55, y) * (1.0 - smoothstep(2.35, 3.00, y))
	var wrack_var := 0.80 + 0.20 * smoothstep(-0.5, 0.6, _fbm2(x * 0.08, z * 0.08, 1217, 2))
	var cove_bias := lerpf(0.65, 1.0, 1.0 - smoothstep(-8.0, 12.0, s))
	var strand := clampf(maxf(wrack_core, wrack_fringe) * wrack_var * cove_bias * (1.0 - rock), 0.0, 1.0)
	return Color(rock, upland, runnel, strand)


# ---------------------------------------------------------------------------
# Placement Geometry Helpers
# ---------------------------------------------------------------------------

func _find_elevation_point(phi: float, target_y: float, r_inner: float, r_outer: float) -> Vector2:
	var lo := r_inner
	var hi := r_outer
	var y_lo := _height_at(_polar(lo, phi).x, _polar(lo, phi).y)
	var y_hi := _height_at(_polar(hi, phi).x, _polar(hi, phi).y)
	var ascending := y_hi >= y_lo
	for _i in range(14):
		var mid := (lo + hi) * 0.5
		var p := _polar(mid, phi)
		var ym := _height_at(p.x, p.y)
		if (ym < target_y) == ascending:
			lo = mid
		else:
			hi = mid
	return _polar((lo + hi) * 0.5, phi)


func _tangent_yaw(phi: float) -> float:
	var t_dir := RIGHT_DIR * cos(phi) - BACK_DIR * sin(phi)
	return atan2(-t_dir.y, t_dir.x)


func _dir_yaw(dir: Vector2) -> float:
	return atan2(-dir.y, dir.x)


func _make_prop(kit: String, pos: Vector2, yaw: float, scale_v: Vector3 = Vector3.ONE,
		burial: float = 0.08, slope_align: float = 0.55, tilt: Vector3 = Vector3.ZERO,
		y_offset: float = 0.0, allow_perch: bool = false, collide: bool = true) -> Dictionary:
	return {
		"kit": kit,
		"pos": pos,
		"yaw": yaw,
		"scale": scale_v,
		"burial": burial,
		"slope_align": slope_align,
		"tilt": tilt,
		"y_offset": y_offset,
		"allow_perch": allow_perch,
		"collide": collide,
	}


func _add_span_net(props: Array[Dictionary], kit: String, p_a: Vector2, p_b: Vector2,
		nominal_span: float, y_lift: float = 0.0, height_scale: float = 1.0) -> void:
	var mid := (p_a + p_b) * 0.5
	var delta := p_b - p_a
	var dist := maxf(2.0, delta.length())
	var y_a := _height_at(p_a.x, p_a.y)
	var y_b := _height_at(p_b.x, p_b.y)
	var y_mid := _height_at(mid.x, mid.y)
	var avg_lift := (y_a + y_b) * 0.5 - y_mid + y_lift
	var sx := clampf(dist / nominal_span, 0.72, 1.32)
	props.append(_make_prop(
		kit, mid, _dir_yaw(delta), Vector3(sx, height_scale, 1.0),
		0.0, 0.0, Vector3.ZERO, avg_lift, false, false))


func _add_attached_flag(props: Array[Dictionary], host_pos: Vector2, host_yaw: float,
		host_scale: Vector3, host_burial: float, host_slope: float, host_tilt: Vector3,
		attach_local: Vector3, flag_yaw: float, flag_scale: float = 1.0) -> void:
	# Replicate ShoalIslandBuilder's basis composition so the flag grips the host anchor exactly.
	var basis := Basis.IDENTITY
	if host_slope > 0.01:
		var n := _sample_normal(host_pos.x, host_pos.y)
		var up := Vector3.UP.lerp(n, host_slope).normalized()
		var axis := Vector3.UP.cross(up)
		if axis.length_squared() > 1e-6:
			basis = Basis(axis.normalized(), acos(clampf(Vector3.UP.dot(up), -1.0, 1.0)))
	basis = basis * Basis(Vector3.UP, host_yaw)
	if host_tilt != Vector3.ZERO:
		basis = basis * Basis.from_euler(host_tilt)
	basis = basis.scaled(host_scale)
	var host_origin := Vector3(host_pos.x, _height_at(host_pos.x, host_pos.y) - host_burial, host_pos.y)
	var anchor := Transform3D(basis, host_origin) * attach_local
	var ground_here := _height_at(anchor.x, anchor.z)
	props.append(_make_prop(
		"net_flag_shred", Vector2(anchor.x, anchor.z), flag_yaw,
		Vector3(flag_scale, flag_scale, flag_scale), 0.0, 0.0,
		Vector3.ZERO, anchor.y - ground_here, false, false))


# ---------------------------------------------------------------------------
# Five Cohesive Coastal Vignettes (97 Static Props, 10 Balanced Gull Perches)
# ---------------------------------------------------------------------------

func _build_props() -> Array[Dictionary]:
	# Ordered so the 10-perch cap in ShoalIslandBuilder distributes gulls across all 4 quadrants:
	# 2 on Outer Reef spar + 3 on East Cove red bell + 3 on Rampart rootball + 2 on West Spit pilings.
	var props: Array[Dictionary] = []
	_add_outer_reef_overlook(props)
	_add_east_cove_buoy_graveyard(props)
	_add_hero_driftwood_rampart(props)
	_add_west_spit_mooring_anchor(props)
	_add_se_spit_skiff_and_wrecks(props)
	return props


func _add_outer_reef_overlook(props: Array[Dictionary]) -> void:
	var downwind_yaw := _dir_yaw(-BACK_DIR)
	var spar_pos := _polar(107.0, 0.72)
	var spar_yaw := -2.35
	var spar_scale := Vector3(1.06, 1.08, 1.06)
	var spar_tilt := Vector3(0.05, 0.0, -0.06)
	props.append(_make_prop(
		"wreck_spar_upright_lean", spar_pos, spar_yaw, spar_scale,
		0.28, 0.12, spar_tilt, 0.0, true))
	_add_attached_flag(props, spar_pos, spar_yaw, spar_scale, 0.28, 0.12, spar_tilt,
		SPAR_COLLAR_LOCAL, downwind_yaw + 0.18, 1.12)

	var ledge_log := _polar(106.0, 0.60)
	props.append(_make_prop("drift_trunk_bent_b", ledge_log, _tangent_yaw(0.60) + 0.35,
		Vector3(1.05, 1.0, 1.05), 0.10, 0.45))
	props.append(_make_prop("net_flag_shred", ledge_log + Vector2(-0.5, 0.4), downwind_yaw - 0.12,
		Vector3(0.95, 0.95, 0.95), 0.0, 0.0, Vector3.ZERO, 0.72, false, false))
	props.append(_make_prop("drift_plank_pile_a", _polar(104.0, 0.54), _tangent_yaw(0.54) - 0.22,
		Vector3(1.08, 1.0, 1.04), 0.08, 0.45))
	props.append(_make_prop("drift_plank_pile_a", _polar(108.5, 0.86), _tangent_yaw(0.86) + 0.48,
		Vector3(0.96, 1.0, 1.02), 0.08, 0.48))
	props.append(_make_prop("drift_fork_branch_b", _polar(111.5, 0.79), _tangent_yaw(0.79) + 1.15,
		Vector3(1.04, 1.04, 1.04), 0.08, 0.50))
	props.append(_make_prop("rope_coil_anchor", _polar(103.5, 0.69), 0.85,
		Vector3(1.05, 1.0, 1.05), 0.05, 0.55, Vector3.ZERO, 0.0, false, false))


func _add_east_cove_buoy_graveyard(props: Array[Dictionary]) -> void:
	_bell_red_pos = _find_elevation_point(0.79, 1.25, 36.0, 68.0)
	_bell_green_pos = _find_elevation_point(1.22, 0.78, 42.0, 84.0)
	props.append(_make_prop("wreck_bell_tilted_red", _bell_red_pos, 0.78,
		Vector3(1.04, 1.04, 1.04), 0.14, 0.30, Vector3(0.06, 0.0, -0.08), 0.0, true))
	props.append(_make_prop("wreck_bell_tilted_green", _bell_green_pos, -2.18,
		Vector3(1.02, 1.02, 1.02), 0.16, 0.28, Vector3(-0.08, 0.0, 0.14), 0.0, false))

	var snag_root := _bell_red_pos + (BACK_DIR * 3.8 + RIGHT_DIR * 4.8)
	props.append(_make_prop("drift_rootball_a", snag_root, _tangent_yaw(0.85) + 0.40,
		Vector3(1.05, 1.08, 1.05), 0.12, 0.45))
	_add_span_net(props, "net_drape_wide", _bell_red_pos, snag_root, NET_WIDE_SPAN_M, 0.25, 1.08)

	var spar_pos := _find_elevation_point(0.95, 2.02, 42.0, 74.0)
	var drum_pos := _find_elevation_point(1.06, 1.62, 44.0, 78.0)
	var can_pos := _find_elevation_point(1.01, 0.98, 40.0, 74.0)
	props.append(_make_prop("wreck_spar_beached", spar_pos, _tangent_yaw(0.95) + 0.14,
		Vector3(1.04, 1.04, 1.04), 0.10, 0.58))
	props.append(_make_prop("wreck_drum_crushed", drum_pos, -1.05,
		Vector3(1.02, 1.02, 1.02), 0.16, 0.42, Vector3(0.05, 0.0, 0.08)))
	props.append(_make_prop("wreck_warning_can", can_pos, 1.85,
		Vector3(1.0, 1.0, 1.0), 0.14, 0.35, Vector3(-0.06, 0.0, -0.05)))

	# Anchor chains dragging down the storm current basin.
	var chain_a := _bell_red_pos + (_bell_red_pos - COVE_CENTER).normalized() * -4.2
	var chain_b := drum_pos.lerp(_bell_green_pos, 0.42)
	props.append(_make_prop("wreck_chain_drag", chain_a, _dir_yaw(COVE_CENTER - _bell_red_pos),
		Vector3(1.08, 1.0, 1.08), 0.04, 0.72, Vector3.ZERO, 0.0, false, false))
	props.append(_make_prop("wreck_chain_drag", chain_b, _dir_yaw(_bell_green_pos - drum_pos),
		Vector3(1.05, 1.0, 1.05), 0.04, 0.72, Vector3.ZERO, 0.0, false, false))

	# Harbour clusters wedged high in the eastern rocky lee.
	props.append(_make_prop("wreck_harbour_cluster", _find_elevation_point(0.89, 2.25, 44.0, 76.0),
		_tangent_yaw(0.89) - 0.42, Vector3(1.06, 1.04, 1.06), 0.10, 0.52))
	props.append(_make_prop("wreck_harbour_cluster", _find_elevation_point(1.13, 2.10, 48.0, 84.0),
		_tangent_yaw(1.13) + 0.65, Vector3(0.98, 1.02, 0.98), 0.10, 0.52))

	# Secondary organic framing around the buoy catch basin.
	props.append(_make_prop("drift_trunk_bent_a", _find_elevation_point(0.75, 1.82, 38.0, 68.0),
		_tangent_yaw(0.75) - 0.18, Vector3(1.04, 1.0, 1.04), 0.10, 0.55))
	props.append(_make_prop("drift_plank_pile_b", _find_elevation_point(1.11, 1.28, 44.0, 78.0),
		_tangent_yaw(1.11) + 0.28, Vector3(1.02, 1.0, 1.02), 0.06, 0.58))
	props.append(_make_prop("net_mound_a", can_pos + Vector2(-1.6, 1.4), 0.55,
		Vector3(1.08, 0.95, 1.08), 0.06, 0.65, Vector3.ZERO, 0.0, false, false))
	props.append(_make_prop("net_drape_sloped", drum_pos + Vector2(-1.5, -1.2), -2.45,
		Vector3(1.02, 0.96, 1.0), 0.05, 0.30, Vector3.ZERO, 0.0, false, false))
	props.append(_make_prop("rope_coil_anchor", _bell_green_pos + Vector2(-2.6, -1.4), 1.40,
		Vector3(1.04, 1.0, 1.04), 0.04, 0.65, Vector3.ZERO, 0.0, false, false))


func _add_hero_driftwood_rampart(props: Array[Dictionary]) -> void:
	# Clean ~15 m clear walkable landing gap centered at LANDING_PHI (-0.15):
	# West wing ends at phi = -0.34, East wing starts at phi = +0.04.
	var west_sentinel := _find_elevation_point(-0.34, 1.85, 38.0, 66.0)
	var west_mid := _find_elevation_point(-0.76, 2.10, 38.0, 68.0)
	var west_crown := _find_elevation_point(-0.56, 2.35, 42.0, 70.0)
	var east_sentinel := _find_elevation_point(0.04, 1.88, 38.0, 66.0)
	var east_center := _find_elevation_point(0.35, 2.25, 40.0, 70.0)
	_west_gap_pos = west_sentinel
	_east_gap_pos = east_sentinel

	# Hero sculptural rootball arches & windbreaks (3x rootball_a, 2x rootball_b).
	props.append(_make_prop("drift_rootball_b", east_center, _tangent_yaw(0.35) - 0.12,
		Vector3(1.12, 1.16, 1.12), 0.14, 0.42, Vector3.ZERO, 0.0, true))
	props.append(_make_prop("drift_rootball_a", west_sentinel, _tangent_yaw(-0.34) + 0.18,
		Vector3(1.10, 1.12, 1.08), 0.12, 0.45))
	props.append(_make_prop("drift_rootball_a", west_mid, _tangent_yaw(-0.76) - 0.24,
		Vector3(1.06, 1.08, 1.06), 0.12, 0.45))
	props.append(_make_prop("drift_rootball_b", west_crown, _tangent_yaw(-0.56) + 2.85,
		Vector3(1.08, 1.10, 1.06), 0.14, 0.42))
	props.append(_make_prop("drift_rootball_a", east_sentinel, _tangent_yaw(0.04) + 2.95,
		Vector3(1.08, 1.10, 1.08), 0.12, 0.45))

	# Two arch-draped nets bridging sculptural rootballs to adjacent bent trunks (~4.4 m span).
	var west_arch_post := _find_elevation_point(-0.43, 1.98, 40.0, 68.0)
	var east_arch_post := _find_elevation_point(0.43, 2.10, 40.0, 70.0)
	props.append(_make_prop("drift_trunk_bent_a", west_arch_post, _tangent_yaw(-0.43) + 0.25,
		Vector3(1.08, 1.12, 1.06), 0.10, 0.50))
	props.append(_make_prop("drift_trunk_bent_a", east_arch_post, _tangent_yaw(0.43) - 0.22,
		Vector3(1.10, 1.12, 1.06), 0.10, 0.50))
	_add_span_net(props, "net_drape_arch", west_sentinel, west_arch_post, NET_ARCH_SPAN_M, 0.05, 1.04)
	_add_span_net(props, "net_drape_arch", east_center, east_arch_post, NET_ARCH_SPAN_M, 0.08, 1.06)

	# Four sloped draped nets cascading off the rootball shoulders onto the sand.
	props.append(_make_prop("net_drape_sloped", west_crown + Vector2(-0.8, 1.2), _tangent_yaw(-0.56) + 1.45,
		Vector3(1.06, 1.02, 1.04), 0.05, 0.28, Vector3.ZERO, 0.0, false, false))
	props.append(_make_prop("net_drape_sloped", west_mid + Vector2(1.0, 1.3), _tangent_yaw(-0.76) + 1.65,
		Vector3(1.02, 0.98, 1.02), 0.05, 0.28, Vector3.ZERO, 0.0, false, false))
	props.append(_make_prop("net_drape_sloped", east_sentinel + Vector2(0.8, 1.0), _tangent_yaw(0.04) + 1.50,
		Vector3(1.04, 1.0, 1.04), 0.05, 0.28, Vector3.ZERO, 0.0, false, false))
	props.append(_make_prop("net_drape_sloped", east_center + Vector2(-1.1, 1.1), _tangent_yaw(0.35) + 1.62,
		Vector3(1.08, 1.05, 1.04), 0.05, 0.28, Vector3.ZERO, 0.0, false, false))

	# Interlocked driftwood trunks (remaining 8 -> 10 total), forked branches (10), planks (6), net mounds (6).
	_add_rampart_trunks_and_branches(props)
	_add_rampart_planks_and_mounds(props)
	props.append(_make_prop("rope_coil_anchor", east_sentinel + Vector2(1.8, 1.4), -0.65,
		Vector3(1.04, 1.0, 1.04), 0.04, 0.62, Vector3.ZERO, 0.0, false, false))


func _add_rampart_trunks_and_branches(props: Array[Dictionary]) -> void:
	# Remaining 8 bent trunks (3x bent_a + 5x bent_b = 10 total with the 2 arch posts).
	var trunks := [
		["drift_trunk_bent_b", -0.88, 1.62, 0.22, 1.06],
		["drift_trunk_bent_a", -0.68, 1.68, -0.18, 1.08],
		["drift_trunk_bent_b", -0.53, 1.54, 0.30, 1.04],
		["drift_trunk_bent_b", -0.43, 2.38, -0.26, 1.02],
		["drift_trunk_bent_a", 0.16, 1.58, 0.16, 1.10],
		["drift_trunk_bent_b", 0.26, 1.82, -0.24, 1.04],
		["drift_trunk_bent_a", 0.52, 1.72, 0.28, 1.06],
		["drift_trunk_bent_b", 0.61, 2.08, -0.15, 1.05],
	]
	for t in trunks:
		var phi: float = float(t[1])
		var pos := _find_elevation_point(phi, float(t[2]), 36.0, 72.0)
		var sc: float = float(t[4])
		props.append(_make_prop(String(t[0]), pos, _tangent_yaw(phi) + float(t[3]),
			Vector3(sc, sc * 0.96, sc), 0.09, 0.56))

	# 10 forked branches (5x branch_a + 5x branch_b) interlocked along the wrack line.
	var branches := [
		["drift_fork_branch_a", -0.92, 1.42, 0.62, 1.08],
		["drift_fork_branch_b", -0.82, 2.34, -0.45, 1.04],
		["drift_fork_branch_a", -0.64, 2.02, 0.88, 1.05],
		["drift_fork_branch_b", -0.50, 1.40, -0.72, 1.02],
		["drift_fork_branch_a", -0.41, 1.52, 0.42, 1.00],
		["drift_fork_branch_b", 0.13, 2.28, -0.58, 1.06],
		["drift_fork_branch_a", 0.22, 1.46, 0.52, 1.08],
		["drift_fork_branch_b", 0.39, 1.58, -0.85, 1.04],
		["drift_fork_branch_a", 0.49, 2.36, 0.35, 1.06],
		["drift_fork_branch_b", 0.58, 1.52, -0.34, 1.02],
	]
	for b in branches:
		var phi: float = float(b[1])
		var pos := _find_elevation_point(phi, float(b[2]), 36.0, 72.0)
		var sc: float = float(b[4])
		props.append(_make_prop(String(b[0]), pos, _tangent_yaw(phi) + float(b[3]),
			Vector3(sc, sc, sc), 0.07, 0.62))


func _add_rampart_planks_and_mounds(props: Array[Dictionary]) -> void:
	# 6 weathered plank piles (3x pile_a + 3x pile_b).
	var planks := [
		["drift_plank_pile_a", -0.84, 1.88, 0.32, 1.06],
		["drift_plank_pile_b", -0.62, 1.48, -0.40, 1.04],
		["drift_plank_pile_a", -0.45, 2.18, 0.18, 1.02],
		["drift_plank_pile_b", 0.18, 2.12, -0.25, 1.06],
		["drift_plank_pile_a", 0.32, 1.50, 0.46, 1.04],
		["drift_plank_pile_b", 0.55, 2.24, -0.32, 1.08],
	]
	for pl in planks:
		var phi: float = float(pl[1])
		var pos := _find_elevation_point(phi, float(pl[2]), 36.0, 72.0)
		var sc: float = float(pl[4])
		props.append(_make_prop(String(pl[0]), pos, _tangent_yaw(phi) + float(pl[3]),
			Vector3(sc, 1.0, sc), 0.06, 0.62))

	# 6 tangled trawl net mounds (3x mound_a + 3x mound_b) nestled against rootballs & logs.
	var mounds := [
		["net_mound_a", -0.78, 1.80, 0.40, 1.10],
		["net_mound_b", -0.56, 2.04, -0.85, 1.04],
		["net_mound_a", -0.40, 1.62, 1.15, 1.02],
		["net_mound_b", 0.11, 1.66, -1.20, 1.06],
		["net_mound_a", 0.33, 1.92, 0.72, 1.12],
		["net_mound_b", 0.47, 1.86, -0.50, 1.04],
	]
	for md in mounds:
		var phi: float = float(md[1])
		var pos := _find_elevation_point(phi, float(md[2]), 36.0, 72.0)
		var sc: float = float(md[4])
		props.append(_make_prop(String(md[0]), pos, _tangent_yaw(phi) + float(md[3]),
			Vector3(sc, sc * 0.95, sc), 0.06, 0.64, Vector3.ZERO, 0.0, false, false))


func _add_west_spit_mooring_anchor(props: Array[Dictionary]) -> void:
	# Two rotting piling clusters canted into the cove side of the NW horn, 6.0 m apart.
	var p1 := _find_elevation_point(-1.42, 0.88, 52.0, 86.0)
	_piling_one_pos = p1
	var p1_yaw := _tangent_yaw(-1.42) + 0.25
	var p1_scale := Vector3(1.08, 1.12, 1.08)
	var p1_tilt := Vector3(0.06, 0.0, -0.07)
	var p2 := _find_elevation_point(-1.51, 0.64, 56.0, 90.0)
	# Keep exact 5.8-6.4 m spacing along shore for taut net_drape_wide span.
	var shore_vec := (p2 - p1).normalized()
	p2 = p1 + shore_vec * 6.05
	var p2_yaw := _tangent_yaw(-1.51) - 0.45
	var p2_scale := Vector3(1.04, 1.04, 1.04)
	var p2_tilt := Vector3(-0.05, 0.0, 0.06)

	props.append(_make_prop("drift_piling_cluster", p1, p1_yaw, p1_scale, 0.16, 0.12, p1_tilt, 0.0, true))
	props.append(_make_prop("drift_piling_cluster", p2, p2_yaw, p2_scale, 0.16, 0.12, p2_tilt, 0.0, false))

	# Wide net billowing between both piling clusters, plus flag shred flying from tallest piling!
	_add_span_net(props, "net_drape_wide", p1, p2, NET_WIDE_SPAN_M, 0.28, 1.06)
	_add_attached_flag(props, p1, p1_yaw, p1_scale, 0.16, 0.12, p1_tilt,
		PILING_TALL_TIP_LOCAL, _dir_yaw(-BACK_DIR) - 0.15, 1.15)

	# Onshore bent trunk anchor ~4.2 m behind Piling #2 for net_drape_arch!
	var anchor_dir := (p2 - COVE_CENTER).normalized()
	var onshore_trunk := p2 + anchor_dir * 4.25
	props.append(_make_prop("drift_trunk_bent_a", onshore_trunk, _tangent_yaw(-1.51) + 0.15,
		Vector3(1.06, 1.08, 1.06), 0.10, 0.50))
	_add_span_net(props, "net_drape_arch", p2, onshore_trunk, NET_ARCH_SPAN_M, 0.18, 1.05)

	# Mooring clutter leading from pilings down into the tidal water.
	var toward_cove := (COVE_CENTER - p1).normalized()
	props.append(_make_prop("rope_coil_anchor", p1 + shore_vec * -1.4 + toward_cove * 0.6, 0.45,
		Vector3(1.08, 1.0, 1.08), 0.04, 0.62, Vector3.ZERO, 0.0, false, false))
	props.append(_make_prop("rope_coil_anchor", p2 + toward_cove * 1.6, -1.15,
		Vector3(1.0, 1.0, 1.0), 0.04, 0.65, Vector3.ZERO, 0.0, false, false))
	props.append(_make_prop("wreck_drum_tire_loose", p1 + toward_cove * 2.1 + shore_vec * 1.4, 0.92,
		Vector3(1.02, 1.02, 1.02), 0.09, 0.58))
	props.append(_make_prop("wreck_chain_drag", p1 + toward_cove * 4.4, _dir_yaw(toward_cove),
		Vector3(1.12, 1.0, 1.08), 0.04, 0.72, Vector3.ZERO, 0.0, false, false))

	# Supporting West Spit driftwood & low-tide ground snag.
	props.append(_make_prop("drift_trunk_bent_b", _find_elevation_point(-1.26, 1.45, 48.0, 82.0),
		_tangent_yaw(-1.26) - 0.20, Vector3(1.06, 1.0, 1.06), 0.09, 0.56))
	props.append(_make_prop("drift_fork_branch_a", _find_elevation_point(-1.34, 1.15, 50.0, 84.0),
		_tangent_yaw(-1.34) + 0.55, Vector3(1.04, 1.04, 1.04), 0.07, 0.60))
	props.append(_make_prop("drift_plank_pile_a", _find_elevation_point(-1.58, 1.18, 60.0, 94.0),
		_tangent_yaw(-1.58) - 0.30, Vector3(1.02, 1.0, 1.02), 0.06, 0.60))
	props.append(_make_prop("net_mound_a", onshore_trunk + shore_vec * -1.8, -0.75,
		Vector3(1.05, 0.95, 1.05), 0.06, 0.62, Vector3.ZERO, 0.0, false, false))
	props.append(_make_prop("net_ground_snag", _find_elevation_point(-1.74, -0.05, 62.0, 102.0),
		_tangent_yaw(-1.74) + 0.32, Vector3(1.10, 1.0, 1.08), 0.03, 0.78, Vector3.ZERO, 0.0, false, false))


func _add_se_spit_skiff_and_wrecks(props: Array[Dictionary]) -> void:
	# Two weathered boat skeletons: one perched on damp upper beach, one half-buried on low-tide bar!
	var upper_skiff := _find_elevation_point(1.48, 0.92, 54.0, 88.0)
	var lowtide_skiff := _find_elevation_point(1.76, -0.18, 58.0, 96.0)
	props.append(_make_prop("drift_boat_ribs", upper_skiff, _tangent_yaw(1.48) + 0.42,
		Vector3(1.06, 1.04, 1.06), 0.11, 0.52, Vector3(0.04, 0.0, -0.08)))
	props.append(_make_prop("drift_boat_ribs", lowtide_skiff, _tangent_yaw(1.76) - 0.55,
		Vector3(1.02, 1.0, 1.02), 0.24, 0.48, Vector3(-0.08, 0.0, 0.16)))

	# Paired buried bell hull + snapped truss ~11 m apart on the low-tide sandbar flat (Y in [-0.35, +0.4]).
	_hull_buried_pos = _find_elevation_point(1.94, -0.30, 62.0, 104.0)
	_truss_snapped_pos = _find_elevation_point(1.80, 0.28, 62.0, 102.0)
	props.append(_make_prop("wreck_bell_hull_buried", _hull_buried_pos, -1.25,
		Vector3(1.04, 1.04, 1.04), 0.16, 0.42, Vector3(0.06, 0.0, 0.10)))
	props.append(_make_prop("wreck_bell_truss_snapped", _truss_snapped_pos, 1.65,
		Vector3(1.02, 1.02, 1.02), 0.10, 0.48, Vector3(-0.04, 0.0, -0.06)))

	# Four low-tide ground-snagged trawl nets + loose tire revealed when tide ebbs!
	var snag_specs := [
		[1.68, -0.10, 0.45, 1.10],
		[1.81, -0.26, -0.62, 1.06],
		[1.89, 0.12, 0.85, 1.12],
		[2.02, -0.36, -0.25, 1.05],
	]
	for sn in snag_specs:
		var phi: float = float(sn[0])
		var pos := _find_elevation_point(phi, float(sn[1]), 58.0, 106.0)
		var sc: float = float(sn[3])
		props.append(_make_prop("net_ground_snag", pos, _tangent_yaw(phi) + float(sn[2]),
			Vector3(sc, 1.0, sc), 0.03, 0.78, Vector3.ZERO, 0.0, false, false))

	var tire_pos := _find_elevation_point(1.88, -0.14, 60.0, 102.0)
	props.append(_make_prop("wreck_drum_tire_loose", tire_pos, -0.82,
		Vector3(1.04, 1.04, 1.04), 0.10, 0.62))

	# Supporting spit chain & scattered timbers.
	var hull_out := (_hull_buried_pos - _truss_snapped_pos).normalized()
	props.append(_make_prop("wreck_chain_drag", _hull_buried_pos + hull_out * 3.8, _dir_yaw(hull_out),
		Vector3(1.06, 1.0, 1.06), 0.04, 0.74, Vector3.ZERO, 0.0, false, false))
	props.append(_make_prop("drift_plank_pile_a", upper_skiff + Vector2(2.8, 2.0), _tangent_yaw(1.48) - 0.15,
		Vector3(1.02, 1.0, 1.02), 0.06, 0.60))
	props.append(_make_prop("drift_fork_branch_a", _find_elevation_point(1.58, 0.62, 56.0, 92.0),
		_tangent_yaw(1.58) + 0.70, Vector3(1.04, 1.04, 1.04), 0.06, 0.62))
	props.append(_make_prop("drift_fork_branch_b", _find_elevation_point(1.66, 0.35, 58.0, 94.0),
		_tangent_yaw(1.66) - 0.45, Vector3(1.0, 1.0, 1.0), 0.06, 0.62))
	props.append(_make_prop("rope_coil_anchor", upper_skiff + Vector2(-2.2, 1.6), 1.90,
		Vector3(1.02, 1.0, 1.02), 0.04, 0.65, Vector3.ZERO, 0.0, false, false))


# ---------------------------------------------------------------------------
# Micro Debris, Dune Vegetation & Coastal Sound Markers
# ---------------------------------------------------------------------------

func _build_micro_specs() -> Array[Dictionary]:
	return [
		{ "kit": "micro_twig_a", "count": 240, "seed": 2101, "min_y": -0.25, "max_y": 2.50,
			"min_scale": 0.78, "max_scale": 1.48, "max_slope": 0.36, "vis_end": 38.0 },
		{ "kit": "micro_twig_b", "count": 220, "seed": 2102, "min_y": -0.25, "max_y": 2.50,
			"min_scale": 0.75, "max_scale": 1.45, "max_slope": 0.36, "vis_end": 36.0 },
		{ "kit": "micro_shell_cluster", "count": 280, "seed": 2103, "min_y": -0.55, "max_y": 2.15,
			"min_scale": 0.80, "max_scale": 1.50, "max_slope": 0.34, "vis_end": 34.0 },
		{ "kit": "micro_pebble_cluster", "count": 220, "seed": 2104, "min_y": -0.55, "max_y": 2.25,
			"min_scale": 0.78, "max_scale": 1.46, "max_slope": 0.36, "vis_end": 36.0 },
		{ "kit": "micro_kelp_wrack", "count": 260, "seed": 2105, "min_y": 0.10, "max_y": 2.65,
			"min_scale": 0.85, "max_scale": 1.55, "max_slope": 0.34, "wrack_bias": 0.45, "vis_end": 42.0 },
		{ "kit": "micro_net_float", "count": 90, "seed": 2106, "min_y": 0.20, "max_y": 2.70,
			"min_scale": 0.85, "max_scale": 1.38, "max_slope": 0.35, "wrack_bias": 0.55, "vis_end": 40.0 },
	]


func _build_ecology_config() -> Dictionary:
	return ShoalEcology.new().default_biome_preset(ISLAND_ID)


func _build_pine_specs() -> Array[Dictionary]:
	# Curated stunted wind-twisted salt pine tucked into the sheltered leeward flank of the highest NE dune ridge.
	return [
		{
			"name": "SaltPine_NE_RidgeLee",
			"pos": _polar(73.0, 0.36),
			"scale": 0.72,
			"wind_dir": -BACK_DIR,
			"tilt": 0.14,
			"embed": 0.24,
		},
	]


func _build_sound_markers() -> Array[Dictionary]:
	var cove_beach := _find_elevation_point(0.05, 0.45, 28.0, 56.0)
	var se_spit_beach := _find_elevation_point(1.62, 0.35, 56.0, 94.0)
	var ne_reef := _polar(115.0, 0.40)
	var e_reef := _polar(118.0, 0.86)
	return [
		{ "name": "SoundBeachInnerCove", "pos": Vector3(cove_beach.x, _height_at(cove_beach.x, cove_beach.y), cove_beach.y),
			"material": SOUND_MAT_BEACH },
		{ "name": "SoundBeachSESpit", "pos": Vector3(se_spit_beach.x, _height_at(se_spit_beach.x, se_spit_beach.y), se_spit_beach.y),
			"material": SOUND_MAT_BEACH },
		{ "name": "SoundRockNEReef", "pos": Vector3(ne_reef.x, _height_at(ne_reef.x, ne_reef.y), ne_reef.y),
			"material": SOUND_MAT_ROCK },
		{ "name": "SoundRockEReef", "pos": Vector3(e_reef.x, _height_at(e_reef.x, e_reef.y), e_reef.y),
			"material": SOUND_MAT_ROCK },
		{ "name": "SoundTimberWestPilings", "pos": Vector3(_piling_one_pos.x, _height_at(_piling_one_pos.x, _piling_one_pos.y) + 0.6, _piling_one_pos.y),
			"material": SOUND_MAT_TIMBER },
	]


# ---------------------------------------------------------------------------
# Fail-Fast Pre-Bake Assertions
# ---------------------------------------------------------------------------

func _verify_spec(spec: Dictionary, builder: ShoalIslandBuilder) -> void:
	var landing: Vector3 = spec.landing_local
	var mooring: Vector3 = spec.mooring_local
	var mooring_bed := _height_at(mooring.x, mooring.z)
	assert(mooring_bed >= MOORING_MIN_Y and mooring_bed <= MOORING_MAX_Y,
		"Wrack Cove mooring depth %.2f m outside [%.1f, %.1f] m" % [mooring_bed, MOORING_MIN_Y, MOORING_MAX_Y])
	assert(landing.y >= 1.1 and landing.y <= 1.4,
		"Wrack Cove landing elevation %.2f m outside [1.1, 1.4] m" % landing.y)

	# Confirm unobstructed navigable channel out through the SW/SSW cove mouth.
	for step_i in range(1, 9):
		var ch_p := Vector2(mooring.x, mooring.z) - BACK_DIR * (float(step_i) * 14.0)
		var ch_y := _height_at(ch_p.x, ch_p.y)
		assert(ch_y <= -3.5, "Cove mouth shoals to %.2f m at %s" % [ch_y, str(ch_p)])

	var props: Array = spec.props
	assert(props.size() >= 85 and props.size() <= 105,
		"Wrack Cove prop count %d outside [85, 105]" % props.size())
	var landing_xz := Vector2(landing.x, landing.z)
	for item in props:
		var kit: String = item.kit
		assert(not builder.get_manifest(kit).is_empty(), "Unknown shoal kit ID: " + kit)
		var pos2: Vector2 = item.pos
		assert(pos2.distance_to(landing_xz) >= LANDING_CLEARANCE_M,
			"Prop '%s' at %s intrudes on landing clearance (%.2f m)" % [kit, str(pos2), pos2.distance_to(landing_xz)])

	var gap_w := _west_gap_pos.distance_to(_east_gap_pos)
	assert(gap_w >= 14.0, "Rampart landing gap %.2f m narrower than 14 m" % gap_w)
	var bell_sep := _bell_red_pos.distance_to(_bell_green_pos)
	assert(bell_sep >= 19.0 and bell_sep <= 25.0, "Red/green bell separation %.2f m outside [19, 25] m" % bell_sep)
	var lowtide_sep := _hull_buried_pos.distance_to(_truss_snapped_pos)
	assert(lowtide_sep >= 9.5 and lowtide_sep <= 12.5, "Buried hull/truss separation %.2f m outside [9.5, 12.5] m" % lowtide_sep)

	var hull_y := _height_at(_hull_buried_pos.x, _hull_buried_pos.y)
	var truss_y := _height_at(_truss_snapped_pos.x, _truss_snapped_pos.y)
	assert(hull_y >= -0.55 and hull_y <= 0.15, "Buried bell hull Y %.2f m off low-tide flat" % hull_y)
	assert(truss_y >= -0.15 and truss_y <= 0.65, "Snapped bell truss Y %.2f m off low-tide flat" % truss_y)
	for pine in spec.get("pine_specs", []):
		var pp: Vector2 = pine.pos
		var ps: Dictionary = _sample_point(pp.x, pp.y)
		var py: float = float(ps.y)
		var pn := _sample_normal(pp.x, pp.y)
		assert(py >= 4.5 and float(ps.color.r) < 0.15 and pn.y >= 0.70,
			"Wrack Cove salt pine at %s sits on unsuitable ground (y=%.2f, rock=%.2f, ny=%.2f)" % [str(pp), py, float(ps.color.r), pn.y])
		assert(pp.distance_to(landing_xz) >= 24.0, "Wrack Cove salt pine too close to landing beach.")
		print("  -> Salt pine '%s' at %s: y=%.2f m, rock=%.2f, ny=%.3f" % [pine.name, str(pp), py, float(ps.color.r), pn.y])
