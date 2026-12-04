extends SceneTree
## Deterministic procedural sculptor & baker for the 4 North Sea coastal flora
## meshes designed for bold, sculptural readability under the Kuwahara oil-paint
## filter with zero new shaders and zero new textures.

const OUT_DIR := "res://world/voyage/shoal_kit/meshes/flora/"
const MANIFEST_PATH := "res://world/voyage/shoal_kit/meshes/flora_manifest.json"
const DEBRIS_MAT_PATH := "res://world/voyage/shoal_kit/materials/shoal_debris.tres"
const LOD_MERGE_ANGLE_DEG := 25.0

const MAT_FOLIAGE := "foliage"
const MAT_DEBRIS := "debris"
const STEM_UV := Vector2(-1.0, 0.0)

const SEED_LYME_REED := 4101
const SEED_SANDWORT := 4207
const SEED_GORSE := 4319
const SEED_KELP := 4423

# North Sea coastal palette (authored in natural mid-values for foliage/debris shaders).
const REED_ROOT_COL := Color(0.075, 0.125, 0.108, 1.0)
const REED_GLAUCOUS_COL := Color(0.175, 0.262, 0.222, 1.0)
const REED_SAGE_COL := Color(0.305, 0.345, 0.218, 1.0)
const REED_STRAW_COL := Color(0.555, 0.482, 0.278, 1.0)
const REED_PLUME_COL := Color(0.640, 0.562, 0.340, 1.0)

const SANDWORT_STEM_BASE := Color(0.285, 0.140, 0.105, 1.0)
const SANDWORT_STEM_TIP := Color(0.215, 0.225, 0.145, 1.0)
const SANDWORT_LEAF_DEEP := Color(0.130, 0.198, 0.148, 1.0)
const SANDWORT_LEAF_MID := Color(0.235, 0.320, 0.238, 1.0)
const SANDWORT_LEAF_FROST := Color(0.345, 0.405, 0.305, 1.0)
const SANDWORT_LEAF_BLUSH := Color(0.325, 0.245, 0.175, 1.0)
const SANDWORT_BLOOM_CREAM := Color(0.755, 0.715, 0.595, 1.0)
const SANDWORT_BLOOM_PINK := Color(0.725, 0.555, 0.555, 1.0)
const SANDWORT_BLOOM_CORE := Color(0.555, 0.435, 0.175, 1.0)

const GORSE_BARK_ROOT := Color(0.082, 0.076, 0.068, 1.0)
const GORSE_BARK_MID := Color(0.185, 0.174, 0.156, 1.0)
const GORSE_BARK_TIP := Color(0.255, 0.238, 0.206, 1.0)
const GORSE_LEAF_SHADE := Color(0.052, 0.092, 0.046, 1.0)
const GORSE_LEAF_MID := Color(0.125, 0.200, 0.096, 1.0)
const GORSE_LEAF_SAGE := Color(0.205, 0.278, 0.158, 1.0)
const GORSE_LEAF_CREST := Color(0.268, 0.328, 0.185, 1.0)
const GORSE_BLOSSOM_BASE := Color(0.360, 0.285, 0.110, 1.0)
const GORSE_BLOSSOM_OCHRE := Color(0.625, 0.475, 0.138, 1.0)
const GORSE_BLOSSOM_SUN := Color(0.720, 0.575, 0.195, 1.0)

const KELP_TAR_DARK := Color(0.052, 0.058, 0.036, 1.0)
const KELP_OLIVE_WET := Color(0.098, 0.114, 0.058, 1.0)
const KELP_BRONZE_MID := Color(0.185, 0.174, 0.082, 1.0)
const KELP_OCHRE_DRY := Color(0.315, 0.275, 0.138, 1.0)
const KELP_SALT_TIP := Color(0.455, 0.402, 0.228, 1.0)
const KELP_BLADDER_TOP := Color(0.295, 0.258, 0.112, 1.0)
const KELP_STIPE_DARK := Color(0.085, 0.082, 0.054, 1.0)


static func scale_rgb(c: Color, factor: float) -> Color:
	return Color(
		clampf(c.r * factor, 0.0, 1.0),
		clampf(c.g * factor, 0.0, 1.0),
		clampf(c.b * factor, 0.0, 1.0),
		1.0
	)


static func ortho_basis(axis: Vector3) -> Array[Vector3]:
	var t := axis.normalized()
	var ref := Vector3.RIGHT if absf(t.y) > 0.85 else Vector3.UP
	var s := t.cross(ref).normalized()
	var u := s.cross(t).normalized()
	return [t, s, u]


static func quad_bezier(a: Vector3, b: Vector3, c: Vector3, t: float) -> Vector3:
	return a.lerp(b, t).lerp(b.lerp(c, t), t)


static func quad_bezier_tan(a: Vector3, b: Vector3, c: Vector3, t: float) -> Vector3:
	var tan_v := 2.0 * (1.0 - t) * (b - a) + 2.0 * t * (c - b)
	return tan_v.normalized() if tan_v.length_squared() > 1e-10 else Vector3.UP


class FloraBuilder:
	var verts := PackedVector3Array()
	var uvs := PackedVector2Array()
	var uv2s := PackedVector2Array()
	var colors := PackedColorArray()
	var indices := PackedInt32Array()
	var weld_pairs := PackedInt32Array()

	func add_vertex(pos: Vector3, uv: Vector2, col: Color, flex: float = 0.0) -> int:
		var idx := verts.size()
		verts.append(pos)
		uvs.append(uv)
		uv2s.append(Vector2(flex, 0.0))
		colors.append(Color(clampf(col.r, 0.0, 1.0), clampf(col.g, 0.0, 1.0), clampf(col.b, 0.0, 1.0), 1.0))
		return idx

	func mark_weld(a: int, b: int) -> void:
		weld_pairs.append(a)
		weld_pairs.append(b)

	func add_tri_oriented(a: int, b: int, c: int, outward: Vector3) -> void:
		var n := (verts[c] - verts[a]).cross(verts[b] - verts[a])
		if n.length_squared() < 1e-12:
			return
		if n.dot(outward) >= 0.0:
			indices.append(a); indices.append(b); indices.append(c)
		else:
			indices.append(a); indices.append(c); indices.append(b)

	func add_quad_oriented(p00: int, p01: int, p11: int, p10: int, outward: Vector3) -> void:
		add_tri_oriented(p00, p01, p11, outward)
		add_tri_oriented(p00, p11, p10, outward)

	func _accumulate_nt(normals: PackedVector3Array, tan1: PackedVector3Array, tan2: PackedVector3Array) -> void:
		for t in range(indices.size() / 3):
			var i0 := indices[t * 3]
			var i1 := indices[t * 3 + 1]
			var i2 := indices[t * 3 + 2]
			var v0 := verts[i0]
			var v1 := verts[i1]
			var v2 := verts[i2]
			var fn := (v2 - v0).cross(v1 - v0)
			normals[i0] += fn; normals[i1] += fn; normals[i2] += fn
			_accum_tri_tangent(i0, i1, i2, v1 - v0, v2 - v0, tan1, tan2)

	func _accum_tri_tangent(i0: int, i1: int, i2: int, e1: Vector3, e2: Vector3,
			tan1: PackedVector3Array, tan2: PackedVector3Array) -> void:
		var du1 := uvs[i1].x - uvs[i0].x
		var dv1 := uvs[i1].y - uvs[i0].y
		var du2 := uvs[i2].x - uvs[i0].x
		var dv2 := uvs[i2].y - uvs[i0].y
		var det := du1 * dv2 - du2 * dv1
		if absf(det) <= 1e-8:
			return
		var inv := 1.0 / det
		var td := (e1 * dv2 - e2 * dv1) * inv
		var bd := (e2 * du1 - e1 * du2) * inv
		tan1[i0] += td; tan1[i1] += td; tan1[i2] += td
		tan2[i0] += bd; tan2[i1] += bd; tan2[i2] += bd

	func _apply_welds(normals: PackedVector3Array, tan1: PackedVector3Array, tan2: PackedVector3Array) -> void:
		for w in range(0, weld_pairs.size(), 2):
			var a := weld_pairs[w]
			var b := weld_pairs[w + 1]
			var sn := normals[a] + normals[b]
			var st1 := tan1[a] + tan1[b]
			var st2 := tan2[a] + tan2[b]
			normals[a] = sn; normals[b] = sn
			tan1[a] = st1; tan1[b] = st1
			tan2[a] = st2; tan2[b] = st2

	func _pack_tangents(normals: PackedVector3Array, tan1: PackedVector3Array, tan2: PackedVector3Array) -> PackedFloat32Array:
		var v_count := verts.size()
		var tangents := PackedFloat32Array()
		tangents.resize(v_count * 4)
		for i in range(v_count):
			var n := normals[i].normalized() if normals[i].length_squared() >= 1e-12 else Vector3.UP
			normals[i] = n
			var td := tan1[i] - n * n.dot(tan1[i])
			if td.length_squared() < 1e-10:
				var fb := Vector3.UP if absf(n.y) < 0.9 else Vector3.RIGHT
				td = n.cross(fb).normalized()
			else:
				td = td.normalized()
			var sgn := -1.0 if n.cross(td).dot(tan2[i]) < 0.0 else 1.0
			var b := i * 4
			tangents[b] = td.x; tangents[b + 1] = td.y; tangents[b + 2] = td.z; tangents[b + 3] = sgn
		return tangents

	func build_arrays() -> Array:
		var v_count := verts.size()
		var normals := PackedVector3Array(); normals.resize(v_count)
		var tan1 := PackedVector3Array(); tan1.resize(v_count)
		var tan2 := PackedVector3Array(); tan2.resize(v_count)
		normals.fill(Vector3.ZERO); tan1.fill(Vector3.ZERO); tan2.fill(Vector3.ZERO)
		_accumulate_nt(normals, tan1, tan2)
		_apply_welds(normals, tan1, tan2)
		var tangents := _pack_tangents(normals, tan1, tan2)
		var arrays := []
		arrays.resize(Mesh.ARRAY_MAX)
		arrays[Mesh.ARRAY_VERTEX] = verts
		arrays[Mesh.ARRAY_NORMAL] = normals
		arrays[Mesh.ARRAY_TANGENT] = tangents
		arrays[Mesh.ARRAY_TEX_UV] = uvs
		arrays[Mesh.ARRAY_TEX_UV2] = uv2s
		arrays[Mesh.ARRAY_COLOR] = colors
		arrays[Mesh.ARRAY_INDEX] = indices
		return arrays


# ---------------------------------------------------------------------------
# Reusable Botanical Geometry Primitives
# ---------------------------------------------------------------------------

static func _add_v_blade(fb: FloraBuilder, foot: Vector3, ctrl: Vector3, tip: Vector3,
		half_w: float, v_depth: float, spans: int, cols: Array[Color], tip_flex: float) -> void:
	var across := (tip - foot).cross(Vector3.UP)
	across = across.normalized() if across.length_squared() > 1e-6 else Vector3.RIGHT
	var prev: Array[int] = _v_blade_ring(fb, foot, ctrl, tip, across, half_w, v_depth, 0.0, cols, tip_flex)
	for i in range(1, spans):
		var t := float(i) / float(spans)
		var next: Array[int] = _v_blade_ring(fb, foot, ctrl, tip, across, half_w, v_depth, t, cols, tip_flex)
		var up_n := across.cross(quad_bezier_tan(foot, ctrl, tip, t - 0.5 / float(spans))).normalized()
		fb.add_quad_oriented(prev[0], next[0], next[1], prev[1], up_n)
		fb.add_quad_oriented(prev[1], next[1], next[2], prev[2], up_n)
		prev = next
	var tip_n := across.cross(quad_bezier_tan(foot, ctrl, tip, 1.0)).normalized()
	var tip_idx := fb.add_vertex(tip, Vector2(0.5, 1.0), cols[3], tip_flex)
	fb.add_tri_oriented(prev[0], tip_idx, prev[1], tip_n)
	fb.add_tri_oriented(prev[1], tip_idx, prev[2], tip_n)


static func _v_blade_ring(fb: FloraBuilder, foot: Vector3, ctrl: Vector3, tip: Vector3,
		across: Vector3, half_w: float, v_depth: float, t: float, cols: Array[Color], tip_flex: float) -> Array[int]:
	var center := quad_bezier(foot, ctrl, tip, t)
	var up_n := across.cross(quad_bezier_tan(foot, ctrl, tip, t)).normalized()
	var taper := (1.0 - t * t * 0.85) * (0.76 + 0.24 * sin(PI * t))
	var w := half_w * taper
	var crease := v_depth * (1.0 - t * 0.70)
	var col := _sample_grad4(cols, t)
	var flex := tip_flex * pow(t, 1.65)
	var l_idx := fb.add_vertex(center - across * w + up_n * crease, Vector2(0.0, t), scale_rgb(col, 0.94), flex)
	var c_idx := fb.add_vertex(center - up_n * (crease * 0.45), Vector2(0.5, t), scale_rgb(col, 1.05), flex)
	var r_idx := fb.add_vertex(center + across * w + up_n * crease, Vector2(1.0, t), scale_rgb(col, 0.92), flex)
	return [l_idx, c_idx, r_idx]


static func _sample_grad4(cols: Array[Color], t: float) -> Color:
	var ct := clampf(t, 0.0, 1.0)
	if ct < 0.35:
		return cols[0].lerp(cols[1], ct / 0.35)
	if ct < 0.72:
		return cols[1].lerp(cols[2], (ct - 0.35) / 0.37)
	return cols[2].lerp(cols[3], (ct - 0.72) / 0.28)


static func _add_tapered_tube(fb: FloraBuilder, pts: Array[Vector3], radii: Array[float],
		cols: Array[Color], flexes: Array[float], sides: int, cap_top: bool) -> void:
	var rings: Array = []
	for i in range(pts.size()):
		var prev_p := pts[maxi(i - 1, 0)]
		var next_p := pts[mini(i + 1, pts.size() - 1)]
		var ob := ortho_basis(next_p - prev_p)
		rings.append(_tube_ring(fb, pts[i], ob[1], ob[2], radii[i], cols[i], flexes[i], sides))
	for i in range(pts.size() - 1):
		_connect_tube_rings(fb, rings[i], rings[i + 1], pts[i].lerp(pts[i + 1], 0.5), sides)
	if cap_top:
		var last_i := pts.size() - 1
		var top_dir := (pts[last_i] - pts[last_i - 1]).normalized()
		var tip_idx := fb.add_vertex(pts[last_i] + top_dir * (radii[last_i] * 1.3), STEM_UV, cols[last_i], flexes[last_i])
		var last_ring: Array = rings[last_i]
		for j in range(sides):
			fb.add_tri_oriented(last_ring[j], last_ring[(j + 1) % sides], tip_idx, top_dir)


static func _tube_ring(fb: FloraBuilder, center: Vector3, side_a: Vector3, side_b: Vector3,
		rad: float, col: Color, flex: float, sides: int) -> Array[int]:
	var ring: Array[int] = []
	for j in range(sides):
		var ang := TAU * float(j) / float(sides)
		var dir := side_a * cos(ang) + side_b * sin(ang)
		var shade := 0.84 + 0.18 * clampf(dir.y * 0.5 + 0.5, 0.0, 1.0)
		ring.append(fb.add_vertex(center + dir * rad, STEM_UV, scale_rgb(col, shade), flex))
	return ring


static func _connect_tube_rings(fb: FloraBuilder, r0: Array, r1: Array, mid: Vector3, sides: int) -> void:
	for j in range(sides):
		var jn := (j + 1) % sides
		var fc := (fb.verts[r0[j]] + fb.verts[r0[jn]] + fb.verts[r1[j]] + fb.verts[r1[jn]]) * 0.25
		fb.add_quad_oriented(r0[j], r1[j], r1[jn], r0[jn], fc - mid)


static func _add_spatulate_leaf(fb: FloraBuilder, base_p: Vector3, dir: Vector3, roll: float,
		length: float, half_w: float, arch: float, c_base: Color, c_mid: Color, c_tip: Color,
		flex_base: float, flex_tip: float) -> void:
	# Plump curved succulent leaf (broad mid-belly, gently nodding tip) for lush sandwort mats.
	var fwd := dir.normalized()
	var side := fwd.cross(Vector3.UP)
	side = side.normalized() if side.length_squared() > 1e-6 else Vector3.RIGHT
	var up := side.cross(fwd).normalized()
	var r_side := (side * cos(roll) + up * sin(roll)).normalized()
	var r_up := r_side.cross(fwd).normalized()
	var wide_p := base_p + fwd * (length * 0.52) + r_up * arch
	var tip_p := base_p + fwd * length - r_up * (arch * 0.20)
	var b_i := fb.add_vertex(base_p, Vector2(0.5, 0.0), c_base, flex_base)
	var ml_i := fb.add_vertex(wide_p - r_side * half_w + r_up * (arch * 0.25), Vector2(0.0, 0.52), scale_rgb(c_mid, 0.94), lerpf(flex_base, flex_tip, 0.55))
	var mc_i := fb.add_vertex(wide_p - r_up * (arch * 0.28), Vector2(0.5, 0.52), scale_rgb(c_mid, 1.06), lerpf(flex_base, flex_tip, 0.52))
	var mr_i := fb.add_vertex(wide_p + r_side * half_w + r_up * (arch * 0.25), Vector2(1.0, 0.52), scale_rgb(c_mid, 0.92), lerpf(flex_base, flex_tip, 0.55))
	var t_i := fb.add_vertex(tip_p, Vector2(0.5, 1.0), c_tip, flex_tip)
	fb.add_tri_oriented(b_i, ml_i, mc_i, r_up)
	fb.add_tri_oriented(b_i, mc_i, mr_i, r_up)
	fb.add_tri_oriented(ml_i, t_i, mc_i, r_up)
	fb.add_tri_oriented(mc_i, t_i, mr_i, r_up)


static func _add_arched_spray(fb: FloraBuilder, base_p: Vector3, dir: Vector3, roll: float,
		length: float, half_w: float, droop: float, c_base: Color, c_mid: Color, c_tip: Color,
		flex_base: float, flex_tip: float) -> void:
	# Softly domed botanical bough spray (domed center keel + drooping tip) for billowy coastal shrubs.
	var fwd := dir.normalized()
	var side := fwd.cross(Vector3.UP)
	side = side.normalized() if side.length_squared() > 1e-6 else Vector3.RIGHT
	var up := side.cross(fwd).normalized()
	var r_side := (side * cos(roll) + up * sin(roll)).normalized()
	var r_up := r_side.cross(fwd).normalized()
	var mid_p := base_p + fwd * (length * 0.56) + r_up * (droop * 0.65)
	var tip_p := base_p + fwd * length - r_up * (droop * 0.40)
	var b_i := fb.add_vertex(base_p, Vector2(0.5, 0.0), c_base, flex_base)
	var ml_i := fb.add_vertex(mid_p - r_side * half_w - r_up * (droop * 0.32), Vector2(0.0, 0.56), scale_rgb(c_mid, 0.90), lerpf(flex_base, flex_tip, 0.58))
	var mc_i := fb.add_vertex(mid_p + r_up * (droop * 0.45), Vector2(0.5, 0.56), scale_rgb(c_mid, 1.08), lerpf(flex_base, flex_tip, 0.54))
	var mr_i := fb.add_vertex(mid_p + r_side * half_w - r_up * (droop * 0.32), Vector2(1.0, 0.56), scale_rgb(c_mid, 0.92), lerpf(flex_base, flex_tip, 0.58))
	var t_i := fb.add_vertex(tip_p, Vector2(0.5, 1.0), c_tip, flex_tip)
	fb.add_tri_oriented(b_i, ml_i, mc_i, r_up)
	fb.add_tri_oriented(b_i, mc_i, mr_i, r_up)
	fb.add_tri_oriented(ml_i, t_i, mc_i, r_up)
	fb.add_tri_oriented(mc_i, t_i, mr_i, r_up)


# ---------------------------------------------------------------------------
# 1. Dune Lyme Reed (Leymus arenarius) — ~240-340 tris, ~1.15-1.35 m tall
# ---------------------------------------------------------------------------

static func build_dune_lyme_reed() -> FloraBuilder:
	var fb := FloraBuilder.new()
	var rng := RandomNumberGenerator.new()
	rng.seed = SEED_LYME_REED
	_add_lyme_core_blades(fb, rng)
	_add_lyme_outer_blades(fb, rng)
	_add_lyme_seed_plumes(fb, rng)
	return fb


static func _lyme_blade_colors(rng: RandomNumberGenerator, dry_bias: float) -> Array[Color]:
	var dry := clampf(dry_bias + pow(rng.randf(), 2.2) * 0.55, 0.0, 0.85)
	var mid := REED_GLAUCOUS_COL.lerp(REED_SAGE_COL, dry * 0.45)
	var upper := REED_SAGE_COL.lerp(REED_STRAW_COL, dry * 0.65)
	var tip := REED_SAGE_COL.lerp(REED_STRAW_COL, clampf(0.55 + dry * 0.45, 0.0, 1.0))
	return [REED_ROOT_COL, mid, upper, tip]


static func _add_lyme_core_blades(fb: FloraBuilder, rng: RandomNumberGenerator) -> void:
	for i in range(5):
		var ang := (float(i) + rng.randf_range(-0.22, 0.22)) * TAU / 5.0
		var dir := Vector3(cos(ang), 0.0, sin(ang))
		var foot := dir * rng.randf_range(0.035, 0.095) + Vector3(0.0, -0.055, 0.0)
		var h := rng.randf_range(0.95, 1.18)
		var reach := rng.randf_range(0.32, 0.44)
		var wind_push := Vector3(rng.randf_range(0.10, 0.20), 0.0, rng.randf_range(-0.04, 0.04))
		var ctrl := foot + dir * (reach * 0.36) + wind_push * 0.36 + Vector3(0.0, h * 0.90, 0.0)
		var tip := foot + dir * reach + wind_push + Vector3(0.0, h * rng.randf_range(0.76, 0.92), 0.0)
		var hw := rng.randf_range(0.038, 0.049)
		_add_v_blade(fb, foot, ctrl, tip, hw, 0.014, 5, _lyme_blade_colors(rng, 0.12), rng.randf_range(0.86, 0.96))


static func _add_lyme_outer_blades(fb: FloraBuilder, rng: RandomNumberGenerator) -> void:
	for i in range(7):
		var ang := (float(i) + 0.42 + rng.randf_range(-0.18, 0.18)) * TAU / 7.0
		var dir := Vector3(cos(ang), 0.0, sin(ang))
		var foot := dir * rng.randf_range(0.075, 0.145) + Vector3(0.0, -0.05, 0.0)
		var h := rng.randf_range(0.58, 0.90)
		var reach := rng.randf_range(0.36, 0.48)
		var wind_push := Vector3(rng.randf_range(0.06, 0.15), 0.0, rng.randf_range(-0.04, 0.04))
		var ctrl := foot + dir * (reach * 0.56) + wind_push * 0.42 + Vector3(0.0, h * 0.90, 0.0)
		var tip := foot + dir * reach + wind_push + Vector3(0.0, h * rng.randf_range(0.58, 0.78), 0.0)
		var hw := rng.randf_range(0.032, 0.043)
		_add_v_blade(fb, foot, ctrl, tip, hw, 0.012, 5, _lyme_blade_colors(rng, 0.34), rng.randf_range(0.66, 0.86))


static func _add_lyme_seed_plumes(fb: FloraBuilder, rng: RandomNumberGenerator) -> void:
	var specs := [
		[Vector3(-0.04, -0.055, -0.03), 1.30, 0.34, -0.05],
		[Vector3(0.05, -0.055, 0.05), 1.22, 0.38, 0.07],
		[Vector3(-0.02, -0.055, 0.05), 1.14, 0.28, -0.08],
	]
	for sp in specs:
		var root: Vector3 = sp[0]
		var top_y: float = float(sp[1])
		var lean_x: float = float(sp[2])
		var lean_z: float = float(sp[3])
		var ctrl := root + Vector3(lean_x * 0.22, top_y * 0.86, lean_z * 0.32)
		var ear_tip := root + Vector3(lean_x, top_y, lean_z)
		var p1 := quad_bezier(root, ctrl, ear_tip, 0.40)
		var ear_base := quad_bezier(root, ctrl, ear_tip, 0.74)
		_add_tapered_tube(fb, [root, p1, ear_base], [0.008, 0.0065, 0.0055],
			[REED_ROOT_COL, REED_SAGE_COL, REED_STRAW_COL], [0.0, 0.32, 0.74], 3, false)
		_add_plume_spike(fb, ear_base, quad_bezier(root, ctrl, ear_tip, 0.88), ear_tip, rng)


static func _add_plume_spike(fb: FloraBuilder, base_p: Vector3, mid_p: Vector3,
		tip_p: Vector3, rng: RandomNumberGenerator) -> void:
	_add_tapered_tube(fb, [base_p, mid_p, tip_p], [0.010, 0.017, 0.004],
		[REED_STRAW_COL, REED_PLUME_COL, scale_rgb(REED_PLUME_COL, 1.07)], [0.74, 0.89, 1.0], 3, true)
	var axis := (tip_p - base_p).normalized()
	var ob := ortho_basis(axis)
	for i in range(6):
		var t := (float(i) + 0.35) / 6.2
		var p := quad_bezier(base_p, mid_p, tip_p, t)
		var side_sign := -1.0 if (i % 2 == 0) else 1.0
		var wing := (ob[1] * side_sign + ob[2] * rng.randf_range(-0.65, 0.65)).normalized()
		var flex := lerpf(0.76, 1.0, t)
		var a := fb.add_vertex(p, STEM_UV, REED_STRAW_COL, flex)
		var b := fb.add_vertex(p + axis * 0.048 + wing * 0.014, STEM_UV, REED_PLUME_COL, minf(1.0, flex + 0.04))
		var c := fb.add_vertex(p + axis * 0.088 + wing * 0.046, STEM_UV, scale_rgb(REED_PLUME_COL, 1.09), minf(1.0, flex + 0.08))
		fb.add_tri_oriented(a, b, c, ob[2])


# ---------------------------------------------------------------------------
# 2. Beach Sandwort Mat (Honckenya peploides) — ~180-260 tris, ~0.16-0.26 m
# ---------------------------------------------------------------------------

static func build_beach_sandwort_mat() -> FloraBuilder:
	var fb := FloraBuilder.new()
	var rng := RandomNumberGenerator.new()
	rng.seed = SEED_SANDWORT
	var bloom_sites: Array[Vector3] = []
	_add_sandwort_runners(fb, rng, bloom_sites)
	_add_sandwort_cushion_core(fb, rng, bloom_sites)
	_add_sandwort_blossoms(fb, rng, bloom_sites)
	return fb


static func _add_sandwort_runners(fb: FloraBuilder, rng: RandomNumberGenerator, bloom_sites: Array[Vector3]) -> void:
	# Asymmetric natural drift angles & lengths (never a uniform wagon wheel).
	var runner_angles: Array[float] = [0.05, 0.92, 1.85, 2.95, 3.88, 5.05]
	var runner_reaches: Array[float] = [0.58, 0.48, 0.54, 0.44, 0.56, 0.50]
	for i in range(runner_angles.size()):
		var ang := runner_angles[i]
		var dir := Vector3(cos(ang), 0.0, sin(ang))
		var side := Vector3(-dir.z, 0.0, dir.x)
		var reach := runner_reaches[i]
		var bend := rng.randf_range(-0.18, 0.18)
		var p0 := Vector3(rng.randf_range(-0.04, 0.04), -0.022, rng.randf_range(-0.04, 0.04))
		var p1 := dir * (reach * 0.48) + side * bend + Vector3(0.0, rng.randf_range(0.032, 0.068), 0.0)
		var p2 := dir * reach + side * (bend * 0.45) + Vector3(0.0, rng.randf_range(0.055, 0.115), 0.0)
		_add_creeping_stem_ridge(fb, p0, p1, p2)
		_populate_runner_leaves(fb, rng, p0, p1, p2, side, i, bloom_sites)


static func _add_creeping_stem_ridge(fb: FloraBuilder, p0: Vector3, p1: Vector3, p2: Vector3) -> void:
	var pts: Array[Vector3] = [p0, p1, p2]
	var cols: Array[Color] = [SANDWORT_STEM_BASE, SANDWORT_STEM_BASE.lerp(SANDWORT_STEM_TIP, 0.55), SANDWORT_STEM_TIP]
	var flexes: Array[float] = [0.0, 0.06, 0.14]
	var rings: Array = []
	for i in range(3):
		var fwd := (pts[mini(i + 1, 2)] - pts[maxi(i - 1, 0)]).normalized()
		var side := Vector3.UP.cross(fwd).normalized()
		var w := lerpf(0.015, 0.008, float(i) * 0.5)
		var h := lerpf(0.012, 0.007, float(i) * 0.5)
		rings.append([
			fb.add_vertex(pts[i] - side * w, STEM_UV, scale_rgb(cols[i], 0.85), flexes[i]),
			fb.add_vertex(pts[i] + Vector3.UP * h, STEM_UV, scale_rgb(cols[i], 1.08), flexes[i]),
			fb.add_vertex(pts[i] + side * w, STEM_UV, scale_rgb(cols[i], 0.85), flexes[i]),
		])
	for i in range(2):
		fb.add_quad_oriented(rings[i][0], rings[i + 1][0], rings[i + 1][1], rings[i][1], Vector3.UP)
		fb.add_quad_oriented(rings[i][1], rings[i + 1][1], rings[i + 1][2], rings[i][2], Vector3.UP)


static func _populate_runner_leaves(fb: FloraBuilder, rng: RandomNumberGenerator,
		p0: Vector3, p1: Vector3, p2: Vector3, side: Vector3, r_idx: int, bloom_sites: Array[Vector3]) -> void:
	for step in range(2):
		var t := 0.28 + float(step) * 0.36
		var anchor := quad_bezier(p0, p1, p2, t)
		var fwd := quad_bezier_tan(p0, p1, p2, t)
		for sgn: float in [-1.0, 1.0]:
			var l_dir: Vector3 = (fwd * rng.randf_range(0.55, 0.85) + side * (sgn * rng.randf_range(0.52, 0.82)) + Vector3(0.0, rng.randf_range(0.18, 0.38), 0.0)).normalized()
			var tip_c := SANDWORT_LEAF_BLUSH if (step == 1 and rng.randf() < 0.25) else SANDWORT_LEAF_FROST
			_add_spatulate_leaf(fb, anchor, l_dir, rng.randf_range(-0.28, 0.28),
				rng.randf_range(0.115, 0.155), rng.randf_range(0.044, 0.058), 0.016,
				SANDWORT_LEAF_DEEP, SANDWORT_LEAF_MID, tip_c, 0.04 + t * 0.08, 0.16 + t * 0.10)
	var tip_dir := (quad_bezier_tan(p0, p1, p2, 1.0) + Vector3(0.0, 0.28, 0.0)).normalized()
	_add_spatulate_leaf(fb, p2, tip_dir, rng.randf_range(-0.20, 0.20), rng.randf_range(0.10, 0.135), 0.046, 0.014,
		SANDWORT_LEAF_MID, SANDWORT_LEAF_FROST, SANDWORT_LEAF_FROST, 0.14, 0.27)
	if r_idx < 4:
		bloom_sites.append(quad_bezier(p0, p1, p2, rng.randf_range(0.38, 0.78)) + Vector3(0.0, 0.062, 0.0))


static func _add_sandwort_cushion_core(fb: FloraBuilder, rng: RandomNumberGenerator, bloom_sites: Array[Vector3]) -> void:
	# Dense overlapping fleshy central cushion (eliminates center hole & bridges runners organically).
	for ring in range(2):
		var count := 6 if ring == 0 else 7
		var rad := 0.018 if ring == 0 else 0.130
		var base_y := 0.052 if ring == 0 else 0.032
		for i in range(count):
			var ang := (float(i) + float(ring) * 0.45 + rng.randf_range(-0.22, 0.22)) * TAU / float(count)
			var anchor := Vector3(cos(ang) * rad, base_y, sin(ang) * rad)
			var elev := rng.randf_range(0.32, 0.65) if ring == 0 else rng.randf_range(0.22, 0.48)
			var dir := Vector3(cos(ang), elev, sin(ang)).normalized()
			var c_tip := SANDWORT_LEAF_FROST if ring == 0 else SANDWORT_LEAF_MID.lerp(SANDWORT_LEAF_FROST, 0.7)
			_add_spatulate_leaf(fb, anchor, dir, rng.randf_range(-0.28, 0.28),
				rng.randf_range(0.125, 0.165), rng.randf_range(0.048, 0.062), 0.018,
				SANDWORT_LEAF_DEEP, SANDWORT_LEAF_MID, c_tip, 0.03, 0.22)
	bloom_sites.append(Vector3(-0.04, 0.165, -0.03))
	bloom_sites.append(Vector3(0.08, 0.185, 0.05))
	bloom_sites.append(Vector3(-0.02, 0.175, 0.09))
	bloom_sites.append(Vector3(0.14, 0.140, -0.10))


static func _add_sandwort_blossoms(fb: FloraBuilder, rng: RandomNumberGenerator, sites: Array[Vector3]) -> void:
	for i in range(sites.size()):
		var c_pos := sites[i]
		var petal_col := SANDWORT_BLOOM_PINK if (i % 3 == 0) else SANDWORT_BLOOM_CREAM
		var rad := rng.randf_range(0.030, 0.042)
		var flex := clampf(0.16 + c_pos.y * 0.45, 0.16, 0.28)
		var yaw := rng.randf_range(0.0, TAU)
		var core := fb.add_vertex(c_pos, STEM_UV, SANDWORT_BLOOM_CORE, flex * 0.85)
		for p in range(5):
			var a0 := yaw + float(p) * TAU / 5.0
			var a1 := a0 + TAU / 10.5
			var v1 := c_pos + Vector3(cos(a0) * rad, 0.015, sin(a0) * rad)
			var v2 := c_pos + Vector3(cos(a1) * rad, 0.017, sin(a1) * rad)
			var i1 := fb.add_vertex(v1, STEM_UV, petal_col, flex)
			var i2 := fb.add_vertex(v2, STEM_UV, scale_rgb(petal_col, 1.05), flex)
			fb.add_tri_oriented(core, i1, i2, Vector3.UP)


# ---------------------------------------------------------------------------
# 3. Coastal Gorse Shrub — ~450-680 tris, ~0.95-1.30 m tall, ~1.55 x 1.15 m
# ---------------------------------------------------------------------------

static func build_coastal_gorse_shrub() -> FloraBuilder:
	var fb := FloraBuilder.new()
	var rng := RandomNumberGenerator.new()
	rng.seed = SEED_GORSE
	_add_gorse_woody_skeleton(fb)
	_add_gorse_foliage_bouquets(fb, rng)
	_add_gorse_blossom_sprays(fb, rng)
	return fb


static func _add_gorse_woody_skeleton(fb: FloraBuilder) -> void:
	# Unified gnarled rootstock splitting into 3 wind-sheared limbs (zero parallel stilts).
	_add_tapered_tube(fb, [Vector3(-0.26, -0.065, 0.0), Vector3(-0.20, 0.16, 0.02)], [0.088, 0.064],
		[GORSE_BARK_ROOT, GORSE_BARK_MID], [0.0, 0.02], 5, false)
	var limbs := [
		[[Vector3(-0.20, 0.14, 0.02), Vector3(0.02, 0.42, 0.05), Vector3(0.32, 0.64, 0.02), Vector3(0.64, 0.72, -0.04)], [0.052, 0.036, 0.022, 0.012]],
		[[Vector3(-0.20, 0.15, 0.00), Vector3(-0.08, 0.48, -0.18), Vector3(0.16, 0.80, -0.22), Vector3(0.42, 0.94, -0.12)], [0.046, 0.032, 0.020, 0.011]],
		[[Vector3(-0.21, 0.14, 0.03), Vector3(-0.18, 0.36, 0.22), Vector3(0.04, 0.56, 0.32), Vector3(0.30, 0.66, 0.26)], [0.044, 0.030, 0.018, 0.010]],
	]
	for limb in limbs:
		var pts: Array[Vector3] = []
		for p in limb[0]: pts.append(p as Vector3)
		var rads: Array[float] = []
		for r in limb[1]: rads.append(float(r))
		_add_tapered_tube(fb, pts, rads, [GORSE_BARK_ROOT, GORSE_BARK_MID, GORSE_BARK_MID, GORSE_BARK_TIP],
			[0.02, 0.06, 0.10, 0.14], 4, true)
	_add_gorse_forked_twigs(fb)


static func _add_gorse_forked_twigs(fb: FloraBuilder) -> void:
	var twigs := [
		[Vector3(-0.16, 0.22, 0.00), Vector3(-0.32, 0.36, -0.05), Vector3(-0.42, 0.44, -0.02)],
		[Vector3(0.34, 0.62, 0.02), Vector3(0.58, 0.64, 0.08), Vector3(0.78, 0.58, 0.04)],
		[Vector3(0.10, 0.72, -0.16), Vector3(0.20, 0.90, -0.04), Vector3(0.30, 1.02, 0.04)],
		[Vector3(-0.02, 0.46, -0.20), Vector3(0.06, 0.58, -0.34), Vector3(0.14, 0.62, -0.42)],
		[Vector3(-0.06, 0.44, 0.26), Vector3(0.08, 0.52, 0.38), Vector3(0.18, 0.56, 0.44)],
	]
	for tw in twigs:
		var pts: Array[Vector3] = [tw[0], tw[1], tw[2]]
		_add_tapered_tube(fb, pts, [0.020, 0.013, 0.008],
			[GORSE_BARK_MID, GORSE_BARK_MID, GORSE_BARK_TIP], [0.06, 0.11, 0.15], 3, true)


static func _add_gorse_foliage_bouquets(fb: FloraBuilder, rng: RandomNumberGenerator) -> void:
	# 11 layered billowy foliage spray bouquets (zero geometric cones) along wind-sheared +X profile.
	var bouquets := [
		[Vector3(-0.34, 0.44, -0.04), 0.26, 9, 0.25, 0.52],
		[Vector3(-0.22, 0.54, 0.22), 0.27, 9, 0.26, 0.56],
		[Vector3(-0.06, 0.68, -0.22), 0.29, 9, 0.30, 0.62],
		[Vector3(0.12, 0.64, -0.36), 0.26, 9, 0.32, 0.65],
		[Vector3(0.14, 0.58, 0.36), 0.27, 9, 0.32, 0.64],
		[Vector3(0.04, 0.80, 0.04), 0.31, 10, 0.36, 0.72],
		[Vector3(0.24, 0.96, -0.06), 0.31, 10, 0.42, 0.78],
		[Vector3(0.42, 0.88, 0.16), 0.29, 10, 0.44, 0.80],
		[Vector3(0.56, 0.82, -0.14), 0.28, 9, 0.48, 0.84],
		[Vector3(0.70, 0.62, 0.06), 0.27, 9, 0.50, 0.85],
		[Vector3(0.26, 0.74, 0.10), 0.27, 9, 0.36, 0.68],
	]
	for bq in bouquets:
		_add_foliage_bouquet(fb, rng, bq[0], float(bq[1]), int(bq[2]), float(bq[3]), float(bq[4]))


static func _add_foliage_bouquet(fb: FloraBuilder, rng: RandomNumberGenerator, center: Vector3,
		scale_r: float, sprays: int, f_base: float, f_tip: float) -> void:
	for s in range(sprays):
		var frac := float(s) / float(sprays)
		var is_crown := s < 4
		var is_under := s >= sprays - 2
		var ang := frac * TAU * 1.618 + rng.randf_range(-0.28, 0.28)
		var elev := rng.randf_range(0.38, 0.78) if is_crown else (rng.randf_range(-0.04, 0.14) if is_under else rng.randf_range(0.12, 0.44))
		var wind_shear := 0.85 if not is_under else 0.55
		var dir := Vector3(cos(ang) * 0.72 + wind_shear, elev, sin(ang) * 0.76).normalized()
		var anchor := center + Vector3(cos(ang) * scale_r * 0.14, (0.10 if is_crown else (-0.08 if is_under else 0.0)) * scale_r, sin(ang) * scale_r * 0.14)
		var s_len := scale_r * rng.randf_range(0.88, 1.24)
		var s_hw := s_len * rng.randf_range(0.24, 0.34)
		var c_mid := GORSE_LEAF_SHADE.lerp(GORSE_LEAF_MID, 0.50) if is_under else (GORSE_LEAF_MID.lerp(GORSE_LEAF_SAGE, 0.65) if is_crown else GORSE_LEAF_MID)
		var c_tip := GORSE_LEAF_MID if is_under else (GORSE_LEAF_CREST if is_crown else GORSE_LEAF_SAGE)
		_add_arched_spray(fb, anchor, dir, rng.randf_range(-0.52, 0.52), s_len, s_hw, s_len * 0.14,
			GORSE_LEAF_SHADE, c_mid, c_tip, f_base, lerpf(f_base, f_tip, 0.85 if is_under else 1.0))


static func _add_gorse_blossom_sprays(fb: FloraBuilder, rng: RandomNumberGenerator) -> void:
	var sites: Array[Vector3] = [
		Vector3(-0.26, 0.65, -0.02), Vector3(-0.08, 0.78, 0.22), Vector3(0.04, 0.96, -0.14),
		Vector3(0.20, 1.12, 0.04), Vector3(0.38, 1.15, -0.06), Vector3(0.54, 1.05, 0.18),
		Vector3(0.68, 0.96, -0.10), Vector3(0.84, 0.75, 0.06), Vector3(0.22, 0.80, -0.36), Vector3(0.26, 0.74, 0.36),
	]
	for pos in sites:
		_add_blossom_tuft(fb, rng, pos, clampf(0.50 + pos.y * 0.28, 0.52, 0.82))


static func _add_blossom_tuft(fb: FloraBuilder, rng: RandomNumberGenerator, pos: Vector3, flex: float) -> void:
	for k in range(3):
		var a := float(k) * TAU / 3.0 + rng.randf_range(-0.35, 0.35)
		var dir := Vector3(cos(a) * 0.52 + 0.58, rng.randf_range(0.45, 0.90), sin(a) * 0.52).normalized()
		var ob := ortho_basis(dir)
		var p0 := pos + dir * rng.randf_range(0.01, 0.03)
		var i0 := fb.add_vertex(p0, STEM_UV, GORSE_BLOSSOM_BASE, flex * 0.88)
		var i1 := fb.add_vertex(p0 + dir * 0.048 + ob[1] * 0.026, STEM_UV, GORSE_BLOSSOM_OCHRE, flex)
		var i2 := fb.add_vertex(p0 + dir * 0.048 - ob[1] * 0.026, STEM_UV, GORSE_BLOSSOM_OCHRE, flex)
		var i3 := fb.add_vertex(p0 + dir * 0.084 + ob[2] * 0.018, STEM_UV, GORSE_BLOSSOM_SUN, flex)
		fb.add_tri_oriented(i0, i1, i3, ob[2])
		fb.add_tri_oriented(i0, i3, i2, ob[2])


# ---------------------------------------------------------------------------
# 4. Dried Kelp Mat (Bladderwrack & Bull-Kelp) — ~160-240 tris, ~1.45 x 0.85 m
# ---------------------------------------------------------------------------

static func build_dried_kelp_mat() -> FloraBuilder:
	var fb := FloraBuilder.new()
	var rng := RandomNumberGenerator.new()
	rng.seed = SEED_KELP
	_add_kelp_hero_ribbons(fb, rng)
	_add_kelp_cross_ribbons(fb, rng)
	_add_kelp_gas_bladders(fb, rng)
	_add_kelp_stipes(fb)
	return fb


static func _add_kelp_hero_ribbons(fb: FloraBuilder, rng: RandomNumberGenerator) -> void:
	var ribbons := [
		[
			Vector3(-0.72, -0.016, -0.07), Vector3(-0.48, 0.042, 0.07), Vector3(-0.12, 0.135, -0.04),
			Vector3(0.22, 0.118, 0.10), Vector3(0.54, 0.034, -0.02), Vector3(0.73, -0.015, 0.05),
		],
		[
			Vector3(-0.66, -0.015, 0.21), Vector3(-0.38, 0.046, 0.10), Vector3(-0.02, 0.162, 0.14),
			Vector3(0.32, 0.095, 0.24), Vector3(0.58, 0.025, 0.16), Vector3(0.70, -0.016, 0.25),
		],
		[
			Vector3(-0.64, -0.016, -0.27), Vector3(-0.32, 0.068, -0.22), Vector3(0.06, 0.128, -0.17),
			Vector3(0.40, 0.065, -0.25), Vector3(0.66, -0.016, -0.18),
		],
	]
	for idx in range(ribbons.size()):
		var pts: Array[Vector3] = []
		for p in ribbons[idx]: pts.append(p as Vector3)
		var hw := rng.randf_range(0.090, 0.118)
		var c_dry := KELP_OCHRE_DRY if idx == 1 else KELP_BRONZE_MID
		_add_closed_kelp_ribbon(fb, pts, hw, 0.026, KELP_OLIVE_WET, c_dry, rng.randf_range(-0.32, 0.32))


static func _add_kelp_cross_ribbons(fb: FloraBuilder, rng: RandomNumberGenerator) -> void:
	var ribbons := [
		[Vector3(-0.52, -0.015, -0.36), Vector3(-0.24, 0.078, -0.10), Vector3(0.04, 0.172, 0.04), Vector3(0.28, 0.052, 0.25), Vector3(0.46, -0.015, 0.40)],
		[Vector3(-0.42, -0.015, 0.38), Vector3(-0.16, 0.075, 0.17), Vector3(0.14, 0.152, -0.06), Vector3(0.38, 0.048, -0.25), Vector3(0.55, -0.016, -0.39)],
		[Vector3(-0.56, -0.015, 0.05), Vector3(-0.34, 0.058, -0.11), Vector3(-0.04, 0.106, 0.21), Vector3(0.24, 0.036, 0.33), Vector3(0.49, -0.015, 0.29)],
		[Vector3(-0.30, -0.015, -0.40), Vector3(-0.02, 0.062, -0.23), Vector3(0.24, 0.130, -0.04), Vector3(0.50, 0.040, 0.12), Vector3(0.68, -0.015, 0.02)],
		[Vector3(-0.58, -0.015, -0.18), Vector3(-0.38, 0.042, 0.20), Vector3(-0.10, 0.112, 0.29), Vector3(0.20, -0.015, 0.37)],
	]
	for idx in range(ribbons.size()):
		var pts: Array[Vector3] = []
		for p in ribbons[idx]: pts.append(p as Vector3)
		var hw := rng.randf_range(0.072, 0.098)
		var c_hi := KELP_OCHRE_DRY if (idx % 2 == 0) else KELP_BRONZE_MID
		_add_closed_kelp_ribbon(fb, pts, hw, 0.024, KELP_TAR_DARK, c_hi, rng.randf_range(-0.38, 0.38))


static func _add_closed_kelp_ribbon(fb: FloraBuilder, pts: Array[Vector3], half_w: float,
		ridge_h: float, col_low: Color, col_high: Color, roll_bias: float) -> void:
	var n := pts.size()
	var s_top := fb.add_vertex(pts[0], Vector2(0.5, 0.0), KELP_TAR_DARK.lerp(col_low, 0.5), 0.0)
	var s_bot := fb.add_vertex(pts[0], Vector2(0.5, 0.0), KELP_TAR_DARK, 0.0)
	var e_top := fb.add_vertex(pts[n - 1], Vector2(0.5, 1.0), col_low.lerp(KELP_SALT_TIP, 0.28), 0.0)
	var e_bot := fb.add_vertex(pts[n - 1], Vector2(0.5, 1.0), KELP_TAR_DARK, 0.0)
	var top_rings: Array = []
	var bot_rings: Array = []
	for i in range(1, n - 1):
		var t := float(i) / float(n - 1)
		var ring_pair := _kelp_ribbon_ring(fb, pts, i, t, half_w, ridge_h, col_low, col_high, roll_bias)
		top_rings.append(ring_pair[0])
		bot_rings.append(ring_pair[1])
	_stitch_closed_ribbon(fb, s_top, s_bot, e_top, e_bot, top_rings, bot_rings, pts)


static func _kelp_ribbon_ring(fb: FloraBuilder, pts: Array[Vector3], i: int, t: float, half_w: float,
		ridge_h: float, col_low: Color, col_high: Color, roll_bias: float) -> Array:
	var tang := (pts[i + 1] - pts[i - 1]).normalized()
	var side := Vector3.UP.cross(tang)
	side = side.normalized() if side.length_squared() > 1e-6 else Vector3.RIGHT
	var up := tang.cross(side).normalized()
	var roll := roll_bias * sin(t * TAU)
	var r_side := (side * cos(roll) + up * sin(roll)).normalized()
	var r_up := tang.cross(r_side).normalized()
	var env := 0.62 + 0.38 * sin(t * PI)
	var p := pts[i]
	var h_frac := clampf((p.y + 0.015) / 0.17, 0.0, 1.0)
	var c_mid := col_low.lerp(col_high, h_frac * h_frac)
	var c_top := c_mid.lerp(KELP_SALT_TIP, smoothstep(0.62, 1.0, h_frac) * 0.55)
	var c_edge := KELP_TAR_DARK.lerp(c_mid, 0.52)
	var pl := p - r_side * (half_w * env) - r_up * 0.005
	var pc := p + r_up * (ridge_h * env)
	var pr := p + r_side * (half_w * env) - r_up * 0.005
	var t_ring := [fb.add_vertex(pl, Vector2(0.0, t), c_edge), fb.add_vertex(pc, Vector2(0.5, t), c_top), fb.add_vertex(pr, Vector2(1.0, t), c_edge)]
	var b_ring := [fb.add_vertex(pl, Vector2(0.0, t), KELP_TAR_DARK), fb.add_vertex(pr, Vector2(1.0, t), KELP_TAR_DARK)]
	return [t_ring, b_ring]


static func _stitch_closed_ribbon(fb: FloraBuilder, s_top: int, s_bot: int, e_top: int, e_bot: int,
		top_rings: Array, bot_rings: Array, pts: Array[Vector3]) -> void:
	var ft: Array = top_rings[0]
	var fb_r: Array = bot_rings[0]
	var lt: Array = top_rings[top_rings.size() - 1]
	var lb_r: Array = bot_rings[bot_rings.size() - 1]
	var s_dir := (pts[0] - pts[1]).normalized()
	var e_dir := (pts[pts.size() - 1] - pts[pts.size() - 2]).normalized()
	fb.add_tri_oriented(s_top, ft[0], ft[1], (s_dir + Vector3.UP).normalized())
	fb.add_tri_oriented(s_top, ft[1], ft[2], (s_dir + Vector3.UP).normalized())
	fb.add_tri_oriented(s_bot, fb_r[1], fb_r[0], Vector3.DOWN)
	for i in range(top_rings.size() - 1):
		var t0: Array = top_rings[i]; var t1: Array = top_rings[i + 1]
		var b0: Array = bot_rings[i]; var b1: Array = bot_rings[i + 1]
		fb.add_quad_oriented(t0[0], t1[0], t1[1], t0[1], Vector3.UP)
		fb.add_quad_oriented(t0[1], t1[1], t1[2], t0[2], Vector3.UP)
		fb.add_quad_oriented(b0[1], b1[1], b1[0], b0[0], Vector3.DOWN)
	fb.add_tri_oriented(e_top, lt[1], lt[0], (e_dir + Vector3.UP).normalized())
	fb.add_tri_oriented(e_top, lt[2], lt[1], (e_dir + Vector3.UP).normalized())
	fb.add_tri_oriented(e_bot, lb_r[0], lb_r[1], Vector3.DOWN)


static func _add_kelp_gas_bladders(fb: FloraBuilder, rng: RandomNumberGenerator) -> void:
	# Paired plump bladderwrack pneumatocysts along the raised wrack crest.
	var specs := [
		[Vector3(-0.14, 0.148, -0.02), Vector3(0.85, 0.15, 0.45), 0.062, 0.038],
		[Vector3(-0.02, 0.172, 0.06), Vector3(0.75, 0.10, -0.60), 0.066, 0.040],
		[Vector3(0.14, 0.160, -0.05), Vector3(0.92, -0.08, 0.35), 0.058, 0.036],
		[Vector3(0.24, 0.125, 0.13), Vector3(0.60, 0.12, 0.78), 0.055, 0.034],
		[Vector3(-0.28, 0.105, 0.11), Vector3(0.88, 0.18, -0.42), 0.052, 0.032],
		[Vector3(0.06, 0.138, 0.16), Vector3(0.80, 0.08, 0.55), 0.052, 0.032],
	]
	for sp in specs:
		_add_oval_pod(fb, sp[0], (sp[1] as Vector3).normalized(), float(sp[2]), float(sp[3]), rng.randf_range(0.92, 1.08))


static func _add_oval_pod(fb: FloraBuilder, center: Vector3, axis: Vector3,
		half_len: float, rad: float, tint_s: float) -> void:
	var ob := ortho_basis(axis)
	var p_a := fb.add_vertex(center - ob[0] * half_len, Vector2(0.5, 0.0), scale_rgb(KELP_BRONZE_MID, tint_s), 0.0)
	var p_b := fb.add_vertex(center + ob[0] * half_len, Vector2(0.5, 1.0), scale_rgb(KELP_OCHRE_DRY, tint_s), 0.0)
	var eq: Array[int] = []
	for j in range(4):
		var a := float(j) * PI * 0.5 + PI * 0.25
		var dir := ob[1] * cos(a) + ob[2] * sin(a)
		var col := KELP_TAR_DARK.lerp(KELP_BLADDER_TOP, clampf(dir.y * 0.5 + 0.55, 0.0, 1.0))
		eq.append(fb.add_vertex(center + dir * rad, Vector2(float(j) / 4.0, 0.5), scale_rgb(col, tint_s), 0.0))
	for j in range(4):
		var jn := (j + 1) % 4
		var mid_a := (fb.verts[eq[j]] + fb.verts[eq[jn]] + fb.verts[p_a]) / 3.0
		var mid_b := (fb.verts[eq[j]] + fb.verts[eq[jn]] + fb.verts[p_b]) / 3.0
		fb.add_tri_oriented(p_a, eq[j], eq[jn], mid_a - center)
		fb.add_tri_oriented(p_b, eq[jn], eq[j], mid_b - center)


static func _add_kelp_stipes(fb: FloraBuilder) -> void:
	var stipes := [
		[Vector3(-0.68, -0.018, 0.14), Vector3(-0.24, 0.105, 0.04), Vector3(0.20, 0.095, -0.14), Vector3(0.62, -0.016, -0.08)],
		[Vector3(-0.46, -0.016, -0.32), Vector3(-0.04, 0.122, -0.04), Vector3(0.32, 0.082, 0.18), Vector3(0.56, -0.015, 0.34)],
	]
	for st in stipes:
		var pts: Array[Vector3] = [st[0], st[1], st[2], st[3]]
		_add_closed_kelp_ribbon(fb, pts, 0.020, 0.018, KELP_STIPE_DARK, KELP_OLIVE_WET, 0.15)


# ---------------------------------------------------------------------------
# Validation, LOD Packing, Saving, and Manifest Export
# ---------------------------------------------------------------------------

var _errors: Array[String] = []


func _check(cond: bool, msg: String) -> void:
	if not cond:
		push_error("FLORA VALIDATION FAILED: " + msg)
		_errors.append(msg)


func _validate_surface(flora_id: String, mat_kind: String, arrays: Array, min_tris: int, max_tris: int) -> Dictionary:
	var verts: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var norms: PackedVector3Array = arrays[Mesh.ARRAY_NORMAL]
	var uvs: PackedVector2Array = arrays[Mesh.ARRAY_TEX_UV]
	var uv2s: PackedVector2Array = arrays[Mesh.ARRAY_TEX_UV2]
	var cols: PackedColorArray = arrays[Mesh.ARRAY_COLOR]
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	var tris := indices.size() / 3
	_check(tris >= min_tris and tris <= max_tris, "%s tris %d outside [%d, %d]" % [flora_id, tris, min_tris, max_tris])
	var v_stats := _validate_vertices(flora_id, mat_kind, verts, norms, uvs, uv2s, cols)
	var t_stats := _validate_triangles(flora_id, mat_kind, verts, norms, uvs, indices)
	v_stats.merge(t_stats)
	v_stats["tris"] = tris
	return v_stats


func _validate_vertices(flora_id: String, mat_kind: String, verts: PackedVector3Array,
		norms: PackedVector3Array, uvs: PackedVector2Array, uv2s: PackedVector2Array, cols: PackedColorArray) -> Dictionary:
	var c_min := Vector3(99.0, 99.0, 99.0)
	var c_max := Vector3(-99.0, -99.0, -99.0)
	var uv2_min := 99.0
	var uv2_max := -99.0
	for i in range(verts.size()):
		_check(verts[i].is_finite(), "%s non-finite vertex %d" % [flora_id, i])
		_check(norms[i].is_finite() and absf(norms[i].length() - 1.0) < 0.02, "%s non-unit normal %d" % [flora_id, i])
		_check(uvs[i].is_finite() and uv2s[i].is_finite(), "%s non-finite UV %d" % [flora_id, i])
		_check(cols[i].a >= 0.99, "%s vertex alpha != 1" % flora_id)
		var c := cols[i]
		c_min = Vector3(minf(c_min.x, c.r), minf(c_min.y, c.g), minf(c_min.z, c.b))
		c_max = Vector3(maxf(c_max.x, c.r), maxf(c_max.y, c.g), maxf(c_max.z, c.b))
		uv2_min = minf(uv2_min, uv2s[i].x)
		uv2_max = maxf(uv2_max, uv2s[i].x)
	if mat_kind == MAT_FOLIAGE:
		_check(uv2_min >= -0.001 and uv2_max <= 1.001, "%s UV2.x out of [0,1]: %.3f..%.3f" % [flora_id, uv2_min, uv2_max])
	return {"c_min": c_min, "c_max": c_max, "uv2_min": uv2_min, "uv2_max": uv2_max}


func _validate_triangles(flora_id: String, mat_kind: String, verts: PackedVector3Array,
		norms: PackedVector3Array, uvs: PackedVector2Array, indices: PackedInt32Array) -> Dictionary:
	var tris := indices.size() / 3
	var aligned := 0
	var mixed_uv := 0
	var signed_vol := 0.0
	for t in range(tris):
		var i0 := indices[t * 3]; var i1 := indices[t * 3 + 1]; var i2 := indices[t * 3 + 2]
		var v0 := verts[i0]; var v1 := verts[i1]; var v2 := verts[i2]
		var fn := (v2 - v0).cross(v1 - v0)
		_check(fn.length_squared() >= 1e-12, "%s degenerate tri %d" % [flora_id, t])
		if fn.dot(norms[i0] + norms[i1] + norms[i2]) > 0.0:
			aligned += 1
		signed_vol += v0.dot(v2.cross(v1)) / 6.0
		var pos_u := (1 if uvs[i0].x >= 0.0 else 0) + (1 if uvs[i1].x >= 0.0 else 0) + (1 if uvs[i2].x >= 0.0 else 0)
		if mat_kind == MAT_FOLIAGE and pos_u > 0 and pos_u < 3:
			mixed_uv += 1
	_check(aligned == tris, "%s winding mismatch: %d/%d aligned" % [flora_id, aligned, tris])
	_check(mixed_uv == 0, "%s has %d triangles mixing blade & stem UVs" % [flora_id, mixed_uv])
	if mat_kind == MAT_DEBRIS:
		_check(signed_vol > 0.0, "%s solid debris mesh has non-positive volume %.6f" % [flora_id, signed_vol])
	return {"vol": signed_vol}


func _pack_and_save(spec: Dictionary, debris_mat: Material) -> Dictionary:
	var flora_id: String = spec["id"]
	var mat_kind: String = spec["material_kind"]
	var fb: FloraBuilder = spec["builder"]
	var arrays := fb.build_arrays()
	var stats := _validate_surface(flora_id, mat_kind, arrays, int(spec["min_tris"]), int(spec["max_tris"]))
	var surf_mat: Material = debris_mat if mat_kind == MAT_DEBRIS else null
	var importer := ImporterMesh.new()
	importer.add_surface(Mesh.PRIMITIVE_TRIANGLES, arrays, [], {}, surf_mat, mat_kind)
	importer.generate_lods(LOD_MERGE_ANGLE_DEG, 0.0, [])
	var lod_count := importer.get_surface_lod_count(0)
	var mesh := importer.get_mesh()
	assert(mesh != null, "Failed to build ArrayMesh for " + flora_id)
	mesh.resource_name = flora_id
	mesh.surface_set_name(0, mat_kind)
	if surf_mat != null:
		mesh.surface_set_material(0, surf_mat)
	var out_path := OUT_DIR + flora_id + ".res"
	var err := ResourceSaver.save(mesh, out_path, ResourceSaver.FLAG_COMPRESS)
	assert(err == OK, "Failed to save %s (%d)" % [out_path, err])
	return _format_manifest_entry(flora_id, out_path, mat_kind, mesh, int(stats["tris"]), lod_count,
		float(spec["vis_end"]), stats)


func _format_manifest_entry(flora_id: String, out_path: String, mat_kind: String, mesh: ArrayMesh,
		tris: int, lod_count: int, vis_end: float, stats: Dictionary) -> Dictionary:
	var aabb := mesh.get_aabb()
	var cmin: Vector3 = stats["c_min"]
	var cmax: Vector3 = stats["c_max"]
	print("  [OK] %-20s mat=%-7s tris=%-3d lods=%d size=(%.2f, %.2f, %.2f) minY=%.3f uv2=[%.2f..%.2f] rgb=[(%.2f,%.2f,%.2f)..(%.2f,%.2f,%.2f)]" % [
		flora_id, mat_kind, tris, lod_count, aabb.size.x, aabb.size.y, aabb.size.z, aabb.position.y,
		float(stats["uv2_min"]), float(stats["uv2_max"]),
		cmin.x, cmin.y, cmin.z, cmax.x, cmax.y, cmax.z
	])
	return {
		"path": out_path,
		"material_kind": mat_kind,
		"tris_lod0": tris,
		"lod_count": lod_count,
		"aabb_min": [snappedf(aabb.position.x, 0.0001), snappedf(aabb.position.y, 0.0001), snappedf(aabb.position.z, 0.0001)],
		"aabb_max": [snappedf(aabb.end.x, 0.0001), snappedf(aabb.end.y, 0.0001), snappedf(aabb.end.z, 0.0001)],
		"recommended_vis_end": vis_end,
	}


func _flora_specs() -> Array[Dictionary]:
	return [
		{"id": "dune_lyme_reed", "material_kind": MAT_FOLIAGE, "min_tris": 240, "max_tris": 340, "vis_end": 145.0, "builder": build_dune_lyme_reed()},
		{"id": "beach_sandwort_mat", "material_kind": MAT_FOLIAGE, "min_tris": 180, "max_tris": 260, "vis_end": 95.0, "builder": build_beach_sandwort_mat()},
		{"id": "coastal_gorse_shrub", "material_kind": MAT_FOLIAGE, "min_tris": 450, "max_tris": 680, "vis_end": 190.0, "builder": build_coastal_gorse_shrub()},
		{"id": "dried_kelp_mat", "material_kind": MAT_DEBRIS, "min_tris": 160, "max_tris": 240, "vis_end": 85.0, "builder": build_dried_kelp_mat()},
	]


func _initialize() -> void:
	print("Baking sculpted North Sea coastal flora kit...")
	var abs_out := ProjectSettings.globalize_path(OUT_DIR)
	assert(DirAccess.make_dir_recursive_absolute(abs_out) == OK, "Cannot create " + abs_out)
	var debris_mat := load(DEBRIS_MAT_PATH) as Material
	assert(debris_mat != null, "Missing required material: " + DEBRIS_MAT_PATH)
	var manifest := {}
	for spec in _flora_specs():
		manifest[spec["id"]] = _pack_and_save(spec, debris_mat)
	if not _errors.is_empty():
		printerr("Flora bake failed with %d validation error(s)." % _errors.size())
		quit(1)
		return
	var abs_manifest := ProjectSettings.globalize_path(MANIFEST_PATH)
	var fh := FileAccess.open(abs_manifest, FileAccess.WRITE)
	assert(fh != null, "Cannot write manifest: " + abs_manifest)
	fh.store_string(JSON.stringify(manifest, "  ") + "\n")
	fh.close()
	print("Wrote 4 flora meshes + manifest: " + MANIFEST_PATH)
	quit(0)
