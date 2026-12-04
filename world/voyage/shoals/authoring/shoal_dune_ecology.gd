class_name ShoalDuneEcology
extends RefCounted

## Multi-species North Sea coastal dune ecology, wind-drift prop sand grounding,
## and curated stunted salt-pine placement library for crescent shoal islands.

const QUADRANT_NAMES := ["NW", "NE", "SW", "SE"]
const DEFAULT_WIND_DIR := Vector2(0.86, -0.51)

const CELL_SIZE_M := 16.0
const INV_CELL_SIZE := 1.0 / CELL_SIZE_M
const CELL_BIAS := 32768

const MIN_MOUND_H_M := 0.08
const MAX_MOUND_H_M := 0.26
const MAX_COMBINED_DRIFT_M := 0.28
const MIN_TAIL_LEN_M := 1.8
const MAX_TAIL_LEN_M := 3.8
const MAX_WRACK_BOOST := 0.85
const MAX_DAMP_BOOST := 0.55
const SUBMERGED_START_Y := -0.35
const SUBMERGED_ZERO_Y := -1.15
const ELEVATED_PROP_CUTOFF_M := 0.45

const FOLIAGE_SHADER_PATH := "res://world/island/woodland/foliage.gdshader"
const BLADE_DETAIL_PATH := "res://world/island/woodland/species/blade_detail.png"
const DEBRIS_MATERIAL_PATH := "res://world/voyage/shoal_kit/materials/shoal_debris.tres"
const PINE_SHADER_PATH := "res://world/island/woodland/pine.gdshader"

const SPECIES_DIR := "res://world/island/woodland/species/"
const FLORA_DIR := "res://world/voyage/shoal_kit/meshes/flora/"
const SALT_PINE_MESH_PATH := SPECIES_DIR + "salt_pine.res"
const SALT_PINE_LOD_PATH := SPECIES_DIR + "salt_pine_lod.res"
const SALT_PINE_TRUNK_PATH := SPECIES_DIR + "salt_pine_trunk.res"

# GrassModel.cs leans blades along local (+0.96, 0, -0.28); PineModel.cs leans opposite Windward (-0.95, 0, +0.30).
const GRASS_LOCAL_LEAN_ANGLE := 0.2837941
const PINE_LOCAL_LEAN_ANGLE := 0.3059369

const DEFAULT_LANDING_CLEAR_M := 8.5
const MIN_LANDING_CLEAR_M := 8.0
const SHRUB_EXTRA_CLEAR_M := 1.5
const VEG_CULL_MARGIN_M := 0.55
const HABITAT_SCAN_SMALL_M := 4.0
const HABITAT_SCAN_LARGE_M := 5.0
const EDGE_MARGIN_M := 14.0

const PINE_EMBED_M := 0.22
const PINE_DEFAULT_SCALE := 0.76
const PINE_LOD_SPLIT_M := 95.0
const PINE_LOD_MARGIN_M := 8.0
const PINE_FAR_END_M := 260.0
const PINE_FAR_MARGIN_M := 16.0
const PINE_CULL_MARGIN_M := 0.65

const TINT_WINDWARD_OCHRE := Color(1.06, 0.96, 0.74, 1.0)
const TINT_WINDWARD_SILVER := Color(0.92, 0.90, 0.76, 1.0)
const TINT_SHELTER_MOSS := Color(0.76, 0.88, 0.76, 1.0)
const TINT_SHELTER_SAGE := Color(0.86, 0.94, 0.80, 1.0)
const TINT_PIONEER_OAT := Color(0.98, 0.94, 0.82, 1.0)
const TINT_THRIFT_BLOOM := Color(0.96, 0.92, 0.94, 1.0)
const TINT_LYME_GLAUCOUS := Color(0.84, 0.95, 0.91, 1.0)
const TINT_GORSE_OLIVE := Color(0.95, 0.96, 0.86, 1.0)
const TINT_KELP_DARK := Color(0.80, 0.78, 0.72, 1.0)
const TINT_KELP_BLEACHED := Color(1.06, 1.00, 0.88, 1.0)

const MAJOR_KIT_PREFIXES := [
	"drift_rootball_",
	"drift_trunk_",
	"drift_plank_pile_",
	"wreck_bell_",
	"wreck_spar_",
	"wreck_drum_",
]
const MAJOR_KIT_EXACT := {
	"drift_boat_ribs": true,
	"drift_piling_cluster": true,
	"wreck_warning_can": true,
	"wreck_harbour_cluster": true,
}

var _mesh_cache: Dictionary = {}
var _indexed_field: Array = []
var _spatial_grid: Dictionary = {}


class PropFootprint extends RefCounted:
	var kit: String = ""
	var pos: Vector2 = Vector2.ZERO
	var center: Vector2 = Vector2.ZERO
	var axis_x: Vector2 = Vector2.RIGHT
	var axis_z: Vector2 = Vector2.DOWN
	var rx: float = 1.6
	var rz: float = 1.6
	var contact_rx: float = 1.4
	var contact_rz: float = 1.4
	var wind_dir: Vector2 = Vector2.RIGHT
	var wind_perp: Vector2 = Vector2.DOWN
	var tail_len: float = 2.4
	var tail_start: float = 0.5
	var tail_width: float = 1.2
	var foot_r: float = 1.4
	var mound_h: float = 0.14
	var contact_strength: float = 0.72
	var damp_strength: float = 0.42
	var bound_r: float = 6.0
	var bound_r_sq: float = 36.0
	var min_x: float = 0.0
	var max_x: float = 0.0
	var min_z: float = 0.0
	var max_z: float = 0.0
	var base_y: float = 1.0
	var has_base_y: bool = false


# ===========================================================================
# 1. Prop Wind-Drift Sand Grounding & Contact Halo (PropDriftField)
# ===========================================================================

func build_prop_drift_field(props: Array, manifests: Dictionary,
		wind_dir: Vector2 = DEFAULT_WIND_DIR, sample_fn: Callable = Callable()) -> Array:
	var wdir := _normalize_wind(wind_dir)
	var flat_manifests := _normalize_manifests(manifests)
	var field: Array = []
	for raw in props:
		if typeof(raw) != TYPE_DICTIONARY:
			continue
		var item: Dictionary = raw
		var kit := String(item.get("kit", ""))
		if not _is_major_grounded_kit(kit):
			continue
		if absf(float(item.get("y_offset", 0.0))) > ELEVATED_PROP_CUTOFF_M:
			continue
		var info: Dictionary = flat_manifests.get(kit, {})
		field.append(_make_prop_footprint(item, info, wdir, sample_fn))
	_rebuild_spatial_index(field)
	return field


func eval_prop_grounding(x: float, z: float, field: Array, base_y: float = INF) -> Vector3:
	if field.is_empty():
		return Vector3.ZERO
	if not is_same(field, _indexed_field):
		_rebuild_spatial_index(field)
	var key := _cell_key(int(floorf(x * INV_CELL_SIZE)), int(floorf(z * INV_CELL_SIZE)))
	var bucket: Variant = _spatial_grid.get(key)
	if bucket == null:
		return Vector3.ZERO
	var total_raise := 0.0
	var wrack_inv := 1.0
	var total_damp := 0.0
	for fp_var in (bucket as Array):
		var fp: PropFootprint = fp_var
		if x < fp.min_x or x > fp.max_x or z < fp.min_z or z > fp.max_z:
			continue
		var contrib := _eval_single_footprint(x, z, fp, base_y)
		if contrib == Vector3.ZERO:
			continue
		total_raise = maxf(total_raise, contrib.x) + minf(total_raise, contrib.x) * 0.25
		wrack_inv *= (1.0 - contrib.y)
		total_damp = maxf(total_damp, contrib.z)
	return Vector3(
		minf(total_raise, MAX_COMBINED_DRIFT_M),
		minf(1.0 - wrack_inv, MAX_WRACK_BOOST),
		minf(total_damp, MAX_DAMP_BOOST)
	)


func _is_major_grounded_kit(kit: String) -> bool:
	if MAJOR_KIT_EXACT.has(kit):
		return true
	for prefix in MAJOR_KIT_PREFIXES:
		if kit.begins_with(prefix):
			return true
	return false


func _normalize_manifests(manifests: Dictionary) -> Dictionary:
	if manifests.has("meshes") and typeof(manifests["meshes"]) == TYPE_ARRAY:
		var flat := {}
		for entry in manifests["meshes"]:
			if typeof(entry) == TYPE_DICTIONARY and entry.has("id"):
				flat[String(entry["id"])] = entry
		return flat
	return manifests


func _make_prop_footprint(item: Dictionary, info: Dictionary, wdir: Vector2,
		sample_fn: Callable) -> PropFootprint:
	var fp := PropFootprint.new()
	fp.kit = String(item.get("kit", ""))
	fp.pos = _vec2_from(item.get("pos", Vector2.ZERO))
	var yaw := float(item.get("yaw", 0.0))
	var scale_v: Vector3 = item.get("scale", Vector3.ONE)
	var metrics := _extract_aabb_metrics(fp.kit, info, scale_v)
	fp.axis_x = Vector2(cos(yaw), -sin(yaw))
	fp.axis_z = Vector2(sin(yaw), cos(yaw))
	fp.center = fp.pos + fp.axis_x * float(metrics.lc_x) + fp.axis_z * float(metrics.lc_z)
	fp.wind_dir = wdir
	fp.wind_perp = Vector2(-wdir.y, wdir.x)
	_populate_footprint_profile(fp, float(metrics.hx), float(metrics.hz), float(metrics.hh))
	_resolve_prop_elevation(fp, item, sample_fn)
	_assign_footprint_bounds(fp)
	return fp


func _populate_footprint_profile(fp: PropFootprint, hx: float, hz: float, hh: float) -> void:
	fp.foot_r = clampf(sqrt(maxf(0.16, hx * hz)), 0.65, 3.2)
	var size_t := clampf((fp.foot_r - 0.65) / 1.95, 0.0, 1.0)
	var height_t := clampf((hh - 0.40) / 2.60, 0.0, 1.0)
	var mass_t := clampf(size_t * 0.72 + height_t * 0.28, 0.0, 1.0)
	fp.rx = maxf(hx * 0.92 + 0.85, 1.55)
	fp.rz = maxf(hz * 0.92 + 0.85, 1.55)
	fp.contact_rx = maxf(hx * 0.96 + 0.72, 1.35)
	fp.contact_rz = maxf(hz * 0.96 + 0.72, 1.35)
	fp.tail_len = lerpf(MIN_TAIL_LEN_M, MAX_TAIL_LEN_M, mass_t)
	var along_proj := absf(fp.axis_x.dot(fp.wind_dir)) * hx + absf(fp.axis_z.dot(fp.wind_dir)) * hz
	fp.tail_start = along_proj * 0.45
	var cross_proj := absf(fp.axis_x.dot(fp.wind_perp)) * hx + absf(fp.axis_z.dot(fp.wind_perp)) * hz
	fp.tail_width = maxf(0.85, cross_proj * 0.72 + 0.55)
	fp.mound_h = clampf(lerpf(0.085, 0.255, mass_t), MIN_MOUND_H_M, MAX_MOUND_H_M)
	fp.contact_strength = lerpf(0.58, MAX_WRACK_BOOST, mass_t)
	fp.damp_strength = lerpf(0.32, MAX_DAMP_BOOST, mass_t)


func _resolve_prop_elevation(fp: PropFootprint, item: Dictionary, sample_fn: Callable) -> void:
	if sample_fn.is_valid():
		var s: Dictionary = sample_fn.call(fp.pos.x, fp.pos.y)
		fp.base_y = float(s.get("y", 1.0))
		fp.has_base_y = true
	elif item.has("ground_y") or item.has("y"):
		fp.base_y = float(item.get("ground_y", item.get("y", 1.0)))
		fp.has_base_y = true


func _extract_aabb_metrics(kit: String, info: Dictionary, scale_v: Vector3) -> Dictionary:
	if info.has("aabb") and typeof(info["aabb"]) == TYPE_DICTIONARY:
		var aabb: Dictionary = info["aabb"]
		var mn: Array = aabb.get("min", [-1.5, 0.0, -1.0])
		var mx: Array = aabb.get("max", [1.5, 1.2, 1.0])
		return {
			"lc_x": 0.5 * (float(mn[0]) + float(mx[0])) * scale_v.x,
			"lc_z": 0.5 * (float(mn[2]) + float(mx[2])) * scale_v.z,
			"hx": maxf(0.45, 0.5 * (float(mx[0]) - float(mn[0])) * scale_v.x),
			"hz": maxf(0.45, 0.5 * (float(mx[2]) - float(mn[2])) * scale_v.z),
			"hh": maxf(0.30, (float(mx[1]) - float(mn[1])) * scale_v.y),
		}
	var hx := 1.5
	var hz := 1.0
	var hh := 1.1
	if kit.begins_with("drift_rootball_") or kit.begins_with("wreck_bell_") or kit == "drift_boat_ribs":
		hx = 2.4; hz = 1.3; hh = 1.8
	elif kit.begins_with("drift_trunk_") or kit.begins_with("wreck_spar_"):
		hx = 2.4; hz = 0.75; hh = 1.2
	elif kit == "drift_piling_cluster":
		hx = 0.9; hz = 0.9; hh = 2.6
	return { "lc_x": 0.0, "lc_z": 0.0, "hx": hx * scale_v.x, "hz": hz * scale_v.z, "hh": hh * scale_v.y }


func _assign_footprint_bounds(fp: PropFootprint) -> void:
	var base_reach := maxf(fp.rx, fp.rz) * 2.25
	var tail_reach := fp.tail_start + fp.tail_len * 1.25 + fp.tail_width * 1.35
	fp.bound_r = maxf(base_reach, tail_reach)
	fp.bound_r_sq = fp.bound_r * fp.bound_r
	fp.min_x = fp.center.x - fp.bound_r
	fp.max_x = fp.center.x + fp.bound_r
	fp.min_z = fp.center.y - fp.bound_r
	fp.max_z = fp.center.y + fp.bound_r


func _rebuild_spatial_index(field: Array) -> void:
	_indexed_field = field
	_spatial_grid.clear()
	for fp_var in field:
		var fp: PropFootprint = fp_var
		var cx0 := int(floorf(fp.min_x * INV_CELL_SIZE))
		var cx1 := int(floorf(fp.max_x * INV_CELL_SIZE))
		var cz0 := int(floorf(fp.min_z * INV_CELL_SIZE))
		var cz1 := int(floorf(fp.max_z * INV_CELL_SIZE))
		for cz in range(cz0, cz1 + 1):
			for cx in range(cx0, cx1 + 1):
				var key := _cell_key(cx, cz)
				if not _spatial_grid.has(key):
					_spatial_grid[key] = []
				(_spatial_grid[key] as Array).append(fp)


func _cell_key(cx: int, cz: int) -> int:
	return ((cx + CELL_BIAS) << 16) | ((cz + CELL_BIAS) & 0xFFFF)


func _eval_single_footprint(x: float, z: float, fp: PropFootprint, base_y: float) -> Vector3:
	var rx_d := x - fp.center.x
	var rz_d := z - fp.center.y
	var dist_sq := rx_d * rx_d + rz_d * rz_d
	if dist_sq >= fp.bound_r_sq:
		return Vector3.ZERO
	var rel := Vector2(rx_d, rz_d)
	var edge_fade := 1.0 - smoothstep(fp.bound_r * 0.78, fp.bound_r, sqrt(dist_sq))
	var lx := rel.dot(fp.axis_x)
	var lz := rel.dot(fp.axis_z)
	var base_mound := exp(-((lx / fp.rx) * (lx / fp.rx) + (lz / fp.rz) * (lz / fp.rz)) * 1.15)
	var tail_mound := _eval_leeward_tail(rel, fp)
	var clx := lx / fp.contact_rx
	var clz := lz / fp.contact_rz
	var c_r2 := clx * clx + clz * clz
	var contact_core := exp(-c_r2 * 1.65)
	var weights := _resolve_grounding_weights(fp, base_y)
	var mound := minf(1.0, base_mound + tail_mound * (1.0 - 0.65 * base_mound))
	var raise_m := fp.mound_h * mound * weights.x * edge_fade
	var wrack := clampf((contact_core + 0.35 * tail_mound * (1.0 - contact_core)) * fp.contact_strength * edge_fade, 0.0, MAX_WRACK_BOOST)
	var scour := exp(-pow((sqrt(c_r2) - 0.85) / 0.65, 2.0)) * 0.75 + contact_core * 0.45
	var damp := clampf(minf(1.0, scour * 0.65 + tail_mound * 0.45) * fp.damp_strength * weights.y * edge_fade, 0.0, MAX_DAMP_BOOST)
	return Vector3(raise_m, wrack, damp)


func _eval_leeward_tail(rel: Vector2, fp: PropFootprint) -> float:
	var along := rel.dot(fp.wind_dir) - fp.tail_start
	var t := along / fp.tail_len
	if t <= -0.45 or t >= 1.20:
		return 0.0
	var across := rel.dot(fp.wind_perp)
	var lat_w := maxf(0.45, fp.tail_width * lerpf(0.95, 0.34, clampf(t, 0.0, 1.0)))
	var onset := smoothstep(-0.42, 0.10, t)
	var decay := exp(-pow(maxf(0.0, t - 0.10) / 0.68, 1.8))
	var cutoff := 1.0 - smoothstep(0.76, 1.20, t)
	return 0.74 * onset * decay * cutoff * exp(-pow(across / lat_w, 2.0))


func _resolve_grounding_weights(fp: PropFootprint, base_y: float) -> Vector2:
	var y_ref := base_y if is_finite(base_y) else (fp.base_y if fp.has_base_y else INF)
	if not is_finite(y_ref):
		return Vector2(1.0, 1.0)
	# Wind-blown sand mounds taper off smoothly when a prop sits below y = -0.35 m underwater.
	var dry_w := smoothstep(SUBMERGED_ZERO_Y, SUBMERGED_START_Y, y_ref)
	var intertidal_w := smoothstep(-1.15, -0.45, y_ref) * (1.0 - smoothstep(1.15, 2.15, y_ref))
	return Vector2(dry_w, intertidal_w)


# ===========================================================================
# 2. Full 10-Species Layered North Sea Coastal Dune Biome
# ===========================================================================

func default_biome_preset(island_id: String) -> Dictionary:
	match island_id:
		"spit_shoal":
			return _preset_spit_shoal()
		"wrack_cove":
			return _preset_wrack_cove()
		"shoal_atoll":
			return _preset_shoal_atoll()
		_:
			return _preset_generic(island_id)


func build_dune_ecosystem(root: Node3D, veg_root: Node3D, mesh_dir: String, half: float,
		config: Dictionary, sample_fn: Callable, prop_field: Array,
		landing_local: Vector3) -> Dictionary:
	assert(root != null and veg_root != null, "ShoalDuneEcology requires valid root and veg_root nodes.")
	assert(sample_fn.is_valid(), "ShoalDuneEcology requires a valid terrain sample_fn Callable.")
	assert(half > EDGE_MARGIN_M, "Island half-extent %.1f m too small for dune ecology." % half)
	var resolved := _resolve_biome_config(config)
	if not mesh_dir.is_empty():
		DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(mesh_dir))
	var zones := _build_clear_zones(landing_local, resolved)
	var ctx := {
		"root": root, "veg_root": veg_root, "mesh_dir": mesh_dir, "half": half,
		"wind_dir": _normalize_wind(resolved.get("wind_dir", DEFAULT_WIND_DIR)),
		"sample_fn": sample_fn, "zones": zones,
		"habitat": _scan_habitat_samples(half, sample_fn, zones),
		"foliage_mat": _create_foliage_material(),
		"debris_mat": load(DEBRIS_MATERIAL_PATH) if ResourceLoader.exists(DEBRIS_MATERIAL_PATH) else null,
		"density_scale": maxf(0.0, float(resolved.get("density_scale", 1.0))),
	}
	return _run_biome_passes(ctx, resolved, prop_field)


func _run_biome_passes(ctx: Dictionary, resolved: Dictionary, prop_field: Array) -> Dictionary:
	var total_tufts := 0
	var total_draws := 0
	for raw_spec in resolved.get("species", []):
		var spec := _merge_species_defaults(raw_spec as Dictionary)
		var res := _populate_living_species(ctx, spec)
		total_tufts += int(res.count)
		total_draws += int(res.draws)
	var kelp_mats := 0
	var kelp_spec: Dictionary = resolved.get("kelp_spec", {})
	if not kelp_spec.is_empty() and int(kelp_spec.get("count", 0)) > 0:
		var kres := _populate_kelp_mats(ctx, kelp_spec, prop_field)
		kelp_mats = int(kres.count)
		total_draws += int(kres.draws)
	var pines := 0
	var pine_specs: Array = resolved.get("pine_specs", [])
	if not pine_specs.is_empty():
		var col_root: Node3D = resolved.get("col_root", null)
		pines = build_dune_pines(ctx.root, ctx.veg_root, col_root, pine_specs, ctx.sample_fn)
		total_draws += pines * 2
	return { "tufts": total_tufts, "pines": pines, "kelp_mats": kelp_mats, "draws": total_draws }


# Pack MultiMesh.buffer directly (16-float stride) because set_instance_transform() is a no-op under --headless.
func pack_multimesh_colored(mesh: ArrayMesh, xforms: Array, colors: Array) -> MultiMesh:
	assert(mesh != null, "pack_multimesh_colored requires a valid ArrayMesh.")
	assert(xforms.size() == colors.size(),
		"Transform count (%d) must match color count (%d)." % [xforms.size(), colors.size()])
	var count := xforms.size()
	var buf := PackedFloat32Array()
	buf.resize(count * 16)
	var mesh_aabb := mesh.get_aabb()
	var bounds := AABB()
	for i in range(count):
		var xf: Transform3D = xforms[i]
		var c: Color = colors[i]
		_write_multimesh_slot(buf, i * 16, xf, c)
		var inst_aabb := xf * mesh_aabb
		bounds = inst_aabb if i == 0 else bounds.merge(inst_aabb)
	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.use_colors = true
	mm.mesh = mesh
	mm.instance_count = count
	if count > 0:
		mm.buffer = buf
		mm.custom_aabb = bounds
	return mm


func _write_multimesh_slot(buf: PackedFloat32Array, base: int, xf: Transform3D, c: Color) -> void:
	buf[base] = xf.basis.x.x
	buf[base + 1] = xf.basis.y.x
	buf[base + 2] = xf.basis.z.x
	buf[base + 3] = xf.origin.x
	buf[base + 4] = xf.basis.x.y
	buf[base + 5] = xf.basis.y.y
	buf[base + 6] = xf.basis.z.y
	buf[base + 7] = xf.origin.y
	buf[base + 8] = xf.basis.x.z
	buf[base + 9] = xf.basis.y.z
	buf[base + 10] = xf.basis.z.z
	buf[base + 11] = xf.origin.z
	buf[base + 12] = c.r
	buf[base + 13] = c.g
	buf[base + 14] = c.b
	buf[base + 15] = c.a


func _resolve_biome_config(config: Dictionary) -> Dictionary:
	if config.has("species"):
		return config
	var base := default_biome_preset(String(config.get("island_id", "default")))
	for k in config:
		base[k] = config[k]
	return base


func _species_catalog() -> Dictionary:
	return {
		"marram": _catalog_row("Marram", SPECIES_DIR + "marram.res", "marram", 165.0, 14.0, 1.90, 18.5, 0.28, 0.44, 0.68, 0.88, 1.52, 4.6, 12, "wind_soft", 0.0, 0.04),
		"bank_straw": _catalog_row("BankStraw", SPECIES_DIR + "bank_straw.res", "straw", 90.0, 10.0, 1.75, 18.0, 0.22, 0.48, 0.56, 0.80, 1.42, 3.8, 10, "bank_lip", GRASS_LOCAL_LEAN_ANGLE, 0.03),
		"swept_fescue": _catalog_row("SweptFescue", SPECIES_DIR + "swept_fescue.res", "fescue_wind", 120.0, 12.0, 2.05, 18.5, 0.32, 0.46, 0.68, 0.88, 1.44, 4.2, 11, "wind", GRASS_LOCAL_LEAN_ANGLE, 0.035),
		"open_fescue": _catalog_row("OpenFescue", SPECIES_DIR + "open_fescue.res", "fescue_open", 115.0, 12.0, 2.20, 18.5, 0.30, 0.54, 0.66, 0.85, 1.38, 4.0, 10, "random", 0.0, 0.035),
		"red_fescue": _catalog_row("RedFescue", SPECIES_DIR + "red_fescue.res", "meadow", 115.0, 12.0, 2.65, 18.5, 0.44, 0.38, 0.72, 0.90, 1.42, 4.4, 12, "random", 0.0, 0.035),
		"sea_thrift": _catalog_row("SeaThrift", SPECIES_DIR + "sea_thrift.res", "sea_thrift", 85.0, 10.0, 2.05, 18.5, 0.28, 0.62, 0.64, 0.82, 1.36, 2.8, 8, "random", 0.0, 0.03),
		"dune_lyme_reed": _catalog_row("DuneLymeReed", FLORA_DIR + "dune_lyme_reed.res", "lyme_reed", 165.0, 14.0, 2.35, 18.5, 0.36, 0.42, 0.70, 0.78, 1.22, 4.2, 10, "wind_soft", 0.0, 0.05),
		"beach_sandwort_mat": _catalog_row("BeachSandwort", FLORA_DIR + "beach_sandwort_mat.res", "pioneer", 85.0, 10.0, 1.35, 3.65, 0.0, 0.38, 0.74, 0.78, 1.26, 3.4, 9, "random", 0.0, 0.025),
		"coastal_gorse_shrub": _catalog_row("CoastalGorse", FLORA_DIR + "coastal_gorse_shrub.res", "gorse", 175.0, 16.0, 2.60, 18.0, 0.40, 0.36, 0.72, 0.82, 1.24, 4.8, 4, "wind", 0.0, 0.07),
	}


func _catalog_row(label: String, path: String, profile: String, vis_end: float, vis_margin: float,
		min_y: float, max_y: float, min_dune_g: float, max_rock_r: float, min_ny: float,
		min_sc: float, max_sc: float, clump_r: float, per_clump: int,
		orient_mode: String, lean_angle: float, embed: float) -> Dictionary:
	return {
		"name": label, "mesh_path": path, "color_profile": profile,
		"vis_end": vis_end, "vis_margin": vis_margin,
		"min_y": min_y, "max_y": max_y, "min_dune_g": min_dune_g,
		"max_rock_r": max_rock_r, "min_normal_y": min_ny,
		"min_scale": min_sc, "max_scale": max_sc,
		"clump_radius": clump_r, "tufts_per_clump": per_clump,
		"orient_mode": orient_mode, "local_lean_angle": lean_angle, "embed": embed,
		"slope_align": 0.78 if profile == "pioneer" else 0.38,
		"max_exposure": 0.64 if profile == "gorse" else 1.0,
		"min_spacing": 2.2 if profile == "gorse" else 0.0,
		"extra_clear": SHRUB_EXTRA_CLEAR_M if profile == "gorse" else 0.0,
	}


func _make_species_spec(species_id: String, count: int, seed_val: int, overrides: Dictionary = {}) -> Dictionary:
	var catalog := _species_catalog()
	assert(catalog.has(species_id), "Unknown dune species id: " + species_id)
	var row: Dictionary = (catalog[species_id] as Dictionary).duplicate()
	row["id"] = species_id
	row["count"] = count
	row["seed"] = seed_val
	for k in overrides:
		row[k] = overrides[k]
	return row


func _merge_species_defaults(raw: Dictionary) -> Dictionary:
	var sid := String(raw.get("id", ""))
	var catalog := _species_catalog()
	if catalog.has(sid):
		var out: Dictionary = (catalog[sid] as Dictionary).duplicate()
		for k in raw:
			out[k] = raw[k]
		return out
	return raw


func _preset_spit_shoal() -> Dictionary:
	# Sparse pioneer tidal sandbar: ~2,320 living tufts (0 shrubs, 0 pines) + 240 dried kelp mats.
	return {
		"island_id": "spit_shoal",
		"wind_dir": Vector2(0.92, -0.38).normalized(),
		"landing_clear_radius": 8.5,
		"clear_zones": [],
		"species": [
			_make_species_spec("marram", 760, 10201, { "min_y": 1.85, "max_y": 5.5, "min_dune_g": 0.26 }),
			_make_species_spec("dune_lyme_reed", 340, 10202, { "min_y": 2.05, "max_y": 5.5, "min_dune_g": 0.30 }),
			_make_species_spec("swept_fescue", 380, 10203, { "min_y": 1.95, "max_y": 5.5, "min_dune_g": 0.28 }),
			_make_species_spec("bank_straw", 290, 10204, { "min_y": 1.75, "max_y": 5.2, "min_dune_g": 0.20 }),
			_make_species_spec("beach_sandwort_mat", 340, 10205, { "min_y": 1.32, "max_y": 3.2, "min_dune_g": 0.0 }),
			_make_species_spec("sea_thrift", 210, 10206, { "min_y": 2.00, "max_y": 5.5, "min_dune_g": 0.28 }),
		],
		"kelp_spec": _make_kelp_spec(240, 10210, 0.42),
		"pine_specs": [],
	}


func _preset_wrack_cove() -> Dictionary:
	# Sweeping coastal dune cove: ~4,750 living tufts (all 9 species incl. gorse) + 380 dried kelp mats.
	return {
		"island_id": "wrack_cove",
		"wind_dir": Vector2(-0.530, 0.848).normalized(),
		"landing_clear_radius": 9.0,
		"clear_zones": [],
		"species": [
			_make_species_spec("marram", 1180, 22201, { "min_y": 1.95, "max_y": 10.5 }),
			_make_species_spec("dune_lyme_reed", 560, 22202, { "min_y": 2.40, "max_y": 10.5 }),
			_make_species_spec("swept_fescue", 720, 22203, { "min_y": 2.15, "max_y": 10.5 }),
			_make_species_spec("open_fescue", 560, 22204, { "min_y": 2.25, "max_y": 10.5 }),
			_make_species_spec("red_fescue", 480, 22205, { "min_y": 2.80, "max_y": 10.5 }),
			_make_species_spec("bank_straw", 420, 22206, { "min_y": 1.80, "max_y": 9.8 }),
			_make_species_spec("sea_thrift", 340, 22207, { "min_y": 2.15, "max_y": 10.5 }),
			_make_species_spec("beach_sandwort_mat", 390, 22208, { "min_y": 1.35, "max_y": 3.6 }),
			_make_species_spec("coastal_gorse_shrub", 100, 22209, { "min_y": 2.75, "max_y": 9.8 }),
		],
		"kelp_spec": _make_kelp_spec(380, 22210, 0.45),
		"pine_specs": [],
	}


func _preset_shoal_atoll() -> Dictionary:
	# Grand crescent lagoon + +17 m headland crown: ~5,750 living tufts (all 9 species) + 460 kelp mats.
	return {
		"island_id": "shoal_atoll",
		"wind_dir": Vector2(0.86, 0.51).normalized(),
		"landing_clear_radius": 10.0,
		"clear_zones": [],
		"species": [
			_make_species_spec("marram", 1350, 32201, { "min_y": 2.00, "max_y": 19.0 }),
			_make_species_spec("dune_lyme_reed", 640, 32202, { "min_y": 2.45, "max_y": 19.0 }),
			_make_species_spec("swept_fescue", 840, 32203, { "min_y": 2.20, "max_y": 19.0 }),
			_make_species_spec("open_fescue", 680, 32204, { "min_y": 2.30, "max_y": 19.0 }),
			_make_species_spec("red_fescue", 740, 32205, { "min_y": 2.85, "max_y": 19.0 }),
			_make_species_spec("bank_straw", 460, 32206, { "min_y": 1.85, "max_y": 18.2 }),
			_make_species_spec("sea_thrift", 450, 32207, { "min_y": 2.15, "max_y": 19.0 }),
			_make_species_spec("beach_sandwort_mat", 450, 32208, { "min_y": 1.35, "max_y": 3.8 }),
			_make_species_spec("coastal_gorse_shrub", 140, 32209, { "min_y": 2.80, "max_y": 18.0 }),
		],
		"kelp_spec": _make_kelp_spec(460, 32210, 0.46),
		"pine_specs": [],
	}


func _preset_generic(island_id: String) -> Dictionary:
	return {
		"island_id": island_id,
		"wind_dir": DEFAULT_WIND_DIR.normalized(),
		"landing_clear_radius": DEFAULT_LANDING_CLEAR_M,
		"clear_zones": [],
		"species": [
			_make_species_spec("marram", 820, 42201),
			_make_species_spec("dune_lyme_reed", 380, 42202),
			_make_species_spec("swept_fescue", 460, 42203),
			_make_species_spec("open_fescue", 360, 42204),
			_make_species_spec("red_fescue", 360, 42205),
			_make_species_spec("bank_straw", 280, 42206),
			_make_species_spec("sea_thrift", 240, 42207),
			_make_species_spec("beach_sandwort_mat", 260, 42208),
			_make_species_spec("coastal_gorse_shrub", 75, 42209),
		],
		"kelp_spec": _make_kelp_spec(280, 42210, 0.45),
		"pine_specs": [],
	}


func _make_kelp_spec(count: int, seed_val: int, prop_ratio: float) -> Dictionary:
	return {
		"name": "DriedKelpMat",
		"mesh_path": FLORA_DIR + "dried_kelp_mat.res",
		"count": count,
		"seed": seed_val,
		"prop_ratio": prop_ratio,
		"min_y": 0.40,
		"max_y": 2.45,
		"min_wrack_a": 0.28,
		"max_rock_r": 0.50,
		"min_normal_y": 0.72,
		"min_scale": 0.78,
		"max_scale": 1.36,
		"vis_end": 95.0,
		"vis_margin": 10.0,
		"embed": 0.018,
	}


func _create_foliage_material() -> ShaderMaterial:
	var mat := ShaderMaterial.new()
	mat.shader = load(FOLIAGE_SHADER_PATH)
	mat.set_shader_parameter("blade_detail", load(BLADE_DETAIL_PATH))
	return mat


func _build_clear_zones(landing_local: Vector3, config: Dictionary) -> Array:
	var zones: Array = []
	var land_r := maxf(MIN_LANDING_CLEAR_M, float(config.get("landing_clear_radius", DEFAULT_LANDING_CLEAR_M)))
	zones.append({ "kind": 0, "cx": landing_local.x, "cz": landing_local.z, "r": land_r })
	for raw in config.get("clear_zones", []):
		_append_clear_zone(zones, raw)
	return zones


func _append_clear_zone(out: Array, raw: Variant) -> void:
	if typeof(raw) != TYPE_DICTIONARY:
		return
	var z: Dictionary = raw
	var r := maxf(1.0, float(z.get("radius", z.get("half_width", 5.5))))
	if z.has("polyline") or z.has("points"):
		var pts: Array = z.get("polyline", z.get("points", []))
		for i in range(pts.size() - 1):
			_append_clear_segment(out, _vec2_from(pts[i]), _vec2_from(pts[i + 1]), r)
	elif z.has("from") and z.has("to"):
		_append_clear_segment(out, _vec2_from(z["from"]), _vec2_from(z["to"]), r)
	elif z.has("pos") or z.has("center"):
		var c := _vec2_from(z.get("pos", z.get("center")))
		out.append({ "kind": 0, "cx": c.x, "cz": c.y, "r": r })


func _append_clear_segment(out: Array, a: Vector2, b: Vector2, r: float) -> void:
	var dx := b.x - a.x
	var dz := b.y - a.y
	var len2 := dx * dx + dz * dz
	if len2 < 1e-4:
		out.append({ "kind": 0, "cx": a.x, "cz": a.y, "r": r })
		return
	out.append({ "kind": 1, "ax": a.x, "az": a.y, "dx": dx, "dz": dz, "inv_len2": 1.0 / len2, "r": r })


func _is_cleared(x: float, z: float, zones: Array, extra_pad: float) -> bool:
	for z_var in zones:
		var zc: Dictionary = z_var
		var rad := float(zc.r) + extra_pad
		if int(zc.kind) == 0:
			var dx := x - float(zc.cx)
			var dz := z - float(zc.cz)
			if dx * dx + dz * dz < rad * rad:
				return true
		else:
			var t := clampf(((x - float(zc.ax)) * float(zc.dx) + (z - float(zc.az)) * float(zc.dz)) * float(zc.inv_len2), 0.0, 1.0)
			var dx := x - (float(zc.ax) + float(zc.dx) * t)
			var dz := z - (float(zc.az) + float(zc.dz) * t)
			if dx * dx + dz * dz < rad * rad:
				return true
	return false


func _scan_habitat_samples(half: float, sample_fn: Callable, zones: Array) -> Array:
	var step := HABITAT_SCAN_SMALL_M if half <= 220.0 else HABITAT_SCAN_LARGE_M
	var lo := -half + EDGE_MARGIN_M
	var hi := half - EDGE_MARGIN_M
	var out: Array = []
	var z := lo
	while z <= hi:
		var x := lo
		while x <= hi:
			if not _is_cleared(x, z, zones, 0.0):
				var s: Dictionary = sample_fn.call(x, z)
				var y := float(s.y)
				if y >= 0.25:
					out.append({ "x": x, "z": z, "y": y, "col": s.color, "step": step })
			x += step
		z += step
	return out


func _populate_living_species(ctx: Dictionary, spec: Dictionary) -> Dictionary:
	var target_count := int(round(float(spec.get("count", 0)) * float(ctx.density_scale)))
	if target_count <= 0:
		return { "count": 0, "draws": 0 }
	var mesh := _load_mesh_optional(String(spec.get("mesh_path", "")))
	if mesh == null:
		return { "count": 0, "draws": 0 }
	var rng := RandomNumberGenerator.new()
	rng.seed = int(spec.get("seed", 77))
	var clumps := _seed_species_clumps(spec, target_count, ctx.habitat, ctx.wind_dir, ctx.sample_fn, rng)
	if clumps.is_empty():
		return { "count": 0, "draws": 0 }
	var quad_xforms: Array = [[], [], [], []]
	var quad_colors: Array = [[], [], [], []]
	var placed := _scatter_species_tufts(spec, clumps, ctx, rng, target_count, quad_xforms, quad_colors)
	var draws := _emit_quadrant_multimeshes(
		ctx, String(spec.get("name", "Grass")), "veg", mesh, ctx.foliage_mat,
		quad_xforms, quad_colors, float(spec.get("vis_end", 120.0)), float(spec.get("vis_margin", 12.0)), true
	)
	return { "count": placed, "draws": draws }


func _scatter_species_tufts(spec: Dictionary, clumps: Array, ctx: Dictionary, rng: RandomNumberGenerator,
		target_count: int, quad_xforms: Array, quad_colors: Array) -> int:
	var placed := 0
	var placed_pts: Array[Vector2] = []
	var max_attempts := target_count * (28 if float(spec.get("min_spacing", 0.0)) > 0.0 else 18)
	for _a in range(max_attempts):
		if placed >= target_count:
			break
		var clump: Dictionary = clumps[rng.randi() % clumps.size()]
		var inst := _try_place_living_tuft(spec, clump, ctx, rng, placed_pts)
		if inst.is_empty():
			continue
		var q_idx := int(inst.q_idx)
		quad_xforms[q_idx].append(inst.xform)
		quad_colors[q_idx].append(inst.color)
		placed += 1
	return placed


func _seed_species_clumps(spec: Dictionary, target_count: int, habitat: Array, wind_dir: Vector2,
		sample_fn: Callable, rng: RandomNumberGenerator) -> Array:
	var eligible := _filter_habitat_cells(spec, habitat)
	if eligible.is_empty():
		return []
	var per_clump := maxi(2, int(spec.get("tufts_per_clump", 10)))
	var clump_target := mini(eligible.size(), maxi(10, target_count / per_clump))
	var base_r := float(spec.get("clump_radius", 4.0))
	var max_exp := float(spec.get("max_exposure", 1.0))
	var seed_off := int(spec.get("seed", 77))
	var tries := clump_target * (16 if max_exp < 0.99 else 6)
	var clumps: Array = []
	for _i in range(tries):
		if clumps.size() >= clump_target:
			break
		var cell: Dictionary = eligible[rng.randi() % eligible.size()]
		var jitter := float(cell.step) * 0.5
		var cx := float(cell.x) + rng.randf_range(-jitter, jitter)
		var cz := float(cell.z) + rng.randf_range(-jitter, jitter)
		if _patch_noise(cx * 0.042, cz * 0.042, seed_off) < rng.randf() * 0.42:
			continue
		if max_exp < 0.99 and _compute_wind_exposure(cx, cz, float(cell.y), _sample_normal(cx, cz, sample_fn), wind_dir, sample_fn) > max_exp:
			continue
		clumps.append({ "pos": Vector2(cx, cz), "radius": base_r * rng.randf_range(0.65, 1.35) })
	return clumps


func _filter_habitat_cells(spec: Dictionary, habitat: Array) -> Array:
	var min_y := float(spec.get("min_y", 2.0))
	var max_y := float(spec.get("max_y", 18.5))
	var min_g := float(spec.get("min_dune_g", 0.30))
	var max_r := float(spec.get("max_rock_r", 0.48))
	var out: Array = []
	for cell_var in habitat:
		var cell: Dictionary = cell_var
		var y := float(cell.y)
		var col: Color = cell.col
		if y >= min_y and y <= max_y and col.r <= max_r and col.g >= min_g:
			out.append(cell)
	return out


func _try_place_living_tuft(spec: Dictionary, clump: Dictionary, ctx: Dictionary,
		rng: RandomNumberGenerator, placed_pts: Array[Vector2]) -> Dictionary:
	var is_core := rng.randf() < 0.65
	var pos2 := _sample_clump_offset(clump, ctx.wind_dir, is_core, rng)
	if absf(pos2.x) > float(ctx.half) - EDGE_MARGIN_M or absf(pos2.y) > float(ctx.half) - EDGE_MARGIN_M:
		return {}
	if _is_cleared(pos2.x, pos2.y, ctx.zones, float(spec.get("extra_clear", 0.0))):
		return {}
	var min_sp := float(spec.get("min_spacing", 0.0))
	if min_sp > 0.0 and not _is_spaced_from(pos2, placed_pts, min_sp * min_sp):
		return {}
	var s: Dictionary = ctx.sample_fn.call(pos2.x, pos2.y)
	var y := float(s.y)
	if not _passes_surface_constraints(spec, y, s.color):
		return {}
	var n := _sample_normal(pos2.x, pos2.y, ctx.sample_fn)
	if n.y < float(spec.get("min_normal_y", 0.68)):
		return {}
	var exposure := _compute_wind_exposure(pos2.x, pos2.y, y, n, ctx.wind_dir, ctx.sample_fn)
	if exposure > float(spec.get("max_exposure", 1.0)):
		return {}
	if min_sp > 0.0:
		placed_pts.append(pos2)
	var xf := _build_living_transform(spec, Vector3(pos2.x, y, pos2.y), n, ctx.wind_dir, is_core, rng)
	var col := _grade_tuft_color(String(spec.get("color_profile", "marram")), pos2.x, pos2.y, y, n, exposure, rng)
	return { "q_idx": _quadrant_index(pos2.x, pos2.y), "xform": xf, "color": col }


func _sample_clump_offset(clump: Dictionary, wind_dir: Vector2, is_core: bool,
		rng: RandomNumberGenerator) -> Vector2:
	var origin: Vector2 = clump.pos
	var cr := float(clump.radius)
	if is_core:
		var rad := cr * 0.58 * pow(rng.randf(), 0.72)
		var ang := rng.randf_range(0.0, TAU)
		return origin + Vector2(cos(ang), sin(ang)) * rad
	# Trailing downwind satellite runner gives clumps sweeping coastal dune tails.
	var wperp := Vector2(-wind_dir.y, wind_dir.x)
	return origin + wind_dir * rng.randf_range(-0.25, 1.35) * cr + wperp * rng.randf_range(-0.68, 0.68) * cr


func _passes_surface_constraints(spec: Dictionary, y: float, col: Color) -> bool:
	if y < float(spec.get("min_y", 2.0)) - 0.16 or y > float(spec.get("max_y", 18.5)):
		return false
	if col.r > float(spec.get("max_rock_r", 0.48)):
		return false
	return col.g >= float(spec.get("min_dune_g", 0.30)) * 0.80


func _build_living_transform(spec: Dictionary, pos: Vector3, normal: Vector3, wind_dir: Vector2,
		is_core: bool, rng: RandomNumberGenerator) -> Transform3D:
	var align := float(spec.get("slope_align", 0.38))
	var up := Vector3.UP.lerp(normal, align).normalized()
	var yaw := _pick_living_yaw(spec, normal, wind_dir, rng)
	var sc := rng.randf_range(float(spec.get("min_scale", 0.85)), float(spec.get("max_scale", 1.45)))
	sc *= rng.randf_range(0.96, 1.14) if is_core else rng.randf_range(0.74, 0.96)
	var b := _align_to_normal(up) * Basis(Vector3.UP, yaw)
	var y_stretch := rng.randf_range(0.92, 1.22) if align < 0.6 else rng.randf_range(0.88, 1.08)
	b = b.scaled(Vector3(sc, sc * y_stretch, sc))
	return Transform3D(b, Vector3(pos.x, pos.y - float(spec.get("embed", 0.04)), pos.z))


func _pick_living_yaw(spec: Dictionary, normal: Vector3, wind_dir: Vector2,
		rng: RandomNumberGenerator) -> float:
	var mode := String(spec.get("orient_mode", "random"))
	var lean := float(spec.get("local_lean_angle", 0.0))
	if mode == "wind":
		return _yaw_for_lean(wind_dir, lean) + rng.randf_range(-0.40, 0.40)
	if mode == "wind_soft":
		if rng.randf() < 0.45:
			return _yaw_for_lean(wind_dir, lean) + rng.randf_range(-0.85, 0.85)
		return rng.randf_range(0.0, TAU)
	if mode == "bank_lip":
		var slope_xz := Vector2(normal.x, normal.z)
		var dir := (slope_xz * 2.2 + wind_dir * 0.65)
		if dir.length_squared() > 1e-4:
			return _yaw_for_lean(dir.normalized(), lean) + rng.randf_range(-0.55, 0.55)
	return rng.randf_range(0.0, TAU)


func _populate_kelp_mats(ctx: Dictionary, kelp_spec: Dictionary, prop_field: Array) -> Dictionary:
	var target := int(round(float(kelp_spec.get("count", 0)) * float(ctx.density_scale)))
	if target <= 0:
		return { "count": 0, "draws": 0 }
	var mesh := _load_mesh_optional(String(kelp_spec.get("mesh_path", FLORA_DIR + "dried_kelp_mat.res")))
	if mesh == null:
		return { "count": 0, "draws": 0 }
	var rng := RandomNumberGenerator.new()
	rng.seed = int(kelp_spec.get("seed", 991))
	var quad_xforms: Array = [[], [], [], []]
	var quad_colors: Array = [[], [], [], []]
	var prop_target := int(round(float(target) * float(kelp_spec.get("prop_ratio", 0.45)))) if not prop_field.is_empty() else 0
	var placed := _scatter_prop_kelp(kelp_spec, prop_field, ctx, rng, quad_xforms, quad_colors, prop_target)
	placed += _scatter_strandline_kelp(kelp_spec, ctx, rng, quad_xforms, quad_colors, target - placed)
	var draws := _emit_quadrant_multimeshes(
		ctx, String(kelp_spec.get("name", "DriedKelpMat")), "kelp", mesh, ctx.debris_mat,
		quad_xforms, quad_colors, float(kelp_spec.get("vis_end", 95.0)), float(kelp_spec.get("vis_margin", 10.0)), false
	)
	return { "count": placed, "draws": draws }


func _scatter_prop_kelp(spec: Dictionary, prop_field: Array, ctx: Dictionary, rng: RandomNumberGenerator,
		quad_xforms: Array, quad_colors: Array, target: int) -> int:
	if target <= 0 or prop_field.is_empty():
		return 0
	var beach_props := _filter_beach_props(prop_field)
	if beach_props.is_empty():
		return 0
	var placed := 0
	for _a in range(target * 14):
		if placed >= target:
			break
		var fp: PropFootprint = beach_props[rng.randi() % beach_props.size()]
		var ang := rng.randf_range(0.0, TAU)
		var ring_r := fp.foot_r * rng.randf_range(0.82, 1.58)
		var p2 := fp.center + Vector2(cos(ang), sin(ang)) * ring_r + fp.wind_dir * rng.randf_range(0.0, fp.tail_len * 0.55)
		if _try_emit_kelp(p2.x, p2.y, 0.15, 2.95, spec, ctx, rng, quad_xforms, quad_colors):
			placed += 1
	return placed


func _filter_beach_props(prop_field: Array) -> Array:
	var out: Array = []
	for fp_var in prop_field:
		var fp: PropFootprint = fp_var
		if not fp.has_base_y or (fp.base_y >= -0.25 and fp.base_y <= 3.20):
			out.append(fp)
	return out


func _scatter_strandline_kelp(spec: Dictionary, ctx: Dictionary, rng: RandomNumberGenerator,
		quad_xforms: Array, quad_colors: Array, target: int) -> int:
	if target <= 0:
		return 0
	var seeds := _filter_wrack_cells(spec, ctx.habitat)
	if seeds.is_empty():
		return 0
	var min_y := float(spec.get("min_y", 0.40))
	var max_y := float(spec.get("max_y", 2.45))
	var placed := 0
	for _a in range(target * 16):
		if placed >= target:
			break
		var cell: Dictionary = seeds[rng.randi() % seeds.size()]
		var rad := rng.randf_range(0.0, 3.8) * sqrt(rng.randf())
		var ang := rng.randf_range(0.0, TAU)
		if _try_emit_kelp(float(cell.x) + cos(ang) * rad, float(cell.z) + sin(ang) * rad, min_y, max_y, spec, ctx, rng, quad_xforms, quad_colors):
			placed += 1
	return placed


func _try_emit_kelp(x: float, z: float, min_y: float, max_y: float, spec: Dictionary,
		ctx: Dictionary, rng: RandomNumberGenerator, quad_xforms: Array, quad_colors: Array) -> bool:
	if _is_cleared(x, z, ctx.zones, 0.0):
		return false
	var s: Dictionary = ctx.sample_fn.call(x, z)
	var y := float(s.y)
	if y < min_y or y > max_y or float(s.color.r) > float(spec.get("max_rock_r", 0.50)):
		return false
	var n := _sample_normal(x, z, ctx.sample_fn)
	if n.y < float(spec.get("min_normal_y", 0.72)):
		return false
	_emit_kelp_instance(x, z, y, n, spec, rng, quad_xforms, quad_colors)
	return true


func _filter_wrack_cells(spec: Dictionary, habitat: Array) -> Array:
	var min_y := float(spec.get("min_y", 0.40))
	var max_y := float(spec.get("max_y", 2.45))
	var min_a := float(spec.get("min_wrack_a", 0.28))
	var max_r := float(spec.get("max_rock_r", 0.50))
	var strong: Array = []
	var fallback: Array = []
	for cell_var in habitat:
		var cell: Dictionary = cell_var
		var y := float(cell.y)
		var col: Color = cell.col
		if y < min_y or y > max_y or col.r > max_r:
			continue
		fallback.append(cell)
		if col.a >= min_a:
			strong.append(cell)
	return strong if strong.size() >= 8 else fallback


func _emit_kelp_instance(x: float, z: float, y: float, normal: Vector3, spec: Dictionary,
		rng: RandomNumberGenerator, quad_xforms: Array, quad_colors: Array) -> void:
	var contour := Vector2(-normal.z, normal.x)
	var yaw := _yaw_for_lean(contour.normalized(), 0.0) + rng.randf_range(-0.55, 0.55) if contour.length_squared() > 1e-4 else rng.randf_range(0.0, TAU)
	var sc := rng.randf_range(float(spec.get("min_scale", 0.80)), float(spec.get("max_scale", 1.48)))
	var up := Vector3.UP.lerp(normal, 0.88).normalized()
	var b := (_align_to_normal(up) * Basis(Vector3.UP, yaw)).scaled(Vector3(sc, sc * rng.randf_range(0.85, 1.15), sc))
	var q_idx := _quadrant_index(x, z)
	quad_xforms[q_idx].append(Transform3D(b, Vector3(x, y - float(spec.get("embed", 0.018)), z)))
	quad_colors[q_idx].append(_grade_tuft_color("kelp", x, z, y, normal, 0.5, rng))


func _emit_quadrant_multimeshes(ctx: Dictionary, label: String, prefix: String, mesh: ArrayMesh,
		mat: Material, quad_xforms: Array, quad_colors: Array,
		vis_end: float, vis_margin: float, wind_sway: bool) -> int:
	var draws := 0
	var mesh_dir: String = ctx.mesh_dir
	for q_idx in range(4):
		var arr: Array = quad_xforms[q_idx]
		if arr.is_empty():
			continue
		var mm := pack_multimesh_colored(mesh, arr, quad_colors[q_idx])
		var vname := "%s_%s" % [QUADRANT_NAMES[q_idx], label]
		var res_mm := mm
		if not mesh_dir.is_empty():
			var vm_path := mesh_dir.path_join("%s_%s.res" % [prefix, vname.to_lower()])
			_save_res(mm, vm_path)
			res_mm = ResourceLoader.load(vm_path, "", ResourceLoader.CACHE_MODE_REPLACE)
		var mmi := _make_veg_mmi(vname, res_mm, mat, vis_end, vis_margin, wind_sway)
		_add_owned(ctx.root, ctx.veg_root, mmi)
		draws += 1
	return draws


func _make_veg_mmi(vname: String, mm: MultiMesh, mat: Material,
		vis_end: float, vis_margin: float, wind_sway: bool) -> MultiMeshInstance3D:
	var mmi := MultiMeshInstance3D.new()
	mmi.name = vname
	mmi.multimesh = mm
	if mat != null:
		mmi.material_override = mat
	mmi.extra_cull_margin = VEG_CULL_MARGIN_M
	mmi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	mmi.visibility_range_end = vis_end
	mmi.visibility_range_end_margin = vis_margin
	if wind_sway:
		mmi.add_to_group("shoal_wind_grass", true)
	return mmi


func _compute_wind_exposure(x: float, z: float, y: float, normal: Vector3,
		wind_dir: Vector2, sample_fn: Callable) -> float:
	var n_xz := Vector2(normal.x, normal.z)
	var windward_face := clampf(0.5 + n_xz.dot(-wind_dir) * 1.45, 0.0, 1.0)
	var up_y := float(sample_fn.call(x - wind_dir.x * 6.0, z - wind_dir.y * 6.0).y)
	var ridge_exp := clampf(0.5 + (y - up_y) * 0.32, 0.0, 1.0)
	return clampf(windward_face * 0.52 + ridge_exp * 0.48, 0.0, 1.0)


func _grade_tuft_color(profile: String, x: float, z: float, y: float, normal: Vector3,
		exposure: float, rng: RandomNumberGenerator) -> Color:
	var patch := _patch_noise(x * 0.085, z * 0.085, 733)
	var micro_p := _patch_noise(x * 0.28, z * 0.28, 1451)
	var slope_bleach := smoothstep(0.08, 0.34, 1.0 - normal.y)
	var base := _base_profile_color(profile, y, exposure, slope_bleach, patch, micro_p)
	var jitter := rng.randf_range(0.90, 1.10)
	return Color(
		clampf(base.r * jitter, 0.55, 1.18),
		clampf(base.g * jitter, 0.55, 1.18),
		clampf(base.b * jitter, 0.55, 1.18),
		1.0
	)


func _base_profile_color(profile: String, y: float, exposure: float, slope_bleach: float,
		patch: float, micro_p: float) -> Color:
	var bleach := clampf(exposure * 0.68 + slope_bleach * 0.20 + (patch - 0.5) * 0.24, 0.0, 1.0)
	match profile:
		"sea_thrift":
			return Color(TINT_THRIFT_BLOOM.r + (patch - 0.5) * 0.07, TINT_THRIFT_BLOOM.g + (micro_p - 0.5) * 0.06, TINT_THRIFT_BLOOM.b + (0.5 - exposure) * 0.06, 1.0)
		"straw":
			return TINT_WINDWARD_SILVER.lerp(TINT_WINDWARD_OCHRE, clampf(0.45 + 0.45 * patch + 0.15 * exposure, 0.0, 1.0))
		"pioneer":
			return TINT_PIONEER_OAT.lerp(TINT_SHELTER_SAGE, (1.0 - exposure) * 0.32 + micro_p * 0.16)
		"lyme_reed":
			return TINT_LYME_GLAUCOUS.lerp(TINT_WINDWARD_SILVER, bleach * 0.58)
		"gorse":
			return TINT_SHELTER_MOSS.lerp(TINT_GORSE_OLIVE, clampf(0.32 + 0.45 * patch + 0.22 * exposure, 0.0, 1.0))
		"kelp":
			return TINT_KELP_DARK.lerp(TINT_KELP_BLEACHED, clampf(0.25 + 0.55 * patch + 0.25 * smoothstep(0.9, 2.1, y), 0.0, 1.0))
		_:
			return _grass_exposure_color(profile, y, bleach, patch, micro_p)


func _grass_exposure_color(profile: String, y: float, bleach: float, patch: float, micro_p: float) -> Color:
	var meadow_cool := 0.65 if (profile == "meadow" or y > 9.0) else 1.0
	var sheltered := TINT_SHELTER_MOSS.lerp(TINT_SHELTER_SAGE, micro_p)
	var exposed := TINT_WINDWARD_SILVER.lerp(TINT_WINDWARD_OCHRE, patch)
	var col := sheltered.lerp(exposed, bleach * meadow_cool)
	return col.lerp(TINT_PIONEER_OAT, (1.0 - smoothstep(1.65, 3.10, y)) * 0.62)


# ===========================================================================
# 3. Curated Wind-Twisted Stunted Salt Pines
# ===========================================================================

func build_dune_pines(root: Node3D, veg_root: Node3D, col_root: Node3D,
		pine_specs: Array, sample_fn: Callable) -> int:
	if pine_specs.is_empty():
		return 0
	assert(root != null and veg_root != null and sample_fn.is_valid(),
		"build_dune_pines requires valid root, veg_root, and sample_fn.")
	var near_mesh := _load_mesh_optional(SALT_PINE_MESH_PATH)
	var lod_mesh := _load_mesh_optional(SALT_PINE_LOD_PATH)
	var trunk_shape: Shape3D = load(SALT_PINE_TRUNK_PATH) as Shape3D if ResourceLoader.exists(SALT_PINE_TRUNK_PATH) else null
	if near_mesh == null:
		push_warning("Missing salt_pine.res at " + SALT_PINE_MESH_PATH)
		return 0
	var pine_mat := _create_pine_material()
	var pines_root := Node3D.new()
	pines_root.name = "DunePines"
	_add_owned(root, veg_root, pines_root)
	var placed := 0
	for raw in pine_specs:
		if typeof(raw) != TYPE_DICTIONARY or not (raw as Dictionary).has("pos"):
			continue
		_place_single_pine(root, pines_root, col_root, raw as Dictionary, placed, near_mesh, lod_mesh, trunk_shape, pine_mat, sample_fn)
		placed += 1
	return placed


func _create_pine_material() -> ShaderMaterial:
	var mat := ShaderMaterial.new()
	mat.shader = load(PINE_SHADER_PATH)
	return mat


func _place_single_pine(root: Node3D, pines_root: Node3D, col_root: Node3D, spec: Dictionary,
		idx: int, near_mesh: ArrayMesh, lod_mesh: ArrayMesh, trunk_shape: Shape3D,
		pine_mat: Material, sample_fn: Callable) -> void:
	var pos2 := _vec2_from(spec["pos"])
	var ground_y := float(sample_fn.call(pos2.x, pos2.y).y)
	var xforms := _compute_pine_transform(spec, pos2, ground_y, sample_fn)
	var holder := Node3D.new()
	holder.name = String(spec.get("name", "SaltPine_%02d" % idx))
	holder.transform = xforms.visual
	_add_owned(root, pines_root, holder)
	_add_owned(root, holder, _make_pine_mesh_node("Near", near_mesh, pine_mat, false))
	if lod_mesh != null:
		_add_owned(root, holder, _make_pine_mesh_node("Lod", lod_mesh, pine_mat, true))
	if col_root != null and trunk_shape != null:
		_add_pine_collider(root, col_root, idx, trunk_shape, xforms.collider)


func _compute_pine_transform(spec: Dictionary, pos2: Vector2, ground_y: float,
		sample_fn: Callable) -> Dictionary:
	var wdir := _normalize_wind(spec.get("wind_dir", DEFAULT_WIND_DIR))
	var embed := float(spec.get("embed", PINE_EMBED_M))
	var origin := Vector3(pos2.x, ground_y - embed, pos2.y)
	var n := _sample_normal(pos2.x, pos2.y, sample_fn)
	var up := Vector3.UP.lerp(n, float(spec.get("slope_align", 0.14))).normalized()
	var yaw := float(spec.get("yaw", _yaw_for_lean(wdir, PINE_LOCAL_LEAN_ANGLE)))
	var rot_basis := _align_to_normal(up) * Basis(Vector3.UP, yaw)
	rot_basis = _apply_pine_tilt(rot_basis, spec.get("tilt", 0.0), wdir)
	var raw_scale: Variant = spec.get("scale", PINE_DEFAULT_SCALE)
	var vis_scale := raw_scale as Vector3 if typeof(raw_scale) == TYPE_VECTOR3 else Vector3.ONE * float(raw_scale)
	var col_sc := maxf(0.25, (vis_scale.x + vis_scale.y + vis_scale.z) / 3.0)
	return {
		"visual": Transform3D(rot_basis.scaled(vis_scale), origin),
		"collider": Transform3D(rot_basis.orthonormalized().scaled(Vector3.ONE * col_sc), origin),
	}


func _apply_pine_tilt(basis: Basis, raw_tilt: Variant, wdir: Vector2) -> Basis:
	if typeof(raw_tilt) == TYPE_VECTOR3:
		var tv: Vector3 = raw_tilt
		return basis * Basis.from_euler(tv) if tv != Vector3.ZERO else basis
	var tilt_rad := float(raw_tilt)
	if absf(tilt_rad) < 1e-4:
		return basis
	var lean_dir := Vector3(wdir.x, 0.0, wdir.y).normalized()
	var axis := Vector3.UP.cross(lean_dir)
	return Basis(axis.normalized(), tilt_rad) * basis if axis.length_squared() > 1e-6 else basis


func _make_pine_mesh_node(node_name: String, mesh: ArrayMesh, mat: Material,
		is_lod: bool) -> MeshInstance3D:
	var mi := MeshInstance3D.new()
	mi.name = node_name
	mi.mesh = mesh
	mi.material_override = mat
	mi.extra_cull_margin = PINE_CULL_MARGIN_M
	if is_lod:
		mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		mi.visibility_range_begin = PINE_LOD_SPLIT_M
		mi.visibility_range_begin_margin = PINE_LOD_MARGIN_M
		mi.visibility_range_end = PINE_FAR_END_M
		mi.visibility_range_end_margin = PINE_FAR_MARGIN_M
	else:
		mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
		mi.visibility_range_end = PINE_LOD_SPLIT_M
		mi.visibility_range_end_margin = PINE_LOD_MARGIN_M
	mi.add_to_group("shoal_wind_grass", true)
	return mi


func _add_pine_collider(root: Node3D, col_root: Node3D, idx: int, shape: Shape3D,
		col_xform: Transform3D) -> void:
	var cshape := CollisionShape3D.new()
	cshape.name = "PineTrunk_%02d" % idx
	cshape.shape = shape
	cshape.transform = col_xform
	_add_owned(root, col_root, cshape)


# ===========================================================================
# Shared Math, Deterministic Noise & Resource Helpers
# ===========================================================================

func _sample_normal(x: float, z: float, sample_fn: Callable) -> Vector3:
	const EPS := 0.55
	var y_xp := float(sample_fn.call(x + EPS, z).y)
	var y_xm := float(sample_fn.call(x - EPS, z).y)
	var y_zp := float(sample_fn.call(x, z + EPS).y)
	var y_zm := float(sample_fn.call(x, z - EPS).y)
	return Vector3(y_xm - y_xp, 2.0 * EPS, y_zm - y_zp).normalized()


func _align_to_normal(up: Vector3) -> Basis:
	var axis := Vector3.UP.cross(up)
	if axis.length_squared() < 1e-6:
		return Basis.IDENTITY
	return Basis(axis.normalized(), acos(clampf(Vector3.UP.dot(up), -1.0, 1.0)))


func _yaw_for_lean(dir: Vector2, local_lean_angle: float) -> float:
	return atan2(-dir.y, dir.x) - local_lean_angle


func _normalize_wind(wind_dir: Vector2) -> Vector2:
	return wind_dir.normalized() if wind_dir.length_squared() > 1e-6 else DEFAULT_WIND_DIR.normalized()


func _vec2_from(v: Variant) -> Vector2:
	if typeof(v) == TYPE_VECTOR3:
		var v3: Vector3 = v
		return Vector2(v3.x, v3.z)
	return v as Vector2


func _quadrant_index(x: float, z: float) -> int:
	return (0 if z < 0.0 else 2) + (0 if x < 0.0 else 1)


func _is_spaced_from(pos: Vector2, pts: Array[Vector2], min_dist_sq: float) -> bool:
	for p in pts:
		if pos.distance_squared_to(p) < min_dist_sq:
			return false
	return true


func _hash2(ix: int, iz: int, seed_val: int) -> float:
	var h: int = ((ix * 374761393) ^ (iz * 668265263) ^ (seed_val * 1274126177)) & 0xFFFFFFFF
	h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
	h = (h ^ (h >> 16)) & 0x7FFFFFFF
	return float(h) / 2147483647.0


func _patch_noise(x: float, z: float, seed_val: int) -> float:
	var ix := int(floorf(x))
	var iz := int(floorf(z))
	var fx := x - float(ix)
	var fz := z - float(iz)
	var ux := fx * fx * (3.0 - 2.0 * fx)
	var uz := fz * fz * (3.0 - 2.0 * fz)
	var lo := lerpf(_hash2(ix, iz, seed_val), _hash2(ix + 1, iz, seed_val), ux)
	var hi := lerpf(_hash2(ix, iz + 1, seed_val), _hash2(ix + 1, iz + 1, seed_val), ux)
	return lerpf(lo, hi, uz)


func _load_mesh_optional(path: String) -> ArrayMesh:
	if path.is_empty():
		return null
	if _mesh_cache.has(path):
		return _mesh_cache[path]
	if not ResourceLoader.exists(path):
		_mesh_cache[path] = null
		return null
	var m := load(path) as ArrayMesh
	_mesh_cache[path] = m
	return m


func _add_owned(owner_root: Node, parent: Node, child: Node) -> void:
	parent.add_child(child)
	child.owner = owner_root


func _save_res(res: Resource, path: String) -> void:
	var err := ResourceSaver.save(res, path, ResourceSaver.FLAG_COMPRESS)
	assert(err == OK, "Failed to save %s: %s" % [path, error_string(err)])
