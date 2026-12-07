class_name ShoalIslandBuilder
extends RefCounted

const ShoalEcology := preload("res://world/voyage/shoals/authoring/shoal_dune_ecology.gd")

const MIN_DEPTH_M := -2.0
const OFFSHORE_DEPTH_M := 48.0
const OFFSHORE_BLEND_M := 18.0
const PERIMETER_EDGE_LOCK_M := 18.0
const PERIMETER_BLEND_OUTER_M := 68.0
const COLLISION_FLOOR_M := -8.0
const DEEP_SUBMERGED_SHADOW_CUTOFF_M := -2.0
const DEFAULT_SKIRT_DEPTH_M := 185.0
const DEFAULT_SKIRT_EXTRA_M := 220.0
const SKIRT_MAX_REDUCTIONS := 3
const SKIRT_RING_RADII_T := [0.0, 0.08, 0.20, 0.38, 0.62, 0.84, 1.0]
const SKIRT_RING_DEPTH_T := [0.0, 0.07, 0.20, 0.40, 0.64, 0.86, 1.0]
const SECTIONS_PER_SIDE := 4
const TERRAIN_LOD_MERGE_DEG := 2.0
const PROP_LOD_MERGE_DEG := 25.0
const MAX_TERRAIN_LODS := 2
const LANDING_FLAT_RADIUS_M := 6.0
const LANDING_GUARD_BLEND_M := 9.0
const QUADRANT_NAMES := ["NW", "NE", "SW", "SE"]

const SAND_MATERIAL_PATH := "res://world/voyage/shoal_kit/materials/shoal_sand.tres"
const DRIFTWOOD_MATERIAL_PATH := "res://world/voyage/shoal_kit/materials/shoal_driftwood.tres"
const BUOY_MATERIAL_PATH := "res://world/voyage/shoal_kit/materials/shoal_buoy_wreck.tres"
const NET_MATERIAL_PATH := "res://world/voyage/shoal_kit/materials/shoal_torn_net.tres"
const ROPE_MATERIAL_PATH := "res://world/voyage/shoal_kit/materials/shoal_rope_timber.tres"
const DEBRIS_MATERIAL_PATH := "res://world/voyage/shoal_kit/materials/shoal_debris.tres"
const SANDBED_SURFACE_PATH := "res://world/interaction/sandbed.tres"
const SHOAL_COAST_SCRIPT := "res://world/voyage/shoal_kit/ShoalIslandCoast.cs"
const SHOAL_GULLS_SCRIPT := "res://world/voyage/shoal_kit/ShoalGulls.cs"
const TERRAIN_SKYLIGHT_SCRIPT := "res://world/lighting/skylight/TerrainSkylight.cs"

var _mesh_cache: Dictionary = {}
var _manifests: Dictionary = {}


func load_manifests() -> void:
	_manifests.clear()
	for path in [
		"res://world/voyage/shoal_kit/meshes/organic_manifest.json",
		"res://world/voyage/shoal_kit/meshes/buoy_manifest.json",
		"res://world/voyage/shoal_kit/meshes/flora_manifest.json",
	]:
		if not FileAccess.file_exists(path):
			push_warning("Manifest not found: " + path)
			continue
		var parsed = JSON.parse_string(FileAccess.get_file_as_string(path))
		if typeof(parsed) != TYPE_DICTIONARY:
			continue
		if parsed.has("meshes") and typeof(parsed.meshes) == TYPE_ARRAY:
			for entry in parsed.meshes:
				if typeof(entry) == TYPE_DICTIONARY and entry.has("id"):
					_manifests[String(entry.id)] = entry
		else:
			for key in parsed:
				if typeof(parsed[key]) == TYPE_DICTIONARY:
					_manifests[String(key)] = parsed[key]


func get_manifest(key: String) -> Dictionary:
	return _manifests.get(key, {})


func build_island(spec: Dictionary, sample_fn: Callable) -> void:
	# spec keys: id, display_name, callsign, center (Vector2), grid_size (int),
	#   mesh_step (float), out_dir (String), props (Array), micro_specs (Array),
	#   ecology_config (Dictionary), pine_specs (Array), sound_markers (Array),
	#   landing_local (Vector3), mooring_local (Vector3), heading (float),
	#   gull_soar_count (int), gull_soar_radius (float), colony_seed (int), skylight_texel_m (float)
	load_manifests()
	var id: String = spec.id
	var out_dir: String = spec.out_dir
	var mesh_dir := out_dir.path_join("meshes")
	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(out_dir))
	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(mesh_dir))
	var grid_size: int = int(spec.grid_size)
	var half: float = float(grid_size) * 0.5
	var step: float = float(spec.get("mesh_step", 2.0))
	var landing_local: Vector3 = spec.landing_local

	print("=== Baking shoal island: ", id, " (", grid_size, "x", grid_size, " m) ===")
	var enriched_props := _enrich_wrack_clusters(
		spec.get("props", []), landing_local, int(spec.get("colony_seed", 101)), sample_fn
	)
	var ecology := ShoalEcology.new()
	var eco_cfg := _resolve_ecology_config(ecology, id, spec)
	var wind_dir: Vector2 = eco_cfg.get("wind_dir", ShoalEcology.DEFAULT_WIND_DIR)
	var prop_field := ecology.build_prop_drift_field(enriched_props, _manifests, wind_dir, sample_fn)
	var grounded_sample_fn := _make_grounded_sampler(sample_fn, ecology, prop_field, landing_local)
	var collision_grid := _terrain_collision_grid(half, maxf(step, 2.0), grounded_sample_fn)
	var collision_sampler := _collision_height_sampler(half, collision_grid)
	var soundings_path := out_dir.path_join(id + "_soundings.res")
	var scene_path := out_dir.path_join(id + "_coast.tscn")
	_save_res(_bake_soundings(grid_size, grounded_sample_fn, collision_sampler), soundings_path, false)
	var shoreline := _extract_shoreline(grid_size, collision_sampler, int(spec.get("shore_rays", 72)))
	if "--survey-only" in OS.get_cmdline_user_args():
		_write_chart_tres(spec, soundings_path, scene_path, shoreline)
		return

	var root := Node3D.new()
	root.name = _to_pascal(id) + "Coast"
	root.set_script(load(SHOAL_COAST_SCRIPT))

	# 1. Sound Markers (direct children on root, lightweight)
	var sounds_root := Node3D.new()
	sounds_root.name = "SoundMarkers"
	_add_owned(root, root, sounds_root)
	for sm in spec.get("sound_markers", []):
		var m := Marker3D.new()
		m.name = sm.name
		m.position = sm.pos
		m.set_meta("coastal_sound_material", int(sm.material))
		_add_owned(root, sounds_root, m)

	# 2. Terrain Collision (uses grounded terrain with wind-drift sand mounds)
	var collision_path := out_dir.path_join(id + "_collision.tres")
	var col_shape := _bake_terrain_collision(collision_grid)
	_save_res(col_shape, collision_path, true)
	var terrain_body := StaticBody3D.new()
	terrain_body.name = "TerrainCollision"
	terrain_body.add_to_group("island_walkable", true)
	terrain_body.add_to_group("coastal_impact", true)
	terrain_body.add_to_group("wave_barrier", true)
	terrain_body.set_meta("ground_surface", load(SANDBED_SURFACE_PATH))
	_add_owned(root, root, terrain_body)
	var terrain_col := CollisionShape3D.new()
	terrain_col.name = "Shape"
	terrain_col.shape = load(collision_path)
	_add_owned(root, terrain_body, terrain_col)

	# 3. 4x4 Adaptive Terrain Sections grouped into NW/NE/SW/SE quadrants
	var terrain_root := Node3D.new()
	terrain_root.name = "TerrainSections"
	_add_owned(root, root, terrain_root)
	var sand_mat := _load_material(SAND_MATERIAL_PATH)
	var total_terrain_tris := _build_terrain_sections(root, terrain_root, mesh_dir, half, step, sand_mat, grounded_sample_fn)

	# 3b. Seamless deep continental-slope skirt welded to TerrainSections perimeter (no shadows/GI/HLOD)
	var skirt_tris := _build_deep_shelf_skirt(root, mesh_dir, half, step, sand_mat, grounded_sample_fn, spec)

	# 4. Spatial-chunked merged static wreckage + simplified collision + gull perches
	var wreckage_root := Node3D.new()
	wreckage_root.name = "WreckageSections"
	_add_owned(root, root, wreckage_root)
	var wreck_col_root := StaticBody3D.new()
	wreck_col_root.name = "WreckageCollision"
	wreck_col_root.add_to_group("island_walkable", true)
	_add_owned(root, root, wreck_col_root)
	var wave_barrier_body := StaticBody3D.new()
	wave_barrier_body.name = "WreckWaveBarriers"
	wave_barrier_body.add_to_group("wave_barrier", true)
	wave_barrier_body.add_to_group("coastal_impact", true)
	_add_owned(root, wreck_col_root, wave_barrier_body)
	var perches_root := Node3D.new()
	perches_root.name = "GullPerches"
	_add_owned(root, root, perches_root)

	var wreck_stats := _build_wreckage(
		root, wreckage_root, wreck_col_root, wave_barrier_body, perches_root,
		mesh_dir, enriched_props, sample_fn, grounded_sample_fn
	)

	# 5. Strandline Micro MultiMesh (chunked 2x2, cast_shadow OFF, near fadeout)
	var micro_root := Node3D.new()
	micro_root.name = "StrandlineMicro"
	_add_owned(root, root, micro_root)
	var micro_count := _build_micro_debris(root, micro_root, mesh_dir, half, spec.get("micro_specs", []), grounded_sample_fn)

	# 6. Full 10-Species Coastal Dune Ecology + Curated Stunted Salt Pines
	var veg_root := Node3D.new()
	veg_root.name = "DuneVegetation"
	_add_owned(root, root, veg_root)
	var pine_specs: Array = spec.get("pine_specs", eco_cfg.get("pine_specs", []))
	var eco_for_biome := eco_cfg.duplicate()
	eco_for_biome["pine_specs"] = []
	var eco_stats := ecology.build_dune_ecosystem(
		root, veg_root, mesh_dir, half, eco_for_biome, grounded_sample_fn, prop_field, landing_local
	)
	var pine_count := 0
	if not pine_specs.is_empty():
		pine_count = ecology.build_dune_pines(root, veg_root, wreck_col_root, pine_specs, grounded_sample_fn)
	var veg_draws: int = int(eco_stats.draws) + pine_count * 2

	# 7. TerrainSkylight (receivers = TerrainSections, occluders = TerrainSections + WreckageSections)
	var skylight := Node.new()
	skylight.name = "TerrainSkylight"
	skylight.set_script(load(TERRAIN_SKYLIGHT_SCRIPT))
	skylight.set("ReceiverRoots", [NodePath("TerrainSections")])
	skylight.set("OccluderRoots", [NodePath("TerrainSections"), NodePath("WreckageSections")])
	skylight.set("TexelMeters", float(spec.get("skylight_texel_m", 1.25)))
	var skylight_res_path := out_dir.path_join(id + "_skylight.res")
	if ResourceLoader.exists(skylight_res_path):
		skylight.set("Data", load(skylight_res_path))
	_add_owned(root, root, skylight)

	# 8. Gull Colony
	var gulls := Node3D.new()
	gulls.name = "GullColony"
	gulls.set_script(load(SHOAL_GULLS_SCRIPT))
	gulls.set("SoaringCount", int(spec.get("gull_soar_count", 4)))
	gulls.set("SoarRadius", float(spec.get("gull_soar_radius", 65.0)))
	gulls.set("SoarHeightMin", float(spec.get("gull_height_min", 13.0)))
	gulls.set("SoarHeightMax", float(spec.get("gull_height_max", 25.0)))
	gulls.set("ColonySeed", int(spec.get("colony_seed", 101)))
	gulls.set("PerchesRoot", NodePath("../GullPerches"))
	_add_owned(root, root, gulls)

	# Berth markers (for clarity/inspection)
	var landing_marker := Marker3D.new()
	landing_marker.name = "BerthLanding"
	landing_marker.position = landing_local
	_add_owned(root, root, landing_marker)
	var mooring_marker := Marker3D.new()
	mooring_marker.name = "BerthWater"
	mooring_marker.position = spec.mooring_local
	_add_owned(root, root, mooring_marker)

	# Pack coast scene
	var packed := PackedScene.new()
	var err := packed.pack(root)
	assert(err == OK, "Failed to pack coast scene " + scene_path + ": " + error_string(err))
	_save_res(packed, scene_path, false)
	root.free()

	# Write VoyageCoastDefinition chart .tres
	_write_chart_tres(spec, soundings_path, scene_path, shoreline)
	print("  -> Terrain tris LOD0: ", total_terrain_tris,
		" | Abyss skirt tris: ", skirt_tris,
		" | Wreckage draws: ", wreck_stats.draws, " (", wreck_stats.tris, " tris)",
		" | Colliders: ", wreck_stats.colliders + pine_count,
		" | Perches: ", wreck_stats.perches,
		" | Micro: ", micro_count,
		" | Dune tufts: ", eco_stats.tufts,
		" | Kelp mats: ", eco_stats.kelp_mats,
		" | Pines: ", pine_count,
		" | Veg draws: ", veg_draws)


func _resolve_ecology_config(ecology: ShoalEcology, id: String, spec: Dictionary) -> Dictionary:
	var cfg := ecology.default_biome_preset(id)
	var custom: Variant = spec.get("ecology_config", {})
	if typeof(custom) == TYPE_DICTIONARY and not (custom as Dictionary).is_empty():
		for key in (custom as Dictionary):
			cfg[key] = (custom as Dictionary)[key]
	if spec.has("wind_dir"):
		cfg["wind_dir"] = spec["wind_dir"]
	if spec.has("clear_zones"):
		cfg["clear_zones"] = spec["clear_zones"]
	return cfg


func _make_grounded_sampler(base_fn: Callable, ecology: ShoalEcology,
		prop_field: Array, landing_local: Vector3) -> Callable:
	var landing_xz := Vector2(landing_local.x, landing_local.z)
	return func(x: float, z: float) -> Dictionary:
		var s: Dictionary = base_fn.call(x, z)
		var base_y: float = float(s.y)
		var g: Vector3 = ecology.eval_prop_grounding(x, z, prop_field, base_y)
		if g == Vector3.ZERO:
			return s
		# Keep open landing beach strictly flat within LANDING_FLAT_RADIUS_M.
		var land_guard := smoothstep(LANDING_FLAT_RADIUS_M, LANDING_GUARD_BLEND_M, Vector2(x, z).distance_to(landing_xz))
		if land_guard <= 0.0:
			return s
		var c: Color = s.color
		var sand_w := 1.0 - clampf(c.r, 0.0, 1.0)
		var new_y := base_y + g.x * land_guard
		var new_b := clampf(maxf(c.b, g.z * sand_w * land_guard), 0.0, 1.0)
		var new_a := clampf(c.a + g.y * (1.0 - c.a) * sand_w * land_guard, 0.0, 1.0)
		return { "y": new_y, "color": Color(c.r, c.g, new_b, new_a) }


func _radial_offshore_elev(x: float, z: float, half: float, raw_elev: float) -> float:
	# Organic perimeter envelope: smoothly converges outer bathymetry to -OFFSHORE_DEPTH_M inside
	# SHELF_EDGE_BLEND_M (16 m) without stamping a rigid geometric circle into shallow coastal water.
	var ang := atan2(z, x)
	var warp := (sin(ang * 3.0 + 0.7) * 0.45 + cos(ang * 5.0 - 1.2) * 0.30 + sin(ang * 2.0 - 0.4) * 0.25) * 14.0
	var radial_margin := half - Vector2(x, z).length() + warp
	var box_margin := minf(half - absf(x), half - absf(z))
	var margin := minf(radial_margin, box_margin)
	var radial_blend := smoothstep(PERIMETER_EDGE_LOCK_M, PERIMETER_BLEND_OUTER_M, margin)
	return lerpf(-OFFSHORE_DEPTH_M, raw_elev, radial_blend)


func _bake_soundings(grid_size: int, grounded_sample: Callable, collision_height: Callable) -> Image:
	var half := float(grid_size) * 0.5
	var img := Image.create(grid_size, grid_size, false, Image.FORMAT_RGBAH)
	for gz in range(grid_size):
		var z := -half + (float(gz) + 0.5)
		for gx in range(grid_size):
			var x := -half + (float(gx) + 0.5)
			var elevation: float = collision_height.call(x, z)
			var depth_m: float = clampf(-elevation, MIN_DEPTH_M, OFFSHORE_DEPTH_M)
			var depth_frac: float = clampf((depth_m - MIN_DEPTH_M) / (OFFSHORE_DEPTH_M - MIN_DEPTH_M), 0.0, 1.0)
			var rock: float = clampf(float(grounded_sample.call(x, z).color.r), 0.0, 1.0)
			img.set_pixel(gx, gz, Color(depth_frac, rock, 0.0, elevation))
	return img


func _extract_shoreline(grid_size: int, sample_fn: Callable, rays: int) -> PackedVector2Array:
	var half := float(grid_size) * 0.5
	var max_r := half - 14.0
	var pts := PackedVector2Array()
	for i in range(rays):
		var angle := TAU * float(i) / float(rays)
		var dir := Vector2(sin(angle), -cos(angle))
		var hit_r := 0.0
		var r := max_r
		while r >= 4.0:
			var p := dir * r
			var y: float = sample_fn.call(p.x, p.y)
			if y >= -0.05:
				hit_r = r
				break
			r -= 2.0
		if hit_r > 2.0:
			# Refine radially between hit_r and hit_r + 2.0
			var lo := hit_r
			var hi := minf(hit_r + 2.0, max_r)
			for _iter in range(5):
				var mid := (lo + hi) * 0.5
				var mp := dir * mid
				if float(sample_fn.call(mp.x, mp.y)) >= 0.0:
					lo = mid
				else:
					hi = mid
			pts.append(dir * lo)
	if pts.size() < 8:
		# Fallback minimal circle if island is deeply submerged or crescent center is open water:
		# trace around bounding hull of y >= 0 points
		pts = _extract_hull_shoreline(grid_size, sample_fn)
	return pts


func _extract_hull_shoreline(grid_size: int, sample_fn: Callable) -> PackedVector2Array:
	var half := float(grid_size) * 0.5
	var land_pts: Array[Vector2] = []
	var sum := Vector2.ZERO
	for z_i in range(int(-half) + 12, int(half) - 12, 4):
		for x_i in range(int(-half) + 12, int(half) - 12, 4):
			if float(sample_fn.call(float(x_i), float(z_i))) >= 0.0:
				var p := Vector2(float(x_i), float(z_i))
				land_pts.append(p)
				sum += p
	if land_pts.is_empty():
		return PackedVector2Array([Vector2(-20, -20), Vector2(20, -20), Vector2(20, 20), Vector2(-20, 20)])
	var centroid := sum / float(land_pts.size())
	var bins := 48
	var best_r := PackedFloat32Array()
	best_r.resize(bins)
	var best_pt: Array[Vector2] = []
	best_pt.resize(bins)
	for p in land_pts:
		var d := p - centroid
		var a := fposmod(atan2(d.x, -d.y), TAU)
		var b := int(floor(a / TAU * float(bins))) % bins
		var r := d.length()
		if r > best_r[b]:
			best_r[b] = r
			best_pt[b] = p
	var result := PackedVector2Array()
	for b in range(bins):
		if best_r[b] > 0.0:
			result.append(best_pt[b])
	return result


func _terrain_collision_grid(half: float, step: float, sample_fn: Callable) -> PackedVector3Array:
	var cells := int(round((half * 2.0) / step))
	var actual_step := (half * 2.0) / float(cells)
	var stride := cells + 1
	var grid := PackedVector3Array()
	grid.resize(stride * stride)
	for gz in range(stride):
		var z := -half + float(gz) * actual_step
		for gx in range(stride):
			var x := -half + float(gx) * actual_step
			var y: float = float(sample_fn.call(x, z).y)
			grid[gz * stride + gx] = Vector3(x, y, z)
	return grid


func _collision_height_sampler(half: float, grid: PackedVector3Array) -> Callable:
	var stride := roundi(sqrt(grid.size()))
	var cells := stride - 1
	var step := (half * 2.0) / float(cells)
	return func(x: float, z: float) -> float:
		var gx := clampi(floori((x + half) / step), 0, cells - 1)
		var gz := clampi(floori((z + half) / step), 0, cells - 1)
		var a := grid[gz * stride + gx]
		var b := grid[gz * stride + gx + 1]
		var c := grid[(gz + 1) * stride + gx + 1]
		var d := grid[(gz + 1) * stride + gx]
		# Interpolate the two collision triangles across their shared A–C diagonal.
		var u := (x - a.x) / (b.x - a.x)
		var v := (z - a.z) / (d.z - a.z)
		var y := a.y + u * (b.y - a.y) + v * (c.y - b.y) if u >= v \
			else a.y + u * (c.y - d.y) + v * (d.y - a.y)
		if _has_collision(a, b, c, d):
			return y
		return _radial_offshore_elev(x, z, half, y)


func _has_collision(a: Vector3, b: Vector3, c: Vector3, d: Vector3) -> bool:
	return maxf(maxf(a.y, b.y), maxf(c.y, d.y)) >= COLLISION_FLOOR_M


func _bake_terrain_collision(grid: PackedVector3Array) -> ConcavePolygonShape3D:
	var stride := roundi(sqrt(grid.size()))
	var cells := stride - 1
	var faces := PackedVector3Array()
	for gz in range(cells):
		for gx in range(cells):
			var a := grid[gz * stride + gx]
			var b := grid[gz * stride + gx + 1]
			var c := grid[(gz + 1) * stride + gx + 1]
			var d := grid[(gz + 1) * stride + gx]
			# Skip deep offshore floor where neither player nor boat hull can reach
			if not _has_collision(a, b, c, d):
				continue
			faces.append(a); faces.append(b); faces.append(c)
			faces.append(a); faces.append(c); faces.append(d)
	var shape := ConcavePolygonShape3D.new()
	shape.backface_collision = true
	shape.data = faces
	return shape


func _build_terrain_sections(root: Node3D, terrain_root: Node3D, mesh_dir: String, half: float, step: float,
		sand_mat: Material, sample_fn: Callable) -> int:
	var quadrants: Array[Node3D] = []
	for qname in QUADRANT_NAMES:
		var qnode := Node3D.new()
		qnode.name = qname
		_add_owned(root, terrain_root, qnode)
		quadrants.append(qnode)

	var section_span := (half * 2.0) / float(SECTIONS_PER_SIDE)
	var cells_per_sec := maxi(16, int(round(section_span / step)))
	var cell_m := section_span / float(cells_per_sec)
	var total_tris := 0

	for sz in range(SECTIONS_PER_SIDE):
		for sx in range(SECTIONS_PER_SIDE):
			var min_x := -half + float(sx) * section_span
			var min_z := -half + float(sz) * section_span
			var mesh := _build_one_terrain_section(min_x, min_z, half, cells_per_sec, cell_m, sand_mat, sample_fn)
			if mesh == null:
				continue
			var arrays := mesh.surface_get_arrays(0)
			total_tris += (arrays[Mesh.ARRAY_INDEX] as PackedInt32Array).size() / 3
			var mpath := mesh_dir.path_join("terrain_%d_%d.res" % [sx, sz])
			_save_res(mesh, mpath, true)
			var q_idx := (0 if sz < 2 else 2) + (0 if sx < 2 else 1)
			var inst := MeshInstance3D.new()
			inst.name = "Sec_%d_%d" % [sx, sz]
			inst.mesh = load(mpath)
			inst.material_override = sand_mat
			if mesh.get_aabb().end.y >= DEEP_SUBMERGED_SHADOW_CUTOFF_M:
				inst.add_to_group("sea_reflection_occluder", true)
			else:
				# Permanently submerged outer floor never shadows dry land or occludes sky reflections.
				inst.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			_add_owned(root, quadrants[q_idx], inst)
	return total_tris


func _build_deep_shelf_skirt(root: Node3D, mesh_dir: String, half: float, step: float,
		sand_mat: Material, sample_fn: Callable, spec: Dictionary) -> int:
	var section_span := (half * 2.0) / float(SECTIONS_PER_SIDE)
	var cells_per_sec := maxi(16, int(round(section_span / step)))
	var cell_m := section_span / float(cells_per_sec)
	var side_cells := SECTIONS_PER_SIDE * cells_per_sec
	var corner_r := half * sqrt(2.0)
	var outer_radius := maxf(float(spec.get("skirt_outer_radius", half + DEFAULT_SKIRT_EXTRA_M)), corner_r + 32.0)
	var skirt_depth := maxf(float(spec.get("skirt_depth_m", DEFAULT_SKIRT_DEPTH_M)), OFFSHORE_DEPTH_M + 40.0)

	var perim := _collect_perimeter_points(half, side_cells, cell_m)
	var built := _build_skirt_geometry(perim, half, outer_radius, skirt_depth, sample_fn)
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, built.arrays)
	mesh.surface_set_material(0, sand_mat)
	mesh.surface_set_name(0, "shoal_sand")
	var mpath := mesh_dir.path_join("terrain_abyss_skirt.res")
	_save_res(mesh, mpath, true)

	var inst := MeshInstance3D.new()
	inst.name = "DeepShelfSkirt"
	inst.mesh = load(mpath)
	inst.material_override = sand_mat
	inst.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	inst.gi_mode = GeometryInstance3D.GI_MODE_DISABLED
	_add_owned(root, root, inst)
	return int(built.tris)


func _collect_perimeter_points(half: float, side_cells: int, cell_m: float) -> PackedVector2Array:
	var pts := PackedVector2Array()
	pts.resize(side_cells * 4)
	var w := 0
	for i in range(side_cells):
		pts[w] = Vector2(-half + float(i) * cell_m, -half); w += 1
	for i in range(side_cells):
		pts[w] = Vector2(half, -half + float(i) * cell_m); w += 1
	for i in range(side_cells):
		pts[w] = Vector2(half - float(i) * cell_m, half); w += 1
	for i in range(side_cells):
		pts[w] = Vector2(-half, half - float(i) * cell_m); w += 1
	return pts


func _build_skirt_geometry(perim: PackedVector2Array, half: float, outer_radius: float,
		skirt_depth: float, sample_fn: Callable) -> Dictionary:
	var verts := PackedVector3Array()
	var uvs := PackedVector2Array()
	var uv2s := PackedVector2Array()
	var cols := PackedColorArray()
	var indices := PackedInt32Array()
	var ring0_norms := PackedVector3Array()
	var base_dirs := PackedVector2Array()
	var base_r := PackedFloat32Array()
	var base_y := PackedFloat32Array()
	base_dirs.resize(perim.size())
	base_r.resize(perim.size())
	base_y.resize(perim.size())
	var eps := 1.0

	for i in range(perim.size()):
		var p := perim[i]
		var r0 := maxf(p.length(), 1.0)
		var y0 := _radial_offshore_elev(p.x, p.y, half, float(sample_fn.call(p.x, p.y).y))
		base_dirs[i] = p / r0
		base_r[i] = r0
		base_y[i] = y0
		var y_xp := _radial_offshore_elev(p.x + eps, p.y, half, float(sample_fn.call(p.x + eps, p.y).y))
		var y_xm := _radial_offshore_elev(p.x - eps, p.y, half, float(sample_fn.call(p.x - eps, p.y).y))
		var y_zp := _radial_offshore_elev(p.x, p.y + eps, half, float(sample_fn.call(p.x, p.y + eps).y))
		var y_zm := _radial_offshore_elev(p.x, p.y - eps, half, float(sample_fn.call(p.x, p.y - eps).y))
		ring0_norms.append(Vector3(y_xm - y_xp, 2.0 * eps, y_zm - y_zp).normalized())
		_append_skirt_vertex(verts, uvs, uv2s, cols, Vector3(p.x, y0, p.y))

	var prev_start := 0
	var prev_count := perim.size()
	var reductions := 0
	for r_i in range(1, SKIRT_RING_RADII_T.size()):
		var decimate := reductions < SKIRT_MAX_REDUCTIONS and (prev_count % 2 == 0)
		var stride := 2 if decimate else 1
		if decimate:
			reductions += 1
		var next_dirs := PackedVector2Array()
		var next_r := PackedFloat32Array()
		var next_y := PackedFloat32Array()
		var next_start := verts.size()
		var t_rad := float(SKIRT_RING_RADII_T[r_i])
		var t_depth := float(SKIRT_RING_DEPTH_T[r_i])
		for i in range(0, prev_count, stride):
			var dir := base_dirs[i]
			var r0 := base_r[i]
			var y0 := base_y[i]
			var ang := atan2(dir.y, dir.x)
			var ang_warp := (sin(ang * 3.0 + 0.5) * 0.55 + cos(ang * 5.0 - 1.1) * 0.45) * 14.0 * t_rad
			var r_target := lerpf(r0, outer_radius + ang_warp, t_rad)
			var p_out := dir * r_target
			var relief := 2.8 * t_depth * sin(p_out.x * 0.015) * cos(p_out.y * 0.017) if r_i >= 2 else 0.0
			var y_out := lerpf(y0, -skirt_depth, t_depth) + relief
			next_dirs.append(dir)
			next_r.append(r0)
			next_y.append(y0)
			_append_skirt_vertex(verts, uvs, uv2s, cols, Vector3(p_out.x, y_out, p_out.y))
		_append_skirt_strip(indices, prev_start, prev_count, next_start, next_dirs.size(), decimate)
		prev_start = next_start
		prev_count = next_dirs.size()
		base_dirs = next_dirs
		base_r = next_r
		base_y = next_y

	var norms := _compute_skirt_normals(verts, indices, ring0_norms)
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = verts
	arrays[Mesh.ARRAY_NORMAL] = norms
	arrays[Mesh.ARRAY_COLOR] = cols
	arrays[Mesh.ARRAY_TEX_UV] = uvs
	arrays[Mesh.ARRAY_TEX_UV2] = uv2s
	arrays[Mesh.ARRAY_INDEX] = indices
	return { "arrays": arrays, "tris": indices.size() / 3 }


func _append_skirt_vertex(verts: PackedVector3Array, uvs: PackedVector2Array,
		uv2s: PackedVector2Array, cols: PackedColorArray, pos: Vector3) -> void:
	verts.append(pos)
	uvs.append(Vector2(pos.x * 0.125, pos.z * 0.125))
	uv2s.append(Vector2.ZERO)
	cols.append(Color(0.0, 0.0, 0.0, 0.0))


func _append_skirt_strip(indices: PackedInt32Array, inner_start: int, inner_count: int,
		outer_start: int, outer_count: int, decimate: bool) -> void:
	if decimate:
		for k in range(outer_count):
			var i0 := inner_start + (k * 2) % inner_count
			var i1 := inner_start + (k * 2 + 1) % inner_count
			var i2 := inner_start + (k * 2 + 2) % inner_count
			var o0 := outer_start + k
			var o1 := outer_start + (k + 1) % outer_count
			indices.append(o0); indices.append(o1); indices.append(i1)
			indices.append(o0); indices.append(i1); indices.append(i0)
			indices.append(i1); indices.append(o1); indices.append(i2)
	else:
		for k in range(outer_count):
			var i0 := inner_start + k
			var i1 := inner_start + (k + 1) % inner_count
			var o0 := outer_start + k
			var o1 := outer_start + (k + 1) % outer_count
			indices.append(o0); indices.append(o1); indices.append(i1)
			indices.append(o0); indices.append(i1); indices.append(i0)


func _compute_skirt_normals(verts: PackedVector3Array, indices: PackedInt32Array,
		ring0_norms: PackedVector3Array) -> PackedVector3Array:
	var norms := PackedVector3Array()
	norms.resize(verts.size())
	for i in range(0, indices.size(), 3):
		var a := indices[i]
		var b := indices[i + 1]
		var c := indices[i + 2]
		# Clockwise triangles in Godot face +Y when (c - a) x (b - a) points upward.
		var fn := (verts[c] - verts[a]).cross(verts[b] - verts[a])
		norms[a] += fn
		norms[b] += fn
		norms[c] += fn
	for i in range(norms.size()):
		norms[i] = norms[i].normalized() if norms[i].length_squared() > 1e-8 else Vector3.UP
	for i in range(ring0_norms.size()):
		norms[i] = ring0_norms[i]
	return norms


func _build_one_terrain_section(min_x: float, min_z: float, half: float, cells: int, cell_m: float,
		mat: Material, sample_fn: Callable) -> ArrayMesh:
	var stride := cells + 1
	var count := stride * stride
	var verts := PackedVector3Array(); verts.resize(count)
	var norms := PackedVector3Array(); norms.resize(count)
	var cols := PackedColorArray(); cols.resize(count)
	var uvs := PackedVector2Array(); uvs.resize(count)
	var uv2s := PackedVector2Array(); uv2s.resize(count)

	var max_y := -999.0
	var eps := maxf(0.4, cell_m * 0.45)
	for gz in range(stride):
		var z := min_z + float(gz) * cell_m
		var v2 := lerpf(0.025, 0.975, float(gz) / float(cells))
		for gx in range(stride):
			var x := min_x + float(gx) * cell_m
			var u2 := lerpf(0.025, 0.975, float(gx) / float(cells))
			var idx := gz * stride + gx
			var s: Dictionary = sample_fn.call(x, z)
			var y: float = _radial_offshore_elev(x, z, half, float(s.y))
			max_y = maxf(max_y, y)
			var y_xp: float = _radial_offshore_elev(x + eps, z, half, float(sample_fn.call(x + eps, z).y))
			var y_xm: float = _radial_offshore_elev(x - eps, z, half, float(sample_fn.call(x - eps, z).y))
			var y_zp: float = _radial_offshore_elev(x, z + eps, half, float(sample_fn.call(x, z + eps).y))
			var y_zm: float = _radial_offshore_elev(x, z - eps, half, float(sample_fn.call(x, z - eps).y))
			var n := Vector3(y_xm - y_xp, 2.0 * eps, y_zm - y_zp).normalized()
			verts[idx] = Vector3(x, y, z)
			norms[idx] = n
			cols[idx] = s.color
			uvs[idx] = Vector2(x * 0.125, z * 0.125)
			uv2s[idx] = Vector2(u2, v2)

	var indices := PackedInt32Array()
	indices.resize(cells * cells * 6)
	var w := 0
	for gz in range(cells):
		for gx in range(cells):
			var a := gz * stride + gx
			var b := a + 1
			var c := a + stride + 1
			var d := a + stride
			indices[w] = a; indices[w + 1] = b; indices[w + 2] = c
			indices[w + 3] = a; indices[w + 4] = c; indices[w + 5] = d
			w += 6

	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = verts
	arrays[Mesh.ARRAY_NORMAL] = norms
	arrays[Mesh.ARRAY_COLOR] = cols
	arrays[Mesh.ARRAY_TEX_UV] = uvs
	arrays[Mesh.ARRAY_TEX_UV2] = uv2s
	arrays[Mesh.ARRAY_INDEX] = indices

	var lods := _generate_boundary_safe_lods(arrays)
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays, [], lods)
	mesh.surface_set_material(0, mat)
	mesh.surface_set_name(0, "shoal_sand")
	var hint_side := clampi(int(round((float(cells) * cell_m) / 1.5)), 48, 96)
	mesh.lightmap_size_hint = Vector2i(hint_side, hint_side)
	return mesh


func _generate_boundary_safe_lods(arrays: Array) -> Dictionary:
	var simplifier := ImporterMesh.new()
	simplifier.add_surface(Mesh.PRIMITIVE_TRIANGLES, arrays)
	simplifier.generate_lods(TERRAIN_LOD_MERGE_DEG, 0.0, [])
	var base_edges := _boundary_edge_set(arrays[Mesh.ARRAY_INDEX])
	var lods := {}
	var min_err := 0.06
	for level in range(simplifier.get_surface_lod_count(0)):
		if lods.size() >= MAX_TERRAIN_LODS:
			break
		var lod_idx := simplifier.get_surface_lod_indices(0, level)
		if not _edge_sets_equal(base_edges, _boundary_edge_set(lod_idx)):
			break
		var err := maxf(min_err, simplifier.get_surface_lod_size(0, level))
		lods[err] = lod_idx
		min_err = err * 1.85
	return lods


func _boundary_edge_set(indices: PackedInt32Array) -> Dictionary:
	var counts := {}
	for i in range(0, indices.size(), 3):
		var tri := [indices[i], indices[i + 1], indices[i + 2]]
		for e in range(3):
			var u: int = tri[e]
			var v: int = tri[(e + 1) % 3]
			var key := (mini(u, v) << 20) | maxi(u, v)
			counts[key] = counts.get(key, 0) + 1
	var border := {}
	for key in counts:
		if counts[key] == 1:
			border[key] = true
	return border


func _edge_sets_equal(a: Dictionary, b: Dictionary) -> bool:
	if a.size() != b.size():
		return false
	for key in a:
		if not b.has(key):
			return false
	return true


func _enrich_wrack_clusters(base_props: Array, landing_local: Vector3, seed_val: int, sample_fn: Callable) -> Array:
	# Weave secondary tangled driftwood, broken planks, and torn beach net heaps tightly around hero clusters
	# for authentic piled-up wrack lines while strictly preserving the walkable landing beach corridor.
	var out: Array = []
	var rng := RandomNumberGenerator.new()
	rng.seed = seed_val * 31 + 7919
	var landing_xz := Vector2(landing_local.x, landing_local.z)
	var accent_wood := ["drift_fork_branch_a", "drift_fork_branch_b", "drift_plank_pile_a", "drift_plank_pile_b", "drift_trunk_bent_b"]
	var accent_nets := ["net_mound_a", "net_mound_b", "net_ground_snag", "rope_coil_anchor"]
	for raw in base_props:
		var item: Dictionary = raw.duplicate()
		var kit: String = String(item.kit)
		var base_scale: Vector3 = item.get("scale", Vector3.ONE)
		if kit.begins_with("drift_") and kit != "drift_piling_cluster" and kit != "drift_boat_ribs":
			item["scale"] = base_scale * 1.24
		elif kit.begins_with("net_mound") or kit == "net_ground_snag":
			item["scale"] = base_scale * 1.28
		out.append(item)

		var is_hero := kit.begins_with("drift_rootball") or kit.begins_with("wreck_bell_tilted") or kit.begins_with("wreck_spar") or kit == "wreck_drum_crushed" or kit == "drift_boat_ribs" or kit == "drift_piling_cluster"
		if not is_hero:
			continue
		var p2: Vector2 = item.pos
		var extras := 2 if kit.begins_with("drift_rootball") or kit.begins_with("wreck_bell") else 1
		for k in range(extras):
			var ang := rng.randf_range(0.0, TAU)
			var dist := rng.randf_range(2.2, 4.4)
			var ep := p2 + Vector2(cos(ang), sin(ang)) * dist
			if ep.distance_to(landing_xz) < 8.5:
				continue
			var es: Dictionary = sample_fn.call(ep.x, ep.y)
			var ey: float = float(es.y)
			if ey < -0.55 or ey > 4.2 or float(es.color.r) > 0.55:
				continue
			var pick_net := (k == 0 and (kit.begins_with("wreck_") or kit == "drift_piling_cluster")) or rng.randf() < 0.48
			var ekit: String = accent_nets[rng.randi() % accent_nets.size()] if pick_net else accent_wood[rng.randi() % accent_wood.size()]
			var esc := rng.randf_range(0.95, 1.32)
			out.append({
				"kit": ekit,
				"pos": ep,
				"yaw": rng.randf_range(0.0, TAU),
				"scale": Vector3(esc, esc * rng.randf_range(0.9, 1.12), esc),
				"burial": 0.08 if not pick_net else 0.05,
				"slope_align": 0.72,
				"collide": false,
				"allow_perch": false,
			})
	return out


func _uses_base_prop_surface(kit: String, y_extra: float) -> bool:
	if absf(y_extra) > 0.01:
		return true
	if kit == "net_flag_shred" or kit == "net_drape_arch" or kit == "net_drape_wide":
		return true
	if ShoalEcology.MAJOR_KIT_EXACT.has(kit):
		return true
	for prefix in ShoalEcology.MAJOR_KIT_PREFIXES:
		if kit.begins_with(prefix):
			return true
	return false


func _build_wreckage(root: Node3D, wreckage_root: Node3D, col_body: StaticBody3D,
		wave_body: StaticBody3D, perches_root: Node3D, mesh_dir: String, props: Array,
		base_sample_fn: Callable, grounded_sample_fn: Callable) -> Dictionary:
	var quadrants: Array[Node3D] = []
	for qname in QUADRANT_NAMES:
		var qnode := Node3D.new()
		qnode.name = qname
		_add_owned(root, wreckage_root, qnode)
		quadrants.append(qnode)

	# Bucket per (quadrant_idx, surface_key) -> Array of { mesh, surf_idx, xform, tint }
	var buckets := {}
	var col_idx := 0
	var perch_idx := 0
	var mat_map := {
		"driftwood": _load_material(DRIFTWOOD_MATERIAL_PATH),
		"buoy_wreck": _load_material(BUOY_MATERIAL_PATH),
		"torn_net": _load_material(NET_MATERIAL_PATH),
		"rope_timber": _load_material(ROPE_MATERIAL_PATH),
		"debris": _load_material(DEBRIS_MATERIAL_PATH),
	}

	for item in props:
		var key: String = item.kit
		var info := get_manifest(key)
		if info.is_empty():
			push_warning("Unknown shoal kit piece: " + key)
			continue
		var mesh_path: String = info.path
		var mesh := _load_mesh(mesh_path)
		if mesh == null:
			push_warning("Missing mesh: " + mesh_path)
			continue
		var pos2: Vector2 = item.pos
		var y_extra: float = float(item.get("y_offset", 0.0))
		# Major grounded props & span/flag nets use base surface so wind-drift sand rises around their bases;
		# flat ground-hugging clutter (chains, coils, ground snags) rests atop the drifted sand surface.
		var place_fn := base_sample_fn if _uses_base_prop_surface(key, y_extra) else grounded_sample_fn
		var s: Dictionary = place_fn.call(pos2.x, pos2.y)
		var ground_y: float = float(s.y)
		var burial: float = float(item.get("burial", absf(float(info.get("burial_offset_y", 0.08)))))
		var pos3 := Vector3(pos2.x, ground_y - burial + y_extra, pos2.y)

		var yaw: float = float(item.get("yaw", 0.0))
		var scale_v: Vector3 = item.get("scale", Vector3.ONE)
		var slope_align: float = float(item.get("slope_align", 0.55))
		var tilt: Vector3 = item.get("tilt", Vector3.ZERO)

		var basis := Basis.IDENTITY
		if slope_align > 0.01:
			var n := _sample_normal(pos2.x, pos2.y, place_fn)
			var aligned_up := Vector3.UP.lerp(n, slope_align).normalized()
			var rot_axis := Vector3.UP.cross(aligned_up)
			if rot_axis.length_squared() > 1e-6:
				var rot_angle := acos(clampf(Vector3.UP.dot(aligned_up), -1.0, 1.0))
				basis = Basis(rot_axis.normalized(), rot_angle)
		basis = basis * Basis(Vector3.UP, yaw)
		if tilt != Vector3.ZERO:
			basis = basis * Basis.from_euler(tilt)
		basis = basis.scaled(scale_v)
		var xform := Transform3D(basis, pos3)

		var q_idx := (0 if pos2.y < 0.0 else 2) + (0 if pos2.x < 0.0 else 1)
		var tint: Color = item.get("tint", Color.WHITE)
		for surf_i in range(mesh.get_surface_count()):
			var sname := mesh.surface_get_name(surf_i)
			if sname.is_empty():
				sname = _infer_surface_key(mesh_path)
			var bkey := "%d|%s" % [q_idx, sname]
			if not buckets.has(bkey):
				buckets[bkey] = []
			buckets[bkey].append({ "mesh": mesh, "surf": surf_i, "xform": xform, "tint": tint })

		# Simplified collision shapes (never collide on nets/micro)
		var cols: Array = info.get("collision", [])
		var is_barrier: bool = bool(info.get("wave_barrier", false)) and bool(item.get("wave_barrier", true))
		var target_body := wave_body if is_barrier else col_body
		if bool(item.get("collide", true)):
			for cdef in cols:
				var cshape := CollisionShape3D.new()
				cshape.name = "Col_%03d" % col_idx
				col_idx += 1
				var ctype: String = cdef.get("type", "box")
				var pos_arr: Array = cdef.get("center", cdef.get("pos", [0.0, 0.0, 0.0]))
				var local_off := Vector3(float(pos_arr[0]), float(pos_arr[1]), float(pos_arr[2]))
				var local_rot := Vector3.ZERO
				if cdef.has("rotation_deg"):
					var rd: Array = cdef.rotation_deg
					local_rot = Vector3(deg_to_rad(float(rd[0])), deg_to_rad(float(rd[1])), deg_to_rad(float(rd[2])))
				elif cdef.has("rot"):
					var rr: Array = cdef.rot
					local_rot = Vector3(float(rr[0]), float(rr[1]), float(rr[2]))
				var avg_scale := (scale_v.x + scale_v.y + scale_v.z) / 3.0
				if ctype == "capsule":
					var cap := CapsuleShape3D.new()
					cap.radius = maxf(0.12, float(cdef.radius) * avg_scale)
					cap.height = maxf(cap.radius * 2.05, float(cdef.height) * avg_scale)
					cshape.shape = cap
				else:
					var box := BoxShape3D.new()
					box.size = Vector3(
						maxf(0.2, float(cdef.size[0]) * scale_v.x),
						maxf(0.2, float(cdef.size[1]) * scale_v.y),
						maxf(0.2, float(cdef.size[2]) * scale_v.z))
					cshape.shape = box
				var cbasis := basis.orthonormalized() * Basis.from_euler(local_rot)
				cshape.transform = Transform3D(cbasis, xform * local_off)
				_add_owned(root, target_body, cshape)

		# Gull perches on prominent hero pieces
		if bool(item.get("allow_perch", true)) and perch_idx < 10:
			for pdef in info.get("perches", []):
				if perch_idx >= 10:
					break
				var local_p := Vector3(pdef[0], pdef[1], pdef[2])
				var world_p := xform * local_p
				if world_p.y < 1.35:
					continue
				var marker := Marker3D.new()
				marker.name = "Perch_%02d" % perch_idx
				perch_idx += 1
				var out_dir := Vector3(pos2.x, 0.0, pos2.y).normalized()
				if out_dir.length_squared() < 0.01:
					out_dir = Vector3.FORWARD
				marker.transform = Transform3D(Basis.looking_at(out_dir, Vector3.UP, true), world_p)
				_add_owned(root, perches_root, marker)

	var total_draws := 0
	var total_tris := 0
	for bkey in buckets:
		var parts := (bkey as String).split("|")
		var q_idx := int(parts[0])
		var sname := parts[1]
		var merged := _merge_prop_bucket(buckets[bkey], mat_map.get(sname, null), sname)
		if merged == null:
			continue
		var arr := merged.surface_get_arrays(0)
		total_tris += (arr[Mesh.ARRAY_INDEX] as PackedInt32Array).size() / 3
		total_draws += 1
		var wname := "%s_%s" % [QUADRANT_NAMES[q_idx], _to_pascal(sname)]
		var wpath := mesh_dir.path_join("wreck_" + wname.to_lower() + ".res")
		_save_res(merged, wpath, true)
		var inst := MeshInstance3D.new()
		inst.name = wname
		inst.mesh = load(wpath)
		if mat_map.has(sname):
			inst.material_override = mat_map[sname]
		if sname == "torn_net":
			inst.add_to_group("shoal_wind_net", true)
			inst.visibility_range_end = 195.0
			inst.visibility_range_end_margin = 18.0
		elif sname == "debris":
			inst.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			inst.visibility_range_end = 75.0
			inst.visibility_range_end_margin = 10.0
		_add_owned(root, quadrants[q_idx], inst)

	return { "draws": total_draws, "tris": total_tris, "colliders": col_idx, "perches": perch_idx }


func _merge_prop_bucket(entries: Array, mat: Material, sname: String) -> ArrayMesh:
	var verts := PackedVector3Array()
	var norms := PackedVector3Array()
	var tangents := PackedFloat32Array()
	var uvs := PackedVector2Array()
	var uv2s := PackedVector2Array()
	var cols := PackedColorArray()
	var indices := PackedInt32Array()

	for e in entries:
		var m: ArrayMesh = e.mesh
		var arr := m.surface_get_arrays(int(e.surf))
		var sv: PackedVector3Array = arr[Mesh.ARRAY_VERTEX]
		if sv.is_empty():
			continue
		var sn: PackedVector3Array = arr[Mesh.ARRAY_NORMAL] if arr[Mesh.ARRAY_NORMAL] != null else PackedVector3Array()
		var st: PackedFloat32Array = arr[Mesh.ARRAY_TANGENT] if arr[Mesh.ARRAY_TANGENT] != null else PackedFloat32Array()
		var suv: PackedVector2Array = arr[Mesh.ARRAY_TEX_UV] if arr[Mesh.ARRAY_TEX_UV] != null else PackedVector2Array()
		var suv2: PackedVector2Array = arr[Mesh.ARRAY_TEX_UV2] if arr[Mesh.ARRAY_TEX_UV2] != null else PackedVector2Array()
		var sc: PackedColorArray = arr[Mesh.ARRAY_COLOR] if arr[Mesh.ARRAY_COLOR] != null else PackedColorArray()
		var si: PackedInt32Array = arr[Mesh.ARRAY_INDEX] if arr[Mesh.ARRAY_INDEX] != null else PackedInt32Array()

		var xform: Transform3D = e.xform
		var nbasis := xform.basis.inverse().transposed()
		var det_sign := -1.0 if xform.basis.determinant() < 0.0 else 1.0
		var tint: Color = e.tint
		var base := verts.size()
		for i in range(sv.size()):
			verts.append(xform * sv[i])
			var nn := (nbasis * (sn[i] if i < sn.size() else Vector3.UP)).normalized()
			norms.append(nn)
			if i * 4 + 3 < st.size():
				var lt := Vector3(st[i * 4], st[i * 4 + 1], st[i * 4 + 2])
				var wt := (xform.basis * lt)
				wt = (wt - nn * wt.dot(nn))
				if wt.length_squared() > 1e-8:
					wt = wt.normalized()
				else:
					wt = _fallback_tangent(nn)
				tangents.append(wt.x)
				tangents.append(wt.y)
				tangents.append(wt.z)
				tangents.append(st[i * 4 + 3] * det_sign)
			else:
				var ft := _fallback_tangent(nn)
				tangents.append(ft.x)
				tangents.append(ft.y)
				tangents.append(ft.z)
				tangents.append(1.0)
			uvs.append(suv[i] if i < suv.size() else Vector2.ZERO)
			uv2s.append(suv2[i] if i < suv2.size() else Vector2.ZERO)
			var c := sc[i] if i < sc.size() else Color.WHITE
			if sname == "buoy_wreck":
				# Preserve vertex alpha paint-survival mask while tinting RGB if custom tint provided
				cols.append(Color(c.r * tint.r, c.g * tint.g, c.b * tint.b, c.a))
			else:
				cols.append(Color(c.r * tint.r, c.g * tint.g, c.b * tint.b, c.a * tint.a))

		if si.is_empty():
			for i in range(sv.size()):
				indices.append(base + i)
		else:
			for idx in si:
				indices.append(base + idx)

	if verts.is_empty() or indices.is_empty():
		return null

	var out_arr := []
	out_arr.resize(Mesh.ARRAY_MAX)
	out_arr[Mesh.ARRAY_VERTEX] = verts
	out_arr[Mesh.ARRAY_NORMAL] = norms
	out_arr[Mesh.ARRAY_TANGENT] = tangents
	out_arr[Mesh.ARRAY_TEX_UV] = uvs
	out_arr[Mesh.ARRAY_TEX_UV2] = uv2s
	out_arr[Mesh.ARRAY_COLOR] = cols
	out_arr[Mesh.ARRAY_INDEX] = indices

	var importer := ImporterMesh.new()
	importer.add_surface(Mesh.PRIMITIVE_TRIANGLES, out_arr, [], {}, mat, sname)
	importer.generate_lods(PROP_LOD_MERGE_DEG, 0.0, [])
	var mesh := importer.get_mesh()
	mesh.surface_set_name(0, sname)
	if mat != null:
		mesh.surface_set_material(0, mat)
	return mesh


func _build_micro_debris(root: Node3D, micro_root: Node3D, mesh_dir: String, half: float, specs: Array, sample_fn: Callable) -> int:
	var debris_mat := _load_material(DEBRIS_MATERIAL_PATH)
	var total := 0
	for spec in specs:
		var kit: String = spec.kit
		var info := get_manifest(kit)
		if info.is_empty():
			continue
		var mesh := _load_mesh(info.path)
		if mesh == null:
			continue
		var quad_xforms: Array = [[], [], [], []]
		var quad_colors: Array = [[], [], [], []]
		var rng := RandomNumberGenerator.new()
		rng.seed = int(spec.get("seed", 42))
		var target_count: int = int(round(float(spec.get("count", 160)) * 1.20))
		var min_y: float = float(spec.get("min_y", -0.35))
		var max_y: float = float(spec.get("max_y", 2.0))
		var min_scale: float = float(spec.get("min_scale", 0.7)) * 1.08
		var max_scale: float = float(spec.get("max_scale", 1.45)) * 1.15
		var max_slope: float = float(spec.get("max_slope", 0.35))
		var wrack_bias: float = float(spec.get("wrack_bias", 0.0))
		var placed := 0
		var attempts := target_count * 45
		for _a in range(attempts):
			if placed >= target_count:
				break
			var x := rng.randf_range(-half + 16.0, half - 16.0)
			var z := rng.randf_range(-half + 16.0, half - 16.0)
			var s: Dictionary = sample_fn.call(x, z)
			var y: float = float(s.y)
			if y < min_y or y > max_y:
				continue
			if float(s.color.r) > 0.55:
				continue
			if wrack_bias > 0.0 and float(s.color.a) < wrack_bias * rng.randf():
				continue
			var n := _sample_normal(x, z, sample_fn)
			if n.y < 1.0 - max_slope:
				continue
			var sc := rng.randf_range(min_scale, max_scale)
			var b := _align_to_normal(n) * Basis(Vector3.UP, rng.randf_range(0.0, TAU))
			b = b.scaled(Vector3(sc, sc * rng.randf_range(0.85, 1.15), sc))
			var xf := Transform3D(b, Vector3(x, y - 0.012, z))
			var q_idx := (0 if z < 0.0 else 2) + (0 if x < 0.0 else 1)
			var shade := rng.randf_range(0.82, 1.14)
			quad_xforms[q_idx].append(xf)
			quad_colors[q_idx].append(Color(shade, shade * rng.randf_range(0.95, 1.03), shade * rng.randf_range(0.92, 1.04), 1.0))
			placed += 1

		var vis_end: float = maxf(54.0, float(spec.get("vis_end", 54.0)))
		for q_idx in range(4):
			var arr: Array = quad_xforms[q_idx]
			if arr.is_empty():
				continue
			var mm := _pack_multimesh(mesh, arr, quad_colors[q_idx])
			var mname := "%s_%s" % [QUADRANT_NAMES[q_idx], _to_pascal(kit)]
			var mm_path := mesh_dir.path_join("micro_" + mname.to_lower() + ".res")
			_save_res(mm, mm_path, true)
			var mmi := MultiMeshInstance3D.new()
			mmi.name = mname
			mmi.multimesh = load(mm_path)
			mmi.material_override = debris_mat
			mmi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			mmi.visibility_range_end = vis_end
			mmi.visibility_range_end_margin = 6.0
			_add_owned(root, micro_root, mmi)
			total += arr.size()
	return total


# Pack MultiMesh.buffer directly because set_instance_transform() is a no-op under --headless RenderingServerDummy.
func _pack_multimesh(mesh: ArrayMesh, xforms: Array, colors: Array) -> MultiMesh:
	var use_col := not colors.is_empty()
	var stride := 16 if use_col else 12
	var buf := PackedFloat32Array()
	buf.resize(xforms.size() * stride)
	var mesh_aabb := mesh.get_aabb()
	var bounds := AABB()
	var has_bounds := false
	for i in range(xforms.size()):
		var xf: Transform3D = xforms[i]
		var base := i * stride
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
		if use_col:
			var c: Color = colors[i]
			buf[base + 12] = c.r
			buf[base + 13] = c.g
			buf[base + 14] = c.b
			buf[base + 15] = c.a
		var inst_aabb := xf * mesh_aabb
		bounds = inst_aabb if not has_bounds else bounds.merge(inst_aabb)
		has_bounds = true
	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.use_colors = use_col
	mm.mesh = mesh
	mm.instance_count = xforms.size()
	mm.buffer = buf
	if has_bounds:
		mm.custom_aabb = bounds
	return mm


func _write_chart_tres(spec: Dictionary, soundings_path: String, scene_path: String, shoreline: PackedVector2Array) -> void:
	var id: String = spec.id
	var center: Vector2 = spec.center
	var gsize: int = int(spec.grid_size)
	var half := float(gsize) * 0.5
	var bounds := Rect2(center.x - half, center.y - half, float(gsize), float(gsize))
	var landing: Vector3 = Vector3(center.x + spec.landing_local.x, spec.landing_local.y, center.y + spec.landing_local.z)
	var mooring: Vector3 = Vector3(center.x + spec.mooring_local.x, spec.mooring_local.y, center.y + spec.mooring_local.z)
	var hlod_profile := "res://world/voyage/island_hlod/%s_profile.tres" % id
	var hlod_far := "res://world/voyage/island_hlod/%s_far.scn" % id
	var has_hlod := FileAccess.file_exists(hlod_profile) and FileAccess.file_exists(hlod_far)

	var shore_nums := PackedStringArray()
	for p in shoreline:
		shore_nums.append("%.3f, %.3f" % [p.x, p.y])

	var lines := PackedStringArray([
		'[gd_resource type="Resource" script_class="VoyageCoastDefinition" format=3]',
		'',
		'[ext_resource type="Script" path="res://world/voyage/VoyageCoastDefinition.cs" id="coast"]',
		'[ext_resource type="Script" path="res://world/weather/CoastSurveyGrid.cs" id="survey_grid"]',
		'[ext_resource type="Image" path="%s" id="soundings"]' % soundings_path,
	])
	if has_hlod:
		lines.append('[ext_resource type="Resource" path="%s" id="hlod"]' % hlod_profile)
	lines.append_array([
		'',
		'[sub_resource type="Resource" id="grid"]',
		'script = ExtResource("survey_grid")',
		'Size = Vector2i(%d, %d)' % [gsize, gsize],
		'CellMeters = 1',
		'',
		'[resource]',
		'script = ExtResource("coast")',
		'Id = "%s"' % id,
		'DisplayName = "%s"' % spec.display_name,
		'BeaconCallsign = "%s"' % spec.callsign,
		'Center = Vector2(%.3f, %.3f)' % [center.x, center.y],
		'CoastalBounds = Rect2(%.3f, %.3f, %.3f, %.3f)' % [bounds.position.x, bounds.position.y, bounds.size.x, bounds.size.y],
		'Shoreline = PackedVector2Array(%s)' % ", ".join(shore_nums),
		'SecondaryShoreline = PackedVector2Array()',
		'Soundings = ExtResource("soundings")',
		'SoundingsGrid = SubResource("grid")',
		'WaterlineHeightPath = "%s"' % spec.out_dir.path_join(id + "_waterline.res"),
		'WaterlineGrid = SubResource("grid")',
		'Landing = Vector3(%.3f, %.3f, %.3f)' % [landing.x, landing.y, landing.z],
		'Mooring = Vector3(%.3f, %.3f, %.3f)' % [mooring.x, mooring.y, mooring.z],
		'Heading = %.5f' % float(spec.get("heading", 0.0)),
		'CollisionAndTerrain = "%s"' % scene_path,
		'Facilities = ""',
	])
	if has_hlod:
		lines.append('Proxy = "%s"' % hlod_far)
		lines.append('VisualLod = ExtResource("hlod")')
	else:
		lines.append('Proxy = ""')

	var chart_path: String = spec.out_dir.path_join(id + "_chart.tres")
	var f := FileAccess.open(chart_path, FileAccess.WRITE)
	assert(f != null, "Cannot write " + chart_path)
	f.store_string("\n".join(lines) + "\n")
	f.close()


func _sample_normal(x: float, z: float, sample_fn: Callable) -> Vector3:
	var eps := 0.55
	var y_xp: float = float(sample_fn.call(x + eps, z).y)
	var y_xm: float = float(sample_fn.call(x - eps, z).y)
	var y_zp: float = float(sample_fn.call(x, z + eps).y)
	var y_zm: float = float(sample_fn.call(x, z - eps).y)
	return Vector3(y_xm - y_xp, 2.0 * eps, y_zm - y_zp).normalized()


func _align_to_normal(up: Vector3) -> Basis:
	var axis := Vector3.UP.cross(up)
	if axis.length_squared() < 1e-6:
		return Basis.IDENTITY
	var angle := acos(clampf(Vector3.UP.dot(up), -1.0, 1.0))
	return Basis(axis.normalized(), angle)


func _load_mesh(path: String) -> ArrayMesh:
	if _mesh_cache.has(path):
		return _mesh_cache[path]
	var m := load(path) as ArrayMesh
	_mesh_cache[path] = m
	return m


func _load_material(path: String) -> Material:
	if ResourceLoader.exists(path):
		return load(path) as Material
	return null


func _infer_surface_key(path: String) -> String:
	if "/buoys/" in path:
		return "buoy_wreck"
	if "/nets/" in path:
		return "torn_net"
	if "/micro/" in path:
		return "debris"
	return "driftwood"


func _add_owned(owner_root: Node, parent: Node, child: Node) -> void:
	parent.add_child(child)
	child.owner = owner_root


func _save_res(res: Resource, path: String, compress: bool) -> void:
	var flags := ResourceSaver.FLAG_COMPRESS if compress else 0
	var err := ResourceSaver.save(res, path, flags)
	assert(err == OK, "Failed to save " + path + ": " + error_string(err))


func _fallback_tangent(n: Vector3) -> Vector3:
	var ref := Vector3.RIGHT if absf(n.x) < 0.85 else Vector3.FORWARD
	return (ref - n * ref.dot(n)).normalized()


func _to_pascal(s: String) -> String:
	var parts := s.split("_")
	var out := ""
	for p in parts:
		if not p.is_empty():
			out += p[0].to_upper() + p.substr(1)
	return out
