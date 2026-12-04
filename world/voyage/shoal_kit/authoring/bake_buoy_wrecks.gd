extends SceneTree
## Deterministic kitbasher and deconstructor for crescent shoal buoy wrecks.
## Loads real voyage buoy (.res) and harbour (.gltf) geometry, applies organic
## structural damage, sculpts heavy stud-link anchor chains and barnacle belts,
## bakes maritime pigment + AO + paint-survival vertex colors, generates LODs,
## and writes compressed ArrayMesh resources plus buoy_manifest.json.

const BUOY_MESH_DIR := "res://world/voyage/marks/models/meshes/"
const HARBOUR_MODEL_DIR := "res://world/harbour/models/"
const OUTPUT_MESH_DIR := "res://world/voyage/shoal_kit/meshes/buoys/"
const MANIFEST_PATH := "res://world/voyage/shoal_kit/meshes/buoy_manifest.json"
const MATERIAL_BUOY_WRECK := "res://world/voyage/shoal_kit/materials/shoal_buoy_wreck.tres"
const MATERIAL_ROPE_TIMBER := "res://world/voyage/shoal_kit/materials/shoal_rope_timber.tres"

const SURFACE_BUOY_WRECK := "buoy_wreck"
const SURFACE_ROPE_TIMBER := "rope_timber"
const LOD_NORMAL_MERGE_DEGREES := 25.0
const SMOOTH_NORMAL_DEGREES := 48.0
const METRIC_UV_SCALE := 0.50

# Maritime pigment contract for shoal_buoy_wreck.gdshader:
# RGB = base maritime paint/material pigment (modulated by baked vertex AO).
# A   = paint survival mask (0.85-1.0 painted hull/tower; 0.0-0.15 bare steel/rust/rubber/dents).
# Note: shoal_buoy_wreck.gdshader classifies low-alpha vertices with linear luma < 0.058 as
# non-metallic rubber (is_rubber). Keep rubber strictly dark charcoal and bare steel/rust above
# that luma band so chains, fittings, and dents receive metallic rust response instead of rubber.
const COL_IRON_RED := Color(0.56, 0.25, 0.21, 0.92)
const COL_IRON_RED_WORN := Color(0.50, 0.23, 0.19, 0.72)
const COL_SEA_GREEN := Color(0.24, 0.37, 0.31, 0.92)
const COL_AMBER_YELLOW := Color(0.68, 0.52, 0.23, 0.92)
const COL_WARM_OCHRE := Color(0.64, 0.43, 0.26, 0.90)
const COL_FADED_WHITE := Color(0.74, 0.72, 0.66, 0.80)
const COL_BARE_STEEL := Color(0.36, 0.27, 0.22, 0.08)
const COL_DARK_RUST := Color(0.34, 0.21, 0.15, 0.03)
const COL_WARM_RUST := Color(0.42, 0.25, 0.16, 0.06)
const COL_RUBBER := Color(0.14, 0.15, 0.16, 0.03)
const COL_TAR_BAND := Color(0.16, 0.17, 0.17, 0.16)
const COL_LAMP_GLASS := Color(0.42, 0.48, 0.44, 0.35)
const COL_BRONZE_BELL := Color(0.45, 0.37, 0.24, 0.18)
const COL_BARNACLE := Color(0.66, 0.65, 0.58, 0.12)
# shoal_rope_timber.gdshader multiplies albedo_map * COLOR.rgb directly and splits UV.y into
# [0.0, 0.5) tarred vertical timber and [0.5, 1.0] horizontal braided rope.
const COL_CRATE_TIMBER := Color(0.70, 0.65, 0.58, 1.0)
const COL_CRATE_SLAT := Color(0.80, 0.74, 0.65, 1.0)
const COL_HEMP_ROPE := Color(0.84, 0.77, 0.65, 1.0)

var _materials: Dictionary = {}
var _has_rope_timber_mat := false
var _had_load_error := false


class PartMesh extends RefCounted:
	var vertices := PackedVector3Array()
	var normals := PackedVector3Array()
	var uvs := PackedVector2Array()
	var colors := PackedColorArray()
	var indices := PackedInt32Array()
	var surface_key: String = SURFACE_BUOY_WRECK

	func _init(p_surface_key: String = SURFACE_BUOY_WRECK) -> void:
		surface_key = p_surface_key

	func is_empty() -> bool:
		return vertices.is_empty() or indices.size() < 3

	func append_part(other: PartMesh) -> void:
		if other.is_empty():
			return
		var base := vertices.size()
		vertices.append_array(other.vertices)
		normals.append_array(other.normals)
		uvs.append_array(other.uvs)
		colors.append_array(other.colors)
		var old_idx_count := indices.size()
		indices.resize(old_idx_count + other.indices.size())
		for i: int in range(other.indices.size()):
			indices[old_idx_count + i] = other.indices[i] + base

	func add_vertex(pos: Vector3, normal: Vector3, uv: Vector2, col: Color) -> int:
		var idx := vertices.size()
		vertices.append(pos)
		normals.append(normal)
		uvs.append(uv)
		colors.append(col)
		return idx

	func add_triangle_cw(a: int, b: int, c: int) -> void:
		indices.append(a)
		indices.append(b)
		indices.append(c)


func _initialize() -> void:
	var exit_code := _run()
	quit(exit_code)


func _run() -> int:
	if not _load_materials():
		return 1
	var dir_err := DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(OUTPUT_MESH_DIR))
	if dir_err != OK:
		push_error("Cannot create output directory '%s': %s" % [OUTPUT_MESH_DIR, error_string(dir_err)])
		return 1

	var builders: Array[Dictionary] = [
		{"name": "wreck_bell_tilted_red", "fn": Callable(self, "_build_wreck_bell_tilted_red")},
		{"name": "wreck_bell_tilted_green", "fn": Callable(self, "_build_wreck_bell_tilted_green")},
		{"name": "wreck_bell_hull_buried", "fn": Callable(self, "_build_wreck_bell_hull_buried")},
		{"name": "wreck_bell_truss_snapped", "fn": Callable(self, "_build_wreck_bell_truss_snapped")},
		{"name": "wreck_spar_beached", "fn": Callable(self, "_build_wreck_spar_beached")},
		{"name": "wreck_spar_upright_lean", "fn": Callable(self, "_build_wreck_spar_upright_lean")},
		{"name": "wreck_drum_crushed", "fn": Callable(self, "_build_wreck_drum_crushed")},
		{"name": "wreck_drum_tire_loose", "fn": Callable(self, "_build_wreck_drum_tire_loose")},
		{"name": "wreck_warning_can", "fn": Callable(self, "_build_wreck_warning_can")},
		{"name": "wreck_chain_drag", "fn": Callable(self, "_build_wreck_chain_drag")},
		{"name": "wreck_harbour_cluster", "fn": Callable(self, "_build_wreck_harbour_cluster")},
	]

	var manifest_meshes: Array = []
	for item: Dictionary in builders:
		var mesh_name: String = item["name"]
		var build_fn: Callable = item["fn"]
		var spec: Dictionary = build_fn.call()
		if _had_load_error or spec.is_empty():
			push_error("Failed to build wreck mesh '%s'." % mesh_name)
			return 1
		var entry := _bake_and_save_wreck(mesh_name, spec)
		if entry.is_empty():
			return 1
		manifest_meshes.append(entry)
		print("  [OK] %-26s tris=%-4d lods=%d surfs=%d perches=%d" % [
			mesh_name, entry["triangles_lod0"], entry["lod_count"],
			entry["surface_count"], (entry["perches"] as Array).size()
		])

	var manifest_materials := {SURFACE_BUOY_WRECK: MATERIAL_BUOY_WRECK}
	if _has_rope_timber_mat:
		manifest_materials[SURFACE_ROPE_TIMBER] = MATERIAL_ROPE_TIMBER
	var manifest := {
		"version": 1,
		"generator": "res://world/voyage/shoal_kit/authoring/bake_buoy_wrecks.gd",
		"materials": manifest_materials,
		"meshes": manifest_meshes,
	}
	if not _write_manifest(manifest):
		return 1
	print("Wrote buoy manifest (%d meshes) to %s" % [manifest_meshes.size(), MANIFEST_PATH])
	return 0


func _load_materials() -> bool:
	if not ResourceLoader.exists(MATERIAL_BUOY_WRECK):
		push_error("Required buoy wreck material is missing: %s" % MATERIAL_BUOY_WRECK)
		return false
	var wreck_mat := ResourceLoader.load(MATERIAL_BUOY_WRECK) as Material
	if wreck_mat == null:
		push_error("Failed to load buoy wreck material as Material: %s" % MATERIAL_BUOY_WRECK)
		return false
	_materials[SURFACE_BUOY_WRECK] = wreck_mat

	if ResourceLoader.exists(MATERIAL_ROPE_TIMBER):
		var rope_mat := ResourceLoader.load(MATERIAL_ROPE_TIMBER) as Material
		if rope_mat != null:
			_materials[SURFACE_ROPE_TIMBER] = rope_mat
			_has_rope_timber_mat = true
	return true


func _resolve_rope_surface() -> String:
	return SURFACE_ROPE_TIMBER if _has_rope_timber_mat else SURFACE_BUOY_WRECK


# ---------------------------------------------------------------------------
# Asset Loaders (.res ArrayMesh and .gltf PackedScene / GLTFDocument fallback)
# ---------------------------------------------------------------------------

func _load_res_part(
	file_name: String,
	palette: Dictionary,
	default_color: Color,
	surface_key: String = SURFACE_BUOY_WRECK,
	uv_mult: Vector2 = Vector2.ONE,
	tri_filter: Callable = Callable()
) -> PartMesh:
	var path := BUOY_MESH_DIR + file_name
	var mesh := ResourceLoader.load(path) as Mesh
	if mesh == null:
		_had_load_error = true
		push_error("Required buoy mesh asset missing or unreadable: %s" % path)
		return PartMesh.new(surface_key)
	var out := PartMesh.new(surface_key)
	_extract_mesh_into_part(mesh, Transform3D.IDENTITY, palette, default_color, uv_mult, tri_filter, out)
	return out


func _load_gltf_scene_root(file_name: String) -> Node:
	var res_path := HARBOUR_MODEL_DIR + file_name
	if ResourceLoader.exists(res_path):
		var packed := ResourceLoader.load(res_path) as PackedScene
		if packed != null:
			return packed.instantiate()
	var doc := GLTFDocument.new()
	var state := GLTFState.new()
	var abs_path := ProjectSettings.globalize_path(res_path)
	var err := doc.append_from_file(abs_path, state)
	if err != OK:
		push_error("Failed to load glTF '%s' via GLTFDocument: %s" % [res_path, error_string(err)])
		return null
	return doc.generate_scene(state)


func _load_gltf_parts(
	file_name: String,
	palette: Dictionary,
	default_color: Color,
	surface_by_tag: Dictionary = {}
) -> Dictionary:
	var root := _load_gltf_scene_root(file_name)
	if root == null:
		_had_load_error = true
		push_error("Required harbour glTF missing or unreadable: %s" % file_name)
		return {}
	var buckets: Dictionary = {}
	_collect_gltf_node(root, Transform3D.IDENTITY, palette, default_color, surface_by_tag, buckets)
	root.free()
	return buckets


func _collect_gltf_node(
	node: Node,
	parent_xform: Transform3D,
	palette: Dictionary,
	default_color: Color,
	surface_by_tag: Dictionary,
	buckets: Dictionary
) -> void:
	var local_xform := parent_xform
	if node is Node3D:
		local_xform = parent_xform * (node as Node3D).transform

	var mesh: Mesh = null
	if node is MeshInstance3D:
		mesh = (node as MeshInstance3D).mesh
	elif node is ImporterMeshInstance3D:
		var imp := (node as ImporterMeshInstance3D).mesh
		if imp != null:
			mesh = imp.get_mesh()

	if mesh != null:
		for s: int in range(mesh.get_surface_count()):
			var tag := _surface_tag(mesh, s)
			var surf_key: String = surface_by_tag.get(tag, SURFACE_BUOY_WRECK)
			if surf_key == SURFACE_ROPE_TIMBER and not _has_rope_timber_mat:
				surf_key = SURFACE_BUOY_WRECK
			if not buckets.has(surf_key):
				buckets[surf_key] = PartMesh.new(surf_key)
			var part: PartMesh = buckets[surf_key]
			var col: Color = palette.get(tag, default_color)
			_extract_surface_into_part(mesh, s, local_xform, col, Vector2.ONE, Callable(), part)

	for child: Node in node.get_children():
		_collect_gltf_node(child, local_xform, palette, default_color, surface_by_tag, buckets)


func _surface_tag(mesh: Mesh, surface_idx: int) -> String:
	var sname: String = mesh.surface_get_name(surface_idx) if mesh is ArrayMesh else ""
	if not sname.is_empty():
		return sname
	var mat := mesh.surface_get_material(surface_idx)
	if mat != null and not mat.resource_name.is_empty():
		return mat.resource_name
	return ""


func _extract_mesh_into_part(
	mesh: Mesh,
	xform: Transform3D,
	palette: Dictionary,
	default_color: Color,
	uv_mult: Vector2,
	tri_filter: Callable,
	out: PartMesh
) -> void:
	for s: int in range(mesh.get_surface_count()):
		var tag := _surface_tag(mesh, s)
		var col: Color = palette.get(tag, default_color)
		_extract_surface_into_part(mesh, s, xform, col, uv_mult, tri_filter, out)


func _extract_surface_into_part(
	mesh: Mesh,
	surface_idx: int,
	xform: Transform3D,
	tint: Color,
	uv_mult: Vector2,
	tri_filter: Callable,
	out: PartMesh
) -> void:
	var arrays: Array = mesh.surface_get_arrays(surface_idx)
	if arrays.size() != Mesh.ARRAY_MAX or arrays[Mesh.ARRAY_VERTEX] == null:
		return
	var src_verts: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	if src_verts.is_empty():
		return
	var src_norms := PackedVector3Array()
	if arrays[Mesh.ARRAY_NORMAL] is PackedVector3Array and (arrays[Mesh.ARRAY_NORMAL] as PackedVector3Array).size() == src_verts.size():
		src_norms = arrays[Mesh.ARRAY_NORMAL]
	var src_uvs := PackedVector2Array()
	if arrays[Mesh.ARRAY_TEX_UV] is PackedVector2Array and (arrays[Mesh.ARRAY_TEX_UV] as PackedVector2Array).size() == src_verts.size():
		src_uvs = arrays[Mesh.ARRAY_TEX_UV]
	var src_cols := PackedColorArray()
	if arrays[Mesh.ARRAY_COLOR] is PackedColorArray and (arrays[Mesh.ARRAY_COLOR] as PackedColorArray).size() == src_verts.size():
		src_cols = arrays[Mesh.ARRAY_COLOR]

	var src_idx := PackedInt32Array()
	if arrays[Mesh.ARRAY_INDEX] is PackedInt32Array and not (arrays[Mesh.ARRAY_INDEX] as PackedInt32Array).is_empty():
		src_idx = arrays[Mesh.ARRAY_INDEX]
	else:
		src_idx.resize(src_verts.size())
		for i: int in range(src_verts.size()):
			src_idx[i] = i

	var normal_basis := xform.basis.inverse().transposed()
	var remap := PackedInt32Array()
	remap.resize(src_verts.size())
	remap.fill(-1)

	var flip_winding := xform.basis.determinant() < 0.0
	for t: int in range(0, src_idx.size() - 2, 3):
		var ia := src_idx[t]
		var ib := src_idx[t + (2 if flip_winding else 1)]
		var ic := src_idx[t + (1 if flip_winding else 2)]
		var va := xform * src_verts[ia]
		var vb := xform * src_verts[ib]
		var vc := xform * src_verts[ic]
		if tri_filter.is_valid() and not bool(tri_filter.call(va, vb, vc)):
			continue
		if (vc - va).cross(vb - va).length_squared() < 1e-12:
			continue
		var tri_in := [ia, ib, ic]
		var tri_pos := [va, vb, vc]
		var tri_out := [0, 0, 0]
		for corner: int in range(3):
			var si: int = tri_in[corner]
			if remap[si] == -1:
				var pos: Vector3 = tri_pos[corner]
				var nrm := Vector3.UP
				if not src_norms.is_empty():
					nrm = _safe_norm(normal_basis * src_norms[si], Vector3.UP)
				else:
					nrm = _safe_norm((vc - va).cross(vb - va), Vector3.UP)
				var uv := _box_uv(pos, nrm) if src_uvs.is_empty() else (src_uvs[si] * uv_mult)
				var col := tint
				if not src_cols.is_empty():
					var sc := src_cols[si]
					col = Color(tint.r * sc.r, tint.g * sc.g, tint.b * sc.b, tint.a)
				remap[si] = out.add_vertex(pos, nrm, uv, col)
			tri_out[corner] = remap[si]
		out.add_triangle_cw(tri_out[0], tri_out[1], tri_out[2])


# ---------------------------------------------------------------------------
# Mesh Deformation, Subdivision, Clipping & Baking Operators
# ---------------------------------------------------------------------------

func _subdivide_long_edges(part: PartMesh, max_edge_len: float, max_passes: int = 2) -> void:
	var max_sq := max_edge_len * max_edge_len
	for _pass: int in range(max_passes):
		var new_idx: Array[int] = []
		var split_any := false
		for t: int in range(0, part.indices.size() - 2, 3):
			var i0 := part.indices[t]
			var i1 := part.indices[t + 1]
			var i2 := part.indices[t + 2]
			var v0 := part.vertices[i0]
			var v1 := part.vertices[i1]
			var v2 := part.vertices[i2]
			var d01 := v0.distance_squared_to(v1)
			var d12 := v1.distance_squared_to(v2)
			var d20 := v2.distance_squared_to(v0)
			if d01 <= max_sq and d12 <= max_sq and d20 <= max_sq:
				_push_tri(new_idx, i0, i1, i2)
				continue
			split_any = true
			if d01 >= d12 and d01 >= d20:
				var m := _lerp_vertex(part, i0, i1, 0.5)
				_push_tri(new_idx, i0, m, i2)
				_push_tri(new_idx, m, i1, i2)
			elif d12 >= d01 and d12 >= d20:
				var m := _lerp_vertex(part, i1, i2, 0.5)
				_push_tri(new_idx, i0, i1, m)
				_push_tri(new_idx, i0, m, i2)
			else:
				var m := _lerp_vertex(part, i2, i0, 0.5)
				_push_tri(new_idx, i0, i1, m)
				_push_tri(new_idx, m, i1, i2)
		part.indices = PackedInt32Array(new_idx)
		if not split_any:
			break


func _lerp_vertex(part: PartMesh, ia: int, ib: int, t: float) -> int:
	var pos := part.vertices[ia].lerp(part.vertices[ib], t)
	var nrm := _safe_norm(part.normals[ia].lerp(part.normals[ib], t), Vector3.UP)
	var uv := part.uvs[ia].lerp(part.uvs[ib], t)
	var col := part.colors[ia].lerp(part.colors[ib], t)
	return part.add_vertex(pos, nrm, uv, col)


func _transform_part(part: PartMesh, xform: Transform3D) -> void:
	var normal_basis := xform.basis.inverse().transposed()
	for i: int in range(part.vertices.size()):
		part.vertices[i] = xform * part.vertices[i]
		part.normals[i] = _safe_norm(normal_basis * part.normals[i], Vector3.UP)


func _apply_dent(
	part: PartMesh,
	center: Vector3,
	push_dir: Vector3,
	rad_a: float,
	rad_b: float,
	depth: float,
	seed: float
) -> void:
	var dir := _safe_norm(push_dir, Vector3.DOWN)
	var ref := Vector3.UP if absf(dir.y) < 0.85 else Vector3.RIGHT
	var ax := _safe_norm(ref.cross(dir), Vector3.RIGHT)
	var ay := _safe_norm(dir.cross(ax), Vector3.FORWARD)
	var depth_rad := maxf(rad_a, rad_b) * 1.15

	for i: int in range(part.vertices.size()):
		var rel := part.vertices[i] - center
		var lx := rel.dot(ax) / rad_a
		var ly := rel.dot(ay) / rad_b
		var lz := rel.dot(dir) / depth_rad
		var r := sqrt(lx * lx + ly * ly + lz * lz * 0.45)
		if r >= 1.12:
			continue
		var crinkle := 0.88 + 0.22 * sin(lx * 5.2 + seed) * cos(ly * 4.7 - seed * 1.3)
		var inward := 0.0
		if r < 0.82:
			var t := 1.0 - r / 0.82
			inward = t * t * (3.0 - 2.0 * t) * depth * crinkle
		else:
			var rim_t := (r - 0.82) / 0.30
			inward = -sin(rim_t * PI) * depth * 0.11
		part.vertices[i] += dir * inward
		if r < 0.88:
			var impact := clampf(1.0 - r / 0.88, 0.0, 1.0)
			var c := part.colors[i]
			var ao := lerpf(1.0, 0.62, impact * impact)
			if part.surface_key == SURFACE_ROPE_TIMBER:
				part.colors[i] = Color(c.r * ao, c.g * ao, c.b * ao, c.a)
			else:
				var stripped_alpha := c.a * (1.0 - smoothstep(0.12, 0.68, impact) * 0.94)
				var rust_mix := smoothstep(0.28, 0.85, impact) * 0.48
				var tinted := c.lerp(COL_DARK_RUST, rust_mix)
				part.colors[i] = Color(tinted.r * ao, tinted.g * ao, tinted.b * ao, minf(c.a, stripped_alpha))


func _apply_kink_bend(
	part: PartMesh,
	pivot: Vector3,
	bend_axis: Vector3,
	along_axis: Vector3,
	start_dist: float,
	span: float,
	angle_rad: float
) -> void:
	var axis := _safe_norm(bend_axis, Vector3.FORWARD)
	var along := _safe_norm(along_axis, Vector3.UP)
	var full_rot := Basis(axis, angle_rad)
	for i: int in range(part.vertices.size()):
		var rel := part.vertices[i] - pivot
		var h := rel.dot(along)
		if h <= start_dist:
			continue
		var frac := clampf((h - start_dist) / maxf(span, 0.001), 0.0, 1.0)
		var local_angle := angle_rad * (frac * frac * (3.0 - 2.0 * frac)) if frac < 1.0 else angle_rad
		var rot := Basis(axis, local_angle) if frac < 1.0 else full_rot
		var hinge := pivot + along * (start_dist + span * 0.5)
		part.vertices[i] = hinge + rot * (part.vertices[i] - hinge)
		part.normals[i] = _safe_norm(rot * part.normals[i], Vector3.UP)
		if frac > 0.05 and frac < 0.95:
			var kink_wear := sin(frac * PI)
			var c := part.colors[i]
			part.colors[i] = Color(c.r * lerpf(1.0, 0.78, kink_wear), c.g * lerpf(1.0, 0.78, kink_wear), c.b * lerpf(1.0, 0.78, kink_wear), c.a * lerpf(1.0, 0.12, kink_wear))


func _apply_lateral_buckle(part: PartMesh, y_min: float, y_max: float, bow_vec: Vector3) -> void:
	var inv_span := 1.0 / maxf(y_max - y_min, 0.001)
	for i: int in range(part.vertices.size()):
		var v := part.vertices[i]
		if v.y <= y_min or v.y >= y_max:
			continue
		var t := (v.y - y_min) * inv_span
		var w := sin(t * PI)
		part.vertices[i] = v + bow_vec * (w * w)


func _apply_warp_noise(part: PartMesh, amplitude: float, freq: float, seed: float) -> void:
	for i: int in range(part.vertices.size()):
		var v := part.vertices[i]
		var wx := sin(v.y * freq + v.z * freq * 0.73 + seed)
		var wy := cos(v.x * freq * 0.87 - v.z * freq + seed * 1.7)
		var wz := sin(v.x * freq * 0.91 + v.y * freq * 0.64 - seed * 2.3)
		part.vertices[i] = v + Vector3(wx, wy, wz) * amplitude


func _clip_jagged(part: PartMesh, eval_fn: Callable, rim_color: Color = COL_DARK_RUST) -> void:
	var kept_idx: Array[int] = []
	var vals := PackedFloat32Array()
	vals.resize(part.vertices.size())
	for i: int in range(part.vertices.size()):
		vals[i] = float(eval_fn.call(part.vertices[i]))

	for t: int in range(0, part.indices.size() - 2, 3):
		var ids := [part.indices[t], part.indices[t + 1], part.indices[t + 2]]
		var ds := [vals[ids[0]], vals[ids[1]], vals[ids[2]]]
		var ins := [ds[0] <= 0.0, ds[1] <= 0.0, ds[2] <= 0.0]
		var count := (1 if ins[0] else 0) + (1 if ins[1] else 0) + (1 if ins[2] else 0)
		if count == 0:
			continue
		if count == 3:
			_push_tri(kept_idx, ids[0], ids[1], ids[2])
			continue
		if count == 1:
			var rot := 0 if ins[0] else (1 if ins[1] else 2)
			var a: int = ids[rot]
			var b: int = ids[(rot + 1) % 3]
			var c: int = ids[(rot + 2) % 3]
			var da: float = ds[rot]
			var db: float = ds[(rot + 1) % 3]
			var dc: float = ds[(rot + 2) % 3]
			var ab := _clip_edge_vertex(part, a, b, da, db, rim_color)
			var ac := _clip_edge_vertex(part, a, c, da, dc, rim_color)
			_push_tri(kept_idx, a, ab, ac)
		else:
			var out_rot := 0 if not ins[0] else (1 if not ins[1] else 2)
			var a: int = ids[(out_rot + 1) % 3]
			var b: int = ids[(out_rot + 2) % 3]
			var c: int = ids[out_rot]
			var da: float = ds[(out_rot + 1) % 3]
			var db: float = ds[(out_rot + 2) % 3]
			var dc: float = ds[out_rot]
			var bc := _clip_edge_vertex(part, b, c, db, dc, rim_color)
			var ac := _clip_edge_vertex(part, a, c, da, dc, rim_color)
			_push_tri(kept_idx, a, b, bc)
			_push_tri(kept_idx, a, bc, ac)
	part.indices = PackedInt32Array(kept_idx)


func _clip_edge_vertex(part: PartMesh, ia: int, ib: int, da: float, db: float, rim_color: Color) -> int:
	var denom := da - db
	var clamped := clampf((da / denom) if absf(denom) > 1e-12 else 0.5, 0.0, 1.0)
	var pos := part.vertices[ia].lerp(part.vertices[ib], clamped)
	var nrm := _safe_norm(part.normals[ia].lerp(part.normals[ib], clamped), Vector3.UP)
	var uv := part.uvs[ia].lerp(part.uvs[ib], clamped)
	return part.add_vertex(pos, nrm, uv, rim_color)


func _remap_rope_timber_uvs(part: PartMesh, is_rope: bool) -> void:
	# shoal_rope_timber.gdshader splits UV.y into [0.0, 0.5) tarred vertical timber
	# and [0.5, 1.0] horizontal braided rope. pingpong() avoids seam wrap discontinuity.
	var v_base := 0.54 if is_rope else 0.04
	for i: int in range(part.uvs.size()):
		var uv := part.uvs[i]
		part.uvs[i] = Vector2(uv.x, v_base + pingpong(absf(uv.y), 1.0) * 0.42)


# ---------------------------------------------------------------------------
# Procedural Maritime Detail Sculptors (Exact Godot CW Winding)
# ---------------------------------------------------------------------------

func _add_quad_cw(
	part: PartMesh,
	p00: Vector3,
	p10: Vector3,
	p11: Vector3,
	p01: Vector3,
	uv00: Vector2,
	uv10: Vector2,
	uv11: Vector2,
	uv01: Vector2,
	col: Color
) -> void:
	# Caller passes CCW quad vertices (p10 - p00) x (p01 - p00) pointing outward;
	# Godot ArrayMesh front faces are CW, so emit (p00, p01, p11) and (p00, p11, p10).
	var n := _safe_norm((p10 - p00).cross(p01 - p00), Vector3.UP)
	var i00 := part.add_vertex(p00, n, uv00, col)
	var i10 := part.add_vertex(p10, n, uv10, col)
	var i11 := part.add_vertex(p11, n, uv11, col)
	var i01 := part.add_vertex(p01, n, uv01, col)
	part.add_triangle_cw(i00, i01, i11)
	part.add_triangle_cw(i00, i11, i10)


func _add_prism_tube(
	part: PartMesh,
	a: Vector3,
	b: Vector3,
	r_start: float,
	r_end: float,
	sides: int,
	col: Color,
	cap_ends: bool = true
) -> void:
	var axis := b - a
	var length := axis.length()
	if length < 1e-5:
		return
	var dir := axis / length
	var ref := Vector3.UP if absf(dir.y) < 0.9 else Vector3.RIGHT
	var u := _safe_norm(dir.cross(ref), Vector3.RIGHT)
	var v := _safe_norm(dir.cross(u), Vector3.FORWARD)
	var ring_a: Array[Vector3] = []
	var ring_b: Array[Vector3] = []
	for i: int in range(sides):
		var ang := TAU * float(i) / float(sides)
		var radial := u * cos(ang) + v * sin(ang)
		ring_a.append(a + radial * r_start)
		ring_b.append(b + radial * r_end)

	var circum := TAU * maxf(r_start, r_end) * METRIC_UV_SCALE
	var v_len := length * METRIC_UV_SCALE
	for i: int in range(sides):
		var j := (i + 1) % sides
		var u0 := circum * float(i) / float(sides)
		var u1 := circum * float(i + 1) / float(sides)
		_add_quad_cw(part, ring_a[i], ring_a[j], ring_b[j], ring_b[i],
			Vector2(u0, 0.0), Vector2(u1, 0.0), Vector2(u1, v_len), Vector2(u0, v_len), col)
	if cap_ends:
		var ca := part.add_vertex(a, -dir, Vector2(0.5, 0.5), col)
		var cb := part.add_vertex(b, dir, Vector2(0.5, 0.5), col)
		for i: int in range(sides):
			var j := (i + 1) % sides
			var ia := part.add_vertex(ring_a[i], -dir, Vector2(0.0, 0.0), col)
			var ja := part.add_vertex(ring_a[j], -dir, Vector2(1.0, 0.0), col)
			part.add_triangle_cw(ca, ja, ia)
			var ib := part.add_vertex(ring_b[i], dir, Vector2(0.0, 0.0), col)
			var jb := part.add_vertex(ring_b[j], dir, Vector2(1.0, 0.0), col)
			part.add_triangle_cw(cb, ib, jb)


func _add_stud_link(
	part: PartMesh,
	center: Vector3,
	tangent: Vector3,
	across: Vector3,
	half_len: float,
	half_wid: float,
	wire_r: float,
	col: Color
) -> void:
	# 6-point forged stadium oval x 4-facet cross-section (48 tris) + 4-facet center stud (8 tris) = 56 tris/link.
	var tan_dir := _safe_norm(tangent, Vector3.RIGHT)
	var wid_dir := _safe_norm(across - tan_dir * across.dot(tan_dir), Vector3.FORWARD)
	var plane_n := _safe_norm(tan_dir.cross(wid_dir), Vector3.UP)

	var stadium_angles: Array[float] = [0.0, PI * 0.28, PI * 0.72, PI, PI * 1.28, PI * 1.72]
	var segs := stadium_angles.size()
	var facets := 4
	var spine: Array[Vector3] = []
	var outward: Array[Vector3] = []
	for a: float in stadium_angles:
		var ca := cos(a)
		var sa := sin(a)
		spine.append(center + tan_dir * (half_len * ca) + wid_dir * (half_wid * sa))
		outward.append(_safe_norm(tan_dir * (ca / half_len) + wid_dir * (sa / half_wid), wid_dir))

	var rings: Array = []
	for i: int in range(segs):
		var ring: Array[Vector3] = []
		for j: int in range(facets):
			var phi := TAU * (float(j) + 0.5) / float(facets)
			var offset := outward[i] * cos(phi) + plane_n * sin(phi)
			ring.append(spine[i] + offset * wire_r)
		rings.append(ring)

	for i: int in range(segs):
		var ni := (i + 1) % segs
		var r0: Array = rings[i]
		var r1: Array = rings[ni]
		for j: int in range(facets):
			var nj := (j + 1) % facets
			var uv_u0 := float(i) * 0.16
			var uv_u1 := float(i + 1) * 0.16
			var uv_v0 := float(j) * 0.12
			var uv_v1 := float(j + 1) * 0.12
			_add_quad_cw(part, r0[j], r1[j], r1[nj], r0[nj],
				Vector2(uv_u0, uv_v0), Vector2(uv_u1, uv_v0), Vector2(uv_u1, uv_v1), Vector2(uv_u0, uv_v1), col)

	# Transverse forged stud bridging the inner waist of the link.
	var stud_span := maxf(half_wid - wire_r * 0.35, wire_r * 0.5)
	_add_prism_tube(part, center - wid_dir * stud_span, center + wid_dir * stud_span,
		wire_r * 0.74, wire_r * 0.74, 4, col.darkened(0.08), false)


func _add_stud_link_chain(
	part: PartMesh,
	control_points: PackedVector3Array,
	link_pitch: float,
	half_len: float,
	half_wid: float,
	wire_r: float,
	seed: int,
	roll_jitter_deg: float = 14.0
) -> void:
	var samples := _resample_polyline(control_points, link_pitch)
	if samples.size() < 2:
		return
	var rng := RandomNumberGenerator.new()
	rng.seed = seed
	for i: int in range(samples.size()):
		var prev_p := samples[maxi(0, i - 1)]
		var next_p := samples[mini(samples.size() - 1, i + 1)]
		var tangent := _safe_norm(next_p - prev_p, Vector3.RIGHT)
		var ref := Vector3.UP if absf(tangent.y) < 0.85 else Vector3.FORWARD
		var flat_side := _safe_norm(ref.cross(tangent), Vector3.FORWARD)
		var roll_deg := (8.0 if (i % 2 == 0) else 86.0) + rng.randf_range(-roll_jitter_deg, roll_jitter_deg)
		var across := Basis(tangent, deg_to_rad(roll_deg)) * flat_side
		var col := COL_BARE_STEEL.lerp(COL_WARM_RUST, rng.randf_range(0.0, 0.55))
		_add_stud_link(part, samples[i], tangent, across, half_len, half_wid, wire_r, col)


func _resample_polyline(points: PackedVector3Array, step: float) -> PackedVector3Array:
	var result := PackedVector3Array()
	if points.size() < 2:
		return result
	var accum := 0.0
	var next_dist := step * 0.5
	for i: int in range(points.size() - 1):
		var a := points[i]
		var b := points[i + 1]
		var seg_len := a.distance_to(b)
		if seg_len < 1e-5:
			continue
		while next_dist <= accum + seg_len:
			var t := (next_dist - accum) / seg_len
			result.append(a.lerp(b, t))
			next_dist += step
		accum += seg_len
	return result


func _add_shackle(part: PartMesh, xform: Transform3D, bow_r: float, wire_r: float, col: Color) -> void:
	var segs := 8
	var prev := Vector3.ZERO
	for i: int in range(segs + 1):
		var ang := lerpf(-PI * 0.15, PI * 1.15, float(i) / float(segs))
		var pt := xform * Vector3(cos(ang) * bow_r, sin(ang) * bow_r * 1.25, 0.0)
		if i > 0:
			_add_prism_tube(part, prev, pt, wire_r, wire_r, 5, col, false)
		prev = pt
	var pin_a := xform * Vector3(-bow_r * 1.32, -bow_r * 0.52, 0.0)
	var pin_b := xform * Vector3(bow_r * 1.32, -bow_r * 0.52, 0.0)
	_add_prism_tube(part, pin_a, pin_b, wire_r * 1.05, wire_r * 1.05, 6, col.darkened(0.1), true)


func _add_barnacle_belt(
	part: PartMesh,
	y_center: float,
	radius_fn: Callable,
	colony_count: int,
	seed: int
) -> void:
	var rng := RandomNumberGenerator.new()
	rng.seed = seed
	for c_idx: int in range(colony_count):
		var base_ang := TAU * float(c_idx) / float(colony_count) + rng.randf_range(-0.22, 0.22)
		var members := rng.randi_range(3, 5)
		for _m: int in range(members):
			var ang := base_ang + rng.randf_range(-0.18, 0.18)
			var y := y_center + rng.randf_range(-0.14, 0.13)
			var r := float(radius_fn.call(y))
			var radial := Vector3(cos(ang), 0.0, -sin(ang))
			var base_p := Vector3(radial.x * (r - 0.012), y, radial.z * (r - 0.012))
			var mound_r := rng.randf_range(0.036, 0.088)
			var mound_h := mound_r * rng.randf_range(0.45, 0.72)
			var tip_p := base_p + radial * mound_h
			var shade := rng.randf_range(0.84, 1.05)
			var bcol := Color(COL_BARNACLE.r * shade, COL_BARNACLE.g * shade, COL_BARNACLE.b * shade, COL_BARNACLE.a)
			_add_prism_tube(part, base_p, tip_p, mound_r, mound_r * 0.42, 5, bcol, true)


func _add_torn_flange_ring(part: PartMesh, center_y: float, radius: float, teeth: int, seed: int) -> void:
	var rng := RandomNumberGenerator.new()
	rng.seed = seed
	var inner_r := radius * 0.86
	for i: int in range(teeth):
		var a0 := TAU * float(i) / float(teeth)
		var a1 := TAU * float(i + 1) / float(teeth)
		var a_mid := 0.5 * (a0 + a1)
		var h0 := 0.05 + rng.randf_range(0.0, 0.08)
		var h_peak := 0.12 + rng.randf_range(0.03, 0.14)
		var curl := rng.randf_range(-0.07, 0.09)
		var r0 := Vector3(cos(a0), 0.0, -sin(a0))
		var r1 := Vector3(cos(a1), 0.0, -sin(a1))
		var rm := Vector3(cos(a_mid), 0.0, -sin(a_mid))
		var bot0 := Vector3(r0.x * radius, center_y, r0.z * radius)
		var bot1 := Vector3(r1.x * radius, center_y, r1.z * radius)
		var top0 := Vector3(r0.x * (radius + curl * 0.5), center_y + h0, r0.z * (radius + curl * 0.5))
		var top1 := Vector3(r1.x * (radius + curl * 0.5), center_y + h0, r1.z * (radius + curl * 0.5))
		var peak := Vector3(rm.x * (radius + curl), center_y + h_peak, rm.z * (radius + curl))
		var in0 := Vector3(r0.x * inner_r, center_y, r0.z * inner_r)
		var in1 := Vector3(r1.x * inner_r, center_y, r1.z * inner_r)
		var col := COL_DARK_RUST.lerp(COL_WARM_RUST, rng.randf())
		_add_quad_cw(part, bot0, bot1, top1, top0, Vector2(0, 0), Vector2(0.2, 0), Vector2(0.2, 0.15), Vector2(0, 0.15), col)
		_add_quad_cw(part, top0, top1, in1, in0, Vector2(0, 0), Vector2(0.2, 0), Vector2(0.2, 0.15), Vector2(0, 0.15), col.darkened(0.2))
		var ia := part.add_vertex(top0, rm, Vector2(0, 0), col)
		var ib := part.add_vertex(top1, rm, Vector2(0.2, 0), col)
		var ip := part.add_vertex(peak, rm, Vector2(0.1, 0.2), COL_DARK_RUST)
		part.add_triangle_cw(ia, ip, ib)
		var ia_b := part.add_vertex(top0, -rm, Vector2(0, 0), col.darkened(0.18))
		var ib_b := part.add_vertex(top1, -rm, Vector2(0.2, 0), col.darkened(0.18))
		var ip_b := part.add_vertex(peak, -rm, Vector2(0.1, 0.2), COL_DARK_RUST)
		part.add_triangle_cw(ia_b, ib_b, ip_b)
		if i % 3 == 0:
			var bolt_base := Vector3(rm.x * (radius - 0.04), center_y, rm.z * (radius - 0.04))
			var bolt_tip := bolt_base + Vector3(rng.randf_range(-0.04, 0.04), 0.11, rng.randf_range(-0.04, 0.04))
			_add_prism_tube(part, bolt_base, bolt_tip, 0.022, 0.018, 5, COL_BARE_STEEL, true)


func _add_snapped_cap_shards(part: PartMesh, origin: Vector3, axis: Vector3, radius: float, seed: int) -> void:
	var rng := RandomNumberGenerator.new()
	rng.seed = seed
	var dir := _safe_norm(axis, Vector3.UP)
	var ref := Vector3.RIGHT if absf(dir.x) < 0.85 else Vector3.FORWARD
	var u := _safe_norm(dir.cross(ref), Vector3.RIGHT)
	var v := _safe_norm(dir.cross(u), Vector3.FORWARD)
	var count := 6
	for i: int in range(count):
		var ang := TAU * float(i) / float(count) + rng.randf_range(-0.2, 0.2)
		var radial := u * cos(ang) + v * sin(ang)
		var a := origin + radial * (radius * 0.78)
		var b := a + dir * rng.randf_range(0.06, 0.17) + radial * rng.randf_range(-0.03, 0.05)
		_add_prism_tube(part, a, b, radius * 0.28, radius * 0.09, 4, COL_DARK_RUST, true)


func _add_bent_daymark(part: PartMesh, base_y: float, radius: float, height: float, seed: int) -> void:
	var rng := RandomNumberGenerator.new()
	rng.seed = seed
	var top_y := base_y + height
	var mid_y := base_y + height * 0.52
	var twist := deg_to_rad(19.0)
	var corners: Array[Vector3] = [
		Vector3(radius, mid_y, 0.0),
		Vector3(0.0, mid_y + 0.04, radius * 0.92),
		Vector3(-radius * 0.88, mid_y - 0.06, 0.08),
		Vector3(0.05, mid_y - 0.03, -radius * 0.96),
	]
	var foot := Vector3(0.0, base_y, 0.0)
	var apex := Vector3(0.09, top_y, -0.05)
	for i: int in range(corners.size()):
		var c: Vector3 = Basis(Vector3.UP, twist) * corners[i]
		var cn: Vector3 = Basis(Vector3.UP, twist) * corners[(i + 1) % corners.size()]
		var col := COL_AMBER_YELLOW if (i % 2 == 0) else COL_BARE_STEEL
		_add_prism_tube(part, foot, c, 0.022, 0.019, 5, col, true)
		_add_prism_tube(part, c, apex, 0.019, 0.017, 5, col, true)
		if i != 2:
			_add_prism_tube(part, c, cn, 0.017, 0.017, 4, COL_BARE_STEEL, true)
	# Crushed horizontal diamond baffle plates inside the daymark cage.
	for pair: Array in [[0, 2], [1, 3]]:
		var p0: Vector3 = Basis(Vector3.UP, twist) * corners[int(pair[0])] * 0.72 + Vector3(0, mid_y * 0.28, 0)
		var p1: Vector3 = Basis(Vector3.UP, twist) * corners[int(pair[1])] * 0.72 + Vector3(0, mid_y * 0.28, 0)
		var off := Vector3(rng.randf_range(-0.02, 0.02), height * 0.22, rng.randf_range(-0.02, 0.02))
		_add_quad_cw(part, p0 - off, p1 - off, p1 + off, p0 + off,
			Vector2(0, 0), Vector2(0.4, 0), Vector2(0.4, 0.3), Vector2(0, 0.3), COL_AMBER_YELLOW)
		_add_quad_cw(part, p1 - off, p0 - off, p0 + off, p1 + off,
			Vector2(0, 0), Vector2(0.4, 0), Vector2(0.4, 0.3), Vector2(0, 0.3), COL_AMBER_YELLOW.darkened(0.12))


# ---------------------------------------------------------------------------
# Palette Maps for Real Project Buoy & Harbour Assets
# ---------------------------------------------------------------------------

func _bell_palette(hull_color: Color) -> Dictionary:
	return {
		"enamel": hull_color,
		"stripe": COL_FADED_WHITE,
		"greenWaterline": COL_BARNACLE.darkened(0.22),
		"chippedIron": COL_BARE_STEEL,
		"rust": COL_WARM_RUST,
		"iron": COL_BARE_STEEL,
		"zinc": Color(0.38, 0.37, 0.34, 0.14),
		"bolt": COL_DARK_RUST,
		"bellLip": COL_BRONZE_BELL.darkened(0.12),
		"bellBronze": COL_BRONZE_BELL,
		"insideBell": COL_BRONZE_BELL.darkened(0.45),
		"brass": COL_BRONZE_BELL,
		"geometryOnly": COL_LAMP_GLASS,
	}


func _spar_palette() -> Dictionary:
	return {
		"yellow": COL_AMBER_YELLOW,
		"tar": COL_TAR_BAND,
		"iron": COL_BARE_STEEL,
		"chippedIron": COL_BARE_STEEL,
		"rust": COL_WARM_RUST,
		"zinc": Color(0.39, 0.38, 0.35, 0.14),
		"bolt": COL_DARK_RUST,
		"scale": COL_BARNACLE.darkened(0.15),
		"brass": COL_BRONZE_BELL,
		"mouth": COL_DARK_RUST,
		"flag": COL_IRON_RED_WORN,
		"flagHem": COL_DARK_RUST,
		"flagFibres": COL_HEMP_ROPE,
	}


func _drum_palette() -> Dictionary:
	return {
		"orange": COL_WARM_OCHRE,
		"greenWaterline": COL_BARNACLE.darkened(0.24),
		"chippedIron": COL_BARE_STEEL,
		"rust": COL_WARM_RUST,
		"iron": COL_BARE_STEEL,
		"bolt": COL_DARK_RUST,
		"zinc": Color(0.39, 0.38, 0.35, 0.14),
		"redRing": COL_IRON_RED,
		"redRingWear": COL_IRON_RED_WORN,
		"locker": COL_FADED_WHITE,
		"rubber": COL_RUBBER,
		"rubberEdge": COL_RUBBER.darkened(0.15),
		"rope": COL_HEMP_ROPE,
	}


func _warning_palette() -> Dictionary:
	return {
		"red": Color(0.60, 0.34, 0.21, 0.90),
		"beam": COL_BARE_STEEL,
		"tire": COL_RUBBER,
		"ivory": COL_FADED_WHITE,
		"brass": COL_BRONZE_BELL,
	}


func _fuel_drum_palette(body_color: Color) -> Dictionary:
	return {
		"oxide": body_color,
		"beam": COL_BARE_STEEL,
		"ivory": COL_FADED_WHITE,
		"brass": COL_BRONZE_BELL,
		"hardware": COL_DARK_RUST,
	}


func _crate_palette() -> Dictionary:
	return {
		"timber": COL_CRATE_TIMBER,
		"crate": COL_CRATE_SLAT,
		"beam": COL_BARE_STEEL,
	}


# ---------------------------------------------------------------------------
# 11 Dedicated Commercial-Grade Buoy Wreck Builders
# ---------------------------------------------------------------------------

func _make_pose(scale_val: float, heel_deg: float, yaw_deg: float, y_shift: float, pre_shift_y: float = 0.0) -> Transform3D:
	var rot := Basis(Vector3.UP, deg_to_rad(yaw_deg)) * Basis(Vector3.BACK, -deg_to_rad(heel_deg))
	var basis := rot * Basis.from_scale(Vector3.ONE * scale_val)
	var origin := Vector3(0.0, y_shift, 0.0) + basis * Vector3(0.0, pre_shift_y, 0.0)
	return Transform3D(basis, origin)


func _bell_radius_at(y: float) -> float:
	if y < -0.67:
		return lerpf(0.61, 0.93, clampf((y + 1.06) / 0.39, 0.0, 1.0))
	if y < 0.09:
		return lerpf(0.93, 1.103, clampf((y + 0.67) / 0.76, 0.0, 1.0))
	return lerpf(1.103, 0.89, clampf((y - 0.09) / 0.52, 0.0, 1.0))


func _build_wreck_bell_tilted_red() -> Dictionary:
	var pal := _bell_palette(COL_IRON_RED)
	var main := PartMesh.new(SURFACE_BUOY_WRECK)

	# 1. Hull + reflectors + fittings with deep stove-in lower flank dent.
	var hull := _load_res_part("bell_hull.res", pal, COL_IRON_RED, SURFACE_BUOY_WRECK, Vector2(6.0, 1.6))
	_subdivide_long_edges(hull, 0.24, 2)
	var reflectors := _load_res_part("bell_reflectors.res", pal, COL_FADED_WHITE)
	var fittings := _load_res_part("bell_fittings.res", pal, COL_BARE_STEEL)
	_subdivide_long_edges(fittings, 0.28, 1)
	hull.append_part(reflectors)
	hull.append_part(fittings)
	_apply_dent(hull, Vector3(0.98, -0.18, 0.38), Vector3(-0.92, 0.12, -0.36), 0.72, 0.56, 0.34, 1.7)
	_apply_dent(hull, Vector3(-0.88, 0.24, -0.52), Vector3(0.84, -0.14, 0.52), 0.46, 0.38, 0.16, 4.3)
	_apply_kink_bend(hull, Vector3(0.0, 2.75, 0.0), Vector3(0.3, 0.0, 1.0), Vector3.UP, 0.02, 0.35, deg_to_rad(11.0))
	_add_barnacle_belt(hull, -0.14, Callable(self, "_bell_radius_at"), 10, 1011)
	main.append_part(hull)

	# 2. Tower legs: 2 intact & buckled, 3rd leg jaggedly snapped halfway up.
	var leg_angles := [0.0, TAU / 3.0, -TAU / 3.0]
	for idx: int in range(3):
		var leg := _load_res_part("bell_tower_leg.res", pal, COL_BARE_STEEL)
		_subdivide_long_edges(leg, 0.20, 3)
		_transform_part(leg, Transform3D(Basis(Vector3.UP, leg_angles[idx]), Vector3.ZERO))
		if idx == 0:
			_apply_lateral_buckle(leg, 0.70, 2.75, Vector3(-0.11, 0.0, 0.09))
		elif idx == 1:
			_apply_lateral_buckle(leg, 0.70, 2.75, Vector3(0.08, 0.0, -0.10))
		else:
			_apply_lateral_buckle(leg, 0.68, 1.75, Vector3(0.09, 0.0, 0.12))
			_clip_jagged(leg, func(p: Vector3) -> float:
				return p.y - (1.62 + 0.09 * sin(p.x * 13.0 + p.z * 11.0)))
			var snap_pt := Basis(Vector3.UP, leg_angles[2]) * Vector3(0.54, 1.60, 0.0)
			_add_snapped_cap_shards(leg, snap_pt, Vector3(-0.18, 1.0, 0.14), 0.075, 1015)
		main.append_part(leg)

	# 3. Braces (clipped cleanly on the snapped-leg upper bay & buckled).
	var braces := _load_res_part("bell_tower_braces.res", pal, COL_BARE_STEEL)
	_subdivide_long_edges(braces, 0.22, 2)
	_clip_jagged(braces, func(p: Vector3) -> float:
		var toward_leg3 := p.x * -0.5 + p.z * 0.8660254 - 0.18
		return minf(p.y - 1.68, toward_leg3))
	_apply_lateral_buckle(braces, 0.85, 2.55, Vector3(-0.07, 0.0, 0.06))
	main.append_part(braces)

	# 4. Crooked clapper + half-shattered Fresnel glass + tilted inner lamp optic.
	var clapper := _load_res_part("bell_clapper.res", pal, COL_BARE_STEEL)
	_transform_part(clapper, Transform3D(Basis(Vector3.BACK, deg_to_rad(-28.0)), Vector3(0.0, 1.994, 0.0)))
	main.append_part(clapper)

	var glass := _load_res_part("bell_glass.res", pal, COL_LAMP_GLASS)
	_clip_jagged(glass, func(p: Vector3) -> float:
		return (p.x + p.z * 0.45) - (0.04 + 0.06 * sin(p.y * 28.0 + p.z * 16.0)))
	_transform_part(glass, Transform3D(Basis(Vector3.BACK, deg_to_rad(10.0)), Vector3(0.02, 3.027, 0.0)))
	main.append_part(glass)

	var lamp := _load_res_part("bell_lamp.res", pal, COL_LAMP_GLASS.lightened(0.12))
	_transform_part(lamp, Transform3D(Basis(Vector3.BACK, deg_to_rad(15.0)), Vector3(0.03, 3.01, 0.01)))
	main.append_part(lamp)

	# 5. Pose heeled 54 deg half-buried in sand + 2.1 m heavy stud-link chain spilling from anchor eye.
	var pose := _make_pose(1.28, 54.0, 14.0, 0.42)
	_transform_part(main, pose)

	var anchor_eye := pose * Vector3(0.0, -1.222, 0.0)
	var chain_pts := PackedVector3Array([
		anchor_eye,
		anchor_eye + Vector3(-0.34, 0.34, 0.14),
		Vector3(anchor_eye.x - 0.72, 0.06, anchor_eye.z + 0.38),
		Vector3(anchor_eye.x - 1.32, 0.08, anchor_eye.z + 0.62),
		Vector3(anchor_eye.x - 1.92, 0.04, anchor_eye.z + 0.48),
		Vector3(anchor_eye.x - 2.38, 0.05, anchor_eye.z + 0.76),
	])
	_add_stud_link_chain(main, chain_pts, 0.28, 0.185, 0.112, 0.036, 1020)

	var hull_col := _make_capsule_col(pose * Vector3(0.0, -0.10, 0.0), pose.basis, 1.38, 2.70)
	var tower_col := _make_capsule_col(pose * Vector3(0.0, 1.92, 0.0), pose.basis, 0.78, 3.15)
	return {
		"parts": [main],
		"burial_offset_y": -0.08,
		"wave_barrier": true,
		"collision": [hull_col, tower_col],
		"perch_targets": [
			pose * Vector3(-0.78, 0.52, 0.0),
			pose * Vector3(0.0, 3.36, 0.0),
			pose * Vector3(-0.22, 2.25, 0.35),
		],
	}


func _build_wreck_bell_tilted_green() -> Dictionary:
	var pal := _bell_palette(COL_SEA_GREEN)
	var main := PartMesh.new(SURFACE_BUOY_WRECK)

	var hull := _load_res_part("bell_hull.res", pal, COL_SEA_GREEN, SURFACE_BUOY_WRECK, Vector2(6.0, 1.6))
	_subdivide_long_edges(hull, 0.24, 2)
	var reflectors := _load_res_part("bell_reflectors.res", pal, COL_FADED_WHITE)
	var fittings := _load_res_part("bell_fittings.res", pal, COL_BARE_STEEL)
	_subdivide_long_edges(fittings, 0.26, 1)
	hull.append_part(reflectors)
	hull.append_part(fittings)
	# Broad side chime crush + pried-open bent upper lantern cage.
	_apply_dent(hull, Vector3(-0.92, 0.16, 0.56), Vector3(0.84, -0.18, -0.51), 0.78, 0.54, 0.32, 2.9)
	_apply_dent(hull, Vector3(0.54, -0.45, -0.82), Vector3(-0.52, 0.28, 0.80), 0.55, 0.44, 0.22, 5.1)
	_apply_kink_bend(hull, Vector3(0.0, 2.78, 0.0), Vector3(-0.25, 0.0, 0.96), Vector3.UP, 0.02, 0.32, deg_to_rad(-24.0))
	_add_barnacle_belt(hull, -0.10, Callable(self, "_bell_radius_at"), 10, 2011)
	main.append_part(hull)

	var leg_angles := [0.0, TAU / 3.0, -TAU / 3.0]
	for idx: int in range(3):
		var leg := _load_res_part("bell_tower_leg.res", pal, COL_BARE_STEEL)
		_subdivide_long_edges(leg, 0.20, 3)
		_transform_part(leg, Transform3D(Basis(Vector3.UP, leg_angles[idx]), Vector3.ZERO))
		var bow := Vector3(-0.14, 0.0, 0.11) if idx == 0 else (Vector3(0.11, 0.0, 0.14) if idx == 1 else Vector3(-0.09, 0.0, -0.12))
		_apply_lateral_buckle(leg, 0.72, 2.75, bow)
		main.append_part(leg)

	var braces := _load_res_part("bell_tower_braces.res", pal, COL_BARE_STEEL)
	_subdivide_long_edges(braces, 0.22, 2)
	_apply_lateral_buckle(braces, 0.85, 2.55, Vector3(-0.12, 0.0, 0.10))
	main.append_part(braces)

	# Gravity-hung clapper + mostly smashed glass leaving 2 jagged shards.
	var clapper := _load_res_part("bell_clapper.res", pal, COL_BARE_STEEL)
	_transform_part(clapper, Transform3D(Basis(Vector3.BACK, deg_to_rad(-52.0)), Vector3(0.0, 1.994, 0.0)))
	main.append_part(clapper)

	var glass := _load_res_part("bell_glass.res", pal, COL_LAMP_GLASS)
	_clip_jagged(glass, func(p: Vector3) -> float:
		return p.y + 0.03 - 0.08 * absf(sin(atan2(p.z, p.x) * 2.0 + 0.6)))
	_transform_part(glass, Transform3D(Basis(Vector3.BACK, deg_to_rad(-22.0)), Vector3(-0.08, 3.01, 0.02)))
	main.append_part(glass)

	var pose := _make_pose(1.24, 72.0, -28.0, 0.52)
	_transform_part(main, pose)

	# Heavy tangled mooring shackle + short 1.5 m stud-link chain looping off the anchor eye.
	var anchor_eye := pose * Vector3(0.0, -1.222, 0.0)
	var shackle_xform := Transform3D(Basis(Vector3.UP, deg_to_rad(-24.0)) * Basis(Vector3.RIGHT, deg_to_rad(72.0)), anchor_eye + Vector3(-0.14, -0.02, 0.04))
	_add_shackle(main, shackle_xform, 0.14, 0.032, COL_BARE_STEEL)
	var chain_pts := PackedVector3Array([
		anchor_eye + Vector3(-0.24, -0.02, 0.06),
		anchor_eye + Vector3(-0.62, 0.02, 0.34),
		anchor_eye + Vector3(-1.02, 0.04, 0.24),
		anchor_eye + Vector3(-1.18, 0.02, -0.18),
		anchor_eye + Vector3(-0.84, 0.03, -0.44),
	])
	_add_stud_link_chain(main, chain_pts, 0.26, 0.175, 0.105, 0.034, 2022)

	var hull_col := _make_capsule_col(pose * Vector3(0.0, -0.10, 0.0), pose.basis, 1.34, 2.60)
	var tower_col := _make_capsule_col(pose * Vector3(0.0, 1.95, 0.0), pose.basis, 0.74, 3.10)
	return {
		"parts": [main],
		"burial_offset_y": -0.08,
		"wave_barrier": true,
		"collision": [hull_col, tower_col],
		"perch_targets": [
			pose * Vector3(-1.02, 0.15, 0.0),
			pose * Vector3(-0.32, 2.95, 0.0),
			pose * Vector3(-0.48, 1.55, 0.18),
		],
	}


func _build_wreck_bell_hull_buried() -> Dictionary:
	var pal := _bell_palette(COL_IRON_RED_WORN)
	var main := PartMesh.new(SURFACE_BUOY_WRECK)

	# Hull + reflectors + lower drum fittings ONLY (tower, bell, lantern completely torn away!).
	var hull := _load_res_part("bell_hull.res", pal, COL_IRON_RED_WORN, SURFACE_BUOY_WRECK, Vector2(6.0, 1.6))
	_subdivide_long_edges(hull, 0.22, 2)
	var reflectors := _load_res_part("bell_reflectors.res", pal, COL_FADED_WHITE.darkened(0.14))
	var lower_fittings := _load_res_part("bell_fittings.res", pal, COL_BARE_STEEL, SURFACE_BUOY_WRECK, Vector2.ONE,
		func(va: Vector3, vb: Vector3, vc: Vector3) -> bool:
			return (va.y + vb.y + vc.y) / 3.0 < 1.18)
	hull.append_part(reflectors)
	hull.append_part(lower_fittings)

	# Deep storm-reef crush across upturned bilge + jagged sheared tower-mount flange ring + heavy barnacles.
	_apply_dent(hull, Vector3(-0.85, -0.35, 0.48), Vector3(0.82, 0.30, -0.48), 0.76, 0.58, 0.36, 3.3)
	_apply_warp_noise(hull, 0.018, 3.4, 3.1)
	_add_torn_flange_ring(hull, 0.62, 0.76, 18, 3015)
	_add_barnacle_belt(hull, -0.14, Callable(self, "_bell_radius_at"), 14, 3019)
	main.append_part(hull)

	# Overturned 112 deg and deeply sunk so barnacle ridge, jagged flange, & anchor eye emerge at low tide.
	var pose := _make_pose(1.32, 112.0, 18.0, -0.10)
	_transform_part(main, pose)

	# Half-submerged 2.4 m anchor chain draping from upturned anchor eye down into the tidal flat.
	var anchor_eye := pose * Vector3(0.0, -1.222, 0.0)
	var chain_pts := PackedVector3Array([
		anchor_eye,
		Vector3(anchor_eye.x - 0.35, anchor_eye.y * 0.45, anchor_eye.z + 0.24),
		Vector3(anchor_eye.x - 0.78, 0.02, anchor_eye.z + 0.52),
		Vector3(anchor_eye.x - 1.30, -0.05, anchor_eye.z + 0.78),
		Vector3(anchor_eye.x - 1.88, 0.04, anchor_eye.z + 0.64),
		Vector3(anchor_eye.x - 2.38, -0.02, anchor_eye.z + 0.92),
	])
	_add_stud_link_chain(main, chain_pts, 0.28, 0.185, 0.112, 0.036, 3030)

	var hull_col := _make_box_col(Vector3(-0.18, 0.52, 0.0), Basis(Vector3.UP, deg_to_rad(18.0)), Vector3(2.85, 1.35, 2.60))
	return {
		"parts": [main],
		"burial_offset_y": -0.06,
		"wave_barrier": true,
		"collision": [hull_col],
		"perch_targets": [
			pose * Vector3(-0.92, -0.25, 0.10),
			pose * Vector3(0.0, -1.16, 0.0),
		],
	}


func _build_wreck_bell_truss_snapped() -> Dictionary:
	var pal := _bell_palette(COL_BARE_STEEL)
	var main := PartMesh.new(SURFACE_BUOY_WRECK)

	# Upper fittings ONLY: real bronze bell casting + yoke + lantern housing + cage (y > 1.30).
	var upper_fittings := _load_res_part("bell_fittings.res", pal, COL_BARE_STEEL, SURFACE_BUOY_WRECK, Vector2.ONE,
		func(va: Vector3, vb: Vector3, vc: Vector3) -> bool:
			return (va.y + vb.y + vc.y) / 3.0 > 1.30)
	_subdivide_long_edges(upper_fittings, 0.22, 1)
	# Dent the bronze bell lip and tilt the smashed lantern crown.
	_apply_dent(upper_fittings, Vector3(0.36, 1.56, 0.14), Vector3(-0.92, 0.15, -0.35), 0.30, 0.24, 0.11, 4.1)
	_apply_kink_bend(upper_fittings, Vector3(0.0, 2.75, 0.0), Vector3(0.2, 0.0, 0.98), Vector3.UP, 0.0, 0.30, deg_to_rad(18.0))
	main.append_part(upper_fittings)

	# 3 sheared, buckled tower legs with jagged torn feet.
	var leg_angles := [0.0, TAU / 3.0, -TAU / 3.0]
	var shear_heights := [0.74, 0.88, 0.69]
	for idx: int in range(3):
		var leg := _load_res_part("bell_tower_leg.res", pal, COL_BARE_STEEL)
		_subdivide_long_edges(leg, 0.18, 3)
		_transform_part(leg, Transform3D(Basis(Vector3.UP, leg_angles[idx]), Vector3.ZERO))
		var cut_y: float = shear_heights[idx]
		_clip_jagged(leg, func(p: Vector3) -> float:
			return (cut_y + 0.07 * sin(p.x * 16.0 - p.z * 14.0)) - p.y)
		var bow := Vector3(0.16, 0.0, -0.09) if idx == 0 else (Vector3(-0.12, 0.0, 0.14) if idx == 1 else Vector3(-0.07, 0.0, -0.11))
		_apply_lateral_buckle(leg, cut_y, 2.78, bow)
		var foot_pt := Basis(Vector3.UP, leg_angles[idx]) * Vector3(0.72, cut_y, 0.0)
		_add_snapped_cap_shards(leg, foot_pt, Vector3(0.15, -1.0, 0.0), 0.08, 4010 + idx)
		main.append_part(leg)

	var braces := _load_res_part("bell_tower_braces.res", pal, COL_BARE_STEEL)
	_subdivide_long_edges(braces, 0.22, 2)
	_apply_lateral_buckle(braces, 0.88, 2.58, Vector3(0.12, 0.0, -0.08))
	main.append_part(braces)

	var clapper := _load_res_part("bell_clapper.res", pal, COL_BARE_STEEL)
	_transform_part(clapper, Transform3D(Basis(Vector3.BACK, deg_to_rad(-66.0)), Vector3(0.0, 1.994, 0.0)))
	main.append_part(clapper)

	var glass := _load_res_part("bell_glass.res", pal, COL_LAMP_GLASS)
	_clip_jagged(glass, func(p: Vector3) -> float:
		return (p.x - 0.04) - 0.05 * cos(p.y * 24.0))
	_transform_part(glass, Transform3D(Basis(Vector3.BACK, deg_to_rad(18.0)), Vector3(0.06, 3.02, 0.0)))
	main.append_part(glass)

	var lamp := _load_res_part("bell_lamp.res", pal, COL_LAMP_GLASS.lightened(0.12))
	_transform_part(lamp, Transform3D(Basis(Vector3.BACK, deg_to_rad(22.0)), Vector3(0.07, 3.00, 0.0)))
	main.append_part(lamp)

	# Pre-rotate 30 deg around buoy axis so 2 legs sit cleanly on the sand, then lay collapsed at 84 deg.
	_transform_part(main, Transform3D(Basis(Vector3.UP, deg_to_rad(30.0)), Vector3(0.0, -1.92, 0.0)))
	var pose := _make_pose(1.28, 84.0, 10.0, 0.44)
	_transform_part(main, pose)

	var col_box := _make_box_col(Vector3(0.05, 0.56, 0.0), Basis(Vector3.UP, deg_to_rad(10.0)), Vector3(3.35, 1.18, 1.55))
	return {
		"parts": [main],
		"burial_offset_y": -0.06,
		"wave_barrier": false,
		"collision": [col_box],
		"perch_targets": [
			pose * Vector3(-0.52, -0.25, 0.0),
			pose * Vector3(-0.24, 1.25, 0.0),
		],
	}


func _spar_float_radius_at(y: float) -> float:
	if y < -0.50:
		return 0.18
	if y < -0.20:
		return lerpf(0.21, 0.315, clampf((y + 0.50) / 0.30, 0.0, 1.0))
	return lerpf(0.326, 0.25, clampf((y + 0.20) / 0.38, 0.0, 1.0))


func _build_wreck_spar_beached() -> Dictionary:
	var pal := _spar_palette()
	var main := PartMesh.new(SURFACE_BUOY_WRECK)

	# Float + counterweight tube snapped jaggedly at y = -1.65 so scaled 1.28x total length = ~5.8 m.
	var float_part := _load_res_part("spar_float.res", pal, COL_AMBER_YELLOW)
	_subdivide_long_edges(float_part, 0.22, 2)
	_clip_jagged(float_part, func(p: Vector3) -> float:
		return (-1.65 + 0.08 * sin(atan2(p.z, p.x) * 3.0 + 0.4)) - p.y)
	_add_snapped_cap_shards(float_part, Vector3(0.0, -1.65, 0.0), Vector3.DOWN, 0.12, 5012)
	_apply_dent(float_part, Vector3(0.30, -0.08, 0.12), Vector3(-0.93, 0.05, -0.36), 0.34, 0.30, 0.14, 5.4)
	_add_barnacle_belt(float_part, -0.32, Callable(self, "_spar_float_radius_at"), 8, 5018)
	main.append_part(float_part)

	# Mast + whistle + twisted vane + tattered flag + bent daymark frame; mast kinked 22 deg near top!
	var mast := _load_res_part("spar_mast.res", pal, COL_AMBER_YELLOW)
	_subdivide_long_edges(mast, 0.24, 2)
	main.append_part(mast)

	var vane := _load_res_part("spar_vane.res", pal, COL_BARE_STEEL)
	_transform_part(vane, Transform3D(Basis(Vector3.UP, deg_to_rad(38.0)) * Basis(Vector3.RIGHT, deg_to_rad(14.0)), Vector3.ZERO))
	main.append_part(vane)

	var flag := _load_res_part("spar_flag.res", pal, COL_IRON_RED_WORN)
	_transform_part(flag, Transform3D(Basis(Vector3.UP, deg_to_rad(-28.0)), Vector3(0.0, 2.805, 0.0)))
	main.append_part(flag)

	_add_bent_daymark(main, 2.42, 0.34, 0.54, 5025)
	_apply_kink_bend(main, Vector3(0.0, 1.82, 0.0), Vector3(0.18, 0.0, 0.98), Vector3.UP, 0.0, 0.26, deg_to_rad(22.0))

	# Center along length (mid ~ 0.62) and lay nearly horizontal along the high-tide wrack line.
	var pose := _make_pose(1.28, 86.0, 6.0, 0.24, -0.62)
	_transform_part(main, pose)

	var float_col := _make_capsule_col(pose * Vector3(0.0, -0.40, 0.0), pose.basis, 0.44, 2.80)
	var mast_col := _make_capsule_col(pose * Vector3(0.14, 1.65, 0.0), pose.basis * Basis(Vector3.BACK, deg_to_rad(16.0)), 0.24, 2.90)
	return {
		"parts": [main],
		"burial_offset_y": -0.06,
		"wave_barrier": true,
		"collision": [float_col, mast_col],
		"perch_targets": [
			pose * Vector3(-0.32, -0.06, 0.0),
			pose * Vector3(-0.18, 1.35, 0.0),
			pose * Vector3(-0.26, 2.65, 0.0),
		],
	}


func _build_wreck_spar_upright_lean() -> Dictionary:
	var pal := _spar_palette()
	var main := PartMesh.new(SURFACE_BUOY_WRECK)

	# Keep generous buried tube skirt down to y = -1.75; float & banded mast rise dramatically at 34 deg lean (~4.2 m tall!).
	var float_part := _load_res_part("spar_float.res", pal, COL_AMBER_YELLOW)
	_subdivide_long_edges(float_part, 0.22, 2)
	_clip_jagged(float_part, func(p: Vector3) -> float: return -1.78 - p.y)
	_apply_dent(float_part, Vector3(-0.30, -0.02, 0.10), Vector3(0.94, 0.08, -0.32), 0.34, 0.28, 0.12, 6.2)
	_add_barnacle_belt(float_part, -0.26, Callable(self, "_spar_float_radius_at"), 9, 6014)
	main.append_part(float_part)

	var mast := _load_res_part("spar_mast.res", pal, COL_AMBER_YELLOW)
	_subdivide_long_edges(mast, 0.24, 2)
	main.append_part(mast)

	var vane := _load_res_part("spar_vane.res", pal, COL_BARE_STEEL)
	_transform_part(vane, Transform3D(Basis(Vector3.UP, deg_to_rad(-44.0)) * Basis(Vector3.BACK, deg_to_rad(12.0)), Vector3.ZERO))
	main.append_part(vane)

	var flag := _load_res_part("spar_flag.res", pal, COL_IRON_RED_WORN)
	_transform_part(flag, Transform3D(Basis(Vector3.UP, deg_to_rad(32.0)), Vector3(0.0, 2.805, 0.0)))
	main.append_part(flag)

	_add_bent_daymark(main, 2.55, 0.30, 0.48, 6028)
	_apply_kink_bend(main, Vector3(0.0, 1.30, 0.0), Vector3(0.0, 0.0, 1.0), Vector3.UP, 0.0, 1.15, deg_to_rad(7.5))

	var pose := _make_pose(1.48, 34.0, -16.0, 0.38)
	_transform_part(main, pose)

	var spar_col := _make_capsule_col(pose * Vector3(0.0, 0.85, 0.0), pose.basis, 0.48, 4.40)
	return {
		"parts": [main],
		"burial_offset_y": -0.10,
		"wave_barrier": true,
		"collision": [spar_col],
		"perch_targets": [
			pose * Vector3(0.05, 3.04, 0.0),
			pose * Vector3(0.22, 0.82, 0.08),
		],
	}


func _drum_radius_at(y: float) -> float:
	if y < -0.45:
		return lerpf(1.15, 1.28, clampf((y + 0.66) / 0.21, 0.0, 1.0))
	return 1.34


func _build_wreck_drum_crushed() -> Dictionary:
	var pal := _drum_palette()
	var main := PartMesh.new(SURFACE_BUOY_WRECK)
	var rope_surf := _resolve_rope_surface()
	var rope_bucket := PartMesh.new(rope_surf)

	var body := _load_res_part("mooring_body.res", pal, COL_WARM_OCHRE, SURFACE_BUOY_WRECK, Vector2(6.0, 1.5))
	_subdivide_long_edges(body, 0.24, 2)
	var hardware := _load_res_part("mooring_hardware.res", pal, COL_BARE_STEEL)
	_subdivide_long_edges(hardware, 0.26, 1)
	body.append_part(hardware)
	# Heavy lower-right side crush dent + subtle upper deck warp + barnacle waterline skirt.
	_apply_dent(body, Vector3(1.24, -0.05, 0.50), Vector3(-0.92, 0.08, -0.37), 0.78, 0.52, 0.30, 7.1)
	_apply_dent(body, Vector3(-0.98, 0.36, -0.84), Vector3(0.75, -0.18, 0.64), 0.54, 0.42, 0.16, 7.8)
	_add_barnacle_belt(body, -0.24, Callable(self, "_drum_radius_at"), 12, 7011)
	main.append_part(body)

	# 4 rubber fender tires: 2 intact, 1 slipped crookedly half off the rim, 1 compressed askew.
	var tire_specs := [
		{"pos": Vector3(1.44, -0.24, 0.18), "rot": Vector3(0.32, 0.24, -0.58)}, # slipped half off rim!
		{"pos": Vector3(0.0, 0.145, -1.36), "rot": Vector3(0.08, PI * 0.5, 0.04)},
		{"pos": Vector3(-1.35, 0.08, -0.06), "rot": Vector3(-0.18, PI, 0.22)},
		{"pos": Vector3(0.04, 0.13, 1.36), "rot": Vector3(-0.06, -PI * 0.5, 0.08)},
	]
	for tspec: Dictionary in tire_specs:
		var tire := _load_res_part("mooring_tire.res", pal, COL_RUBBER)
		_transform_part(tire, Transform3D(Basis.from_euler(tspec["rot"]), tspec["pos"]))
		main.append_part(tire)

	# Popped angled locker lid hinged open 42 deg and slightly twisted.
	var lid := _load_res_part("mooring_lid.res", pal, COL_FADED_WHITE)
	var lid_rot := Basis(Vector3.RIGHT, deg_to_rad(-42.0)) * Basis(Vector3.UP, deg_to_rad(14.0))
	_transform_part(lid, Transform3D(lid_rot, Vector3(0.662, 0.80, 0.393)))
	main.append_part(lid)

	# Coiled weathered mooring rope spilling down the tilted deck.
	var rope := _load_res_part("mooring_rope.res", pal, COL_HEMP_ROPE, rope_surf)
	if rope_surf == SURFACE_ROPE_TIMBER:
		_remap_rope_timber_uvs(rope, true)
	_transform_part(rope, Transform3D(Basis(Vector3.UP, deg_to_rad(25.0)), Vector3(-0.55, 0.628, 0.458)))
	rope_bucket.append_part(rope)

	var pose := _make_pose(1.08, 38.0, -18.0, 0.62)
	_transform_part(main, pose)
	_transform_part(rope_bucket, pose)

	# Heavy shackle + 1.4 m chain draping from the tilted top docking ring down to the sand.
	var top_ring := pose * Vector3(0.24, 1.04, 0.0)
	_add_shackle(main, Transform3D(Basis(Vector3.BACK, deg_to_rad(-35.0)), top_ring + Vector3(0.08, -0.08, 0.04)), 0.13, 0.03, COL_BARE_STEEL)
	var chain_pts := PackedVector3Array([
		top_ring + Vector3(0.14, -0.18, 0.08),
		Vector3(top_ring.x + 0.52, 0.85, top_ring.z + 0.34),
		Vector3(top_ring.x + 0.88, 0.34, top_ring.z + 0.56),
		Vector3(top_ring.x + 1.18, 0.05, top_ring.z + 0.78),
		Vector3(top_ring.x + 1.56, 0.04, top_ring.z + 0.94),
	])
	_add_stud_link_chain(main, chain_pts, 0.27, 0.178, 0.106, 0.034, 7035)

	var parts: Array[PartMesh] = [main]
	if not rope_bucket.is_empty():
		parts.append(rope_bucket)
	var drum_col := _make_capsule_col(pose * Vector3(0.0, 0.0, 0.0), pose.basis, 1.46, 2.95)
	return {
		"parts": parts,
		"burial_offset_y": -0.08,
		"wave_barrier": true,
		"collision": [drum_col],
		"perch_targets": [
			pose * Vector3(0.0, 1.08, 0.0),
			pose * Vector3(-1.12, 0.62, 0.15),
		],
	}


func _build_wreck_drum_tire_loose() -> Dictionary:
	var pal := _drum_palette()
	var main := PartMesh.new(SURFACE_BUOY_WRECK)
	var rope_surf := _resolve_rope_surface()
	var rope_bucket := PartMesh.new(rope_surf)

	# Detached rubber fender tire (flattened & slightly squashed oval, tilted 25 deg half-buried in sand).
	var tire := _load_res_part("mooring_tire.res", pal, COL_RUBBER)
	_apply_warp_noise(tire, 0.012, 4.2, 8.1)
	var tire_xform := Transform3D(
		Basis(Vector3.UP, deg_to_rad(22.0)) * Basis(Vector3.RIGHT, deg_to_rad(25.0)) * Basis(Vector3.BACK, PI * 0.5) * Basis.from_scale(Vector3(1.52, 1.62, 1.48)),
		Vector3(0.0, 0.06, 0.0)
	)
	_transform_part(tire, tire_xform)
	main.append_part(tire)

	# Broken rusted mooring ring sector extracted directly from mooring_hardware.res (top docking ring y > 0.985),
	# clipped cleanly to a ~155 deg jagged arc with forged sheared ends wedged against the tire!
	var rusted_ring_pal := {"redRing": COL_WARM_RUST.lerp(COL_BARE_STEEL, 0.55)}
	var ring_arc := _load_res_part("mooring_hardware.res", rusted_ring_pal, COL_BARE_STEEL, SURFACE_BUOY_WRECK, Vector2.ONE,
		func(va: Vector3, vb: Vector3, vc: Vector3) -> bool:
			return (va.y + vb.y + vc.y) / 3.0 > 0.985)
	_clip_jagged(ring_arc, func(p: Vector3) -> float:
		var ang := atan2(p.z, p.x)
		return absf(ang) - 1.35)
	# Re-center from y = 1.04 to origin, scale 1.45x, and wedge cleanly across the tire rim.
	_transform_part(ring_arc, Transform3D(Basis.IDENTITY, Vector3(0.0, -1.04, 0.0)))
	_add_snapped_cap_shards(ring_arc, Vector3(cos(1.35) * 0.275, 0.0, sin(1.35) * 0.275), Vector3(-sin(1.35), 0.0, cos(1.35)), 0.052, 8021)
	_add_snapped_cap_shards(ring_arc, Vector3(cos(-1.35) * 0.275, 0.0, sin(-1.35) * 0.275), Vector3(sin(-1.35), 0.0, -cos(-1.35)), 0.052, 8022)
	var arc_xform := Transform3D(
		Basis(Vector3.UP, deg_to_rad(-36.0)) * Basis(Vector3.BACK, deg_to_rad(32.0)) * Basis.from_scale(Vector3.ONE * 1.45),
		Vector3(0.28, 0.22, 0.14)
	)
	_transform_part(ring_arc, arc_xform)
	main.append_part(ring_arc)

	# Coiled stub rope resting across the tire shoulder and spilling onto beach sand.
	var rope := _load_res_part("mooring_rope.res", pal, COL_HEMP_ROPE, rope_surf)
	if rope_surf == SURFACE_ROPE_TIMBER:
		_remap_rope_timber_uvs(rope, true)
	var rope_xform := Transform3D(
		Basis(Vector3.UP, deg_to_rad(64.0)) * Basis(Vector3.RIGHT, deg_to_rad(18.0)) * Basis.from_scale(Vector3.ONE * 1.35),
		Vector3(-0.24, 0.20, -0.18)
	)
	_transform_part(rope, rope_xform)
	rope_bucket.append_part(rope)

	var parts: Array[PartMesh] = [main]
	if not rope_bucket.is_empty():
		parts.append(rope_bucket)
	var tire_col := _make_box_col(Vector3(0.04, 0.22, 0.02), Basis(Vector3.UP, deg_to_rad(22.0)), Vector3(1.32, 0.56, 1.28))
	return {
		"parts": parts,
		"burial_offset_y": -0.05,
		"wave_barrier": false,
		"collision": [tire_col],
		"perch_targets": [
			Vector3(0.08, 0.42, 0.36),
		],
	}


func _warning_radius_at(y: float) -> float:
	if y < -0.08:
		return lerpf(0.42, 1.02, clampf((y + 1.05) / 0.97, 0.0, 1.0))
	if y < 0.38:
		return lerpf(1.02, 0.99, clampf((y + 0.08) / 0.46, 0.0, 1.0))
	return lerpf(0.99, 0.63, clampf((y - 0.38) / 0.27, 0.0, 1.0))


func _build_wreck_warning_can() -> Dictionary:
	var pal := _warning_palette()
	var gltf_buckets := _load_gltf_parts("warning_buoy.gltf", pal, COL_IRON_RED)
	if not gltf_buckets.has(SURFACE_BUOY_WRECK):
		return {}
	var main: PartMesh = gltf_buckets[SURFACE_BUOY_WRECK]
	_subdivide_long_edges(main, 0.22, 2)

	# Blend faded amber weathering onto upper hull shoulder & beacon rim before denting.
	for i: int in range(main.vertices.size()):
		var v := main.vertices[i]
		var c := main.colors[i]
		if c.a > 0.70 and v.y > 0.22 and v.y < 0.68:
			var t := clampf((v.y - 0.22) / 0.46, 0.0, 1.0)
			main.colors[i] = c.lerp(COL_AMBER_YELLOW, t * 0.62)

	# Two hull impact dents + tilted upper beacon bracket kink + barnacle waterline ring.
	_apply_dent(main, Vector3(0.95, 0.14, 0.34), Vector3(-0.94, 0.04, -0.34), 0.66, 0.46, 0.26, 9.1)
	_apply_dent(main, Vector3(-0.78, -0.22, -0.58), Vector3(0.80, 0.16, 0.58), 0.54, 0.42, 0.20, 9.6)
	_apply_lateral_buckle(main, 0.68, 2.65, Vector3(-0.12, 0.0, 0.10))
	_apply_kink_bend(main, Vector3(0.0, 2.38, 0.0), Vector3(0.35, 0.0, 0.94), Vector3.UP, 0.0, 0.32, deg_to_rad(15.0))
	_add_barnacle_belt(main, -0.10, Callable(self, "_warning_radius_at"), 10, 9012)

	var pose := _make_pose(1.25, 48.0, 24.0, 0.38)
	_transform_part(main, pose)

	# Short 1.3 m rusted anchor chain stub emerging from the bottom keel cone.
	var keel_pt := pose * Vector3(0.0, -1.04, 0.0)
	var chain_pts := PackedVector3Array([
		keel_pt,
		keel_pt + Vector3(-0.32, 0.34, 0.18),
		Vector3(keel_pt.x - 0.72, 0.06, keel_pt.z + 0.42),
		Vector3(keel_pt.x - 1.18, 0.04, keel_pt.z + 0.34),
	])
	_add_stud_link_chain(main, chain_pts, 0.27, 0.175, 0.106, 0.033, 9024)

	var hull_col := _make_capsule_col(pose * Vector3(0.0, -0.10, 0.0), pose.basis, 1.28, 2.55)
	var tower_col := _make_capsule_col(pose * Vector3(0.0, 1.80, 0.0), pose.basis, 0.68, 2.75)
	return {
		"parts": [main],
		"burial_offset_y": -0.08,
		"wave_barrier": true,
		"collision": [hull_col, tower_col],
		"perch_targets": [
			pose * Vector3(0.04, 2.90, 0.0),
			pose * Vector3(-0.74, 0.56, 0.0),
		],
	}


func _build_wreck_chain_drag() -> Dictionary:
	var main := PartMesh.new(SURFACE_BUOY_WRECK)
	# 15 heavy forged stud-links (15 x 56 = 840 tris at LOD0) spanning 4.8 m in an organic beach S-curve
	# with gentle vertical sand-burial undulations so sand swallows and reveals links naturally.
	var curve := PackedVector3Array()
	var samples := 28
	for i: int in range(samples):
		var t := float(i) / float(samples - 1)
		var x := lerpf(-2.42, 2.42, t)
		var z := 0.42 * sin(t * PI * 1.38 - 0.35) + 0.13 * cos(t * PI * 2.85 + 0.4)
		var y := 0.042 + 0.056 * sin(t * PI * 2.55 + 0.7)
		curve.append(Vector3(x, y, z))
	_add_stud_link_chain(main, curve, 0.32, 0.212, 0.126, 0.044, 10042, 18.0)

	return {
		"parts": [main],
		"burial_offset_y": -0.02,
		"wave_barrier": false,
		"collision": [],
		"perch_targets": [],
	}


func _build_wreck_harbour_cluster() -> Dictionary:
	var main := PartMesh.new(SURFACE_BUOY_WRECK)
	var rope_surf := _resolve_rope_surface()
	var wood_bucket := PartMesh.new(rope_surf)

	# 1. Cracked half-buried weathered wooden crate (freight_case.gltf).
	var crate_surf_map := {"timber": rope_surf, "crate": rope_surf, "beam": SURFACE_BUOY_WRECK}
	var crate_buckets := _load_gltf_parts("freight_case.gltf", _crate_palette(), COL_CRATE_TIMBER, crate_surf_map)
	if crate_buckets.is_empty():
		return {}
	var crate_xform := Transform3D(
		Basis(Vector3.UP, deg_to_rad(28.0)) * Basis(Vector3.RIGHT, deg_to_rad(18.0)) * Basis(Vector3.BACK, deg_to_rad(-14.0)) * Basis.from_scale(Vector3.ONE * 1.15),
		Vector3(-0.46, -0.14, -0.12)
	)
	for key: String in crate_buckets:
		var part: PartMesh = crate_buckets[key]
		_subdivide_long_edges(part, 0.24, 2)
		# Stove-in cracked top corner & warped weathered planks.
		_apply_dent(part, Vector3(0.42, 0.62, 0.30), Vector3(-0.42, -0.82, -0.38), 0.56, 0.44, 0.18, 11.2)
		_apply_warp_noise(part, 0.012, 5.0, 11.4)
		_transform_part(part, crate_xform)
		if key == SURFACE_ROPE_TIMBER and _has_rope_timber_mat:
			_remap_rope_timber_uvs(part, false)
			wood_bucket.append_part(part)
		else:
			main.append_part(part)

	# 2. Oil Drum A (weathered iron-red, deeply dented mid-body, leaning 29 deg against crate).
	var drum_a_buckets := _load_gltf_parts("fuel_drum.gltf", _fuel_drum_palette(COL_IRON_RED_WORN), COL_IRON_RED_WORN)
	if not drum_a_buckets.has(SURFACE_BUOY_WRECK):
		return {}
	var drum_a: PartMesh = drum_a_buckets[SURFACE_BUOY_WRECK]
	_subdivide_long_edges(drum_a, 0.18, 3)
	_apply_dent(drum_a, Vector3(0.31, 0.44, 0.06), Vector3(-0.96, 0.04, -0.26), 0.28, 0.24, 0.12, 11.6)
	var drum_a_xform := Transform3D(
		Basis(Vector3.UP, deg_to_rad(-42.0)) * Basis(Vector3.BACK, deg_to_rad(29.0)) * Basis.from_scale(Vector3.ONE * 1.12),
		Vector3(0.58, -0.10, 0.14)
	)
	_transform_part(drum_a, drum_a_xform)
	main.append_part(drum_a)

	# 3. Oil Drum B (dark sea-green/slate, crushed upper flank, lying 82 deg nearly horizontal in sand).
	var drum_b_buckets := _load_gltf_parts("fuel_drum.gltf", _fuel_drum_palette(COL_SEA_GREEN), COL_SEA_GREEN)
	if not drum_b_buckets.has(SURFACE_BUOY_WRECK):
		return {}
	var drum_b: PartMesh = drum_b_buckets[SURFACE_BUOY_WRECK]
	_subdivide_long_edges(drum_b, 0.18, 3)
	_apply_dent(drum_b, Vector3(-0.28, 0.50, 0.14), Vector3(0.88, -0.06, -0.46), 0.30, 0.26, 0.14, 11.9)
	var drum_b_xform := Transform3D(
		Basis(Vector3.UP, deg_to_rad(24.0)) * Basis(Vector3.BACK, deg_to_rad(-82.0)) * Basis.from_scale(Vector3.ONE * 1.10),
		Vector3(0.08, 0.22, 0.78)
	)
	_transform_part(drum_b, drum_b_xform)
	main.append_part(drum_b)

	# 4. Loose forged chain shackle + 3 heavy stud-links half-buried in sand beside Drum B.
	var shackle_xform := Transform3D(
		Basis(Vector3.UP, deg_to_rad(38.0)) * Basis(Vector3.RIGHT, deg_to_rad(84.0)),
		Vector3(-0.46, 0.06, 0.72)
	)
	_add_shackle(main, shackle_xform, 0.13, 0.030, COL_BARE_STEEL)
	var stub_chain := PackedVector3Array([
		Vector3(-0.56, 0.05, 0.78),
		Vector3(-0.84, 0.06, 0.92),
		Vector3(-1.14, 0.03, 0.86),
		Vector3(-1.38, 0.04, 1.02),
	])
	_add_stud_link_chain(main, stub_chain, 0.26, 0.17, 0.102, 0.032, 11050)

	var parts: Array[PartMesh] = [main]
	if not wood_bucket.is_empty():
		parts.append(wood_bucket)
	var cluster_col := _make_box_col(Vector3(-0.02, 0.42, 0.04), Basis(Vector3.UP, deg_to_rad(18.0)), Vector3(2.05, 0.92, 1.42))
	var drum_b_col := _make_capsule_col(drum_b_xform * Vector3(0.0, 0.45, 0.0), drum_b_xform.basis, 0.37, 1.05)
	return {
		"parts": parts,
		"burial_offset_y": -0.05,
		"wave_barrier": false,
		"collision": [cluster_col, drum_b_col],
		"perch_targets": [
			crate_xform * Vector3(-0.34, 0.70, -0.22),
			drum_a_xform * Vector3(0.0, 0.91, 0.0),
		],
	}


# ---------------------------------------------------------------------------
# Smooth Normal Recomputation, Ground/Hemi AO, Welding, Tangents & Baking
# ---------------------------------------------------------------------------

func _recompute_smooth_normals(part: PartMesh, smooth_angle_deg: float) -> void:
	var tri_count := part.indices.size() / 3
	var face_normals := PackedVector3Array()
	face_normals.resize(tri_count)
	var face_units := PackedVector3Array()
	face_units.resize(tri_count)
	var buckets: Dictionary = {}

	for t: int in range(tri_count):
		var i0 := part.indices[t * 3]
		var i1 := part.indices[t * 3 + 1]
		var i2 := part.indices[t * 3 + 2]
		var v0 := part.vertices[i0]
		var v1 := part.vertices[i1]
		var v2 := part.vertices[i2]
		# Godot CW front faces: outward area-weighted normal is (v2 - v0) x (v1 - v0).
		var fn := (v2 - v0).cross(v1 - v0)
		var fu := _safe_norm(fn, Vector3.UP)
		face_normals[t] = fn
		face_units[t] = fu
		for vi: int in [i0, i1, i2]:
			var key := _pos_key(part.vertices[vi])
			if not buckets.has(key):
				buckets[key] = []
			(buckets[key] as Array).append(t)

	var cos_thresh := cos(deg_to_rad(smooth_angle_deg))
	var vert_face := PackedInt32Array()
	vert_face.resize(part.vertices.size())
	vert_face.fill(-1)
	for t: int in range(tri_count):
		for c: int in range(3):
			var vi := part.indices[t * 3 + c]
			if vert_face[vi] == -1:
				vert_face[vi] = t

	for i: int in range(part.vertices.size()):
		var own_t := vert_face[i]
		if own_t == -1:
			continue
		var own_u := face_units[own_t]
		var key := _pos_key(part.vertices[i])
		var tris: Array = buckets[key]
		var accum := Vector3.ZERO
		for nt_var: Variant in tris:
			var nt: int = nt_var
			if own_u.dot(face_units[nt]) >= cos_thresh:
				accum += face_normals[nt]
		part.normals[i] = _safe_norm(accum, own_u)


func _bake_ground_and_hemi_ao(part: PartMesh, sand_y: float = 0.0) -> void:
	var is_rope_timber := part.surface_key == SURFACE_ROPE_TIMBER
	for i: int in range(part.vertices.size()):
		var v := part.vertices[i]
		var n := part.normals[i]
		var c := part.colors[i]
		var hemi_ao := lerpf(0.72, 1.04, clampf(n.y * 0.5 + 0.5, 0.0, 1.0))
		var sand_t := clampf((v.y - (sand_y - 0.14)) / 0.44, 0.0, 1.0)
		var sand_ao := lerpf(0.66, 1.0, sand_t * sand_t * (3.0 - 2.0 * sand_t))
		var micro := 0.95 + 0.08 * sin(v.x * 7.3 + v.y * 5.9 + v.z * 6.7)
		var shade := clampf(hemi_ao * sand_ao * micro, 0.56, 1.08)
		# Sand-line scouring strips paint survival alpha near and below sand burial plane on metal wrecks.
		var out_a := c.a
		if not is_rope_timber:
			var paint_keep := lerpf(0.08, 1.0, smoothstep(-0.08, 0.24, v.y - sand_y))
			out_a = clampf(c.a * paint_keep, 0.0, 1.0)
		part.colors[i] = Color(
			clampf(c.r * shade, 0.0, 1.0),
			clampf(c.g * shade, 0.0, 1.0),
			clampf(c.b * shade, 0.0, 1.0),
			out_a
		)


func _weld_vertices(part: PartMesh) -> void:
	var out_v := PackedVector3Array()
	var out_n := PackedVector3Array()
	var out_uv := PackedVector2Array()
	var out_c := PackedColorArray()
	var out_i := PackedInt32Array()
	var table: Dictionary = {}
	var remap := PackedInt32Array()
	remap.resize(part.vertices.size())
	remap.fill(-1)

	for t: int in range(0, part.indices.size() - 2, 3):
		var a := part.indices[t]
		var b := part.indices[t + 1]
		var c := part.indices[t + 2]
		var out_tri := [0, 0, 0]
		var in_tri := [a, b, c]
		for k: int in range(3):
			var vi: int = in_tri[k]
			if remap[vi] == -1:
				var v := part.vertices[vi]
				var n := part.normals[vi]
				var uv := part.uvs[vi]
				var col := part.colors[vi]
				var key := "%d,%d,%d|%d,%d,%d|%d,%d|%d,%d,%d,%d" % [
					roundi(v.x * 2000.0), roundi(v.y * 2000.0), roundi(v.z * 2000.0),
					roundi(n.x * 120.0), roundi(n.y * 120.0), roundi(n.z * 120.0),
					roundi(uv.x * 500.0), roundi(uv.y * 500.0),
					roundi(col.r * 64.0), roundi(col.g * 64.0), roundi(col.b * 64.0), roundi(col.a * 64.0)
				]
				if table.has(key):
					remap[vi] = int(table[key])
				else:
					var ni := out_v.size()
					out_v.append(v)
					out_n.append(n)
					out_uv.append(uv)
					out_c.append(col)
					table[key] = ni
					remap[vi] = ni
			out_tri[k] = remap[vi]
		if out_tri[0] != out_tri[1] and out_tri[1] != out_tri[2] and out_tri[2] != out_tri[0]:
			out_i.append(out_tri[0])
			out_i.append(out_tri[1])
			out_i.append(out_tri[2])

	part.vertices = out_v
	part.normals = out_n
	part.uvs = out_uv
	part.colors = out_c
	part.indices = out_i


func _compute_tangents(part: PartMesh) -> PackedFloat32Array:
	var vcount := part.vertices.size()
	var tan1 := PackedVector3Array()
	var tan2 := PackedVector3Array()
	tan1.resize(vcount)
	tan2.resize(vcount)

	for t: int in range(0, part.indices.size() - 2, 3):
		var i0 := part.indices[t]
		var i1 := part.indices[t + 1]
		var i2 := part.indices[t + 2]
		var e1 := part.vertices[i1] - part.vertices[i0]
		var e2 := part.vertices[i2] - part.vertices[i0]
		var duv1 := part.uvs[i1] - part.uvs[i0]
		var duv2 := part.uvs[i2] - part.uvs[i0]
		var det := duv1.x * duv2.y - duv1.y * duv2.x
		if absf(det) < 1e-8:
			continue
		var inv := 1.0 / det
		var sdir := (e1 * duv2.y - e2 * duv1.y) * inv
		var tdir := (e2 * duv1.x - e1 * duv2.x) * inv
		tan1[i0] += sdir
		tan1[i1] += sdir
		tan1[i2] += sdir
		tan2[i0] += tdir
		tan2[i1] += tdir
		tan2[i2] += tdir

	var tangents := PackedFloat32Array()
	tangents.resize(vcount * 4)
	for i: int in range(vcount):
		var n := part.normals[i]
		var t := tan1[i]
		var ortho := t - n * n.dot(t)
		if ortho.length_squared() < 1e-10:
			var ref := Vector3.UP if absf(n.y) < 0.9 else Vector3.RIGHT
			ortho = _safe_norm(ref.cross(n), Vector3.RIGHT)
		else:
			ortho = ortho.normalized()
		var sign_w := -1.0 if n.cross(t).dot(tan2[i]) < 0.0 else 1.0
		var o := i * 4
		tangents[o] = ortho.x
		tangents[o + 1] = ortho.y
		tangents[o + 2] = ortho.z
		tangents[o + 3] = sign_w
	return tangents


func _bake_and_save_wreck(mesh_name: String, spec: Dictionary) -> Dictionary:
	var raw_parts: Array = spec["parts"]
	var merged_by_surface: Dictionary = {}
	for item: Variant in raw_parts:
		var part := item as PartMesh
		if part == null or part.is_empty():
			continue
		var key := part.surface_key
		if not _materials.has(key):
			key = SURFACE_BUOY_WRECK
		if not merged_by_surface.has(key):
			merged_by_surface[key] = PartMesh.new(key)
		(merged_by_surface[key] as PartMesh).append_part(part)

	if merged_by_surface.is_empty():
		push_error("Wreck '%s' produced zero triangles." % mesh_name)
		return {}

	var surface_order: Array[String] = []
	if merged_by_surface.has(SURFACE_BUOY_WRECK):
		surface_order.append(SURFACE_BUOY_WRECK)
	if merged_by_surface.has(SURFACE_ROPE_TIMBER):
		surface_order.append(SURFACE_ROPE_TIMBER)

	var importer := ImporterMesh.new()
	var finalized_parts: Array[PartMesh] = []
	for surf_name: String in surface_order:
		var part: PartMesh = merged_by_surface[surf_name]
		_recompute_smooth_normals(part, SMOOTH_NORMAL_DEGREES)
		_bake_ground_and_hemi_ao(part, 0.0)
		_weld_vertices(part)
		var tangents := _compute_tangents(part)
		var arrays := []
		arrays.resize(Mesh.ARRAY_MAX)
		arrays[Mesh.ARRAY_VERTEX] = part.vertices
		arrays[Mesh.ARRAY_NORMAL] = part.normals
		arrays[Mesh.ARRAY_TANGENT] = tangents
		arrays[Mesh.ARRAY_TEX_UV] = part.uvs
		arrays[Mesh.ARRAY_COLOR] = part.colors
		arrays[Mesh.ARRAY_INDEX] = part.indices
		importer.add_surface(Mesh.PRIMITIVE_TRIANGLES, arrays, [], {}, _materials[surf_name], surf_name)
		finalized_parts.append(part)

	importer.generate_lods(LOD_NORMAL_MERGE_DEGREES, 0.0, [])
	var out_mesh := importer.get_mesh()
	if out_mesh == null:
		push_error("ImporterMesh.get_mesh() returned null for '%s'." % mesh_name)
		return {}
	out_mesh.resource_name = mesh_name

	var max_lods := 0
	var verified_tris := 0
	for s: int in range(out_mesh.get_surface_count()):
		var s_arrays: Array = out_mesh.surface_get_arrays(s)
		var s_idx: PackedInt32Array = s_arrays[Mesh.ARRAY_INDEX]
		verified_tris += s_idx.size() / 3
		max_lods = maxi(max_lods, importer.get_surface_lod_count(s))

	var out_path := OUTPUT_MESH_DIR + mesh_name + ".res"
	var save_err := ResourceSaver.save(out_mesh, out_path, ResourceSaver.FLAG_COMPRESS)
	if save_err != OK:
		push_error("Cannot save baked wreck mesh '%s': %s" % [out_path, error_string(save_err)])
		return {}

	var bounds := out_mesh.get_aabb()
	var perches := _resolve_perches(finalized_parts, spec["perch_targets"])
	return {
		"id": mesh_name,
		"category": "buoys",
		"path": out_path,
		"surface_count": surface_order.size(),
		"surfaces": surface_order,
		"aabb": {
			"min": _vec3_arr(bounds.position),
			"max": _vec3_arr(bounds.end),
		},
		"triangles_lod0": verified_tris,
		"lod_count": max_lods,
		"burial_offset_y": _round4(float(spec["burial_offset_y"])),
		"collision": spec["collision"],
		"wave_barrier": bool(spec["wave_barrier"]),
		"perches": perches,
	}


func _resolve_perches(parts: Array[PartMesh], targets: Array) -> Array:
	var perches: Array = []
	for item: Variant in targets:
		var target: Vector3 = item
		var best := _snap_perch_to_surface(parts, target, 0.55)
		perches.append(_vec3_arr(best))
	return perches


func _snap_perch_to_surface(parts: Array[PartMesh], target: Vector3, radius: float) -> Vector3:
	var best_pos := target
	var best_score := -INF
	var r_sq := radius * radius
	for part: PartMesh in parts:
		for i: int in range(part.vertices.size()):
			var v := part.vertices[i]
			if v.y < 0.25:
				continue
			var d_sq := v.distance_squared_to(target)
			if d_sq > r_sq:
				continue
			var n := part.normals[i]
			if n.y < 0.20:
				continue
			var score := v.y - sqrt(d_sq) * 0.45 + n.y * 0.20
			if score > best_score:
				best_score = score
				best_pos = v + Vector3(0.0, 0.015, 0.0)
	return best_pos


# ---------------------------------------------------------------------------
# Collision Shape Helpers & Math Utilities
# ---------------------------------------------------------------------------

func _make_capsule_col(center: Vector3, basis: Basis, radius: float, height: float) -> Dictionary:
	var rot_deg := basis.orthonormalized().get_euler() * (180.0 / PI)
	return {
		"type": "capsule",
		"center": _vec3_arr(center),
		"rotation_deg": _vec3_arr(rot_deg),
		"radius": _round4(radius),
		"height": _round4(maxf(height, radius * 2.02)),
	}


func _make_box_col(center: Vector3, basis: Basis, size: Vector3) -> Dictionary:
	var rot_deg := basis.orthonormalized().get_euler() * (180.0 / PI)
	return {
		"type": "box",
		"center": _vec3_arr(center),
		"rotation_deg": _vec3_arr(rot_deg),
		"size": _vec3_arr(size),
	}


func _write_manifest(manifest: Dictionary) -> bool:
	var abs_manifest := ProjectSettings.globalize_path(MANIFEST_PATH)
	var file := FileAccess.open(abs_manifest, FileAccess.WRITE)
	if file == null:
		push_error("Cannot open buoy manifest for writing '%s': %s" % [MANIFEST_PATH, error_string(FileAccess.get_open_error())])
		return false
	file.store_string(JSON.stringify(manifest, "  ") + "\n")
	file.close()
	return true


func _push_tri(idx: Array[int], a: int, b: int, c: int) -> void:
	idx.append(a)
	idx.append(b)
	idx.append(c)


func _pos_key(v: Vector3) -> Vector3i:
	return Vector3i(roundi(v.x * 2000.0), roundi(v.y * 2000.0), roundi(v.z * 2000.0))


func _box_uv(pos: Vector3, normal: Vector3) -> Vector2:
	var an := normal.abs()
	if an.y >= an.x and an.y >= an.z:
		return Vector2(pos.x, pos.z) * METRIC_UV_SCALE
	if an.x >= an.z:
		return Vector2(pos.z, pos.y) * METRIC_UV_SCALE
	return Vector2(pos.x, pos.y) * METRIC_UV_SCALE


func _safe_norm(v: Vector3, fallback: Vector3) -> Vector3:
	return v.normalized() if v.length_squared() > 1e-12 else fallback


func _round4(val: float) -> float:
	return snappedf(val, 0.0001)


func _vec3_arr(v: Vector3) -> Array:
	return [_round4(v.x), _round4(v.y), _round4(v.z)]
