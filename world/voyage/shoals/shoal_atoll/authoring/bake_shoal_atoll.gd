extends SceneTree
## Deterministic island baker for Shoal Atoll (shoal_atoll / SHOAL / 残标环礁).
## Builds the grand ~360 m crescent lagoon island at (560, -1480) anchored by a
## +17.4 m wave-eroded NW headland, walkable natural sandy ramp, sweeping dunes,
## detached low-tide southern sandbar, navigable SSW entrance channel, and 6
## maritime wreck vignettes.

const ShoalEcology := preload("res://world/voyage/shoals/authoring/shoal_dune_ecology.gd")

const ISLAND_ID := "shoal_atoll"
const DISPLAY_NAME := "残标环礁"
const CALLSIGN := "SHOAL"
const ISLAND_CENTER := Vector2(560.0, -1480.0)
const OUT_DIR := "res://world/voyage/shoals/shoal_atoll"

const GRID_SIZE := 640
const MESH_STEP := 3.2
const SKIRT_OUTER_RADIUS_M := 620.0
const SKIRT_DEPTH_M := 190.0
const SHORE_RAYS := 72
const SKYLIGHT_TEXEL_M := 1.5

const LAGOON_ORIGIN := Vector2(0.0, 6.0)
const HEADLAND_CENTER := Vector2(-114.0, -58.0)
const LANDING_XZ := Vector2(-52.0, -76.0)
const MOORING_XZ := Vector2(-54.0, 66.0)
const MOORING_HEADING_RAD := 2.78

const LANDING_MIN_Y := 1.1
const LANDING_MAX_Y := 1.5
const LANDING_CLEARANCE_M := 10.0
const RAMP_CLEARANCE_M := 6.5
const MOORING_MIN_Y := -6.0
const MOORING_MAX_Y := -3.8
const CHANNEL_MIN_WIDTH_M := 45.0
const CHANNEL_DEPTH_LIMIT_M := -4.0
const RAMP_MAX_SLOPE_DEG := 20.0
const HEADLAND_MIN_PEAK_M := 16.5
const HEADLAND_MAX_PEAK_M := 17.9
const SANDBAR_MIN_PEAK_M := 0.50
const SANDBAR_MAX_PEAK_M := 0.82

const PILING_MAIN_TOP_LOCAL := Vector3(-0.354, 2.728, -0.32)
const NET_ARCH_NATURAL_SPAN_M := 4.4
const NET_WIDE_NATURAL_SPAN_M := 6.4

# Walkable sandy ramp from sheltered landing cove up to the +17.3 m grassy headland crown.
const RAMP_PTS := [
	Vector3(-52.0, 1.32, -76.0),
	Vector3(-62.0, 3.60, -90.0),
	Vector3(-80.0, 7.20, -96.0),
	Vector3(-100.0, 11.10, -90.0),
	Vector3(-113.0, 14.80, -76.0),
	Vector3(-114.0, 17.25, -60.0),
]

# Navigable SSW entrance channel (facing WATCH): Vector4(x, z, floor_y, half_width).
const CHANNEL_PTS := [
	Vector4(-150.0, 250.0, -40.0, 36.0),
	Vector4(-96.0, 158.0, -8.5, 25.0),
	Vector4(-68.0, 108.0, -5.6, 22.0),
	Vector4(-54.0, 66.0, -4.95, 21.0),
	Vector4(-40.0, 18.0, -4.2, 24.0),
	Vector4(-42.0, -24.0, -2.8, 20.0),
]


func _initialize() -> void:
	quit(_run())


func _run() -> int:
	var builder := ShoalIslandBuilder.new()
	builder.load_manifests()
	var props := _build_props()
	if not _validate_island(builder, props):
		return 1
	var spec := _build_spec(props)
	builder.build_island(spec, Callable(self, "_sample_terrain"))
	print("Shoal Atoll bake completed: ", props.size(), " static props.")
	return 0


func _build_spec(props: Array[Dictionary]) -> Dictionary:
	var landing_y := _height_at(LANDING_XZ.x, LANDING_XZ.y)
	return {
		"id": ISLAND_ID,
		"display_name": DISPLAY_NAME,
		"callsign": CALLSIGN,
		"center": ISLAND_CENTER,
		"grid_size": GRID_SIZE,
		"mesh_step": MESH_STEP,
		"skirt_outer_radius": SKIRT_OUTER_RADIUS_M,
		"skirt_depth_m": SKIRT_DEPTH_M,
		"out_dir": OUT_DIR,
		"shore_rays": SHORE_RAYS,
		"skylight_texel_m": SKYLIGHT_TEXEL_M,
		"props": props,
		"micro_specs": _build_micro_specs(),
		"ecology_config": _build_ecology_config(),
		"pine_specs": _build_pine_specs(),
		"sound_markers": _build_sound_markers(),
		"landing_local": Vector3(LANDING_XZ.x, landing_y, LANDING_XZ.y),
		"mooring_local": Vector3(MOORING_XZ.x, 0.0, MOORING_XZ.y),
		"heading": MOORING_HEADING_RAD,
		"gull_soar_count": 5,
		"gull_soar_radius": 105.0,
		"gull_height_min": 18.0,
		"gull_height_max": 34.0,
		"colony_seed": 3033,
	}


# ---------------------------------------------------------------------------
# Deterministic Noise & Geometry Helpers
# ---------------------------------------------------------------------------

func _hash2(ix: int, iz: int, seed_val: int) -> float:
	var h: int = ((ix * 374761393) ^ (iz * 668265263) ^ (seed_val * 1274126177)) & 0xFFFFFFFF
	h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
	h = (h ^ (h >> 16)) & 0x7FFFFFFF
	return float(h) / 2147483647.0


func _vnoise(x: float, z: float, seed_val: int) -> float:
	var ix: int = int(floor(x))
	var iz: int = int(floor(z))
	var fx: float = x - float(ix)
	var fz: float = z - float(iz)
	var ux: float = fx * fx * fx * (fx * (fx * 6.0 - 15.0) + 10.0)
	var uz: float = fz * fz * fz * (fz * (fz * 6.0 - 15.0) + 10.0)
	var c00 := _hash2(ix, iz, seed_val)
	var c10 := _hash2(ix + 1, iz, seed_val)
	var c01 := _hash2(ix, iz + 1, seed_val)
	var c11 := _hash2(ix + 1, iz + 1, seed_val)
	return lerpf(lerpf(c00, c10, ux), lerpf(c01, c11, ux), uz)


func _fbm(x: float, z: float, octaves: int, seed_val: int) -> float:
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


func _ridge(x: float, z: float, octaves: int, seed_val: int) -> float:
	var total := 0.0
	var amp := 0.5
	var freq := 1.0
	var norm := 0.0
	for o in range(octaves):
		var n := 1.0 - absf(_vnoise(x * freq, z * freq, seed_val + o * 131) * 2.0 - 1.0)
		total += n * n * amp
		norm += amp
		freq *= 2.05
		amp *= 0.5
	return total / norm


func _smin(a: float, b: float, k: float) -> float:
	var h := clampf(0.5 + 0.5 * (b - a) / k, 0.0, 1.0)
	return lerpf(b, a, h) - k * h * (1.0 - h)


func _smax(a: float, b: float, k: float) -> float:
	return -_smin(-a, -b, k)


func _ang_diff_deg(a_deg: float, b_deg: float) -> float:
	return fposmod(a_deg - b_deg + 180.0, 360.0) - 180.0


func _sample_ramp_polyline(x: float, z: float) -> Vector2:
	var best_d2 := 1e18
	var best_y: float = (RAMP_PTS[0] as Vector3).y
	for i in range(RAMP_PTS.size() - 1):
		var a: Vector3 = RAMP_PTS[i] as Vector3
		var b: Vector3 = RAMP_PTS[i + 1] as Vector3
		var dx := b.x - a.x
		var dz := b.z - a.z
		var t := clampf(((x - a.x) * dx + (z - a.z) * dz) / (dx * dx + dz * dz), 0.0, 1.0)
		var px := a.x + dx * t
		var pz := a.z + dz * t
		var d2 := (x - px) * (x - px) + (z - pz) * (z - pz)
		if d2 < best_d2:
			best_d2 = d2
			best_y = lerpf(a.y, b.y, t)
	return Vector2(sqrt(best_d2), best_y)


func _sample_channel_polyline(x: float, z: float) -> Vector3:
	var best_d2 := 1e18
	var first: Vector4 = CHANNEL_PTS[0] as Vector4
	var best_y := first.z
	var best_w := first.w
	for i in range(CHANNEL_PTS.size() - 1):
		var a: Vector4 = CHANNEL_PTS[i] as Vector4
		var b: Vector4 = CHANNEL_PTS[i + 1] as Vector4
		var dx := b.x - a.x
		var dz := b.y - a.y
		var t := clampf(((x - a.x) * dx + (z - a.y) * dz) / (dx * dx + dz * dz), 0.0, 1.0)
		var px := a.x + dx * t
		var pz := a.y + dz * t
		var d2 := (x - px) * (x - px) + (z - pz) * (z - pz)
		if d2 < best_d2:
			best_d2 = d2
			best_y = lerpf(a.z, b.z, t)
			best_w = lerpf(a.w, b.w, t)
	return Vector3(sqrt(best_d2), best_y, best_w)


# ---------------------------------------------------------------------------
# Terrain Elevation & Vertex Color Model
# ---------------------------------------------------------------------------

func _base_seabed_y(x: float, z: float, r: float, b_deg: float) -> float:
	var east_shelf := smoothstep(-0.35, 0.65, sin(deg_to_rad(b_deg - 15.0)))
	var north_shelf := smoothstep(-0.2, 0.8, cos(deg_to_rad(b_deg - 25.0)))
	var flat_bias := clampf(east_shelf * 0.72 + north_shelf * 0.45, 0.0, 1.0)
	var lagoon_floor := lerpf(-3.85, -1.25, flat_bias * smoothstep(42.0, 102.0, r))
	lagoon_floor += _fbm(x * 0.022, z * 0.022, 2, 101) * 0.24
	# Drop the open-sea floor smoothly outside the lagoon rim so the 10-24 m pelagic transition hugs the
	# headland, crescent arm, and southern sandbar organically instead of forming a circular saucer halo.
	var sw_open := 1.0 - smoothstep(14.0, 44.0, absf(_ang_diff_deg(b_deg, 224.0)))
	var se_open := 1.0 - smoothstep(12.0, 38.0, absf(_ang_diff_deg(b_deg, 138.0)))
	var open_pull := maxf(sw_open * 34.0, se_open * 26.0)
	var shelf_warp := _fbm(x * 0.0068, z * 0.0068, 3, 149) * 38.0 + open_pull
	var r_off := r + shelf_warp * smoothstep(105.0, 150.0, r)
	var off_t := clampf((r_off - 128.0) / 164.0, 0.0, 1.0)
	var offshore_y := lerpf(-3.6, -48.0, pow(off_t, 1.18))
	return lerpf(lagoon_floor, offshore_y, smoothstep(118.0, 166.0, r_off))


func _crescent_cross_height(dr: float, dune_h: float, arm_env: float) -> float:
	if dr < 0.0:
		var d_in := -dr
		var dune_prof := dune_h * exp(-pow(d_in / 25.5, 2.0))
		var berm_prof := (2.40 * arm_env) * (1.0 - smoothstep(10.0, 52.0, d_in))
		var flat_apron := (1.15 * arm_env) * (1.0 - smoothstep(34.0, 68.0, d_in))
		return maxf(dune_prof, berm_prof) + 0.35 * flat_apron
	var outer_dune := dune_h * exp(-pow(dr / 23.0, 2.0))
	var outer_shelf := (2.05 * arm_env) * (1.0 - smoothstep(14.0, 44.0, dr))
	return maxf(outer_dune, outer_shelf)


func _east_rock_shelf(x: float, z: float, b_deg: float, dr: float, y: float) -> Vector3:
	var east_ang := smoothstep(50.0, 66.0, b_deg) * (1.0 - smoothstep(108.0, 124.0, b_deg))
	var east_rad := smoothstep(16.0, 26.0, dr) * (1.0 - smoothstep(42.0, 55.0, dr))
	var east_rock_n := _ridge(x * 0.045, z * 0.045, 3, 419)
	var east_rock_w := east_ang * east_rad
	var out_y := y
	if east_rock_w > 0.001:
		var shelf_h := 0.45 + east_rock_n * 1.95 + sin((0.5 + east_rock_n * 2.0) * 3.1) * 0.26
		out_y = _smax(y, lerpf(y, shelf_h, east_rock_w), 0.7)
	return Vector3(out_y, east_rock_w, east_rock_n)


func _crescent_arm_sample(x: float, z: float, r: float, b_deg: float, base_y: float) -> Dictionary:
	var arc := fposmod(b_deg - 266.0, 360.0)
	var arc_s := arc - 360.0 if arc > 300.0 else arc
	var arm_env := smoothstep(-10.0, 20.0, arc_s) * (1.0 - smoothstep(198.0, 242.0, arc_s))
	var coast_warp := _fbm(x * 0.011, z * 0.011, 3, 211) * 7.2
	var r_spine := 130.0 + 18.0 * sin(clampf((arc_s - 40.0) / 192.0, 0.0, 1.0) * PI) + coast_warp
	var dr := r - r_spine
	var dune_wave := sin(clampf((arc_s - 54.0) / 162.0, 0.0, 1.0) * PI)
	var dune_h := (5.0 + 2.95 * dune_wave + (_ridge(x * 0.024, z * 0.024, 3, 307) - 0.45) * 1.45) * arm_env
	var crescent_h := _crescent_cross_height(dr, dune_h, arm_env)
	var span_d := -dr if dr < 0.0 else dr * 1.15
	var mask := clampf(arm_env * (1.0 - smoothstep(46.0, 76.0, span_d)) * 1.15, 0.0, 1.0)
	var shelf := _east_rock_shelf(x, z, b_deg, dr, lerpf(base_y, -0.95 + crescent_h, mask))
	return { "y": shelf.x, "dr": dr, "arm_env": arm_env, "east_rock_w": shelf.y, "east_rock_n": shelf.z }


func _headland_sample(x: float, z: float, base_y: float) -> Dictionary:
	var hx := x - HEADLAND_CENTER.x
	var hz := z - HEADLAND_CENTER.y
	var ca := cos(deg_to_rad(-26.0))
	var sa := sin(deg_to_rad(-26.0))
	var hu := (hx * ca - hz * sa) / 48.0
	var hv := (hx * sa + hz * ca) / 35.0
	var crag := _fbm(x * 0.032, z * 0.032, 3, 521) * 0.13 + (_ridge(x * 0.055, z * 0.055, 2, 547) - 0.5) * 0.10
	var qh := sqrt(hu * hu + hv * hv) + crag
	var summit_n := _fbm(x * 0.045, z * 0.045, 3, 601)
	var raw_hl := (17.35 + summit_n * 0.48) * pow(1.0 - smoothstep(0.36, 1.02, qh), 1.38)
	var cliff_band := smoothstep(0.38, 0.54, qh) * (1.0 - smoothstep(0.86, 1.05, qh))
	var strata_n := _fbm(x * 0.04, z * 0.04, 2, 643)
	# Crisp stepped sea-cliff benches (2nd harmonic flattens treads and sharpens vertical risers).
	var strata_phase := raw_hl * 1.60 + strata_n * 1.2
	var strata_step := (sin(strata_phase) + 0.22 * sin(strata_phase * 2.0)) * 0.68 * cliff_band
	# Angular crag ridges sculpted specifically onto the exposed W/NW storm-beaten cliff faces.
	var radial_len2 := hx * hx + hz * hz
	var out_dir := Vector2(hx, hz) / sqrt(radial_len2) if radial_len2 > 1.0 else Vector2.ZERO
	var exposed_nw := smoothstep(-0.10, 0.72, out_dir.dot(Vector2(-0.80, -0.60)))
	var crag_ridge := (_ridge(x * 0.062, z * 0.062, 3, 661) - 0.46) * 2.10 * exposed_nw * cliff_band
	var toe_bench := (1.0 - smoothstep(0.88, 1.24, qh)) * (0.65 + _ridge(x * 0.06, z * 0.06, 2, 677) * 1.05)
	var hl_mask := 1.0 - smoothstep(1.06, 1.32, qh)
	# Blend against base_y instead of a shallow floor constant so offshore bathymetry can drop freely to -48 m.
	var y := base_y if hl_mask <= 0.0001 else _smax(base_y, lerpf(base_y, maxf(raw_hl + strata_step + crag_ridge, toe_bench), hl_mask), 1.45)
	return { "y": y, "qh": qh, "summit_n": summit_n, "strata_n": strata_n }


func _promontory_pocket_blend(x: float, z: float, y: float) -> Vector2:
	# Sheltered cliff-foot sandy cove (Y ~ 0.5..1.5 m) for Vignette 1 mooring & net pavilion.
	var px := x + 80.0
	var pz := z + 28.0
	var u := (px * 0.78 - pz * 0.62) / 18.0
	var v := (px * 0.62 + pz * 0.78) / 15.0
	var env := exp(-(u * u + v * v))
	var out_y := y
	if env > 0.01:
		var beach_y := 1.15 - (px * 0.62 + pz * 0.78) * 0.055
		out_y = _smax(y, lerpf(y, beach_y, env), 0.55)
	return Vector2(out_y, env)


func _southern_sandbar_blend(x: float, z: float, r: float, b_deg: float, y: float) -> Vector2:
	var bar_ang := 1.0 - smoothstep(14.5, 26.5, absf(_ang_diff_deg(b_deg, 173.5)))
	var out_y := y
	if bar_ang > 0.001:
		var r_bar := 132.0 + _fbm(x * 0.018, z * 0.018, 2, 733) * 4.5
		var bar_cross := exp(-pow((r - r_bar) / 16.5, 2.0))
		var bar_wide := exp(-pow((r - r_bar) / 29.0, 2.0))
		var ripple := _fbm(x * 0.055, z * 0.055, 2, 761) * 0.06
		var bar_w := bar_ang * bar_cross
		var wide_w := bar_ang * bar_wide
		if wide_w > 0.001:
			var bar_y := lerpf(y, 0.70 + ripple, bar_w)
			bar_y = _smax(bar_y, lerpf(y, -0.35 + ripple, wide_w), 0.45)
			out_y = _smax(y, bar_y, 0.65)
	return Vector2(out_y, bar_ang)


func _apply_ramp_and_landing(x: float, z: float, y: float) -> Vector3:
	var out_y := y
	var ramp_info := _sample_ramp_polyline(x, z)
	var ramp_w := 1.0 - smoothstep(5.5, 16.5, ramp_info.x)
	if ramp_w > 0.001:
		out_y = lerpf(out_y, ramp_info.y + _fbm(x * 0.08, z * 0.08, 2, 811) * 0.06, ramp_w * 0.97)
	var d_land := Vector2(x - LANDING_XZ.x, z - LANDING_XZ.y).length()
	var land_w := 1.0 - smoothstep(6.5, 15.5, d_land)
	if land_w > 0.001:
		var slope_dir := (x - LANDING_XZ.x) * 0.45 + (z - LANDING_XZ.y) * 0.893
		out_y = lerpf(out_y, 1.32 - slope_dir * 0.062, land_w * 0.85)
	return Vector3(out_y, ramp_w, land_w)


func _apply_channel_and_runnels(
	x: float, z: float, r: float, b_deg: float, y: float,
	qh: float, v1_env: float, bar_ang: float, land_w: float, ramp_w: float
) -> Vector3:
	var out_y := y
	var chan := _sample_channel_polyline(x, z)
	var chan_w := 1.0 - smoothstep(chan.z, chan.z + 17.0, chan.x)
	if chan_w > 0.001:
		out_y = _smin(out_y, lerpf(out_y, chan.y, chan_w), 0.80)
	var runnel_val := 0.0
	var runnel_band := (1.0 - smoothstep(0.45, 1.05, out_y)) * smoothstep(-1.15, -0.65, out_y)
	var hl_mask := (1.0 - smoothstep(0.95, 1.18, qh)) * (1.0 - smoothstep(0.25, 0.70, v1_env))
	var runnel_env := runnel_band * (1.0 - hl_mask) * (1.0 - chan_w) * (1.0 - land_w)
	if runnel_env > 0.005:
		var swirl := _fbm(x * 0.035, z * 0.035, 2, 907) * 2.2
		var groove := 1.0 - smoothstep(0.08, 0.34, absf(sin(deg_to_rad(b_deg) * 5.0 + r * 0.075 + swirl)))
		var bar_margin := bar_ang * smoothstep(-0.75, -0.15, out_y) * (1.0 - smoothstep(0.20, 0.55, out_y))
		runnel_val = clampf(maxf(groove * 0.92, bar_margin * 0.85) * runnel_env, 0.0, 1.0)
		out_y -= groove * 0.22 * runnel_env
	if out_y > -4.5:
		out_y += _fbm(x * 0.075, z * 0.075, 2, 953) * 0.055 * (1.0 - ramp_w * 0.65)
	return Vector3(out_y, chan_w, runnel_val)


func _paint_vertex_color(x: float, z: float, y: float, ctx: Dictionary) -> Color:
	var qh := float(ctx["qh"])
	var crown_turf := (1.0 - smoothstep(0.32, 0.48, qh)) * smoothstep(14.8, 16.3, y)
	var cliff_rock := (1.0 - smoothstep(0.94, 1.24, qh)) * (1.0 - crown_turf * 0.92)
	cliff_rock *= 1.0 - smoothstep(0.18, 0.62, float(ctx["ramp_w"]))
	cliff_rock *= 1.0 - smoothstep(0.30, 0.72, float(ctx["v1_env"])) * (1.0 - smoothstep(1.2, 2.8, y))
	cliff_rock = clampf(cliff_rock * (0.86 + 0.22 * float(ctx["strata_n"])), 0.0, 1.0)
	var east_rock := clampf(
		float(ctx["east_rock_w"]) * (0.74 + 0.28 * float(ctx["east_rock_n"]))
		* smoothstep(-2.2, -0.5, y) * (1.0 - smoothstep(2.5, 3.8, y)),
		0.0, 1.0)
	var col_r := clampf(maxf(cliff_rock, east_rock), 0.0, 1.0)
	var dune_g := smoothstep(2.20, 3.55, y) * (1.0 - col_r * 1.15) * (0.72 + 0.28 * _fbm(x * 0.04, z * 0.04, 2, 991))
	var col_g := clampf(maxf(dune_g, crown_turf * (0.84 + 0.16 * float(ctx["summit_n"]))), 0.0, 1.0)
	var flat_mirror := smoothstep(-0.85, -0.30, y) * (1.0 - smoothstep(0.15, 0.55, y)) * (1.0 - col_r) * (1.0 - float(ctx["chan_w"]))
	var col_b := clampf(maxf(float(ctx["runnel_val"]), flat_mirror * 0.64 * (0.65 + 0.35 * float(ctx["bar_ang"]))), 0.0, 1.0)
	var yh := y + _fbm(x * 0.06, z * 0.06, 2, 1013) * 0.25
	var wrack_elev := smoothstep(0.65, 1.10, yh) * (1.0 - smoothstep(2.05, 2.65, yh))
	var inner_arc := (1.0 - smoothstep(-8.0, 15.0, float(ctx["dr"]))) * float(ctx["arm_env"])
	var col_a := clampf(maxf(wrack_elev * lerpf(0.42, 0.96, inner_arc) * (1.0 - col_r), float(ctx["bar_ang"]) * smoothstep(0.15, 0.55, y) * 0.38), 0.0, 1.0)
	return Color(col_r, col_g, col_b, col_a)


func _sample_terrain(x: float, z: float) -> Dictionary:
	var d := Vector2(x, z) - LAGOON_ORIGIN
	var r := d.length()
	var b_deg := fposmod(rad_to_deg(atan2(d.x, -d.y)), 360.0)
	var arm := _crescent_arm_sample(x, z, r, b_deg, _base_seabed_y(x, z, r, b_deg))
	var hl := _headland_sample(x, z, float(arm["y"]))
	var pocket := _promontory_pocket_blend(x, z, float(hl["y"]))
	var bar := _southern_sandbar_blend(x, z, r, b_deg, pocket.x)
	var ramp := _apply_ramp_and_landing(x, z, bar.x)
	var hydro := _apply_channel_and_runnels(
		x, z, r, b_deg, ramp.x, float(hl["qh"]), pocket.y, bar.y, ramp.z, ramp.y
	)
	var color := _paint_vertex_color(x, z, hydro.x, {
		"qh": hl["qh"], "summit_n": hl["summit_n"], "strata_n": hl["strata_n"],
		"dr": arm["dr"], "arm_env": arm["arm_env"],
		"east_rock_w": arm["east_rock_w"], "east_rock_n": arm["east_rock_n"],
		"v1_env": pocket.y, "bar_ang": bar.y,
		"ramp_w": ramp.y, "chan_w": hydro.y, "runnel_val": hydro.z,
	})
	return { "y": hydro.x, "color": color }


func _height_at(x: float, z: float) -> float:
	return float(_sample_terrain(x, z)["y"])


func _normal_at(x: float, z: float) -> Vector3:
	const EPS := 0.55
	var yp := _height_at(x + EPS, z)
	var ym := _height_at(x - EPS, z)
	var zp := _height_at(x, z + EPS)
	var zm := _height_at(x, z - EPS)
	return Vector3(ym - yp, 2.0 * EPS, zm - zp).normalized()


# ---------------------------------------------------------------------------
# Prop Composition Helpers & 6 Maritime Vignettes (108 Curated Props)
# ---------------------------------------------------------------------------

func _yaw_for_local_x(dir_xz: Vector2) -> float:
	return atan2(-dir_xz.y, dir_xz.x)


func _make_prop(
	kit: String,
	pos: Vector2,
	yaw: float = 0.0,
	scale_v: Vector3 = Vector3.ONE,
	burial: float = 0.06,
	y_offset: float = 0.0,
	slope_align: float = 0.55,
	tilt: Vector3 = Vector3.ZERO,
	allow_perch: bool = false,
	tint: Color = Color.WHITE
) -> Dictionary:
	return {
		"kit": kit, "pos": pos, "yaw": yaw, "scale": scale_v,
		"burial": burial, "y_offset": y_offset, "slope_align": slope_align,
		"tilt": tilt, "allow_perch": allow_perch, "tint": tint,
	}


func _append_kit_batch(
	props: Array[Dictionary],
	rows: Array,
	burial: float,
	slope_align: float
) -> void:
	for row_variant in rows:
		var row: Array = row_variant as Array
		var sc: float = float(row[3])
		props.append(_make_prop(
			String(row[0]),
			row[1] as Vector2,
			float(row[2]),
			Vector3(sc, sc, sc),
			burial,
			0.0,
			slope_align
		))


func _add_span_net(
	props: Array[Dictionary],
	kit: String,
	pos_a: Vector2,
	pos_b: Vector2,
	natural_span: float,
	y_bias: float = 0.0
) -> void:
	var mid := (pos_a + pos_b) * 0.5
	var diff := pos_b - pos_a
	var scale_x := clampf(diff.length() / natural_span, 0.78, 1.25)
	var y_ref := minf(_height_at(pos_a.x, pos_a.y), _height_at(pos_b.x, pos_b.y))
	var y_off := (y_ref - _height_at(mid.x, mid.y)) + y_bias
	props.append(_make_prop(kit, mid, _yaw_for_local_x(diff), Vector3(scale_x, 1.0, 1.0), 0.0, y_off, 0.0))


func _add_flag_on_piling(
	props: Array[Dictionary],
	piling_pos: Vector2,
	piling_yaw: float,
	piling_scale: Vector3,
	piling_burial: float,
	wind_dir_xz: Vector2
) -> void:
	var local_top := Vector3(
		PILING_MAIN_TOP_LOCAL.x * piling_scale.x, 0.0, PILING_MAIN_TOP_LOCAL.z * piling_scale.z
	)
	var rot_off := Basis(Vector3.UP, piling_yaw) * local_top
	var flag_pos := Vector2(piling_pos.x + rot_off.x, piling_pos.y + rot_off.z)
	var top_y := _height_at(piling_pos.x, piling_pos.y) - piling_burial + PILING_MAIN_TOP_LOCAL.y * piling_scale.y
	var y_off := (top_y - 0.14) - _height_at(flag_pos.x, flag_pos.y)
	props.append(_make_prop(
		"net_flag_shred", flag_pos, _yaw_for_local_x(wind_dir_xz), Vector3(1.05, 1.05, 1.05), 0.0, y_off, 0.0
	))


func _build_props() -> Array[Dictionary]:
	var props: Array[Dictionary] = []
	# Order hero perch landmarks cleanly so all 10 gull perches span summit, east spars, and promontory mooring.
	_add_vignette_6_summit(props)
	_add_vignette_3_east_buoy_shoal(props)
	_add_vignette_1_promontory_pavilion(props)
	_add_vignette_2_north_graveyard(props)
	_add_vignette_4_southern_sandbar(props)
	_add_vignette_5_outer_east_toss(props)
	return props


func _add_vignette_6_summit(props: Array[Dictionary]) -> void:
	# Old storm-wrecked survey beacon post + wind-whipped shred banner crowning the +17.3 m headland overlook.
	var beacon_pos := Vector2(-107.5, -54.0)
	var beacon_scale := Vector3(1.08, 1.16, 1.08)
	props.append(_make_prop(
		"drift_piling_cluster", beacon_pos, 0.65, beacon_scale, 0.22, 0.0, 0.0, Vector3(0.04, 0.0, -0.05), true
	))
	_add_flag_on_piling(props, beacon_pos, 0.65, beacon_scale, 0.22, Vector2(0.85, 0.52))
	props.append(_make_prop("rope_coil_anchor", Vector2(-109.2, -55.4), 1.40, Vector3(1.08, 1.05, 1.08), 0.04, 0.0, 0.80))
	props.append(_make_prop("drift_plank_pile_b", Vector2(-106.2, -56.4), 2.15, Vector3(0.95, 0.95, 0.95), 0.06, 0.0, 0.75))


func _add_vignette_1_promontory_pavilion(props: Array[Dictionary]) -> void:
	# Sheltered NW cliff-foot mooring & draped fishing net pavilion (Y ~ 0.5..1.5 m).
	var p1 := Vector2(-77.2, -26.5)
	var p2 := Vector2(-81.6, -31.2)
	var rb1 := Vector2(-85.4, -33.4)
	var s1 := Vector3(1.06, 1.12, 1.06)
	var s2 := Vector3(1.00, 1.06, 1.00)
	props.append(_make_prop("drift_piling_cluster", p1, 0.42, s1, 0.18, 0.0, 0.0, Vector3(0.04, 0.0, -0.05), true))
	props.append(_make_prop("drift_piling_cluster", p2, -1.15, s2, 0.18, 0.0, 0.0, Vector3(-0.04, 0.0, 0.05)))
	props.append(_make_prop("drift_rootball_a", rb1, 2.35, Vector3(1.16, 1.14, 1.16), 0.12, 0.0, 0.45))
	_add_span_net(props, "net_drape_wide", p1, p2, NET_WIDE_NATURAL_SPAN_M, 0.35)
	_add_span_net(props, "net_drape_arch", p2, rb1, NET_ARCH_NATURAL_SPAN_M, 0.22)
	_add_flag_on_piling(props, p1, 0.42, s1, 0.18, Vector2(0.80, 0.60))
	_add_flag_on_piling(props, p2, -1.15, s2, 0.18, Vector2(0.92, 0.38))
	props.append(_make_prop("rope_coil_anchor", Vector2(-78.6, -25.4), 0.85, Vector3(1.05, 1.05, 1.05), 0.04, 0.0, 0.75))
	props.append(_make_prop("rope_coil_anchor", Vector2(-83.4, -30.2), 2.60, Vector3(0.98, 1.00, 0.98), 0.04, 0.0, 0.75))
	props.append(_make_prop("wreck_harbour_cluster", Vector2(-86.2, -28.4), 0.78, Vector3(1.04, 1.04, 1.04), 0.10, 0.0, 0.55))
	props.append(_make_prop("drift_plank_pile_a", Vector2(-83.6, -25.4), 1.12, Vector3(1.08, 1.02, 1.08), 0.06, 0.0, 0.70))
	props.append(_make_prop("drift_trunk_bent_a", Vector2(-86.8, -22.8), 0.52, Vector3(1.05, 1.00, 1.05), 0.08, 0.0, 0.65))
	props.append(_make_prop("net_mound_a", Vector2(-79.4, -28.6), 1.75, Vector3(1.05, 1.00, 1.05), 0.06, 0.0, 0.80))
	props.append(_make_prop("net_drape_sloped", Vector2(-84.4, -31.8), -0.65, Vector3(1.00, 0.96, 1.00), 0.05, 0.0, 0.25))


func _add_vignette_2_north_graveyard(props: Array[Dictionary]) -> void:
	# Two half-buried tilted fishing skiff skeletons + sculptural rootball ramparts & draped nets.
	props.append(_make_prop("drift_boat_ribs", Vector2(-11.5, -110.5), 0.28, Vector3(1.12, 1.10, 1.12), 0.18, 0.0, 0.55, Vector3(0.12, 0.0, -0.16)))
	props.append(_make_prop("drift_boat_ribs", Vector2(66.5, -89.5), -0.88, Vector3(1.08, 1.08, 1.08), 0.20, 0.0, 0.55, Vector3(-0.15, 0.0, 0.14)))
	_append_kit_batch(props, [
		["drift_rootball_a", Vector2(-24.5, -108.8), 0.65, 1.12],
		["drift_rootball_b", Vector2(18.5, -112.2), -0.45, 1.18],
		["drift_rootball_a", Vector2(23.0, -111.0), 2.75, 1.10],
		["drift_rootball_b", Vector2(52.5, -98.8), -1.25, 1.14],
		["drift_rootball_a", Vector2(79.5, -77.5), -2.05, 1.08],
	], 0.10, 0.55)
	_add_span_net(props, "net_drape_arch", Vector2(18.5, -112.2), Vector2(23.0, -111.0), NET_ARCH_NATURAL_SPAN_M, -0.15)
	_add_north_graveyard_nets(props)
	_add_north_trunks(props)
	_add_north_forks_and_planks(props)


func _add_north_graveyard_nets(props: Array[Dictionary]) -> void:
	var sloped := [
		[Vector2(-10.2, -108.8), -1.35, 1.05],
		[Vector2(17.2, -110.2), -1.70, 1.02],
		[Vector2(24.6, -109.2), -1.25, 0.96],
		[Vector2(51.4, -96.8), -2.10, 1.04],
		[Vector2(65.0, -87.8), -2.35, 1.06],
	]
	for entry_variant in sloped:
		var s: Array = entry_variant as Array
		var sc: float = float(s[2])
		props.append(_make_prop("net_drape_sloped", s[0] as Vector2, float(s[1]), Vector3(sc, sc * 0.92, sc), 0.05, 0.0, 0.25))
	_append_kit_batch(props, [
		["net_mound_a", Vector2(-16.5, -109.2), 0.40, 1.10],
		["net_mound_b", Vector2(-4.2, -111.8), 1.90, 1.02],
		["net_mound_a", Vector2(11.5, -112.4), 2.55, 1.08],
		["net_mound_b", Vector2(33.0, -107.6), -0.75, 1.12],
		["net_mound_a", Vector2(46.8, -101.2), 1.15, 0.98],
		["net_mound_b", Vector2(61.2, -93.2), 2.80, 1.05],
		["net_mound_a", Vector2(73.8, -83.4), -1.50, 1.10],
	], 0.06, 0.78)


func _add_north_trunks(props: Array[Dictionary]) -> void:
	_append_kit_batch(props, [
		["drift_trunk_bent_a", Vector2(-29.0, -107.5), 0.35, 1.08],
		["drift_trunk_bent_b", Vector2(-19.2, -111.8), -0.22, 1.14],
		["drift_trunk_bent_a", Vector2(-6.5, -113.5), 0.15, 1.04],
		["drift_trunk_bent_b", Vector2(3.5, -111.4), -0.18, 1.16],
		["drift_trunk_bent_a", Vector2(13.0, -114.6), 0.25, 1.02],
		["drift_trunk_bent_b", Vector2(27.8, -111.0), -0.42, 1.10],
		["drift_trunk_bent_a", Vector2(36.5, -106.8), -0.55, 1.12],
		["drift_trunk_bent_b", Vector2(44.0, -103.5), -0.48, 1.05],
		["drift_trunk_bent_a", Vector2(57.5, -96.5), -0.78, 1.08],
		["drift_trunk_bent_b", Vector2(69.5, -87.0), -0.95, 1.14],
		["drift_trunk_bent_a", Vector2(76.2, -82.0), -0.82, 1.02],
		["drift_trunk_bent_b", Vector2(84.5, -72.8), -1.12, 1.10],
	], 0.08, 0.68)


func _add_north_forks_and_planks(props: Array[Dictionary]) -> void:
	_append_kit_batch(props, [
		["drift_fork_branch_a", Vector2(-26.5, -110.2), 1.10, 1.10],
		["drift_fork_branch_b", Vector2(-14.8, -107.4), -0.60, 1.05],
		["drift_fork_branch_a", Vector2(-1.5, -109.8), 2.25, 1.08],
		["drift_fork_branch_b", Vector2(9.0, -110.2), 0.75, 1.12],
		["drift_fork_branch_a", Vector2(21.2, -108.5), -1.40, 1.04],
		["drift_fork_branch_b", Vector2(31.5, -109.8), 1.65, 1.08],
		["drift_fork_branch_a", Vector2(41.2, -102.2), 0.45, 1.12],
		["drift_fork_branch_b", Vector2(55.8, -94.2), 2.40, 1.05],
		["drift_fork_branch_a", Vector2(63.8, -91.5), -0.85, 1.08],
		["drift_fork_branch_b", Vector2(78.2, -79.2), 1.35, 1.10],
	], 0.06, 0.72)
	_append_kit_batch(props, [
		["drift_plank_pile_a", Vector2(-21.0, -110.4), 0.45, 1.08],
		["drift_plank_pile_b", Vector2(-8.0, -108.6), 1.85, 1.04],
		["drift_plank_pile_a", Vector2(6.2, -113.2), -0.30, 1.12],
		["drift_plank_pile_b", Vector2(16.0, -110.8), 2.15, 1.06],
		["drift_plank_pile_a", Vector2(38.0, -105.0), -0.55, 1.08],
		["drift_plank_pile_b", Vector2(49.5, -99.5), 0.90, 1.10],
		["drift_plank_pile_a", Vector2(68.5, -91.2), -1.05, 1.05],
		["drift_plank_pile_b", Vector2(81.5, -74.5), 1.45, 1.08],
	], 0.06, 0.75)


func _add_vignette_3_east_buoy_shoal(props: Array[Dictionary]) -> void:
	# Staggered iconic eastern buoy graveyard visible across the entire crescent lagoon.
	props.append(_make_prop("wreck_spar_upright_lean", Vector2(97.5, -52.0), 2.55, Vector3(1.06, 1.10, 1.06), 0.16, 0.0, 0.18, Vector3.ZERO, true))
	props.append(_make_prop("wreck_spar_upright_lean", Vector2(101.5, 55.0), -1.95, Vector3(1.06, 1.08, 1.06), 0.16, 0.0, 0.18, Vector3.ZERO, true))
	props.append(_make_prop("wreck_warning_can", Vector2(105.5, -39.5), 1.85, Vector3(1.04, 1.04, 1.04), 0.12, 0.0, 0.45))
	props.append(_make_prop("wreck_warning_can", Vector2(105.5, 42.5), -2.05, Vector3(1.04, 1.04, 1.04), 0.12, 0.0, 0.45))
	var bell_red := Vector2(111.8, -25.6)
	var rb_red := Vector2(113.2, -19.2)
	props.append(_make_prop("wreck_bell_tilted_red", bell_red, 2.35, Vector3(1.05, 1.05, 1.05), 0.14, 0.0, 0.35))
	props.append(_make_prop("drift_rootball_b", rb_red, 1.65, Vector3(1.16, 1.16, 1.16), 0.10, 0.0, 0.50))
	_add_span_net(props, "net_drape_wide", bell_red, rb_red, NET_WIDE_NATURAL_SPAN_M, 0.25)
	props.append(_make_prop("wreck_chain_drag", Vector2(107.2, -23.8), 2.82, Vector3(1.10, 1.00, 1.08), 0.03, 0.0, 0.88))
	props.append(_make_prop("wreck_spar_beached", Vector2(111.0, -10.5), 1.42, Vector3(1.06, 1.05, 1.06), 0.10, 0.0, 0.70))
	props.append(_make_prop("wreck_chain_drag", Vector2(106.5, -9.2), 2.95, Vector3(1.05, 1.00, 1.05), 0.03, 0.0, 0.88))
	props.append(_make_prop("wreck_drum_crushed", Vector2(114.2, 7.5), 2.70, Vector3(1.04, 1.04, 1.04), 0.12, 0.0, 0.40))
	props.append(_make_prop("wreck_chain_drag", Vector2(109.2, 8.8), -2.98, Vector3(1.12, 1.00, 1.08), 0.03, 0.0, 0.88))
	var bell_grn := Vector2(110.8, 25.5)
	var rb_grn := Vector2(109.0, 31.8)
	props.append(_make_prop("wreck_bell_tilted_green", bell_grn, -2.25, Vector3(1.05, 1.05, 1.05), 0.14, 0.0, 0.35))
	props.append(_make_prop("drift_rootball_a", rb_grn, -1.35, Vector3(1.15, 1.14, 1.15), 0.10, 0.0, 0.50))
	_add_span_net(props, "net_drape_wide", bell_grn, rb_grn, NET_WIDE_NATURAL_SPAN_M, 0.20)
	_add_east_buoy_accents(props)


func _add_east_buoy_accents(props: Array[Dictionary]) -> void:
	_append_kit_batch(props, [
		["drift_trunk_bent_a", Vector2(115.5, 1.5), 1.48, 1.10],
		["drift_trunk_bent_b", Vector2(113.8, 18.2), 1.72, 1.08],
		["drift_fork_branch_a", Vector2(107.8, -32.0), 0.95, 1.08],
		["drift_fork_branch_b", Vector2(106.2, 36.8), 2.20, 1.06],
		["net_mound_b", Vector2(109.2, -28.0), 1.15, 1.08],
		["drift_plank_pile_a", Vector2(104.2, 48.2), -1.45, 1.05],
	], 0.06, 0.72)


func _add_vignette_4_southern_sandbar(props: Array[Dictionary]) -> void:
	# Submerged beneath breaking shoal water at High Tide (+0.9 m), fully exposed at Low Tide (-0.9 m).
	props.append(_make_prop("wreck_bell_hull_buried", Vector2(18.5, 136.5), 0.45, Vector3(1.04, 1.04, 1.04), 0.14, 0.0, 0.50))
	props.append(_make_prop("wreck_bell_truss_snapped", Vector2(11.8, 137.4), -0.35, Vector3(1.04, 1.04, 1.04), 0.10, 0.0, 0.55))
	props.append(_make_prop("wreck_chain_drag", Vector2(23.6, 134.8), 0.22, Vector3(1.08, 1.00, 1.05), 0.03, 0.0, 0.88))
	props.append(_make_prop("wreck_drum_tire_loose", Vector2(32.5, 131.8), 1.20, Vector3(1.08, 1.08, 1.08), 0.06, 0.0, 0.75))
	props.append(_make_prop("wreck_drum_tire_loose", Vector2(-4.2, 137.2), 2.65, Vector3(1.04, 1.04, 1.04), 0.06, 0.0, 0.75))
	props.append(_make_prop("drift_trunk_bent_b", Vector2(3.8, 137.6), 0.15, Vector3(1.10, 1.05, 1.10), 0.08, 0.0, 0.72))
	_append_kit_batch(props, [
		["net_ground_snag", Vector2(15.0, 135.2), 0.35, 1.10],
		["net_ground_snag", Vector2(27.0, 131.5), -0.55, 1.05],
		["net_ground_snag", Vector2(41.5, 128.5), 0.90, 1.08],
		["net_ground_snag", Vector2(-12.5, 136.5), -0.25, 1.12],
		["net_ground_snag", Vector2(7.5, 141.5), 1.45, 1.02],
	], 0.03, 0.88)


func _add_vignette_5_outer_east_toss(props: Array[Dictionary]) -> void:
	# Storm-heaved debris wedged along the outer eastern wave-cut basalt shelf.
	props.append(_make_prop("drift_rootball_b", Vector2(160.5, -34.0), 2.10, Vector3(1.14, 1.12, 1.14), 0.12, 0.0, 0.55))
	props.append(_make_prop("drift_plank_pile_a", Vector2(156.8, -54.0), 1.25, Vector3(1.08, 1.04, 1.08), 0.06, 0.0, 0.72))
	props.append(_make_prop("drift_plank_pile_b", Vector2(168.5, -10.5), -0.65, Vector3(1.10, 1.06, 1.10), 0.06, 0.0, 0.72))
	props.append(_make_prop("drift_trunk_bent_b", Vector2(170.0, 4.5), 1.55, Vector3(1.08, 1.04, 1.08), 0.08, 0.0, 0.68))
	props.append(_make_prop("wreck_harbour_cluster", Vector2(168.8, 19.0), -2.35, Vector3(1.06, 1.06, 1.06), 0.10, 0.0, 0.55))
	props.append(_make_prop("wreck_drum_tire_loose", Vector2(164.5, 35.0), 0.75, Vector3(1.08, 1.06, 1.08), 0.06, 0.0, 0.72))
	props.append(_make_prop("drift_fork_branch_a", Vector2(159.5, 46.0), -1.10, Vector3(1.08, 1.05, 1.08), 0.06, 0.0, 0.72))
	props.append(_make_prop("wreck_drum_tire_loose", Vector2(153.5, 56.5), 2.25, Vector3(1.05, 1.05, 1.05), 0.06, 0.0, 0.72))


# ---------------------------------------------------------------------------
# Micro-Debris, Dune Vegetation & Coastal Sound Markers
# ---------------------------------------------------------------------------

func _build_micro_specs() -> Array[Dictionary]:
	return [
		{ "kit": "micro_twig_a", "count": 280, "min_y": 0.05, "max_y": 3.6, "min_scale": 0.78, "max_scale": 1.48, "max_slope": 0.35, "wrack_bias": 0.0, "vis_end": 38.0, "seed": 3101 },
		{ "kit": "micro_twig_b", "count": 260, "min_y": 0.0, "max_y": 3.4, "min_scale": 0.75, "max_scale": 1.42, "max_slope": 0.35, "wrack_bias": 0.0, "vis_end": 38.0, "seed": 3102 },
		{ "kit": "micro_shell_cluster", "count": 320, "min_y": -0.65, "max_y": 2.6, "min_scale": 0.80, "max_scale": 1.45, "max_slope": 0.32, "wrack_bias": 0.0, "vis_end": 36.0, "seed": 3103 },
		{ "kit": "micro_pebble_cluster", "count": 260, "min_y": -0.70, "max_y": 2.8, "min_scale": 0.75, "max_scale": 1.40, "max_slope": 0.35, "wrack_bias": 0.0, "vis_end": 36.0, "seed": 3104 },
		{ "kit": "micro_kelp_wrack", "count": 300, "min_y": -0.35, "max_y": 2.6, "min_scale": 0.85, "max_scale": 1.55, "max_slope": 0.32, "wrack_bias": 0.45, "vis_end": 40.0, "seed": 3105 },
		{ "kit": "micro_net_float", "count": 105, "min_y": 0.15, "max_y": 2.7, "min_scale": 0.85, "max_scale": 1.38, "max_slope": 0.34, "wrack_bias": 0.55, "vis_end": 42.0, "seed": 3106 },
	]


func _build_ecology_config() -> Dictionary:
	var cfg := ShoalEcology.new().default_biome_preset(ISLAND_ID)
	cfg["clear_zones"] = [{ "polyline": RAMP_PTS, "radius": 5.2 }]
	return cfg


func _build_pine_specs() -> Array[Dictionary]:
	# Two curated wind-twisted stunted salt pines crowning the sheltered leeward rim of the +17.4 m NW headland,
	# kept strictly clear of the walkable hike ramp (RAMP_PTS) and the ESE summit camera sightline.
	var wind := Vector2(0.86, 0.51).normalized()
	return [
		{
			"name": "SaltPine_HeadlandCrown_W",
			"pos": Vector2(-120.5, -63.0),
			"scale": 0.78,
			"wind_dir": wind,
			"tilt": 0.16,
			"embed": 0.25,
		},
		{
			"name": "SaltPine_HeadlandRim_NE",
			"pos": Vector2(-107.0, -71.5),
			"scale": 0.66,
			"wind_dir": wind,
			"tilt": 0.14,
			"embed": 0.25,
		},
	]


func _build_sound_markers() -> Array[Dictionary]:
	return [
		{ "name": "BeachInnerLagoon", "pos": Vector3(18.0, _height_at(18.0, -108.0), -108.0), "material": 0 },
		{ "name": "BeachOuterSandbar", "pos": Vector3(14.0, _height_at(14.0, 136.0), 136.0), "material": 0 },
		{ "name": "RockHeadlandCliff", "pos": Vector3(-144.0, _height_at(-144.0, -36.0), -36.0), "material": 1 },
		{ "name": "RockEastReef", "pos": Vector3(168.0, _height_at(168.0, 10.0), 10.0), "material": 1 },
		{ "name": "TimberPromontoryMooring", "pos": Vector3(-78.5, _height_at(-78.5, -29.0) + 1.0, -29.0), "material": 2 },
	]


# ---------------------------------------------------------------------------
# Fail-Fast Pre-Bake Validation (Berth, Channel, Ramp, Tidal Bar, Prop Rules)
# ---------------------------------------------------------------------------

func _require(cond: bool, message: String) -> bool:
	assert(cond, message)
	if not cond:
		push_error("ShoalAtoll validation failed: " + message)
	return cond


func _validate_island(builder: ShoalIslandBuilder, props: Array[Dictionary]) -> bool:
	var landing_y := _height_at(LANDING_XZ.x, LANDING_XZ.y)
	var landing_ny := _normal_at(LANDING_XZ.x, LANDING_XZ.y).y
	var mooring_y := _height_at(MOORING_XZ.x, MOORING_XZ.y)
	var ok := true
	ok = _require(landing_y >= LANDING_MIN_Y and landing_y <= LANDING_MAX_Y,
		"Landing height %.3f m outside [%.1f, %.1f]" % [landing_y, LANDING_MIN_Y, LANDING_MAX_Y]) and ok
	ok = _require(landing_ny >= 0.95, "Landing beach too steep (n.y=%.3f)" % landing_ny) and ok
	ok = _require(mooring_y >= MOORING_MIN_Y and mooring_y <= MOORING_MAX_Y,
		"Mooring seabed %.3f m outside [%.1f, %.1f]" % [mooring_y, MOORING_MIN_Y, MOORING_MAX_Y]) and ok
	ok = _validate_channel_and_ramp() and ok
	ok = _validate_peaks() and ok
	ok = _validate_props(builder, props) and ok
	ok = _validate_pines() and ok
	return ok


func _validate_pines() -> bool:
	var ok := true
	for pine in _build_pine_specs():
		var pp: Vector2 = pine["pos"] as Vector2
		var py := _height_at(pp.x, pp.y)
		var ny := _normal_at(pp.x, pp.y).y
		var ramp_d := _sample_ramp_polyline(pp.x, pp.y).x
		ok = _require(py >= 13.5, "Pine '%s' too low on headland (y=%.2f m)" % [pine["name"], py]) and ok
		ok = _require(ny >= 0.65, "Pine '%s' on steep cliff (ny=%.3f)" % [pine["name"], ny]) and ok
		ok = _require(ramp_d >= 5.5, "Pine '%s' intrudes on hike ramp (d=%.2f m)" % [pine["name"], ramp_d]) and ok
		print("  -> Salt pine '%s' at %s: y=%.2f m, ramp_d=%.2f m, ny=%.3f" % [pine["name"], str(pp), py, ramp_d, ny])
	return ok


func _validate_channel_and_ramp() -> bool:
	var mouth_width := 0.0
	var perp := Vector2(0.949, 0.316)
	for s in range(-45, 46, 3):
		var p := Vector2(-68.0, 108.0) + perp * float(s)
		if _height_at(p.x, p.y) <= CHANNEL_DEPTH_LIMIT_M:
			mouth_width += 3.0
	var ok := _require(mouth_width >= CHANNEL_MIN_WIDTH_M,
		"SSW channel width %.1f m < %.1f m at <= %.1f m" % [mouth_width, CHANNEL_MIN_WIDTH_M, CHANNEL_DEPTH_LIMIT_M])
	var max_ramp_deg := 0.0
	for i in range(RAMP_PTS.size() - 1):
		var a: Vector3 = RAMP_PTS[i] as Vector3
		var b: Vector3 = RAMP_PTS[i + 1] as Vector3
		var steps := maxi(2, int(Vector2(b.x - a.x, b.z - a.z).length() / 3.0))
		for k in range(steps + 1):
			var t := float(k) / float(steps)
			var ny := _normal_at(lerpf(a.x, b.x, t), lerpf(a.z, b.z, t)).y
			max_ramp_deg = maxf(max_ramp_deg, rad_to_deg(acos(clampf(ny, -1.0, 1.0))))
	print("  -> Headland ramp max slope: %.2f deg (limit %.1f deg) | SSW channel width: %.1f m" % [max_ramp_deg, RAMP_MAX_SLOPE_DEG, mouth_width])
	return _require(max_ramp_deg <= RAMP_MAX_SLOPE_DEG,
		"Headland ramp max slope %.1f deg > %.1f deg" % [max_ramp_deg, RAMP_MAX_SLOPE_DEG]) and ok


func _validate_peaks() -> bool:
	var hl_peak := _height_at(HEADLAND_CENTER.x, HEADLAND_CENTER.y)
	var bar_peak := maxf(_height_at(14.0, 137.0), _height_at(40.0, 130.0))
	var ok := _require(hl_peak >= HEADLAND_MIN_PEAK_M and hl_peak <= HEADLAND_MAX_PEAK_M,
		"Headland peak %.2f m outside [%.1f, %.1f]" % [hl_peak, HEADLAND_MIN_PEAK_M, HEADLAND_MAX_PEAK_M])
	return _require(bar_peak >= SANDBAR_MIN_PEAK_M and bar_peak <= SANDBAR_MAX_PEAK_M,
		"Detached sandbar peak %.2f m outside [%.2f, %.2f]" % [bar_peak, SANDBAR_MIN_PEAK_M, SANDBAR_MAX_PEAK_M]) and ok


func _validate_props(builder: ShoalIslandBuilder, props: Array[Dictionary]) -> bool:
	var ok := true
	for i in range(props.size()):
		var item: Dictionary = props[i]
		var kit: String = String(item["kit"])
		var pos: Vector2 = item["pos"] as Vector2
		ok = _require(not builder.get_manifest(kit).is_empty(), "Unknown kit '%s' at index %d" % [kit, i]) and ok
		ok = _require(pos.distance_to(LANDING_XZ) >= LANDING_CLEARANCE_M,
			"Prop %d (%s) too close to landing beach (%.1f m)" % [i, kit, pos.distance_to(LANDING_XZ)]) and ok
		var ramp_d := _sample_ramp_polyline(pos.x, pos.y).x
		ok = _require(ramp_d >= RAMP_CLEARANCE_M,
			"Prop %d (%s) obstructs headland ramp (%.1f m)" % [i, kit, ramp_d]) and ok
		var chan := _sample_channel_polyline(pos.x, pos.y)
		ok = _require(chan.x > chan.z,
			"Prop %d (%s) obstructs navigable SSW channel (d=%.1f <= hw=%.1f)" % [i, kit, chan.x, chan.z]) and ok
	return ok
