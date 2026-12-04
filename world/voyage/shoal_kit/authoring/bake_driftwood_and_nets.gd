extends SceneTree

const BASE_MESH_DIR := "res://world/voyage/shoal_kit/meshes/"
const DRIFTWOOD_DIR := BASE_MESH_DIR + "driftwood/"
const NETS_DIR := BASE_MESH_DIR + "nets/"
const MICRO_DIR := BASE_MESH_DIR + "micro/"
const MANIFEST_PATH := BASE_MESH_DIR + "organic_manifest.json"
const SCRIPT_PATH := "res://world/voyage/shoal_kit/authoring/bake_driftwood_and_nets.gd"

const LOD_NORMAL_MERGE_DEGREES := 25.0
const WOOD_UV_TILE_METERS := 1.40
const NET_UV_TILE_METERS := 1.25
const ROPE_UV_U_TILE_METERS := 0.40
const TIMBER_UV_V_MIN := 0.04
const TIMBER_UV_V_MAX := 0.45
const ROPE_UV_V_MIN := 0.588
const ROPE_UV_V_MAX := 0.746

const MAT_DRIFTWOOD := "driftwood"
const MAT_TORN_NET := "torn_net"
const MAT_ROPE_TIMBER := "rope_timber"
const MAT_DEBRIS := "debris"

const MATERIAL_PATHS := {
	MAT_DRIFTWOOD: "res://world/voyage/shoal_kit/materials/shoal_driftwood.tres",
	MAT_TORN_NET: "res://world/voyage/shoal_kit/materials/shoal_torn_net.tres",
	MAT_ROPE_TIMBER: "res://world/voyage/shoal_kit/materials/shoal_rope_timber.tres",
	MAT_DEBRIS: "res://world/voyage/shoal_kit/materials/shoal_debris.tres",
}

const COLOR_FLOAT_OCHRE := Color(0.612, 0.290, 0.227, 1.0)  # #9C4A3A faded red-ochre
const COLOR_FLOAT_TAN := Color(0.659, 0.584, 0.471, 1.0)    # #A89578 weathered cork tan
const COLOR_IRON_DARK := Color(0.26, 0.25, 0.23, 1.0)
const COLOR_HEMP_ROPE := Color(0.95, 0.92, 0.86, 1.0)
const COLOR_TAR_TIMBER := Color(0.90, 0.88, 0.85, 1.0)

const CAP_FLAT := 0
const CAP_SPLINTER := 1
const CAP_NONE := 2


static func scale_rgb(c: Color, factor: float) -> Color:
	return Color(
		clampf(c.r * factor, 0.0, 1.0),
		clampf(c.g * factor, 0.0, 1.0),
		clampf(c.b * factor, 0.0, 1.0),
		1.0
	)


class NoiseUtil:
	static func hash3(ix: int, iy: int, iz: int, seed_val: int) -> float:
		var h: int = (ix * 374761393) ^ (iy * 668265263) ^ (iz * 2147483647) ^ (seed_val * 1274126177)
		h = (h ^ (h >> 13)) * 1274126177
		h = h ^ (h >> 16)
		return float(h & 0x7fffffff) / 2147483647.0

	static func hash1(idx: int, seed_val: int) -> float:
		return hash3(idx, idx * 31 + 7, seed_val, seed_val)

	static func value3(p: Vector3, seed_val: int) -> float:
		var ix: int = int(floor(p.x))
		var iy: int = int(floor(p.y))
		var iz: int = int(floor(p.z))
		var fx: float = p.x - float(ix)
		var fy: float = p.y - float(iy)
		var fz: float = p.z - float(iz)
		var ux: float = fx * fx * (3.0 - 2.0 * fx)
		var uy: float = fy * fy * (3.0 - 2.0 * fy)
		var uz: float = fz * fz * (3.0 - 2.0 * fz)
		var c000 := hash3(ix, iy, iz, seed_val)
		var c100 := hash3(ix + 1, iy, iz, seed_val)
		var c010 := hash3(ix, iy + 1, iz, seed_val)
		var c110 := hash3(ix + 1, iy + 1, iz, seed_val)
		var c001 := hash3(ix, iy, iz + 1, seed_val)
		var c101 := hash3(ix + 1, iy, iz + 1, seed_val)
		var c011 := hash3(ix, iy + 1, iz + 1, seed_val)
		var c111 := hash3(ix + 1, iy + 1, iz + 1, seed_val)
		var x00 := lerpf(c000, c100, ux)
		var x10 := lerpf(c010, c110, ux)
		var x01 := lerpf(c001, c101, ux)
		var x11 := lerpf(c011, c111, ux)
		return lerpf(lerpf(x00, x10, uy), lerpf(x01, x11, uy), uz)

	static func fbm3(p: Vector3, seed_val: int, octaves: int = 3) -> float:
		var total := 0.0
		var amp := 0.5
		var freq := 1.0
		var norm := 0.0
		for o in range(octaves):
			total += (value3(p * freq, seed_val + o * 97) * 2.0 - 1.0) * amp
			norm += amp
			freq *= 2.07
			amp *= 0.5
		return total / maxf(norm, 0.0001)


class SurfaceBuilder:
	var surface_name: String
	var verts := PackedVector3Array()
	var uvs := PackedVector2Array()
	var uv2s := PackedVector2Array()
	var colors := PackedColorArray()
	var indices := PackedInt32Array()
	var weld_pairs := PackedInt32Array()
	var flip_normals := false

	func _init(p_name: String) -> void:
		surface_name = p_name

	func add_vertex(pos: Vector3, uv: Vector2, color: Color, uv2: Vector2 = Vector2.ZERO) -> int:
		var idx := verts.size()
		verts.append(pos)
		uvs.append(uv)
		uv2s.append(uv2)
		colors.append(color)
		return idx

	func mark_seam_weld(a: int, b: int) -> void:
		weld_pairs.append(a)
		weld_pairs.append(b)

	# Adds a Godot CW front-facing triangle: (vc - va).cross(vb - va) points outward.
	func add_tri(a: int, b: int, c: int) -> void:
		var area_vec := (verts[c] - verts[a]).cross(verts[b] - verts[a])
		if area_vec.length_squared() < 1e-12:
			return
		indices.append(a)
		indices.append(b)
		indices.append(c)

	func add_tri_oriented(a: int, b: int, c: int, outward_hint: Vector3) -> void:
		var n := (verts[c] - verts[a]).cross(verts[b] - verts[a])
		if n.length_squared() < 1e-12:
			return
		if n.dot(outward_hint) >= 0.0:
			indices.append(a)
			indices.append(b)
			indices.append(c)
		else:
			indices.append(a)
			indices.append(c)
			indices.append(b)

	# Quad corners (p00, p01, p11, p10) wound CW when viewed from outside.
	func add_quad(p00: int, p01: int, p11: int, p10: int) -> void:
		add_tri(p00, p01, p11)
		add_tri(p00, p11, p10)

	func add_quad_oriented(p00: int, p01: int, p11: int, p10: int, outward_hint: Vector3) -> void:
		add_tri_oriented(p00, p01, p11, outward_hint)
		add_tri_oriented(p00, p11, p10, outward_hint)

	func is_empty() -> bool:
		return indices.is_empty()

	func triangle_count() -> int:
		return indices.size() / 3

	func build_arrays() -> Array:
		var v_count := verts.size()
		var normals := PackedVector3Array()
		normals.resize(v_count)
		var tan1 := PackedVector3Array()
		tan1.resize(v_count)
		var tan2 := PackedVector3Array()
		tan2.resize(v_count)
		for i in range(v_count):
			normals[i] = Vector3.ZERO
			tan1[i] = Vector3.ZERO
			tan2[i] = Vector3.ZERO

		var tri_count := indices.size() / 3
		for t in range(tri_count):
			var i0 := indices[t * 3]
			var i1 := indices[t * 3 + 1]
			var i2 := indices[t * 3 + 2]
			var v0 := verts[i0]
			var v1 := verts[i1]
			var v2 := verts[i2]
			var fn := (v2 - v0).cross(v1 - v0)
			if flip_normals:
				fn = -fn
			normals[i0] += fn
			normals[i1] += fn
			normals[i2] += fn

			var e1 := v1 - v0
			var e2 := v2 - v0
			var du1 := uvs[i1].x - uvs[i0].x
			var dv1 := uvs[i1].y - uvs[i0].y
			var du2 := uvs[i2].x - uvs[i0].x
			var dv2 := uvs[i2].y - uvs[i0].y
			var det := du1 * dv2 - du2 * dv1
			if absf(det) > 1e-8:
				var inv := 1.0 / det
				var td := (e1 * dv2 - e2 * dv1) * inv
				var bd := (e2 * du1 - e1 * du2) * inv
				tan1[i0] += td
				tan1[i1] += td
				tan1[i2] += td
				tan2[i0] += bd
				tan2[i1] += bd
				tan2[i2] += bd

		# Weld smooth normals & tangents across explicit UV seam pairs.
		for w in range(0, weld_pairs.size(), 2):
			var a := weld_pairs[w]
			var b := weld_pairs[w + 1]
			var sum_n := normals[a] + normals[b]
			normals[a] = sum_n
			normals[b] = sum_n
			var sum_t1 := tan1[a] + tan1[b]
			tan1[a] = sum_t1
			tan1[b] = sum_t1
			var sum_t2 := tan2[a] + tan2[b]
			tan2[a] = sum_t2
			tan2[b] = sum_t2

		var tangents := PackedFloat32Array()
		tangents.resize(v_count * 4)
		for i in range(v_count):
			var n := normals[i]
			if n.length_squared() < 1e-12:
				n = Vector3.UP
			else:
				n = n.normalized()
			normals[i] = n

			var td := tan1[i] - n * n.dot(tan1[i])
			if td.length_squared() < 1e-10:
				var fallback := Vector3.UP if absf(n.y) < 0.9 else Vector3.RIGHT
				td = n.cross(fallback).normalized()
			else:
				td = td.normalized()
			var sign_val := -1.0 if n.cross(td).dot(tan2[i]) < 0.0 else 1.0
			var base := i * 4
			tangents[base] = td.x
			tangents[base + 1] = td.y
			tangents[base + 2] = td.z
			tangents[base + 3] = sign_val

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


class MeshAssembly:
	var id: String
	var category: String
	var burial_offset_y: float = 0.0
	var wave_barrier: bool = false
	var collision: Array = []
	var perches: Array = []
	var surface_order: Array[String] = []
	var surfaces: Dictionary = {}

	func _init(p_id: String, p_category: String) -> void:
		id = p_id
		category = p_category

	func surface(mat_key: String) -> SurfaceBuilder:
		if not surfaces.has(mat_key):
			surfaces[mat_key] = SurfaceBuilder.new(mat_key)
			surface_order.append(mat_key)
		return surfaces[mat_key] as SurfaceBuilder

	func add_perch(pos: Vector3) -> void:
		perches.append([
			snappedf(pos.x, 0.001),
			snappedf(pos.y, 0.001),
			snappedf(pos.z, 0.001),
		])

	func add_capsule_collision(center: Vector3, rot_deg: Vector3, radius: float, height: float) -> void:
		collision.append({
			"type": "capsule",
			"center": [snappedf(center.x, 0.001), snappedf(center.y, 0.001), snappedf(center.z, 0.001)],
			"rotation_deg": [snappedf(rot_deg.x, 0.1), snappedf(rot_deg.y, 0.1), snappedf(rot_deg.z, 0.1)],
			"radius": snappedf(radius, 0.001),
			"height": snappedf(height, 0.001),
		})

	func add_box_collision(center: Vector3, rot_deg: Vector3, size: Vector3) -> void:
		collision.append({
			"type": "box",
			"center": [snappedf(center.x, 0.001), snappedf(center.y, 0.001), snappedf(center.z, 0.001)],
			"rotation_deg": [snappedf(rot_deg.x, 0.1), snappedf(rot_deg.y, 0.1), snappedf(rot_deg.z, 0.1)],
			"size": [snappedf(size.x, 0.001), snappedf(size.y, 0.001), snappedf(size.z, 0.001)],
		})

	func add_capsule_from_endpoints(a: Vector3, b: Vector3, radius: float) -> void:
		var delta := b - a
		var length := delta.length()
		var center := (a + b) * 0.5
		var dir := delta / maxf(length, 0.001)
		var q := Quaternion(Vector3.UP, dir)
		var euler := q.get_euler() * (180.0 / PI)
		add_capsule_collision(center, euler, radius, maxf(length + radius * 1.4, radius * 2.1))


# ---------------------------------------------------------------------------
# Reusable Procedural Sculpting Helpers
# ---------------------------------------------------------------------------

static func sample_catmull_rom(controls: Array, steps: int) -> PackedVector3Array:
	var result := PackedVector3Array()
	var n := controls.size()
	assert(n >= 2, "Spline requires at least 2 control points.")
	for s in range(steps + 1):
		var u := float(s) / float(steps)
		var scaled := u * float(n - 1)
		var seg := mini(int(floor(scaled)), n - 2)
		var t := scaled - float(seg)
		var p0: Vector3 = controls[maxi(seg - 1, 0)]
		var p1: Vector3 = controls[seg]
		var p2: Vector3 = controls[seg + 1]
		var p3: Vector3 = controls[mini(seg + 2, n - 1)]
		var t2 := t * t
		var t3 := t2 * t
		var pt := 0.5 * (
			(2.0 * p1)
			+ (-p0 + p2) * t
			+ (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2
			+ (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t3
		)
		result.append(pt)
	return result


static func compute_transport_frames(points: PackedVector3Array) -> Dictionary:
	var count := points.size()
	var tangents := PackedVector3Array()
	var normals := PackedVector3Array()
	var binormals := PackedVector3Array()
	var arc_lens := PackedFloat32Array()
	tangents.resize(count)
	normals.resize(count)
	binormals.resize(count)
	arc_lens.resize(count)

	var accum := 0.0
	for i in range(count):
		if i > 0:
			accum += points[i].distance_to(points[i - 1])
		arc_lens[i] = accum
		var t_vec: Vector3
		if i == 0:
			t_vec = (points[1] - points[0]).normalized()
		elif i == count - 1:
			t_vec = (points[count - 1] - points[count - 2]).normalized()
		else:
			t_vec = (points[i + 1] - points[i - 1]).normalized()
		if t_vec.length_squared() < 1e-8:
			t_vec = Vector3.RIGHT
		tangents[i] = t_vec

	var up_ref := Vector3.UP if absf(tangents[0].y) < 0.92 else Vector3.FORWARD
	var n0 := up_ref.cross(tangents[0]).normalized()
	var b0 := tangents[0].cross(n0).normalized()
	# Ensure right-handed frame: N x B = T
	if n0.cross(b0).dot(tangents[0]) < 0.0:
		b0 = -b0
	normals[0] = n0
	binormals[0] = b0

	for i in range(1, count):
		var prev_t := tangents[i - 1]
		var cur_t := tangents[i]
		var axis := prev_t.cross(cur_t)
		var ni := normals[i - 1]
		if axis.length_squared() > 1e-10:
			var angle := acos(clampf(prev_t.dot(cur_t), -1.0, 1.0))
			ni = ni.rotated(axis.normalized(), angle)
		ni = (ni - cur_t * ni.dot(cur_t)).normalized()
		var bi := cur_t.cross(ni).normalized()
		if ni.cross(bi).dot(cur_t) < 0.0:
			bi = -bi
		normals[i] = ni
		binormals[i] = bi

	return {"T": tangents, "N": normals, "B": binormals, "S": arc_lens}


static func wood_vertex_color(pos: Vector3, radial_dir: Vector3, flute_val: float, base_tint: Color, extra_ao: float = 1.0) -> Color:
	var ground_ao := clampf((pos.y + 0.16) / 0.52, 0.34, 1.0)
	var up_ao := clampf(radial_dir.y * 0.36 + 0.72, 0.44, 1.04)
	var groove_ao := clampf(0.86 + flute_val * 0.22, 0.56, 1.05)
	var bleach := clampf(0.92 + maxf(radial_dir.y, 0.0) * 0.10, 0.88, 1.02)
	var shade := clampf(ground_ao * up_ao * groove_ao * extra_ao, 0.26, 1.0)
	return Color(
		clampf(base_tint.r * shade * bleach, 0.0, 1.0),
		clampf(base_tint.g * shade * bleach, 0.0, 1.0),
		clampf(base_tint.b * shade, 0.0, 1.0),
		1.0
	)


static func add_fluted_limb(sb: SurfaceBuilder, opts: Dictionary) -> Dictionary:
	var controls: Array = opts["controls"]
	var rings: int = opts.get("rings", 12)
	var sides: int = opts.get("sides", 10)
	var r_start: float = opts.get("r_start", 0.24)
	var r_end: float = opts.get("r_end", 0.14)
	var flare_start: float = opts.get("flare_start", 0.0)
	var flare_end: float = opts.get("flare_end", 0.0)
	var waist_pinch: float = opts.get("waist_pinch", 0.0)
	var waist_t: float = opts.get("waist_t", 0.3)
	var flute_freq: float = opts.get("flute_freq", 5.0)
	var flute_amp: float = opts.get("flute_amp", 0.15)
	var twist_rad: float = opts.get("twist_rad", 1.1)
	var oval_x: float = opts.get("oval_x", 1.0)
	var oval_y: float = opts.get("oval_y", 1.0)
	var start_cap: int = opts.get("start_cap", CAP_SPLINTER)
	var end_cap: int = opts.get("end_cap", CAP_SPLINTER)
	var splinter_len: float = opts.get("splinter_len", 0.26)
	var seed_val: int = opts.get("seed", 101)
	var base_tint: Color = opts.get("tint", Color(0.95, 0.93, 0.89, 1.0))
	var crotch_ao_start: float = opts.get("crotch_ao_start", 1.0)
	var tide_stain_y: float = opts.get("tide_stain_y", -99.0)
	var uv_scale: float = opts.get("uv_scale", WOOD_UV_TILE_METERS)
	var uv_v_min: float = opts.get("uv_v_min", -1.0)
	var uv_v_max: float = opts.get("uv_v_max", -1.0)
	var clamp_v := uv_v_max > uv_v_min and uv_v_min >= 0.0

	var spine := sample_catmull_rom(controls, rings)
	var frames := compute_transport_frames(spine)
	var ts: PackedVector3Array = frames["T"]
	var ns: PackedVector3Array = frames["N"]
	var bs: PackedVector3Array = frames["B"]
	var ss: PackedFloat32Array = frames["S"]

	var ring_verts: Array = []
	var ring_radii: Array = []
	var highest_pt := Vector3(0.0, -999.0, 0.0)

	for i in range(spine.size()):
		var t := float(i) / float(spine.size() - 1)
		var base_r := lerpf(r_start, r_end, t)
		if flare_start > 0.0:
			base_r *= 1.0 + flare_start * pow(maxf(1.0 - t * 3.2, 0.0), 2.0)
		if flare_end > 0.0:
			base_r *= 1.0 + flare_end * pow(maxf((t - 0.68) / 0.32, 0.0), 2.0)
		if waist_pinch > 0.0:
			var dist := (t - waist_t) / 0.18
			base_r *= 1.0 - waist_pinch * exp(-dist * dist)
		ring_radii.append(base_r)

		var row: Array[int] = []
		var circum := maxf(TAU * base_r, 0.2)
		var v_coord := lerpf(uv_v_min, uv_v_max, t) if clamp_v else (ss[i] / uv_scale)
		var crotch_mul := lerpf(crotch_ao_start, 1.0, clampf(t * 3.5, 0.0, 1.0))

		for j in range(sides + 1):
			var frac := float(j) / float(sides)
			var angle := frac * TAU
			var twisted := angle + t * twist_rad
			var radial_dir := (ns[i] * cos(angle) * oval_x + bs[i] * sin(angle) * oval_y).normalized()
			var sample_p := spine[i] * 1.45 + radial_dir * 0.85
			var n_val := NoiseUtil.fbm3(sample_p, seed_val, 3)
			var flute := sin(twisted * flute_freq + n_val * 2.1) * 0.65 + cos(twisted * (flute_freq * 2.0 - 1.0) - t * 3.4) * 0.35
			var r_local := base_r * (1.0 + flute * flute_amp + n_val * (flute_amp * 0.72))
			r_local = maxf(r_local, base_r * 0.48)

			var pos := spine[i] + ns[i] * (cos(angle) * oval_x * r_local) + bs[i] * (sin(angle) * oval_y * r_local)
			if pos.y > highest_pt.y:
				highest_pt = pos

			var tint := base_tint
			var extra := crotch_mul
			if tide_stain_y > -50.0 and pos.y < tide_stain_y:
				var wet := clampf((tide_stain_y - pos.y) / maxf(tide_stain_y + 0.18, 0.2), 0.0, 1.0)
				tint = tint.lerp(Color(0.36, 0.40, 0.34, 1.0), wet * 0.72)
				extra *= lerpf(1.0, 0.68, wet)

			var col := wood_vertex_color(pos, radial_dir, flute, tint, extra)
			var u_coord := frac * (circum / uv_scale)
			var v_idx := sb.add_vertex(pos, Vector2(u_coord, v_coord), col)
			row.append(v_idx)

		sb.mark_seam_weld(row[0], row[sides])
		ring_verts.append(row)

	# Connect tube rings with Godot CW winding: (p00, p01, p10) and (p10, p01, p11)
	for i in range(spine.size() - 1):
		var r0: Array = ring_verts[i]
		var r1: Array = ring_verts[i + 1]
		for j in range(sides):
			sb.add_tri(r0[j], r1[j], r0[j + 1])
			sb.add_tri(r0[j + 1], r1[j], r1[j + 1])

	if start_cap != CAP_NONE:
		_add_limb_cap(sb, ring_verts[0], spine[0], -ts[0], ns[0], bs[0], ring_radii[0], sides, start_cap, splinter_len, seed_val + 17, base_tint, true, uv_v_min, uv_v_max)
	if end_cap != CAP_NONE:
		var last := spine.size() - 1
		_add_limb_cap(sb, ring_verts[last], spine[last], ts[last], ns[last], bs[last], ring_radii[last], sides, end_cap, splinter_len, seed_val + 43, base_tint, false, uv_v_min, uv_v_max)

	return {
		"spine": spine,
		"highest": highest_pt,
		"end_pos": spine[spine.size() - 1],
		"start_pos": spine[0],
	}


static func _add_limb_cap(
	sb: SurfaceBuilder,
	edge_ring: Array,
	center: Vector3,
	out_dir: Vector3,
	n_axis: Vector3,
	b_axis: Vector3,
	radius: float,
	sides: int,
	cap_mode: int,
	splinter_len: float,
	seed_val: int,
	tint: Color,
	is_start: bool,
	uv_v_min: float = -1.0,
	uv_v_max: float = -1.0
) -> void:
	var clamp_v := uv_v_max > uv_v_min and uv_v_min >= 0.0
	var cap_v_mid := lerpf(uv_v_min, uv_v_max, 0.5) if clamp_v else 0.5
	var cap_v_span := (uv_v_max - uv_v_min) * 0.35 if clamp_v else 0.35

	if cap_mode == CAP_FLAT:
		var tip_col := wood_vertex_color(center, out_dir, -0.25, tint, 0.78)
		var c_idx := sb.add_vertex(center + out_dir * (radius * 0.08), Vector2(0.5, cap_v_mid), tip_col)
		var cap_ring: Array[int] = []
		for j in range(sides):
			var p := sb.verts[edge_ring[j]]
			var uv_v := cap_v_mid + clampf((p - center).dot(b_axis) / maxf(radius, 0.05), -1.0, 1.0) * cap_v_span
			var uv := Vector2(0.5 + (p - center).dot(n_axis) * 1.4, uv_v)
			cap_ring.append(sb.add_vertex(p, uv, tip_col))
		for j in range(sides):
			var jn := (j + 1) % sides
			sb.add_tri_oriented(c_idx, cap_ring[j], cap_ring[jn], out_dir)
		return

	# Jagged splintered snapped end: crown ring shooting irregularly outward + creased broken heartwood cap.
	var crown: Array[int] = []
	var centroid := Vector3.ZERO
	for j in range(sides + 1):
		var src_pos := sb.verts[edge_ring[j]]
		var j_wrap := j % sides
		var h1 := NoiseUtil.hash1(j_wrap * 3 + 1, seed_val)
		var h2 := NoiseUtil.hash1(j_wrap * 7 + 5, seed_val + 11)
		var spike := splinter_len * (0.28 + 0.72 * pow(h1, 1.25))
		var inward := lerpf(0.18, 0.42, h2)
		var tip_p := src_pos.lerp(center, inward) + out_dir * spike
		if j < sides:
			centroid += tip_p
		var col := wood_vertex_color(tip_p, out_dir, 0.15, Color(minf(tint.r * 1.04, 1.0), tint.g, tint.b * 0.94, 1.0), 0.78)
		var base_uv := sb.uvs[edge_ring[j]]
		var next_v := clampf(base_uv.y, uv_v_min, uv_v_max) if clamp_v else (base_uv.y + spike / WOOD_UV_TILE_METERS)
		crown.append(sb.add_vertex(tip_p, Vector2(base_uv.x, next_v), col))

	centroid /= float(sides)
	sb.mark_seam_weld(crown[0], crown[sides])
	for j in range(sides):
		if is_start:
			sb.add_tri(crown[j], edge_ring[j], crown[j + 1])
			sb.add_tri(crown[j + 1], edge_ring[j], edge_ring[j + 1])
		else:
			sb.add_tri(edge_ring[j], crown[j], edge_ring[j + 1])
			sb.add_tri(edge_ring[j + 1], crown[j], crown[j + 1])

	# Creased snapped end-grain cap so sharp break normals never clash with outer splinter walls.
	var apex_pos := centroid + out_dir * maxf(radius * 0.18, 0.015)
	var apex_col := wood_vertex_color(apex_pos, out_dir, -0.35, tint, 0.62)
	var apex_idx := sb.add_vertex(apex_pos, Vector2(0.5, cap_v_mid), apex_col)
	var cap_ring: Array[int] = []
	for j in range(sides):
		var cp := sb.verts[crown[j]]
		var cuv := Vector2(0.5 + (cp - centroid).dot(n_axis) * 1.2, cap_v_mid + clampf((cp - centroid).dot(b_axis) / maxf(radius, 0.05), -1.0, 1.0) * cap_v_span)
		cap_ring.append(sb.add_vertex(cp, cuv, wood_vertex_color(cp, out_dir, -0.15, tint, 0.72)))
	for j in range(sides):
		var jn := (j + 1) % sides
		sb.add_tri_oriented(apex_idx, cap_ring[j], cap_ring[jn], out_dir)


static func add_hollow_log(sb: SurfaceBuilder, controls: Array, rings: int, arc_segs: int, r_outer: float, wall_thick: float, seed_val: int) -> Dictionary:
	var spine := sample_catmull_rom(controls, rings)
	var frames := compute_transport_frames(spine)
	var ts: PackedVector3Array = frames["T"]
	var ns: PackedVector3Array = frames["N"]
	var bs: PackedVector3Array = frames["B"]
	var ss: PackedFloat32Array = frames["S"]

	# Profile wraps around C-shape: outer arc (arc_segs+1) -> lip B -> inner arc reversed -> lip A.
	var profile_len := (arc_segs + 1) * 2
	var ring_indices: Array = []
	var highest_pt := Vector3(0.0, -999.0, 0.0)
	var outer_tint := Color(0.95, 0.94, 0.90, 1.0)
	var inner_tint := Color(0.56, 0.49, 0.42, 1.0)

	for i in range(spine.size()):
		var t := float(i) / float(spine.size() - 1)
		var r_base := r_outer * lerpf(1.06, 0.84, t)
		var thick := wall_thick * lerpf(1.12, 0.78, t)
		# Open trough faces upward/tilted (+Y/+Z); solid C-shell sits underneath & wraps sides (~230 deg).
		var open_center := PI * 0.42 + sin(t * 2.4) * 0.16
		var half_open := deg_to_rad(64.0 + 14.0 * sin(t * 4.5 + 0.6))
		var ang_start := open_center + half_open
		var ang_span := TAU - 2.0 * half_open
		var row: Array[int] = []
		var v_coord := ss[i] / WOOD_UV_TILE_METERS

		# Outer arc: k = 0 .. arc_segs
		for k in range(arc_segs + 1):
			var fk := float(k) / float(arc_segs)
			var ang := ang_start + fk * ang_span
			var dir := (ns[i] * cos(ang) + bs[i] * sin(ang)).normalized()
			var n_val := NoiseUtil.fbm3(spine[i] * 1.5 + dir * 0.8, seed_val, 3)
			var flute := sin(ang * 7.0 + t * 1.8 + n_val * 2.0)
			var r_loc := r_base * (1.0 + flute * 0.09 + n_val * 0.08)
			var pos := spine[i] + dir * r_loc
			if pos.y > highest_pt.y:
				highest_pt = pos
			var col := wood_vertex_color(pos, dir, flute, outer_tint, 1.0)
			row.append(sb.add_vertex(pos, Vector2(fk * 1.4, v_coord), col))

		# Inner concave heartwood arc: k = arc_segs down to 0
		for k in range(arc_segs, -1, -1):
			var fk := float(k) / float(arc_segs)
			var ang := ang_start + fk * ang_span
			var dir := (ns[i] * cos(ang) + bs[i] * sin(ang)).normalized()
			var n_val := NoiseUtil.fbm3(spine[i] * 1.9 + dir * 0.6, seed_val + 55, 2)
			var groove := sin(ang * 5.0 - t * 1.4)
			var r_in := maxf(r_base - thick * (1.0 + n_val * 0.28), r_base * 0.48)
			var pos := spine[i] + dir * r_in
			var trough_ao := lerpf(0.50, 0.72, absf(fk - 0.5) * 2.0)
			var col := wood_vertex_color(pos, -dir, groove * 0.5, inner_tint, trough_ao)
			row.append(sb.add_vertex(pos, Vector2(1.4 + (1.0 - fk) * 1.1, v_coord), col))

		ring_indices.append(row)

	# Connect closed C-loop ring-to-ring.
	for i in range(spine.size() - 1):
		var r0: Array = ring_indices[i]
		var r1: Array = ring_indices[i + 1]
		for p in range(profile_len):
			var pn := (p + 1) % profile_len
			sb.add_tri(r0[p], r1[p], r0[pn])
			sb.add_tri(r0[pn], r1[p], r1[pn])

	# Cap the C-wall cross-section cleanly at both ends with slight jagged stagger.
	for end_i in [0, spine.size() - 1]:
		var out_n := -ts[0] if end_i == 0 else ts[spine.size() - 1]
		var r_end: Array = ring_indices[end_i]
		for k in range(arc_segs):
			var o0: int = r_end[k]
			var o1: int = r_end[k + 1]
			var i1: int = r_end[profile_len - 2 - k]
			var i0: int = r_end[profile_len - 1 - k]
			sb.add_quad_oriented(o0, o1, i1, i0, out_n)

	return {"highest": highest_pt, "spine": spine}


static func add_weathered_plank(sb: SurfaceBuilder, opts: Dictionary) -> void:
	var center: Vector3 = opts["center"]
	var rot_deg: Vector3 = opts.get("rot_deg", Vector3.ZERO)
	var length: float = opts.get("length", 2.2)
	var width: float = opts.get("width", 0.24)
	var thick: float = opts.get("thick", 0.055)
	var segs_l: int = opts.get("segs_l", 7)
	var warp_bow: float = opts.get("warp_bow", 0.04)
	var warp_twist: float = opts.get("warp_twist", 0.08)
	var seed_val: int = opts.get("seed", 301)
	var tint: Color = opts.get("tint", Color(0.92, 0.89, 0.84, 1.0))
	var base_ao: float = opts.get("ao", 1.0)
	var broken_ends: bool = opts.get("broken_ends", true)

	var basis := Basis.from_euler(rot_deg * (PI / 180.0))
	var hw := width * 0.5
	var ht := thick * 0.5
	var bev := minf(hw, ht) * 0.24

	# 8-point chamfered octagon cross-section (not a sharp box!)
	var prof := [
		Vector2(-hw + bev, -ht),
		Vector2(hw - bev, -ht),
		Vector2(hw, -ht + bev),
		Vector2(hw, ht - bev),
		Vector2(hw - bev, ht),
		Vector2(-hw + bev, ht),
		Vector2(-hw, ht - bev),
		Vector2(-hw, -ht + bev),
	]
	var ring_rows: Array = []
	var u_ring := [0.0, 0.22, 0.28, 0.36, 0.42, 0.64, 0.70, 0.78, 0.84]

	for i in range(segs_l + 1):
		var t := float(i) / float(segs_l)
		var x_loc := (t - 0.5) * length
		var bow_y := sin(t * PI) * warp_bow
		var tw := (t - 0.5) * warp_twist
		var c_tw := cos(tw)
		var s_tw := sin(tw)
		var row: Array[int] = []

		for j in range(9):
			var pt2: Vector2 = prof[j % 8]
			var py := pt2.y
			var pz := pt2.x
			var n_val := NoiseUtil.fbm3(Vector3(x_loc * 1.8, pz * 3.5, py * 3.5), seed_val, 2)
			var end_jag := 0.0
			if broken_ends and (i == 0 or i == segs_l):
				var sign_x := -1.0 if i == 0 else 1.0
				# Jagged break varies smoothly across plank width (pz), keeping top/bottom fiber faces aligned.
				var width_u := clampf((pz / maxf(hw, 0.01)) * 0.5 + 0.5, 0.0, 1.0)
				var grain_bucket := int(round(width_u * 3.0))
				var tooth := NoiseUtil.hash1(grain_bucket * 7 + (13 if i == 0 else 29), seed_val)
				end_jag = sign_x * (0.04 + 0.13 * tooth)
			var ry := py * c_tw - pz * s_tw + bow_y + n_val * 0.010
			var rz := py * s_tw + pz * c_tw + n_val * 0.012
			var local_p := Vector3(x_loc + end_jag, ry, rz)
			var world_p := center + basis * local_p
			var local_n := Vector3(0.0, py, pz).normalized()
			var world_n := (basis * local_n).normalized()
			var col := wood_vertex_color(world_p, world_n, n_val * 0.6, tint, base_ao)
			row.append(sb.add_vertex(world_p, Vector2(u_ring[j], t * length / WOOD_UV_TILE_METERS), col))

		sb.mark_seam_weld(row[0], row[8])
		ring_rows.append(row)

	# Connect plank rings with strictly outward Godot CW winding: (+X) x (+Z) = -Y on bottom face.
	for i in range(segs_l):
		var r0: Array = ring_rows[i]
		var r1: Array = ring_rows[i + 1]
		for j in range(8):
			sb.add_tri(r0[j], r0[j + 1], r1[j])
			sb.add_tri(r0[j + 1], r1[j + 1], r1[j])

	# End caps with outward orientation
	for end_idx in [0, segs_l]:
		var out_dir := (basis * (Vector3.LEFT if end_idx == 0 else Vector3.RIGHT)).normalized()
		var r_end: Array = ring_rows[end_idx]
		var mid := Vector3.ZERO
		for j in range(8):
			mid += sb.verts[r_end[j]]
		mid /= 8.0
		var c_col := wood_vertex_color(mid, out_dir, -0.2, tint, base_ao * 0.72)
		var c_i := sb.add_vertex(mid + out_dir * 0.015, Vector2(0.5, 0.5), c_col)
		var cap_v: Array[int] = []
		for j in range(8):
			cap_v.append(sb.add_vertex(sb.verts[r_end[j]], Vector2(float(j) / 8.0, 0.1), c_col))
		for j in range(8):
			sb.add_tri_oriented(c_i, cap_v[j], cap_v[(j + 1) % 8], out_dir)


static func add_bolt_boss(sb: SurfaceBuilder, pos: Vector3, normal_dir: Vector3, radius: float, height: float) -> void:
	var up := normal_dir.normalized()
	var ref := Vector3.RIGHT if absf(up.x) < 0.9 else Vector3.FORWARD
	var ax := up.cross(ref).normalized()
	var az := ax.cross(up).normalized()
	var sides := 6
	var base_ring: Array[int] = []
	var top_ring: Array[int] = []
	var col_base := COLOR_IRON_DARK * 0.85
	var col_top := COLOR_IRON_DARK * 1.15
	col_base.a = 1.0
	col_top.a = 1.0

	for j in range(sides):
		var a := float(j) / float(sides) * TAU
		var d := ax * cos(a) + az * sin(a)
		base_ring.append(sb.add_vertex(pos + d * radius, Vector2(float(j) / 6.0, 0.0), col_base))
		top_ring.append(sb.add_vertex(pos + d * (radius * 0.82) + up * height, Vector2(float(j) / 6.0, 0.1), col_top))

	var top_center := sb.add_vertex(pos + up * (height * 1.08), Vector2(0.5, 0.5), col_top)
	for j in range(sides):
		var jn := (j + 1) % sides
		var mid_out := ((sb.verts[base_ring[j]] + sb.verts[base_ring[jn]]) * 0.5 - pos).normalized()
		sb.add_quad_oriented(base_ring[j], top_ring[j], top_ring[jn], base_ring[jn], mid_out)
		sb.add_tri_oriented(top_center, top_ring[j], top_ring[jn], up)


static func add_iron_band(sb: SurfaceBuilder, center: Vector3, axis_dir: Vector3, radius: float, band_h: float, sides: int = 10) -> void:
	var up := axis_dir.normalized()
	var ref := Vector3.RIGHT if absf(up.x) < 0.9 else Vector3.FORWARD
	var ax := up.cross(ref).normalized()
	var az := ax.cross(up).normalized()
	var half_h := band_h * 0.5
	var col_outer := Color(0.28, 0.25, 0.23, 1.0)
	var col_edge := Color(0.20, 0.19, 0.18, 1.0)
	var r0: Array[int] = []
	var r1: Array[int] = []
	var r2: Array[int] = []
	var r3: Array[int] = []

	for j in range(sides + 1):
		var f := float(j) / float(sides)
		var a := f * TAU
		var d := ax * cos(a) + az * sin(a)
		var u := f * 1.2
		r0.append(sb.add_vertex(center + d * (radius * 0.94) - up * half_h, Vector2(u, 0.08), col_edge))
		r1.append(sb.add_vertex(center + d * radius - up * (half_h * 0.85), Vector2(u, 0.18), col_outer))
		r2.append(sb.add_vertex(center + d * radius + up * (half_h * 0.85), Vector2(u, 0.28), col_outer))
		r3.append(sb.add_vertex(center + d * (radius * 0.94) + up * half_h, Vector2(u, 0.38), col_edge))

	sb.mark_seam_weld(r1[0], r1[sides])
	sb.mark_seam_weld(r2[0], r2[sides])
	for j in range(sides):
		var out_d := (sb.verts[r1[j]] + sb.verts[r1[j + 1]]) * 0.5 - center
		sb.add_quad_oriented(r0[j], r1[j], r1[j + 1], r0[j + 1], out_d - up * 0.3)
		sb.add_quad_oriented(r1[j], r2[j], r2[j + 1], r1[j + 1], out_d)
		sb.add_quad_oriented(r2[j], r3[j], r3[j + 1], r2[j + 1], out_d + up * 0.3)


static func add_braided_rope(sb: SurfaceBuilder, controls: Array, rings: int, sides: int, radius: float, seed_val: int, tint: Color = COLOR_HEMP_ROPE, closed_caps: bool = true) -> Dictionary:
	var spine := sample_catmull_rom(controls, rings)
	var frames := compute_transport_frames(spine)
	var ts: PackedVector3Array = frames["T"]
	var ns: PackedVector3Array = frames["N"]
	var bs: PackedVector3Array = frames["B"]
	var ss: PackedFloat32Array = frames["S"]

	# Atlas contract for shoal_rope_timber: horizontal braided rope lives in V in [0.5, 1.0], running along U.
	var ring_rows: Array = []
	for i in range(spine.size()):
		var row: Array[int] = []
		var arc := ss[i]
		var u_coord := arc / ROPE_UV_U_TILE_METERS
		for j in range(sides + 1):
			var frac := float(j) / float(sides)
			var ang := frac * TAU
			# 3-strand helical braided profile
			var strand := cos(3.0 * ang + arc * 26.0)
			var r_loc := radius * (1.0 + 0.14 * strand)
			var dir := (ns[i] * cos(ang) + bs[i] * sin(ang)).normalized()
			var pos := spine[i] + dir * r_loc
			var n_ao := 0.88 + 0.12 * strand
			var ground_ao := clampf((pos.y + 0.08) / 0.30, 0.45, 1.0)
			var up_ao := clampf(dir.y * 0.25 + 0.82, 0.55, 1.0)
			var s_mul := clampf(n_ao * ground_ao * up_ao, 0.35, 1.0)
			var col := scale_rgb(tint, s_mul)
			var v_coord := lerpf(ROPE_UV_V_MIN, ROPE_UV_V_MAX, frac)
			row.append(sb.add_vertex(pos, Vector2(u_coord, v_coord), col))
		sb.mark_seam_weld(row[0], row[sides])
		ring_rows.append(row)

	for i in range(spine.size() - 1):
		var r0: Array = ring_rows[i]
		var r1: Array = ring_rows[i + 1]
		for j in range(sides):
			sb.add_tri(r0[j], r1[j], r0[j + 1])
			sb.add_tri(r0[j + 1], r1[j], r1[j + 1])

	if closed_caps:
		var last := spine.size() - 1
		_add_limb_cap(sb, ring_rows[0], spine[0], -ts[0], ns[0], bs[0], radius, sides, CAP_FLAT, 0.0, seed_val, tint, true, ROPE_UV_V_MIN, ROPE_UV_V_MAX)
		_add_limb_cap(sb, ring_rows[last], spine[last], ts[last], ns[last], bs[last], radius, sides, CAP_FLAT, 0.0, seed_val + 9, tint, false, ROPE_UV_V_MIN, ROPE_UV_V_MAX)

	return {"spine": spine, "T": ts, "N": ns, "B": bs, "S": ss}


static func add_barrel_float(sb: SurfaceBuilder, center: Vector3, axis_dir: Vector3, length: float, radius: float, sides: int, body_col: Color, stripe_col: Color = Color(-1.0, 0.0, 0.0)) -> void:
	var ax := axis_dir.normalized()
	var ref := Vector3.UP if absf(ax.y) < 0.92 else Vector3.RIGHT
	var n_dir := ref.cross(ax).normalized()
	var b_dir := ax.cross(n_dir).normalized()
	if n_dir.cross(b_dir).dot(ax) < 0.0:
		b_dir = -b_dir

	var use_stripe := stripe_col.r >= 0.0
	var stations: Array
	if use_stripe:
		stations = [
			[-0.50, 0.72, scale_rgb(body_col, 0.86)],
			[-0.22, 0.96, body_col],
			[-0.16, 1.00, stripe_col],
			[0.16, 1.00, stripe_col],
			[0.22, 0.96, body_col],
			[0.50, 0.72, scale_rgb(body_col, 0.86)],
		]
	else:
		stations = [
			[-0.50, 0.72, scale_rgb(body_col, 0.84)],
			[0.00, 1.00, body_col],
			[0.50, 0.72, scale_rgb(body_col, 0.84)],
		]

	var rows: Array = []
	for s_idx in range(stations.size()):
		var st: Array = stations[s_idx]
		var axial: float = st[0] * length
		var r_cur: float = st[1] * radius
		var st_col: Color = st[2]
		var row: Array[int] = []
		# Keep barrel float UVs strictly inside the wood-grain upper half of shoal_rope_timber [0.06, 0.42].
		var v_coord := lerpf(0.06, 0.42, float(st[0]) + 0.5)
		for j in range(sides + 1):
			var frac := float(j) / float(sides)
			var ang := frac * TAU
			var dir := n_dir * cos(ang) + b_dir * sin(ang)
			var pos := center + ax * axial + dir * r_cur
			var shade := clampf(dir.y * 0.18 + 0.88, 0.65, 1.04)
			var c := scale_rgb(st_col, shade)
			row.append(sb.add_vertex(pos, Vector2(frac, v_coord), c))
		sb.mark_seam_weld(row[0], row[sides])
		rows.append(row)

	for s_idx in range(rows.size() - 1):
		var r0: Array = rows[s_idx]
		var r1: Array = rows[s_idx + 1]
		for j in range(sides):
			sb.add_tri(r0[j], r1[j], r0[j + 1])
			sb.add_tri(r0[j + 1], r1[j], r1[j + 1])

	# Slightly recessed creased rope-bore caps at both ends (dedicated cap verts prevent normal clash)
	var end_specs := [[0, -ax, -0.46], [rows.size() - 1, ax, 0.46]]
	for es in end_specs:
		var r_end: Array = rows[es[0]]
		var out_d: Vector3 = es[1]
		var bore_p := center + ax * (float(es[2]) * length)
		var bore_c := scale_rgb(body_col, 0.48)
		var rim_c := scale_rgb(body_col, 0.78)
		var c_idx := sb.add_vertex(bore_p, Vector2(0.5, 0.24), bore_c)
		var cap_v: Array[int] = []
		for j in range(sides):
			cap_v.append(sb.add_vertex(sb.verts[r_end[j]], Vector2(float(j) / float(sides), 0.14), rim_c))
		for j in range(sides):
			sb.add_tri_oriented(c_idx, cap_v[j], cap_v[(j + 1) % sides], out_d)


static func add_catenary_net_span(
	net_sb: SurfaceBuilder,
	rope_sb: SurfaceBuilder,
	anchors: Array,
	opts: Dictionary
) -> void:
	var cols: int = opts.get("cols", 22)
	var rows: int = opts.get("rows", 9)
	var sag_list: Array = opts.get("sags", [0.34])
	var drop_min: float = opts.get("drop_min", 0.55)
	var drop_max: float = opts.get("drop_max", 1.15)
	var belly_z: float = opts.get("belly_z", 0.32)
	var float_count: int = opts.get("float_count", 7)
	var seed_val: int = opts.get("seed", 401)
	var ground_pool_y: float = opts.get("ground_pool_y", -99.0)
	var floor_y: float = opts.get("floor_y", 0.12)

	var span_count := anchors.size() - 1
	var top_pts := PackedVector3Array()
	var top_anchor_pin := PackedFloat32Array()
	top_pts.resize(cols + 1)
	top_anchor_pin.resize(cols + 1)

	for c in range(cols + 1):
		var u := float(c) / float(cols)
		var scaled := u * float(span_count)
		var sp := mini(int(floor(scaled)), span_count - 1)
		var lt := scaled - float(sp)
		var a0: Vector3 = anchors[sp]
		var a1: Vector3 = anchors[sp + 1]
		var sag: float = sag_list[mini(sp, sag_list.size() - 1)]
		var pt := a0.lerp(a1, lt)
		var cat := 4.0 * lt * (1.0 - lt)
		pt.y -= sag * cat
		pt.z += belly_z * 0.25 * cat
		top_pts[c] = pt
		top_anchor_pin[c] = cat  # 0 at anchor posts, 1 at mid-span

	# Compute arc length along top headrope for distortion-free net UVs.
	var top_arc := PackedFloat32Array()
	top_arc.resize(cols + 1)
	top_arc[0] = 0.0
	for c in range(1, cols + 1):
		top_arc[c] = top_arc[c - 1] + top_pts[c].distance_to(top_pts[c - 1])

	# Sculpt grid vertices with jagged tattered bottom hem and wind-billow weights.
	var grid: Array = []
	var col_drops := PackedFloat32Array()
	col_drops.resize(cols + 1)

	for c in range(cols + 1):
		var u := float(c) / float(cols)
		var jag := 0.5 + 0.26 * sin(u * 17.5 + float(seed_val) * 0.1) + 0.16 * cos(u * 31.0 - 0.7)
		var rip := NoiseUtil.hash1(c * 7 + 3, seed_val)
		var notch := 0.32 if (rip > 0.78 and c > 1 and c < cols - 1) else 0.0
		var edge_taper := lerpf(0.58, 1.0, sin(clampf(u, 0.0, 1.0) * PI) * 0.65 + 0.35)
		col_drops[c] = clampf(lerpf(drop_min, drop_max, clampf(jag - notch, 0.0, 1.0)) * edge_taper, 0.25, drop_max)

	for r in range(rows + 1):
		var v := float(r) / float(rows)
		var row_idx: Array[int] = []
		for c in range(cols + 1):
			var u := float(c) / float(cols)
			var base := top_pts[c]
			var drop := col_drops[c] * v
			var p := base + Vector3(0.0, -drop, 0.0)

			# Organic wind belly bulge & soft folds
			var span_billow := top_anchor_pin[c] * 0.75 + 0.25
			var fold := sin(u * 24.0 + v * 4.5 + float(seed_val)) * 0.045 * v
			var fbm := NoiseUtil.fbm3(Vector3(u * 4.2, v * 3.1, float(seed_val) * 0.07), seed_val, 2)
			p.z += (belly_z * sin(v * PI * 0.78) * span_billow + fold + fbm * 0.06 * v)
			p.x += fbm * 0.07 * v
			p.y = maxf(p.y, floor_y)

			var wind_w: float
			if r == 0:
				wind_w = top_anchor_pin[c] * 0.16
			else:
				var belly_w := lerpf(0.28 * top_anchor_pin[c], 0.82, pow(v, 0.85))
				if r == rows:
					wind_w = clampf(0.88 + 0.12 * span_billow, 0.85, 1.0)
				else:
					wind_w = clampf(belly_w, 0.0, 0.92)
			# Pin corners strictly to 0.0
			if r <= 1 and top_anchor_pin[c] < 0.08:
				wind_w = 0.0
			if ground_pool_y > -50.0 and p.y <= ground_pool_y + 0.14:
				wind_w *= clampf((p.y - ground_pool_y) / 0.14, 0.0, 1.0)

			var ao := clampf(0.68 + 0.28 * (1.0 - v * 0.45) + fbm * 0.12, 0.42, 1.0)
			var stain := 0.94 + 0.06 * sin(u * 11.0 + v * 7.0)
			var col := Color(ao * stain, ao, ao * 0.95, 1.0)
			var uv := Vector2(top_arc[c] / NET_UV_TILE_METERS, drop / NET_UV_TILE_METERS)
			var uv2 := Vector2(clampf(wind_w, 0.0, 1.0), clampf(u, 0.0, 1.0))
			row_idx.append(net_sb.add_vertex(p, uv, col, uv2))
		grid.append(row_idx)

	# Triangulate with consistent parametric CW winding & optional bottom-edge ragged tear cutouts.
	for r in range(rows):
		for c in range(cols):
			var tear_hash := NoiseUtil.hash1(c * 19 + r * 37, seed_val + 77)
			if r == rows - 1 and tear_hash > 0.82 and c > 1 and c < cols - 2:
				continue
			var p00: int = grid[r][c]
			var p10: int = grid[r][c + 1]
			var p01: int = grid[r + 1][c]
			var p11: int = grid[r + 1][c + 1]
			net_sb.add_tri(p00, p10, p01)
			net_sb.add_tri(p10, p11, p01)

	# 3D braided top headrope
	var rope_controls: Array = []
	for c in range(0, cols + 1, maxi(1, cols / 9)):
		rope_controls.append(top_pts[c])
	if rope_controls[rope_controls.size() - 1] != top_pts[cols]:
		rope_controls.append(top_pts[cols])
	var rope_info := add_braided_rope(rope_sb, rope_controls, maxi(12, cols - 2), 5, 0.026, seed_val + 11)

	# Side vertical lash ropes at outer anchor ends
	for end_side in [0, cols]:
		var top_p := top_pts[end_side]
		var bot_p := net_sb.verts[grid[rows - 2][end_side]]
		var mid_p := top_p.lerp(bot_p, 0.5) + Vector3(0.0, 0.0, 0.04)
		add_braided_rope(rope_sb, [top_p, mid_p, bot_p], 4, 4, 0.018, seed_val + 31 + end_side)

	# Barrel cork/wooden floats threaded along the braided headrope
	var r_spine: PackedVector3Array = rope_info["spine"]
	var r_t: PackedVector3Array = rope_info["T"]
	for f in range(float_count):
		var fu := (float(f) + 0.5) / float(float_count)
		var idx := clampi(int(round(fu * float(r_spine.size() - 1))), 1, r_spine.size() - 2)
		var f_col := COLOR_FLOAT_OCHRE if (f % 3 == 1) else COLOR_FLOAT_TAN
		add_barrel_float(rope_sb, r_spine[idx], r_t[idx], 0.14, 0.044, 5, f_col)


static func add_net_mound_layer(
	sb: SurfaceBuilder,
	rx: float,
	rz: float,
	height: float,
	rings: int,
	sides: int,
	y_offset: float,
	burial_y: float,
	max_wind: float,
	seed_val: int
) -> void:
	var center_p := Vector3(0.0, y_offset + height, 0.0)
	var center_col := Color(0.90, 0.90, 0.86, 1.0)
	var center_idx := sb.add_vertex(center_p, Vector2(0.0, 0.0), center_col, Vector2(max_wind * 0.4, 0.5))

	var rows: Array = []
	for r in range(1, rings + 1):
		var vr := float(r) / float(rings)
		var row: Array[int] = []
		for j in range(sides + 1):
			var frac := float(j) / float(sides)
			var ang := frac * TAU
			var lobe := 1.0 + 0.18 * sin(ang * 3.0 + float(seed_val)) + 0.11 * cos(ang * 5.0 - 0.8)
			var px := cos(ang) * rx * vr * lobe
			var pz := sin(ang) * rz * vr * lobe
			var dome := pow(maxf(1.0 - vr * vr, 0.0), 0.72)
			var folds := (sin(ang * 6.0 + vr * 7.5 + float(seed_val)) * 0.5 + 0.5) * 0.11 * sin(vr * PI)
			var n_val := NoiseUtil.fbm3(Vector3(px * 1.4, vr * 2.0, pz * 1.4), seed_val, 3)
			var py := y_offset + height * dome + folds + n_val * 0.07 * sin(vr * PI)
			if r == rings:
				py = burial_y

			var wind_w := 0.0
			if r < rings and py > 0.14:
				wind_w = max_wind * clampf((folds * 4.5 + maxf(n_val, 0.0)) * (1.0 - vr * 0.5), 0.0, 1.0)
			var ao := clampf(0.42 + 0.54 * clampf((py + 0.06) / maxf(height, 0.25), 0.0, 1.0) + n_val * 0.12, 0.34, 0.98)
			var col := Color(ao, ao * 0.99, ao * 0.94, 1.0)
			var uv := Vector2(px / NET_UV_TILE_METERS, pz / NET_UV_TILE_METERS)
			row.append(sb.add_vertex(Vector3(px, py, pz), uv, col, Vector2(wind_w, frac)))
		sb.mark_seam_weld(row[0], row[sides])
		rows.append(row)

	# Cap center fan with continuous upward parametric winding
	var first_row: Array = rows[0]
	for j in range(sides):
		sb.add_tri(center_idx, first_row[j], first_row[j + 1])

	# Outer rings with continuous upward parametric winding
	for r in range(rows.size() - 1):
		var r0: Array = rows[r]
		var r1: Array = rows[r + 1]
		for j in range(sides):
			sb.add_tri(r0[j], r1[j], r0[j + 1])
			sb.add_tri(r0[j + 1], r1[j], r1[j + 1])


# ---------------------------------------------------------------------------
# A. Driftwood Meshes (10 pieces, 300–1,400 tris LOD0)
# ---------------------------------------------------------------------------

static func build_drift_rootball_a() -> MeshAssembly:
	var m := MeshAssembly.new("drift_rootball_a", "driftwood")
	m.burial_offset_y = -0.08
	m.wave_barrier = true
	var sb := m.surface(MAT_DRIFTWOOD)

	# Massive 6.2 m horizontal S-curved trunk
	var trunk_info := add_fluted_limb(sb, {
		"controls": [
			Vector3(-2.10, 0.44, -0.06),
			Vector3(-0.98, 0.30, -0.32),
			Vector3(0.32, 0.36, 0.16),
			Vector3(1.78, 0.40, 0.38),
			Vector3(3.08, 0.20, 0.06),
		],
		"rings": 15,
		"sides": 11,
		"r_start": 0.42,
		"r_end": 0.17,
		"flare_start": 0.42,
		"flute_freq": 6.0,
		"flute_amp": 0.17,
		"twist_rad": 1.45,
		"oval_x": 1.08,
		"oval_y": 0.92,
		"start_cap": CAP_FLAT,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.34,
		"seed": 101,
	})

	# 6 gnarled curling roots flaring up to 1.8 m outward at root end
	var root_specs := [
		[Vector3(-1.88, 0.56, 0.04), Vector3(-2.22, 1.08, 0.36), Vector3(-1.94, 1.56, 0.40), Vector3(-1.60, 1.68, 0.22), 0.15, 0.045],
		[Vector3(-1.94, 0.52, -0.14), Vector3(-2.36, 0.98, -0.58), Vector3(-2.24, 1.36, -0.98), Vector3(-2.02, 1.28, -1.20), 0.14, 0.042],
		[Vector3(-2.00, 0.36, 0.20), Vector3(-2.46, 0.44, 0.72), Vector3(-2.66, 0.22, 1.14), Vector3(-2.58, -0.08, 1.34), 0.14, 0.044],
		[Vector3(-2.04, 0.24, -0.18), Vector3(-2.56, 0.20, -0.54), Vector3(-2.78, 0.04, -0.90), Vector3(-2.72, -0.09, -1.08), 0.13, 0.040],
		[Vector3(-1.92, 0.20, 0.06), Vector3(-2.42, 0.06, 0.22), Vector3(-2.82, -0.04, 0.34), Vector3(-2.96, -0.09, 0.16), 0.12, 0.038],
		[Vector3(-1.82, 0.48, 0.22), Vector3(-1.92, 0.90, 0.74), Vector3(-1.70, 1.12, 1.06), Vector3(-1.50, 0.96, 1.18), 0.12, 0.038],
	]
	var top_root_perches: Array = []
	for k in range(root_specs.size()):
		var rs: Array = root_specs[k]
		var info := add_fluted_limb(sb, {
			"controls": [rs[0], rs[1], rs[2], rs[3]],
			"rings": 6,
			"sides": 7,
			"r_start": rs[4],
			"r_end": rs[5],
			"flute_freq": 4.0,
			"flute_amp": 0.16,
			"twist_rad": 0.9,
			"start_cap": CAP_NONE,
			"end_cap": CAP_SPLINTER,
			"splinter_len": 0.16,
			"seed": 120 + k * 19,
			"crotch_ao_start": 0.48,
		})
		if k < 2:
			top_root_perches.append(info["highest"])

	# 2 broken stub boughs mid-trunk
	var bough_1 := add_fluted_limb(sb, {
		"controls": [Vector3(0.15, 0.36, 0.12), Vector3(0.44, 0.68, -0.16), Vector3(0.72, 0.88, -0.34)],
		"rings": 5,
		"sides": 7,
		"r_start": 0.13,
		"r_end": 0.065,
		"flute_freq": 4.0,
		"flute_amp": 0.14,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.18,
		"seed": 171,
		"crotch_ao_start": 0.56,
	})
	add_fluted_limb(sb, {
		"controls": [Vector3(1.52, 0.34, 0.36), Vector3(1.88, 0.54, 0.68), Vector3(2.14, 0.62, 0.86)],
		"rings": 4,
		"sides": 7,
		"r_start": 0.11,
		"r_end": 0.055,
		"flute_freq": 4.0,
		"flute_amp": 0.14,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.15,
		"seed": 189,
		"crotch_ao_start": 0.56,
	})

	m.add_capsule_from_endpoints(Vector3(-2.1, 0.28, -0.12), Vector3(3.3, 0.24, 0.22), 0.32)
	m.add_box_collision(Vector3(-2.35, 0.68, 0.05), Vector3(0.0, 6.0, 0.0), Vector3(1.45, 1.52, 2.15))
	for p in top_root_perches:
		m.add_perch(p)
	m.add_perch(bough_1["highest"])
	var _unused := trunk_info
	return m


static func build_drift_rootball_b() -> MeshAssembly:
	var m := MeshAssembly.new("drift_rootball_b", "driftwood")
	m.burial_offset_y = -0.10
	m.wave_barrier = true
	var sb := m.surface(MAT_DRIFTWOOD)

	# 5.2 m stout curved driftwood trunk with upturned root crown & forked split top
	add_fluted_limb(sb, {
		"controls": [
			Vector3(-1.62, 0.48, 0.02),
			Vector3(-0.56, 0.32, 0.24),
			Vector3(0.66, 0.38, 0.12),
			Vector3(1.74, 0.48, -0.16),
		],
		"rings": 13,
		"sides": 10,
		"r_start": 0.44,
		"r_end": 0.23,
		"flare_start": 0.38,
		"flute_freq": 6.0,
		"flute_amp": 0.18,
		"twist_rad": -1.3,
		"start_cap": CAP_FLAT,
		"end_cap": CAP_NONE,
		"seed": 201,
	})

	# Forked split top at far end
	var fork_a := add_fluted_limb(sb, {
		"controls": [Vector3(1.58, 0.47, -0.14), Vector3(2.24, 0.72, -0.34), Vector3(2.76, 0.92, -0.44)],
		"rings": 5,
		"sides": 7,
		"r_start": 0.16,
		"r_end": 0.072,
		"flute_freq": 5.0,
		"flute_amp": 0.16,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.24,
		"seed": 215,
		"crotch_ao_start": 0.62,
	})
	add_fluted_limb(sb, {
		"controls": [Vector3(1.62, 0.44, -0.16), Vector3(2.22, 0.30, 0.16), Vector3(2.68, 0.06, 0.40)],
		"rings": 5,
		"sides": 7,
		"r_start": 0.14,
		"r_end": 0.066,
		"flute_freq": 4.0,
		"flute_amp": 0.15,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.22,
		"seed": 229,
		"crotch_ao_start": 0.62,
	})

	# Upturned asymmetric 2.1 m high root crown (5 bold curling roots)
	var crown_roots := [
		[Vector3(-1.48, 0.58, 0.00), Vector3(-1.74, 1.14, -0.16), Vector3(-1.80, 1.72, -0.06), Vector3(-1.62, 1.98, 0.12), 0.18, 0.052],
		[Vector3(-1.56, 0.54, 0.18), Vector3(-1.94, 1.04, 0.58), Vector3(-2.02, 1.52, 0.78), Vector3(-1.78, 1.68, 0.68), 0.15, 0.046],
		[Vector3(-1.58, 0.48, -0.20), Vector3(-1.96, 0.88, -0.74), Vector3(-1.90, 1.22, -1.08), Vector3(-1.72, 1.14, -1.18), 0.14, 0.042],
		[Vector3(-1.64, 0.26, 0.18), Vector3(-2.04, 0.10, 0.54), Vector3(-2.22, -0.06, 0.78), Vector3(-2.14, -0.10, 0.90), 0.14, 0.046],
		[Vector3(-1.68, 0.24, -0.16), Vector3(-2.10, 0.06, -0.44), Vector3(-2.26, -0.08, -0.64), Vector3(-2.16, -0.10, -0.78), 0.13, 0.044],
	]
	var perch_pts: Array = []
	for k in range(crown_roots.size()):
		var rs: Array = crown_roots[k]
		var info := add_fluted_limb(sb, {
			"controls": [rs[0], rs[1], rs[2], rs[3]],
			"rings": 6,
			"sides": 7,
			"r_start": rs[4],
			"r_end": rs[5],
			"flute_freq": 4.0,
			"flute_amp": 0.17,
			"twist_rad": 0.85,
			"start_cap": CAP_NONE,
			"end_cap": CAP_SPLINTER,
			"splinter_len": 0.16,
			"seed": 240 + k * 23,
			"crotch_ao_start": 0.46,
		})
		if k < 2:
			perch_pts.append(info["highest"])

	m.add_capsule_from_endpoints(Vector3(-1.6, 0.36, 0.10), Vector3(2.7, 0.46, -0.20), 0.30)
	m.add_capsule_from_endpoints(Vector3(-1.75, 0.05, 0.0), Vector3(-1.85, 2.02, 0.08), 0.48)
	for p in perch_pts:
		m.add_perch(p)
	m.add_perch(fork_a["highest"])
	return m


static func build_drift_trunk_bent_a() -> MeshAssembly:
	var m := MeshAssembly.new("drift_trunk_bent_a", "driftwood")
	m.burial_offset_y = -0.06
	m.wave_barrier = true
	var sb := m.surface(MAT_DRIFTWOOD)

	# 5.4 m gracefully arched weathered beach log
	var log_info := add_fluted_limb(sb, {
		"controls": [
			Vector3(-2.44, 0.08, -0.26),
			Vector3(-1.24, 0.44, -0.08),
			Vector3(0.06, 0.60, 0.20),
			Vector3(1.38, 0.38, 0.12),
			Vector3(2.46, 0.06, -0.16),
		],
		"rings": 16,
		"sides": 11,
		"r_start": 0.23,
		"r_end": 0.155,
		"flute_freq": 7.0,
		"flute_amp": 0.16,
		"twist_rad": 1.9,
		"start_cap": CAP_SPLINTER,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.24,
		"seed": 301,
	})

	# Two short snapped limbs
	var limb_1 := add_fluted_limb(sb, {
		"controls": [Vector3(-0.62, 0.48, 0.08), Vector3(-0.34, 0.78, 0.36), Vector3(-0.14, 0.92, 0.48)],
		"rings": 5,
		"sides": 7,
		"r_start": 0.10,
		"r_end": 0.05,
		"flute_freq": 4.0,
		"flute_amp": 0.14,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.16,
		"seed": 317,
		"crotch_ao_start": 0.58,
	})
	add_fluted_limb(sb, {
		"controls": [Vector3(1.12, 0.40, 0.16), Vector3(1.42, 0.56, -0.18), Vector3(1.64, 0.62, -0.36)],
		"rings": 4,
		"sides": 7,
		"r_start": 0.09,
		"r_end": 0.042,
		"flute_freq": 4.0,
		"flute_amp": 0.14,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.14,
		"seed": 333,
		"crotch_ao_start": 0.58,
	})

	m.add_capsule_from_endpoints(Vector3(-2.5, 0.06, -0.22), Vector3(0.08, 0.54, 0.20), 0.23)
	m.add_capsule_from_endpoints(Vector3(0.08, 0.54, 0.20), Vector3(2.5, 0.06, -0.14), 0.20)
	m.add_perch(log_info["highest"])
	m.add_perch(limb_1["highest"])
	return m


static func build_drift_trunk_bent_b() -> MeshAssembly:
	var m := MeshAssembly.new("drift_trunk_bent_b", "driftwood")
	m.burial_offset_y = -0.06
	m.wave_barrier = true
	var sb := m.surface(MAT_DRIFTWOOD)

	# 4.2 m thicker split-half hollow driftwood log (C-shaped heartwood trough + outer silver shell)
	var h_info := add_hollow_log(sb, [
		Vector3(-2.08, 0.16, -0.18),
		Vector3(-0.72, 0.20, 0.14),
		Vector3(0.76, 0.22, 0.18),
		Vector3(2.06, 0.14, -0.12),
	], 15, 10, 0.30, 0.078, 355)

	# Short weathered knot spur on outer cheek
	add_fluted_limb(sb, {
		"controls": [Vector3(-0.42, 0.18, -0.14), Vector3(-0.56, 0.34, -0.46), Vector3(-0.66, 0.44, -0.66)],
		"rings": 4,
		"sides": 7,
		"r_start": 0.095,
		"r_end": 0.042,
		"flute_freq": 4.0,
		"flute_amp": 0.15,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.14,
		"seed": 371,
		"crotch_ao_start": 0.55,
	})

	m.add_capsule_from_endpoints(Vector3(-2.0, 0.18, -0.12), Vector3(2.0, 0.18, -0.06), 0.28)
	m.add_perch(h_info["highest"])
	return m


static func build_drift_fork_branch_a() -> MeshAssembly:
	var m := MeshAssembly.new("drift_fork_branch_a", "driftwood")
	m.burial_offset_y = -0.05
	m.wave_barrier = false
	var sb := m.surface(MAT_DRIFTWOOD)

	# 3.2 m crooked Y-forked bleached driftwood limb
	add_fluted_limb(sb, {
		"controls": [
			Vector3(-1.48, -0.04, -0.12),
			Vector3(-0.78, 0.14, 0.04),
			Vector3(-0.12, 0.20, -0.02),
		],
		"rings": 7,
		"sides": 8,
		"r_start": 0.14,
		"r_end": 0.115,
		"flute_freq": 5.0,
		"flute_amp": 0.15,
		"twist_rad": 0.9,
		"start_cap": CAP_SPLINTER,
		"end_cap": CAP_NONE,
		"splinter_len": 0.18,
		"seed": 401,
	})
	# Long curved upper fork
	add_fluted_limb(sb, {
		"controls": [
			Vector3(-0.18, 0.20, -0.02),
			Vector3(0.46, 0.34, 0.36),
			Vector3(1.08, 0.42, 0.56),
			Vector3(1.66, 0.54, 0.48),
		],
		"rings": 8,
		"sides": 7,
		"r_start": 0.095,
		"r_end": 0.036,
		"flute_freq": 4.0,
		"flute_amp": 0.14,
		"twist_rad": 1.1,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.14,
		"seed": 419,
		"crotch_ao_start": 0.58,
	})
	# Lower sweeping fork grounding into sand
	add_fluted_limb(sb, {
		"controls": [
			Vector3(-0.16, 0.18, -0.04),
			Vector3(0.42, 0.16, -0.38),
			Vector3(0.98, 0.06, -0.62),
			Vector3(1.48, -0.06, -0.54),
		],
		"rings": 7,
		"sides": 7,
		"r_start": 0.088,
		"r_end": 0.035,
		"flute_freq": 4.0,
		"flute_amp": 0.14,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.14,
		"seed": 433,
		"crotch_ao_start": 0.58,
	})
	# Two secondary twigs
	add_fluted_limb(sb, {
		"controls": [Vector3(0.58, 0.34, 0.40), Vector3(0.84, 0.54, 0.72), Vector3(1.06, 0.62, 0.88)],
		"rings": 4,
		"sides": 6,
		"r_start": 0.045,
		"r_end": 0.018,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.08,
		"seed": 449,
		"crotch_ao_start": 0.64,
	})
	add_fluted_limb(sb, {
		"controls": [Vector3(0.44, 0.16, -0.38), Vector3(0.68, 0.32, -0.68), Vector3(0.90, 0.42, -0.78)],
		"rings": 4,
		"sides": 6,
		"r_start": 0.042,
		"r_end": 0.016,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.08,
		"seed": 461,
		"crotch_ao_start": 0.64,
	})

	m.add_capsule_from_endpoints(Vector3(-1.4, 0.06, -0.08), Vector3(1.5, 0.24, 0.06), 0.16)
	return m


static func build_drift_fork_branch_b() -> MeshAssembly:
	var m := MeshAssembly.new("drift_fork_branch_b", "driftwood")
	m.burial_offset_y = -0.04
	m.wave_barrier = false
	var sb := m.surface(MAT_DRIFTWOOD)

	# 2.4 m gnarled curved driftwood bough
	add_fluted_limb(sb, {
		"controls": [
			Vector3(-1.18, -0.05, 0.22),
			Vector3(-0.46, 0.16, -0.14),
			Vector3(0.28, 0.34, -0.18),
			Vector3(0.86, 0.28, 0.16),
			Vector3(1.22, 0.46, 0.38),
		],
		"rings": 13,
		"sides": 9,
		"r_start": 0.125,
		"r_end": 0.048,
		"flute_freq": 5.0,
		"flute_amp": 0.18,
		"twist_rad": 1.65,
		"start_cap": CAP_SPLINTER,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.16,
		"seed": 481,
	})
	# Short crooked spur
	add_fluted_limb(sb, {
		"controls": [Vector3(0.18, 0.32, -0.16), Vector3(0.42, 0.14, -0.52), Vector3(0.64, -0.05, -0.68)],
		"rings": 5,
		"sides": 7,
		"r_start": 0.068,
		"r_end": 0.028,
		"flute_freq": 4.0,
		"flute_amp": 0.15,
		"start_cap": CAP_NONE,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.10,
		"seed": 499,
		"crotch_ao_start": 0.60,
	})

	m.add_capsule_from_endpoints(Vector3(-1.1, 0.06, 0.14), Vector3(1.1, 0.32, 0.24), 0.13)
	return m


static func build_drift_plank_pile_a() -> MeshAssembly:
	var m := MeshAssembly.new("drift_plank_pile_a", "driftwood")
	m.burial_offset_y = -0.04
	m.wave_barrier = false
	var sb := m.surface(MAT_DRIFTWOOD)

	# 2.8 m layered heap of 6 weathered broken ship hull planks
	var specs := [
		{"c": Vector3(-0.08, 0.01, 0.24), "r": Vector3(2.0, 8.0, -2.5), "l": 2.68, "w": 0.26, "t": 0.055, "bow": 0.04, "tw": 0.09, "ao": 0.68, "s": 511},
		{"c": Vector3(0.14, 0.02, -0.18), "r": Vector3(-3.0, -14.0, 2.0), "l": 2.45, "w": 0.24, "t": 0.052, "bow": -0.03, "tw": -0.08, "ao": 0.72, "s": 521},
		{"c": Vector3(-0.22, 0.09, 0.02), "r": Vector3(5.0, 22.0, 4.5), "l": 2.28, "w": 0.22, "t": 0.050, "bow": 0.05, "tw": 0.11, "ao": 0.84, "s": 531},
		{"c": Vector3(0.24, 0.15, 0.16), "r": Vector3(-6.0, -26.0, -7.0), "l": 2.12, "w": 0.25, "t": 0.056, "bow": 0.03, "tw": -0.10, "ao": 0.90, "s": 541},
		{"c": Vector3(-0.05, 0.22, -0.06), "r": Vector3(4.0, 12.0, -10.5), "l": 1.94, "w": 0.21, "t": 0.048, "bow": 0.045, "tw": 0.07, "ao": 0.96, "s": 551},
		{"c": Vector3(0.32, 0.25, 0.04), "r": Vector3(-8.0, -34.0, 12.0), "l": 1.56, "w": 0.19, "t": 0.044, "bow": -0.025, "tw": 0.12, "ao": 1.00, "s": 561},
	]
	for sp in specs:
		add_weathered_plank(sb, {
			"center": sp["c"],
			"rot_deg": sp["r"],
			"length": sp["l"],
			"width": sp["w"],
			"thick": sp["t"],
			"segs_l": 5,
			"warp_bow": sp["bow"],
			"warp_twist": sp["tw"],
			"ao": sp["ao"],
			"seed": sp["s"],
		})

	m.add_box_collision(Vector3(0.02, 0.17, 0.04), Vector3(0.0, 6.0, 0.0), Vector3(2.55, 0.36, 1.05))
	return m


static func build_drift_plank_pile_b() -> MeshAssembly:
	var m := MeshAssembly.new("drift_plank_pile_b", "driftwood")
	m.burial_offset_y = -0.05
	m.wave_barrier = false
	var sb := m.surface(MAT_DRIFTWOOD)

	# 2.3 m crossed broken timber deck beams with sculpted iron bolt bosses
	var beams := [
		{"c": Vector3(-0.04, 0.04, 0.14), "r": Vector3(2.0, 16.0, -1.5), "l": 2.26, "w": 0.18, "t": 0.14, "ao": 0.74, "s": 571},
		{"c": Vector3(0.10, 0.05, -0.22), "r": Vector3(-2.0, -28.0, 2.5), "l": 2.08, "w": 0.17, "t": 0.13, "ao": 0.78, "s": 581},
		{"c": Vector3(-0.06, 0.20, -0.02), "r": Vector3(4.0, 44.0, -8.0), "l": 1.92, "w": 0.16, "t": 0.13, "ao": 0.92, "s": 591},
		{"c": Vector3(0.18, 0.28, 0.10), "r": Vector3(-5.0, -14.0, 11.0), "l": 1.68, "w": 0.15, "t": 0.12, "ao": 0.98, "s": 601},
	]
	for bm in beams:
		add_weathered_plank(sb, {
			"center": bm["c"],
			"rot_deg": bm["r"],
			"length": bm["l"],
			"width": bm["w"],
			"thick": bm["t"],
			"segs_l": 5,
			"warp_bow": 0.025,
			"warp_twist": 0.06,
			"ao": bm["ao"],
			"seed": bm["s"],
		})
		# Add 2 protruding rusted iron bolt bosses along top face of each beam
		var basis := Basis.from_euler(bm["r"] * (PI / 180.0))
		var top_n := (basis * Vector3.UP).normalized()
		for bx in [-0.42, 0.36]:
			var b_pos: Vector3 = bm["c"] + basis * Vector3(bx, float(bm["t"]) * 0.48, 0.0)
			add_bolt_boss(sb, b_pos, top_n, 0.028, 0.026)

	m.add_box_collision(Vector3(0.04, 0.20, 0.0), Vector3(0.0, 12.0, 0.0), Vector3(2.15, 0.42, 1.35))
	return m


static func build_drift_boat_ribs() -> MeshAssembly:
	var m := MeshAssembly.new("drift_boat_ribs", "driftwood")
	m.burial_offset_y = -0.12
	m.wave_barrier = true
	var wood_sb := m.surface(MAT_DRIFTWOOD)
	var timber_sb := m.surface(MAT_ROPE_TIMBER)

	# 4.6 m half-buried weathered wooden fishing skiff skeleton, heeled ~11 deg into beach sand!
	var heel := Basis.from_euler(Vector3(deg_to_rad(11.0), 0.0, deg_to_rad(-3.5)))
	var shift := Vector3(0.0, -0.02, 0.0)
	var xform := func(p: Vector3) -> Vector3: return shift + heel * p

	# Curved tarred keel beam sinking into sand & sweeping up into bow stempost
	var keel_pts := [
		xform.call(Vector3(-2.12, 0.14, 0.0)),
		xform.call(Vector3(-1.35, -0.10, 0.0)),
		xform.call(Vector3(0.0, -0.16, 0.0)),
		xform.call(Vector3(1.38, -0.06, 0.0)),
		xform.call(Vector3(2.04, 0.46, 0.0)),
		xform.call(Vector3(2.26, 1.06, 0.0)),
	]
	var keel_info := add_fluted_limb(timber_sb, {
		"controls": keel_pts,
		"rings": 9,
		"sides": 6,
		"r_start": 0.095,
		"r_end": 0.082,
		"flute_freq": 4.0,
		"flute_amp": 0.07,
		"twist_rad": 0.15,
		"oval_x": 0.72,
		"oval_y": 1.28,
		"start_cap": CAP_SPLINTER,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.14,
		"seed": 621,
		"tint": COLOR_TAR_TIMBER,
		"uv_v_min": TIMBER_UV_V_MIN,
		"uv_v_max": TIMBER_UV_V_MAX,
	})

	# 9 curved asymmetric wooden ribs/frames poking out of the sand
	var rib_x := [-1.72, -1.28, -0.84, -0.40, 0.04, 0.48, 0.92, 1.34, 1.72]
	var half_beams := [0.44, 0.64, 0.78, 0.86, 0.88, 0.82, 0.70, 0.52, 0.32]
	# Asymmetric storm-snapped heights on starboard (+Z, higher windward side) & port (-Z, lower buried side)
	var h_starboard := [0.68, 0.96, 1.14, 0.82, 1.18, 1.06, 0.64, 0.92, 0.86]
	var h_port := [0.42, 0.74, 0.52, 0.88, 0.62, 0.46, 0.78, 0.56, 0.48]

	var starboard_tips: Array = []
	var port_tips: Array = []
	var starboard_mid: Array = []

	for k in range(rib_x.size()):
		var rx: float = rib_x[k]
		var hb: float = half_beams[k]
		var hs: float = h_starboard[k]
		var hp: float = h_port[k]
		var ky := -0.15 + 0.055 * rx * rx

		# Starboard rib (+Z)
		var s_pts := [
			xform.call(Vector3(rx, ky, 0.02)),
			xform.call(Vector3(rx, ky + hs * 0.24, hb * 0.62)),
			xform.call(Vector3(rx, ky + hs * 0.68, hb * 0.96)),
			xform.call(Vector3(rx, ky + hs, hb * 0.86)),
		]
		var s_info := add_fluted_limb(wood_sb, {
			"controls": s_pts,
			"rings": 4,
			"sides": 4,
			"r_start": 0.052,
			"r_end": 0.036,
			"flute_freq": 3.0,
			"flute_amp": 0.08,
			"twist_rad": 0.1,
			"start_cap": CAP_NONE,
			"end_cap": CAP_SPLINTER,
			"splinter_len": 0.09,
			"seed": 640 + k * 13,
			"crotch_ao_start": 0.55,
		})
		starboard_tips.append(s_info["end_pos"])
		starboard_mid.append(s_pts[2])

		# Port rib (-Z)
		var p_pts := [
			xform.call(Vector3(rx, ky, -0.02)),
			xform.call(Vector3(rx, ky + hp * 0.26, -hb * 0.60)),
			xform.call(Vector3(rx, ky + hp * 0.72, -hb * 0.94)),
			xform.call(Vector3(rx, ky + hp, -hb * 0.84)),
		]
		var p_info := add_fluted_limb(wood_sb, {
			"controls": p_pts,
			"rings": 3,
			"sides": 4,
			"r_start": 0.050,
			"r_end": 0.034,
			"flute_freq": 3.0,
			"flute_amp": 0.08,
			"twist_rad": 0.1,
			"start_cap": CAP_NONE,
			"end_cap": CAP_SPLINTER,
			"splinter_len": 0.08,
			"seed": 690 + k * 13,
			"crotch_ao_start": 0.55,
		})
		port_tips.append(p_info["end_pos"])

	# Broken partial gunwale strips along starboard & forward port ribs
	add_fluted_limb(timber_sb, {
		"controls": [
			xform.call(Vector3(-1.32, 0.80, 0.58)),
			xform.call(Vector3(-0.78, 0.96, 0.74)),
			xform.call(Vector3(0.06, 1.00, 0.82)),
			xform.call(Vector3(0.54, 0.90, 0.74)),
		],
		"rings": 6,
		"sides": 5,
		"r_start": 0.044,
		"r_end": 0.038,
		"flute_amp": 0.06,
		"start_cap": CAP_SPLINTER,
		"end_cap": CAP_SPLINTER,
		"splinter_len": 0.10,
		"seed": 741,
		"tint": COLOR_TAR_TIMBER,
		"uv_v_min": TIMBER_UV_V_MIN,
		"uv_v_max": TIMBER_UV_V_MAX,
	})
	add_fluted_limb(timber_sb, {
		"controls": [
			xform.call(Vector3(1.24, 0.76, 0.48)),
			xform.call(Vector3(1.74, 0.86, 0.28)),
			xform.call(Vector3(2.22, 1.00, 0.04)),
		],
		"rings": 4,
		"sides": 5,
		"r_start": 0.042,
		"r_end": 0.036,
		"flute_amp": 0.06,
		"start_cap": CAP_SPLINTER,
		"end_cap": CAP_FLAT,
		"splinter_len": 0.09,
		"seed": 755,
		"tint": COLOR_TAR_TIMBER,
		"uv_v_min": TIMBER_UV_V_MIN,
		"uv_v_max": TIMBER_UV_V_MAX,
	})

	# 3 cracked hull strakes clinging along the higher starboard flank
	var strake_heights := [0.28, 0.52, 0.76]
	var strake_spans := [[-1.55, 1.48], [-1.22, 1.72], [-0.90, 0.72]]
	for s_i in range(3):
		var x0: float = strake_spans[s_i][0]
		var x1: float = strake_spans[s_i][1]
		var sh: float = strake_heights[s_i]
		var segs := 6
		var s_ctrls: Array = []
		for k in range(segs):
			var fk := float(k) / float(segs - 1)
			var sx := lerpf(x0, x1, fk)
			var beam_f := sin(clampf((sx + 2.2) / 4.4, 0.05, 0.95) * PI)
			var sz := (0.28 + 0.64 * beam_f) * (0.86 + 0.14 * float(s_i) / 2.0)
			var sy := -0.12 + 0.05 * sx * sx + sh + 0.04 * sin(fk * 5.0 + float(s_i))
			s_ctrls.append(xform.call(Vector3(sx, sy, sz)))
		add_fluted_limb(wood_sb, {
			"controls": s_ctrls,
			"rings": 6,
			"sides": 6,
			"r_start": 0.058,
			"r_end": 0.052,
			"flute_amp": 0.05,
			"twist_rad": 0.08,
			"oval_x": 0.44,
			"oval_y": 1.18,
			"start_cap": CAP_SPLINTER,
			"end_cap": CAP_SPLINTER,
			"splinter_len": 0.09,
			"seed": 770 + s_i * 19,
		})

	m.add_box_collision(Vector3(0.05, 0.44, 0.08), Vector3(11.0, 0.0, -3.5), Vector3(4.35, 1.05, 1.72))
	m.add_perch(keel_info["highest"])
	m.add_perch(starboard_tips[2])
	m.add_perch(starboard_tips[4])
	return m


static func build_drift_piling_cluster() -> MeshAssembly:
	var m := MeshAssembly.new("drift_piling_cluster", "driftwood")
	m.burial_offset_y = -0.15
	m.wave_barrier = true
	var timber_sb := m.surface(MAT_ROPE_TIMBER)
	var wood_sb := m.surface(MAT_DRIFTWOOD)

	# 4 weathered tarred rotting mooring pilings (heights 1.60–2.90 m, leaning 6–18 deg, tide-narrowed waist)
	var pilings := [
		{"base": Vector3(-0.24, -0.14, -0.18), "top": Vector3(-0.50, 2.72, -0.32), "r": 0.172, "s": 801},
		{"base": Vector3(0.28, -0.14, -0.14), "top": Vector3(0.54, 2.30, -0.28), "r": 0.162, "s": 819},
		{"base": Vector3(0.18, -0.14, 0.32), "top": Vector3(0.46, 1.92, 0.62), "r": 0.152, "s": 837},
		{"base": Vector3(-0.34, -0.14, 0.28), "top": Vector3(-0.72, 1.48, 0.54), "r": 0.148, "s": 855},
	]
	var piling_tops: Array = []

	for k in range(pilings.size()):
		var pl: Dictionary = pilings[k]
		var b: Vector3 = pl["base"]
		var t: Vector3 = pl["top"]
		var mid1 := b.lerp(t, 0.34) + Vector3(0.03 * (1.0 if k % 2 == 0 else -1.0), 0.0, 0.02)
		var mid2 := b.lerp(t, 0.68) + Vector3(-0.02 * (1.0 if k % 2 == 0 else -1.0), 0.0, -0.02)
		var info := add_fluted_limb(timber_sb, {
			"controls": [b, mid1, mid2, t],
			"rings": 8,
			"sides": 8,
			"r_start": float(pl["r"]) * 1.06,
			"r_end": float(pl["r"]) * 0.90,
			"waist_pinch": 0.26,
			"waist_t": 0.28,
			"flute_freq": 6.0,
			"flute_amp": 0.12,
			"twist_rad": 0.55,
			"start_cap": CAP_NONE,
			"end_cap": CAP_SPLINTER,
			"splinter_len": 0.20,
			"seed": pl["s"],
			"tint": COLOR_TAR_TIMBER,
			"tide_stain_y": 0.92,
			"uv_v_min": TIMBER_UV_V_MIN,
			"uv_v_max": TIMBER_UV_V_MAX,
		})
		piling_tops.append(info["highest"])
		m.add_capsule_from_endpoints(b, t, float(pl["r"]) * 0.95)

		# Iron bolt band near upper third on first 3 pilings
		if k < 3:
			var band_p := b.lerp(t, 0.68 if k != 1 else 0.74)
			var axis := (t - b).normalized()
			add_iron_band(timber_sb, band_p, axis, float(pl["r"]) * 1.02, 0.085, 7)

	# Half-detached cross-brace timber ("driftwood") bolted across pilings 0 & 2 and hanging loose
	add_weathered_plank(wood_sb, {
		"center": Vector3(-0.08, 1.48, 0.14),
		"rot_deg": Vector3(6.0, -34.0, -18.0),
		"length": 1.66,
		"width": 0.22,
		"thick": 0.068,
		"segs_l": 5,
		"warp_bow": 0.03,
		"warp_twist": 0.07,
		"seed": 877,
	})

	# Heavy wrapped hemp mooring hawser loops cinching around pilings 0 & 1 + hanging loose bight
	var wrap_pts: Array = []
	for turn in range(25):
		var a := float(turn) / 8.0 * TAU
		var h_y := 1.62 + float(turn) * 0.016
		var rx := 0.56 + 0.04 * sin(a * 2.0)
		var rz := 0.36 + 0.03 * cos(a * 2.0)
		wrap_pts.append(Vector3(0.02 + cos(a) * rx, h_y, -0.20 + sin(a) * rz))
	add_braided_rope(timber_sb, wrap_pts, 20, 5, 0.040, 889, COLOR_HEMP_ROPE)

	# Hanging mooring tail draping down from the cinch wrap
	add_braided_rope(timber_sb, [
		Vector3(0.54, 1.82, -0.14),
		Vector3(0.66, 1.36, 0.08),
		Vector3(0.54, 0.96, 0.30),
		Vector3(0.38, 1.24, 0.44),
	], 8, 5, 0.036, 899, COLOR_HEMP_ROPE)

	for top_p in piling_tops:
		m.add_perch(top_p)
	return m


# ---------------------------------------------------------------------------
# B. Torn Nets & Rope Meshes (8 pieces, 200–900 tris LOD0)
# ---------------------------------------------------------------------------

static func build_net_drape_arch() -> MeshAssembly:
	var m := MeshAssembly.new("net_drape_arch", "nets")
	m.burial_offset_y = 0.0
	var net_sb := m.surface(MAT_TORN_NET)
	var rope_sb := m.surface(MAT_ROPE_TIMBER)

	# 4.4 m wide catenary draped torn fishing net (left Y=1.85, right Y=1.45, belly sagging to ~0.55)
	add_catenary_net_span(net_sb, rope_sb, [
		Vector3(-2.20, 1.85, 0.0),
		Vector3(2.20, 1.45, 0.0),
	], {
		"cols": 18,
		"rows": 8,
		"sags": [0.36],
		"drop_min": 0.52,
		"drop_max": 0.98,
		"belly_z": 0.36,
		"float_count": 7,
		"floor_y": 0.34,
		"seed": 901,
	})
	return m


static func build_net_drape_wide() -> MeshAssembly:
	var m := MeshAssembly.new("net_drape_wide", "nets")
	m.burial_offset_y = 0.0
	var net_sb := m.surface(MAT_TORN_NET)
	var rope_sb := m.surface(MAT_ROPE_TIMBER)

	# 6.4 m wide sweeping net between 3 staggered anchor peaks (Y=1.6, 2.1, 1.2)
	add_catenary_net_span(net_sb, rope_sb, [
		Vector3(-3.20, 1.60, -0.18),
		Vector3(-0.12, 2.10, 0.28),
		Vector3(3.20, 1.20, -0.12),
	], {
		"cols": 20,
		"rows": 7,
		"sags": [0.42, 0.34],
		"drop_min": 0.56,
		"drop_max": 1.18,
		"belly_z": 0.42,
		"float_count": 10,
		"floor_y": 0.28,
		"seed": 921,
	})
	return m


static func build_net_drape_sloped() -> MeshAssembly:
	var m := MeshAssembly.new("net_drape_sloped", "nets")
	m.burial_offset_y = -0.04
	var net_sb := m.surface(MAT_TORN_NET)
	var rope_sb := m.surface(MAT_ROPE_TIMBER)

	# 3.2 m cascading snag net draped diagonally from high anchor (Y=2.0) down onto beach sand (Y=0.0)
	var cols := 16
	var rows := 11
	var grid: Array = []
	var top_line := PackedVector3Array()
	top_line.resize(cols + 1)

	for r in range(rows + 1):
		var v := float(r) / float(rows)
		var row_idx: Array[int] = []
		for c in range(cols + 1):
			var u := float(c) / float(cols)
			# High left peak at (-1.50, 2.00, -0.14) descending diagonally to ground pool (+1.65, 0.0)
			var base_x := lerpf(-1.50, 1.68, u)
			var slope_y := 2.00 * pow(maxf(1.0 - u * 1.08, 0.0), 1.45)
			var sag_v := v * lerpf(1.68, 0.34, u)
			var py := slope_y - sag_v
			var pool_x := 0.0
			var pool_z := (v - 0.5) * lerpf(0.28, 1.35, u)

			# When cloth reaches sand, it spills forward/outward into rumpled sand folds
			if py < 0.08:
				var excess := 0.08 - py
				pool_x = excess * 0.46
				pool_z += sin(u * 14.0 + v * 9.0) * 0.14 * minf(excess, 0.6)
				py = maxf(0.02 + 0.05 * sin(u * 19.0 + v * 13.0) * (1.0 - v * 0.5), -0.05)
				if r == rows or (u > 0.78 and r >= rows - 1):
					py = -0.06

			var n_val := NoiseUtil.fbm3(Vector3(u * 4.0, v * 3.5, 1.3), 941, 2)
			var px := base_x + pool_x + n_val * 0.06
			var pz := lerpf(-0.14, 0.24, u) + pool_z + sin(v * PI) * 0.26 * (1.0 - u) + n_val * 0.06
			var pos := Vector3(px, py, pz)
			if r == 0:
				top_line[c] = pos

			# Wind weight drops cleanly to 0.0 at high anchor AND wherever net pools onto sand
			var height_free := clampf((py - 0.12) / 0.42, 0.0, 1.0)
			var anchor_free := clampf((u + v * 0.85) / 0.32, 0.0, 1.0)
			var wind_w := height_free * anchor_free * lerpf(0.25, 0.86, v)
			var ao := clampf(0.46 + 0.48 * clampf((py + 0.05) / 1.4, 0.0, 1.0) + n_val * 0.10, 0.38, 0.98)
			var col := Color(ao, ao * 0.99, ao * 0.95, 1.0)
			var uv := Vector2((px + 1.50) / NET_UV_TILE_METERS, (v * 1.95) / NET_UV_TILE_METERS)
			row_idx.append(net_sb.add_vertex(pos, uv, col, Vector2(clampf(wind_w, 0.0, 1.0), u)))
		grid.append(row_idx)

	for r in range(rows):
		for c in range(cols):
			var h := NoiseUtil.hash1(c * 17 + r * 31, 949)
			if r == rows - 1 and h > 0.80 and c < cols - 3:
				continue
			var p00: int = grid[r][c]
			var p10: int = grid[r][c + 1]
			var p01: int = grid[r + 1][c]
			var p11: int = grid[r + 1][c + 1]
			net_sb.add_tri(p00, p10, p01)
			net_sb.add_tri(p10, p11, p01)

	# Cascading braided headrope + 5 cork floats
	var r_ctrls: Array = []
	for c in range(0, cols + 1, 2):
		r_ctrls.append(top_line[c])
	r_ctrls.append(Vector3(1.88, 0.03, 0.56))
	var r_info := add_braided_rope(rope_sb, r_ctrls, 16, 6, 0.024, 955)
	var sp: PackedVector3Array = r_info["spine"]
	var rt: PackedVector3Array = r_info["T"]
	for f in range(5):
		var idx := clampi(int(round(lerpf(2.0, float(sp.size() - 3), float(f) / 4.0))), 1, sp.size() - 2)
		var f_col := COLOR_FLOAT_OCHRE if (f % 2 == 1) else COLOR_FLOAT_TAN
		add_barrel_float(rope_sb, sp[idx], rt[idx], 0.135, 0.042, 6, f_col)

	return m


static func build_net_mound_a() -> MeshAssembly:
	var m := MeshAssembly.new("net_mound_a", "nets")
	m.burial_offset_y = -0.05
	var net_sb := m.surface(MAT_TORN_NET)
	var rope_sb := m.surface(MAT_ROPE_TIMBER)

	# 2.4 m x 1.8 m sculpted rumpled folded heap of tangled wet trawl net
	add_net_mound_layer(net_sb, 1.18, 0.88, 0.54, 6, 14, 0.02, -0.08, 0.14, 961)
	# Secondary draped overlapping fold on top crest
	add_net_mound_layer(net_sb, 0.72, 0.56, 0.24, 3, 10, 0.34, 0.16, 0.15, 977)

	# Embedded knotted rope coils weaving over the heap
	add_braided_rope(rope_sb, [
		Vector3(-0.96, 0.04, 0.34),
		Vector3(-0.44, 0.44, 0.48),
		Vector3(0.32, 0.56, 0.16),
		Vector3(0.86, 0.26, -0.24),
		Vector3(0.52, 0.12, -0.68),
		Vector3(-0.28, 0.34, -0.52),
	], 15, 5, 0.028, 983)
	add_braided_rope(rope_sb, [
		Vector3(-0.62, 0.16, -0.44),
		Vector3(-0.12, 0.54, -0.14),
		Vector3(0.46, 0.42, 0.44),
		Vector3(1.06, 0.02, 0.52),
	], 9, 5, 0.024, 991)

	# 6 wooden cork floats poking out of the folds
	var float_poses := [
		[Vector3(-0.68, 0.28, 0.42), Vector3(0.7, 0.4, 0.5), COLOR_FLOAT_TAN],
		[Vector3(0.14, 0.56, 0.22), Vector3(0.9, -0.2, 0.4), COLOR_FLOAT_OCHRE],
		[Vector3(0.74, 0.24, -0.18), Vector3(-0.4, 0.5, 0.7), COLOR_FLOAT_TAN],
		[Vector3(-0.26, 0.44, -0.38), Vector3(0.6, 0.2, -0.7), COLOR_FLOAT_OCHRE],
		[Vector3(0.42, 0.32, 0.48), Vector3(0.8, -0.3, 0.5), COLOR_FLOAT_TAN],
		[Vector3(-0.84, 0.12, -0.22), Vector3(0.3, 0.4, -0.8), COLOR_FLOAT_TAN],
	]
	for fp in float_poses:
		add_barrel_float(rope_sb, fp[0], fp[1], 0.14, 0.044, 5, fp[2])

	return m


static func build_net_mound_b() -> MeshAssembly:
	var m := MeshAssembly.new("net_mound_b", "nets")
	m.burial_offset_y = -0.04
	var net_sb := m.surface(MAT_TORN_NET)
	var rope_sb := m.surface(MAT_ROPE_TIMBER)

	# 1.8 m x 1.4 m tighter coiled bundle of abandoned net + heavy hawser loop + floats
	add_net_mound_layer(net_sb, 0.88, 0.68, 0.48, 6, 14, 0.02, -0.07, 0.12, 1009)
	add_net_mound_layer(net_sb, 0.52, 0.42, 0.18, 3, 10, 0.34, 0.18, 0.12, 1019)

	# Heavy hawser loop cinching around the bundle & spilling smoothly onto the beach
	var hawser: Array = []
	for k in range(15):
		var a := float(k) / 14.0 * TAU
		var rad_x := 0.78 - float(k) * 0.008
		var rad_z := 0.58 - float(k) * 0.005
		var hy := 0.14 + 0.18 * sin(a * 1.5 + 0.6)
		hawser.append(Vector3(cos(a) * rad_x, maxf(hy, 0.03), sin(a) * rad_z))
	hawser.append(Vector3(0.84, 0.04, 0.34))
	hawser.append(Vector3(1.04, 0.00, 0.60))
	hawser.append(Vector3(1.16, -0.02, 0.82))
	add_braided_rope(rope_sb, hawser, 20, 6, 0.034, 1031)

	var float_poses := [
		[Vector3(-0.46, 0.34, 0.24), Vector3(0.8, 0.3, 0.4), COLOR_FLOAT_OCHRE],
		[Vector3(0.28, 0.46, -0.14), Vector3(0.5, -0.3, 0.8), COLOR_FLOAT_TAN],
		[Vector3(0.54, 0.18, 0.34), Vector3(-0.7, 0.4, 0.5), COLOR_FLOAT_TAN],
		[Vector3(-0.18, 0.36, -0.36), Vector3(0.9, 0.2, -0.3), COLOR_FLOAT_OCHRE],
	]
	for fp in float_poses:
		add_barrel_float(rope_sb, fp[0], fp[1], 0.135, 0.043, 6, fp[2])

	return m


static func build_net_ground_snag() -> MeshAssembly:
	var m := MeshAssembly.new("net_ground_snag", "nets")
	m.burial_offset_y = -0.02
	var net_sb := m.surface(MAT_TORN_NET)
	var rope_sb := m.surface(MAT_ROPE_TIMBER)

	# 3.8 m x 2.2 m wide irregular low-lying torn net flatly snagged across sand ripples
	var cols := 18
	var rows := 11
	var grid: Array = []

	for r in range(rows + 1):
		var v := float(r) / float(rows)
		var row_idx: Array[int] = []
		for c in range(cols + 1):
			var u := float(c) / float(cols)
			var nx := (u - 0.5) * 2.0
			var nz := (v - 0.5) * 2.0
			var n_edge := NoiseUtil.fbm3(Vector3(nx * 2.1, nz * 2.1, 0.5), 1051, 2)
			var px := nx * 1.88 + n_edge * 0.22
			var pz := nz * 1.08 + NoiseUtil.fbm3(Vector3(nx * 2.4, nz * 2.4, 3.7), 1061, 2) * 0.18
			var dist := sqrt(nx * nx + nz * nz)
			var ripple := 0.07 + 0.10 * sin(px * 2.4 + pz * 1.7) + 0.08 * cos(px * 4.3 - pz * 3.1)
			var snag_bump := 0.12 * exp(-((px + 0.6) * (px + 0.6) + (pz - 0.18) * (pz - 0.18)) * 3.2)
			var py := maxf(ripple + snag_bump, 0.015) * clampf(1.25 - dist * 0.55, 0.15, 1.0)
			if dist > 0.92:
				py = -0.045

			var wind_w := clampf((py - 0.03) * 0.72, 0.0, 0.20) if dist <= 0.92 else 0.0
			var ao := clampf(0.50 + py * 1.65 + n_edge * 0.10, 0.40, 0.96)
			var col := Color(ao, ao * 0.99, ao * 0.95, 1.0)
			var uv := Vector2((px + 1.9) / NET_UV_TILE_METERS, (pz + 1.1) / NET_UV_TILE_METERS)
			row_idx.append(net_sb.add_vertex(Vector3(px, py, pz), uv, col, Vector2(wind_w, u)))
		grid.append(row_idx)

	# Omit ragged outer border quads & 2 interior torn holes
	for r in range(rows):
		for c in range(cols):
			var u := (float(c) + 0.5) / float(cols)
			var v := (float(r) + 0.5) / float(rows)
			var nx := (u - 0.5) * 2.0
			var nz := (v - 0.5) * 2.0
			var mask_n := NoiseUtil.fbm3(Vector3(nx * 2.6, nz * 2.6, 1.9), 1071, 2)
			if sqrt(nx * nx + nz * nz) + mask_n * 0.28 > 1.06:
				continue
			# Two torn interior holes
			var h1 := Vector2(nx - 0.22, nz + 0.14).length()
			var h2 := Vector2(nx + 0.36, nz - 0.18).length()
			if h1 < 0.20 or h2 < 0.17:
				continue
			var p00: int = grid[r][c]
			var p10: int = grid[r][c + 1]
			var p01: int = grid[r + 1][c]
			var p11: int = grid[r + 1][c + 1]
			net_sb.add_tri(p00, p10, p01)
			net_sb.add_tri(p10, p11, p01)

	# Trailing snagged rope border & 4 scattered cork floats
	var rope_info := add_braided_rope(rope_sb, [
		Vector3(-1.82, 0.01, -0.42),
		Vector3(-0.92, 0.16, -0.78),
		Vector3(0.18, 0.09, -0.84),
		Vector3(1.16, 0.12, -0.62),
		Vector3(1.94, 0.02, -0.18),
	], 16, 5, 0.022, 1087)
	add_braided_rope(rope_sb, [
		Vector3(-1.46, 0.06, 0.64),
		Vector3(-0.44, 0.14, 0.88),
		Vector3(0.68, 0.04, 0.92),
	], 9, 5, 0.020, 1097)

	var sp: PackedVector3Array = rope_info["spine"]
	var rt: PackedVector3Array = rope_info["T"]
	for f in range(4):
		var idx := clampi(int(round(lerpf(2.0, float(sp.size() - 3), float(f) / 3.0))), 1, sp.size() - 2)
		var f_col := COLOR_FLOAT_OCHRE if (f % 2 == 0) else COLOR_FLOAT_TAN
		add_barrel_float(rope_sb, sp[idx] + Vector3(0.0, 0.015, 0.0), rt[idx], 0.135, 0.042, 6, f_col)

	return m


static func build_net_flag_shred() -> MeshAssembly:
	var m := MeshAssembly.new("net_flag_shred", "nets")
	m.burial_offset_y = 0.0
	var net_sb := m.surface(MAT_TORN_NET)
	var rope_sb := m.surface(MAT_ROPE_TIMBER)

	# 1.6 m tattered banner/shred anchored at X=0, streaming outward with wind weight 0.0 -> 1.0
	var cols := 15
	var rows := 7
	var grid: Array = []

	for r in range(rows + 1):
		var v := float(r) / float(rows)
		var row_idx: Array[int] = []
		for c in range(cols + 1):
			var u := float(c) / float(cols)
			var px := u * 1.62
			# Banner tapers diagonally & waves gently in wind
			var top_y := -0.06 * u - 0.08 * u * u
			var band_h := lerpf(0.62, 0.24, pow(u, 0.85))
			var jag := 0.12 * sin(u * 19.0 + 0.5) * v
			var py := top_y - v * band_h + jag
			var pz := sin(u * 6.8 + v * 1.6) * 0.14 * pow(u, 0.75) + cos(u * 13.0) * 0.04 * u
			# High wind billow weight 0.0 at X=0 -> 1.0 at trailing tattered tip
			var wind_w := clampf(pow(u, 0.82) * (0.82 + 0.24 * v), 0.0, 1.0)
			if c == 0:
				wind_w = 0.0
			var ao := clampf(0.66 + 0.30 * (1.0 - v * 0.4) + 0.06 * sin(u * 9.0), 0.48, 1.0)
			var col := Color(ao, ao * 0.99, ao * 0.95, 1.0)
			var uv := Vector2(px / NET_UV_TILE_METERS, (v * 0.62) / NET_UV_TILE_METERS)
			row_idx.append(net_sb.add_vertex(Vector3(px, py, pz), uv, col, Vector2(wind_w, v)))
		grid.append(row_idx)

	# Tattered trailing slits on far 35% of banner
	for r in range(rows):
		for c in range(cols):
			var u := float(c) / float(cols)
			if u > 0.66 and (r == 2 or r == 5) and (c % 2 == 1):
				continue
			if u > 0.80 and (r == 0 or r == 6):
				continue
			var p00: int = grid[r][c]
			var p10: int = grid[r][c + 1]
			var p01: int = grid[r + 1][c]
			var p11: int = grid[r + 1][c + 1]
			net_sb.add_tri(p00, p10, p01)
			net_sb.add_tri(p10, p11, p01)

	# Lash rope collar at X=0 + short upper bolt-rope edge + 2 small cork floats
	add_braided_rope(rope_sb, [
		Vector3(-0.02, 0.08, 0.04),
		Vector3(0.02, -0.02, -0.05),
		Vector3(0.00, -0.22, 0.05),
		Vector3(0.02, -0.44, -0.04),
		Vector3(0.00, -0.60, 0.02),
	], 10, 5, 0.020, 1117)
	add_braided_rope(rope_sb, [
		Vector3(0.0, 0.0, 0.0),
		Vector3(0.36, -0.04, 0.03),
		Vector3(0.76, -0.08, 0.05),
	], 8, 5, 0.017, 1129)
	add_barrel_float(rope_sb, Vector3(0.22, -0.02, 0.02), Vector3(1.0, -0.1, 0.1), 0.115, 0.036, 6, COLOR_FLOAT_OCHRE)
	add_barrel_float(rope_sb, Vector3(0.56, -0.06, 0.04), Vector3(1.0, -0.1, 0.05), 0.115, 0.036, 6, COLOR_FLOAT_TAN)

	return m


static func build_rope_coil_anchor() -> MeshAssembly:
	var m := MeshAssembly.new("rope_coil_anchor", "nets")
	m.burial_offset_y = -0.03
	var rope_sb := m.surface(MAT_ROPE_TIMBER)

	# 1.5 m diameter layered spiral / figure-eight coiled thick hemp hawser + smooth frayed trailing tail
	var pts: Array = []
	var steps := 44
	for k in range(steps):
		var t := float(k) / float(steps - 1)
		var turns := t * 2.88 * TAU
		var rad := lerpf(0.68, 0.26, t) + 0.05 * sin(turns * 2.0)
		var layer_y := 0.02 + 0.16 * pow(t, 1.35) + 0.03 * maxf(sin(turns * 1.5), 0.0)
		if k < 10:
			layer_y -= 0.045 * (1.0 - float(k) / 10.0)
		pts.append(Vector3(cos(turns) * rad, layer_y, sin(turns) * rad * 0.88))

	# Trailing tail continuing tangentially out across sand (no hairpin bend)
	pts.append(Vector3(0.46, 0.12, 0.06))
	pts.append(Vector3(0.76, 0.04, 0.34))
	pts.append(Vector3(1.04, 0.01, 0.44))
	pts.append(Vector3(1.26, -0.01, 0.56))

	add_braided_rope(rope_sb, pts, 50, 6, 0.044, 1151, COLOR_HEMP_ROPE, true)

	# 3 frayed untwisted strand tips fanning out from tail end
	var tail_end := Vector3(1.24, 0.00, 0.57)
	var fray_targets := [
		Vector3(1.48, 0.02, 0.50),
		Vector3(1.52, -0.01, 0.64),
		Vector3(1.44, 0.03, 0.74),
	]
	for f in range(3):
		var mid := tail_end.lerp(fray_targets[f], 0.55) + Vector3(0.0, 0.02, 0.0)
		add_braided_rope(rope_sb, [tail_end, mid, fray_targets[f]], 3, 4, 0.016, 1171 + f * 7, scale_rgb(COLOR_HEMP_ROPE, 1.04), false)

	return m


# ---------------------------------------------------------------------------
# C. Micro-Debris MultiMesh Pieces (6 pieces, surface "debris", 24–72 tris LOD0)
# ---------------------------------------------------------------------------

static func _add_lowpoly_limb(sb: SurfaceBuilder, pts: Array, radii: Array, sides: int, cols: Array) -> void:
	var n := pts.size()
	var frames := compute_transport_frames(PackedVector3Array(pts))
	var ns: PackedVector3Array = frames["N"]
	var bs: PackedVector3Array = frames["B"]
	var ts: PackedVector3Array = frames["T"]
	var rings: Array = []

	for i in range(n):
		var row: Array[int] = []
		var r: float = radii[i]
		var c_base: Color = cols[i]
		for j in range(sides):
			var a := float(j) / float(sides) * TAU
			var dir := ns[i] * cos(a) + bs[i] * sin(a)
			var p: Vector3 = pts[i] + dir * r
			var shade := clampf(dir.y * 0.22 + 0.86, 0.62, 1.04)
			var c := scale_rgb(c_base, shade)
			row.append(sb.add_vertex(p, Vector2(float(j) / float(sides), float(i) / float(maxi(n - 1, 1))), c))
		rings.append(row)

	for i in range(n - 1):
		var r0: Array = rings[i]
		var r1: Array = rings[i + 1]
		for j in range(sides):
			var jn := (j + 1) % sides
			sb.add_tri(r0[j], r1[j], r0[jn])
			sb.add_tri(r0[jn], r1[j], r1[jn])

	# Pointed pinched tips at both ends (4 tris each on 4-sided twig)
	var start_tip := sb.add_vertex(pts[0] - ts[0] * (radii[0] * 1.4), Vector2(0.5, 0.0), scale_rgb(cols[0], 0.82))
	var end_tip := sb.add_vertex(pts[n - 1] + ts[n - 1] * (radii[n - 1] * 1.6), Vector2(0.5, 1.0), scale_rgb(cols[n - 1], 0.90))
	for j in range(sides):
		var jn := (j + 1) % sides
		sb.add_tri_oriented(start_tip, rings[0][j], rings[0][jn], -ts[0])
		sb.add_tri_oriented(end_tip, rings[n - 1][j], rings[n - 1][jn], ts[n - 1])


static func build_micro_twig_a() -> MeshAssembly:
	var m := MeshAssembly.new("micro_twig_a", "micro")
	m.burial_offset_y = -0.01
	var sb := m.surface(MAT_DEBRIS)

	var c_light := Color(0.75, 0.73, 0.69, 1.0)
	var c_mid := Color(0.64, 0.62, 0.58, 1.0)
	var c_crotch := Color(0.46, 0.44, 0.41, 1.0)

	# Main bleached twig (3 rings x 4 sides = 16 + 8 tip tris = 24 tris)
	_add_lowpoly_limb(sb, [
		Vector3(-0.26, -0.008, -0.03),
		Vector3(-0.02, 0.024, 0.01),
		Vector3(0.24, 0.014, 0.06),
	], [0.019, 0.016, 0.009], 4, [c_mid, c_light, c_light])

	# Forked offshoot (2 rings x 4 sides = 8 + 4 end tip tris = 12 tris; total ~36 tris)
	var f_pts := [Vector3(-0.03, 0.020, 0.01), Vector3(0.14, 0.038, -0.11)]
	var f_rad := [0.013, 0.007]
	var f_frames := compute_transport_frames(PackedVector3Array(f_pts))
	var fn: PackedVector3Array = f_frames["N"]
	var fb: PackedVector3Array = f_frames["B"]
	var ft: PackedVector3Array = f_frames["T"]
	var r0: Array[int] = []
	var r1: Array[int] = []
	for j in range(4):
		var a := float(j) / 4.0 * TAU
		var d0 := fn[0] * cos(a) + fb[0] * sin(a)
		var d1 := fn[1] * cos(a) + fb[1] * sin(a)
		r0.append(sb.add_vertex(f_pts[0] + d0 * f_rad[0], Vector2(float(j) * 0.25, 0.0), c_crotch))
		r1.append(sb.add_vertex(f_pts[1] + d1 * f_rad[1], Vector2(float(j) * 0.25, 1.0), c_light))
	var f_tip := sb.add_vertex(f_pts[1] + ft[1] * 0.026, Vector2(0.5, 1.0), c_light)
	for j in range(4):
		var jn := (j + 1) % 4
		sb.add_tri(r0[j], r1[j], r0[jn])
		sb.add_tri(r0[jn], r1[j], r1[jn])
		sb.add_tri_oriented(f_tip, r1[j], r1[jn], ft[1])

	return m


static func build_micro_twig_b() -> MeshAssembly:
	var m := MeshAssembly.new("micro_twig_b", "micro")
	m.burial_offset_y = -0.01
	var sb := m.surface(MAT_DEBRIS)

	# Broken splintered driftwood slat (24 tris exact!)
	var c_top := Color(0.66, 0.61, 0.54, 1.0)
	var c_split := Color(0.75, 0.70, 0.61, 1.0)
	var c_bot := Color(0.42, 0.39, 0.35, 1.0)
	var xs := [-0.20, 0.02, 0.20]
	var ys := [-0.008, 0.012, -0.004]
	var ws := [0.042, 0.048, 0.034]
	var ts := [0.013, 0.015, 0.011]
	var rows: Array = []

	for i in range(3):
		var x: float = xs[i]
		var y: float = ys[i]
		var w: float = ws[i]
		var t: float = ts[i]
		var u := float(i) * 0.5
		rows.append([
			sb.add_vertex(Vector3(x, y - t, -w * 0.8), Vector2(0.0, u), c_bot),
			sb.add_vertex(Vector3(x, y - t, w * 0.8), Vector2(0.25, u), c_bot),
			sb.add_vertex(Vector3(x, y + t, w), Vector2(0.5, u), c_top),
			sb.add_vertex(Vector3(x, y + t, -w), Vector2(0.75, u), c_split),
		])

	for i in range(2):
		for j in range(4):
			var jn := (j + 1) % 4
			sb.add_tri(rows[i][j], rows[i][jn], rows[i + 1][j])
			sb.add_tri(rows[i][jn], rows[i + 1][jn], rows[i + 1][j])

	var tip_l := sb.add_vertex(Vector3(-0.27, -0.006, 0.01), Vector2(0.5, 0.0), scale_rgb(c_split, 0.85))
	var tip_r := sb.add_vertex(Vector3(0.28, 0.002, -0.012), Vector2(0.5, 1.0), scale_rgb(c_split, 0.90))
	var cap_l: Array[int] = []
	var cap_r: Array[int] = []
	for j in range(4):
		cap_l.append(sb.add_vertex(sb.verts[rows[0][j]], sb.uvs[rows[0][j]], sb.colors[rows[0][j]]))
		cap_r.append(sb.add_vertex(sb.verts[rows[2][j]], sb.uvs[rows[2][j]], sb.colors[rows[2][j]]))
	for j in range(4):
		var jn := (j + 1) % 4
		sb.add_tri_oriented(tip_l, cap_l[j], cap_l[jn], Vector3.LEFT)
		sb.add_tri_oriented(tip_r, cap_r[j], cap_r[jn], Vector3.RIGHT)

	return m


static func _add_cupped_shell(sb: SurfaceBuilder, center: Vector3, yaw_deg: float, tilt_deg: float, len_x: float, wid_z: float, dome_h: float, col_rim: Color, col_crown: Color, col_bot: Color) -> void:
	# 14-triangle closed cupped coastal shell (6 rim points + 1 raised crown + 1 sunken underside)
	var b := Basis.from_euler(Vector3(deg_to_rad(tilt_deg), deg_to_rad(yaw_deg), 0.0))
	var outline := [
		Vector2(-0.55 * len_x, 0.0),
		Vector2(-0.18 * len_x, -0.48 * wid_z),
		Vector2(0.32 * len_x, -0.44 * wid_z),
		Vector2(0.56 * len_x, 0.0),
		Vector2(0.32 * len_x, 0.44 * wid_z),
		Vector2(-0.18 * len_x, 0.48 * wid_z),
	]
	var rim: Array[int] = []
	for k in range(6):
		var o: Vector2 = outline[k]
		var lp := Vector3(o.x, -0.004, o.y)
		rim.append(sb.add_vertex(center + b * lp, Vector2(0.5 + o.x * 4.0, 0.5 + o.y * 4.0), col_rim))
	var crown := sb.add_vertex(center + b * Vector3(-0.04 * len_x, dome_h, 0.0), Vector2(0.5, 0.5), col_crown)
	var under := sb.add_vertex(center + b * Vector3(0.0, dome_h * 0.25 - 0.012, 0.0), Vector2(0.5, 0.5), col_bot)
	var up_w := (b * Vector3.UP).normalized()
	for k in range(6):
		var kn := (k + 1) % 6
		sb.add_tri_oriented(crown, rim[k], rim[kn], up_w)
		sb.add_tri_oriented(under, rim[kn], rim[k], -up_w)


static func build_micro_shell_cluster() -> MeshAssembly:
	var m := MeshAssembly.new("micro_shell_cluster", "micro")
	m.burial_offset_y = -0.01
	var sb := m.surface(MAT_DEBRIS)

	# 2 mussels (slate-blue-grey) + 2 clams (pale cream/ash) = 4 x 12 = 48 tris (clean, ultra-readable!)
	var mussel_rim := Color(0.24, 0.30, 0.38, 1.0)
	var mussel_top := Color(0.39, 0.46, 0.55, 1.0)
	var mussel_bot := Color(0.18, 0.22, 0.28, 1.0)
	var clam_rim := Color(0.71, 0.67, 0.60, 1.0)
	var clam_top := Color(0.86, 0.83, 0.77, 1.0)
	var clam_bot := Color(0.56, 0.53, 0.47, 1.0)

	_add_cupped_shell(sb, Vector3(-0.06, 0.004, 0.05), 24.0, 12.0, 0.088, 0.046, 0.022, mussel_rim, mussel_top, mussel_bot)
	_add_cupped_shell(sb, Vector3(0.05, 0.002, -0.06), -118.0, 15.0, 0.078, 0.042, 0.020, mussel_rim, mussel_top, mussel_bot)
	_add_cupped_shell(sb, Vector3(0.07, 0.005, 0.05), 72.0, -8.0, 0.068, 0.064, 0.024, clam_rim, clam_top, clam_bot)
	_add_cupped_shell(sb, Vector3(-0.08, 0.003, -0.05), -44.0, 10.0, 0.060, 0.056, 0.020, clam_rim, clam_top, clam_bot)
	return m


static func build_micro_pebble_cluster() -> MeshAssembly:
	var m := MeshAssembly.new("micro_pebble_cluster", "micro")
	m.burial_offset_y = -0.01
	var sb := m.surface(MAT_DEBRIS)

	# 4 smooth flattened beach shingle pebbles (cool grey / warm ochre / ash / dark slate, 60 tris exact)
	var specs := [
		[Vector3(-0.08, 0.008, 0.05), 18.0, 0.072, 0.028, 0.054, Color(0.45, 0.48, 0.51, 1.0), 8, 1201],
		[Vector3(0.08, 0.006, 0.04), -42.0, 0.062, 0.024, 0.048, Color(0.64, 0.55, 0.43, 1.0), 8, 1213],
		[Vector3(-0.01, 0.007, -0.07), 74.0, 0.058, 0.025, 0.044, Color(0.60, 0.62, 0.63, 1.0), 8, 1229],
		[Vector3(0.11, 0.004, -0.06), -110.0, 0.044, 0.020, 0.036, Color(0.31, 0.34, 0.38, 1.0), 6, 1241],
	]
	for sp in specs:
		_add_flat_pebble(sb, sp[0], sp[1], sp[2], sp[3], sp[4], sp[5], sp[6], sp[7])
	return m


static func _add_flat_pebble(sb: SurfaceBuilder, center: Vector3, yaw_deg: float, rx: float, ry: float, rz: float, base_col: Color, sides: int, seed_val: int) -> void:
	var b := Basis.from_euler(Vector3(0.0, deg_to_rad(yaw_deg), 0.0))
	var top_col := scale_rgb(base_col, 1.12)
	var bot_col := scale_rgb(base_col, 0.56)
	var top_c := sb.add_vertex(center + b * Vector3(0.0, ry, 0.0), Vector2(0.5, 0.5), top_col)
	var bot_c := sb.add_vertex(center + b * Vector3(0.0, -ry * 0.65, 0.0), Vector2(0.5, 0.5), bot_col)
	var eq: Array[int] = []
	for j in range(sides):
		var a := float(j) / float(sides) * TAU
		var wob := 0.88 + 0.22 * NoiseUtil.hash1(j * 5 + 3, seed_val)
		var lp := Vector3(cos(a) * rx * wob, ry * 0.16, sin(a) * rz * wob)
		var shade := 0.88 + 0.08 * cos(a)
		eq.append(sb.add_vertex(center + b * lp, Vector2(0.5 + cos(a) * 0.4, 0.5 + sin(a) * 0.4), scale_rgb(base_col, shade)))
	for j in range(sides):
		var jn := (j + 1) % sides
		sb.add_tri_oriented(top_c, eq[j], eq[jn], Vector3.UP)
		sb.add_tri_oriented(bot_c, eq[jn], eq[j], Vector3.DOWN)


static func _add_kelp_frond(sb: SurfaceBuilder, pts: Array, half_w: float, col_a: Color, col_b: Color) -> void:
	# Closed 3-sided thin wavy ribbon blade with creased top ridge & underside (zero knife-edge normal clash).
	var n := pts.size()
	var frames := compute_transport_frames(PackedVector3Array(pts))
	var ts: PackedVector3Array = frames["T"]
	var top_rings: Array = []
	var bot_rings: Array = []

	for i in range(n):
		var t := float(i) / float(maxi(n - 1, 1))
		var w := half_w * (0.45 + 0.55 * sin(t * PI))
		var h := 0.014 * (0.5 + 0.5 * sin(t * PI))
		var side_v := Vector3.UP.cross(ts[i]).normalized()
		if side_v.length_squared() < 0.01:
			side_v = Vector3.RIGHT
		var up_v := ts[i].cross(side_v).normalized()
		var c := col_a.lerp(col_b, t)
		var p: Vector3 = pts[i]
		var pl := p - side_v * w
		var pc := p + up_v * h
		var pr := p + side_v * w
		top_rings.append([
			sb.add_vertex(pl, Vector2(0.0, t), scale_rgb(c, 0.88)),
			sb.add_vertex(pc, Vector2(0.5, t), scale_rgb(c, 1.08)),
			sb.add_vertex(pr, Vector2(1.0, t), scale_rgb(c, 0.88)),
		])
		bot_rings.append([
			sb.add_vertex(pl, Vector2(0.0, t), scale_rgb(c, 0.72)),
			sb.add_vertex(pr, Vector2(1.0, t), scale_rgb(c, 0.72)),
		])

	for i in range(n - 1):
		var t0: Array = top_rings[i]
		var t1: Array = top_rings[i + 1]
		var b0: Array = bot_rings[i]
		var b1: Array = bot_rings[i + 1]
		sb.add_quad_oriented(t0[0], t1[0], t1[1], t0[1], Vector3.UP)
		sb.add_quad_oriented(t0[1], t1[1], t1[2], t0[2], Vector3.UP)
		sb.add_quad_oriented(b0[0], b0[1], b1[1], b1[0], Vector3.DOWN)


static func build_micro_kelp_wrack() -> MeshAssembly:
	var m := MeshAssembly.new("micro_kelp_wrack", "micro")
	m.burial_offset_y = -0.01
	var sb := m.surface(MAT_DEBRIS)

	# 3 tangled curved beach-cast kelp fronds: 2 segments each x 6 tris = 12 tris + 3rd frond of 3 segments = 18 -> 42 tris!
	var dark_olive := Color(0.180, 0.208, 0.141, 1.0)    # #2E3524
	var mid_wrack := Color(0.263, 0.275, 0.165, 1.0)     # #43462A
	var dry_tip := Color(0.325, 0.314, 0.184, 1.0)

	_add_kelp_frond(sb, [
		Vector3(-0.21, -0.005, -0.05),
		Vector3(-0.06, 0.044, 0.04),
		Vector3(0.09, 0.022, -0.06),
		Vector3(0.22, 0.002, 0.03),
	], 0.036, dark_olive, mid_wrack)
	_add_kelp_frond(sb, [
		Vector3(-0.14, 0.002, 0.12),
		Vector3(0.02, 0.056, 0.01),
		Vector3(0.16, 0.014, -0.10),
	], 0.032, dark_olive, dry_tip)
	_add_kelp_frond(sb, [
		Vector3(-0.08, 0.004, -0.14),
		Vector3(0.04, 0.038, 0.04),
		Vector3(0.14, 0.006, 0.14),
	], 0.030, mid_wrack, dark_olive)

	return m


static func build_micro_net_float() -> MeshAssembly:
	var m := MeshAssembly.new("micro_net_float", "micro")
	m.burial_offset_y = -0.01
	var sb := m.surface(MAT_DEBRIS)

	# Single weathered wooden/cork barrel net float with faded iron-red center stripe (~48–60 tris)
	# 6-sided x 4 bands (tan -> red stripe -> tan) + 2 recessed bore end caps: 6x3x2 = 36? With stripe:
	# Using 4 stations for crisp stripe band (left rim, left stripe, right stripe, right rim) -> 3x6x2 + 12 caps = 48 tris exact!
	var center := Vector3(0.0, 0.034, 0.0)
	var axis := Vector3(0.94, 0.12, 0.32).normalized()
	var ref := Vector3.UP
	var n_dir := ref.cross(axis).normalized()
	var b_dir := axis.cross(n_dir).normalized()
	if n_dir.cross(b_dir).dot(axis) < 0.0:
		b_dir = -b_dir

	var sides := 6
	var length := 0.165
	var radius := 0.046
	var stations := [
		[-0.50, 0.72, scale_rgb(COLOR_FLOAT_TAN, 0.88)],
		[-0.17, 1.00, COLOR_FLOAT_OCHRE],
		[0.17, 1.00, COLOR_FLOAT_OCHRE],
		[0.50, 0.72, scale_rgb(COLOR_FLOAT_TAN, 0.88)],
	]
	var rows: Array = []
	for st in stations:
		var axial: float = float(st[0]) * length
		var r_cur: float = float(st[1]) * radius
		var st_col: Color = st[2]
		var row: Array[int] = []
		var v_coord := (float(st[0]) + 0.5)
		for j in range(sides + 1):
			var frac := float(j) / float(sides)
			var ang := frac * TAU
			var dir := n_dir * cos(ang) + b_dir * sin(ang)
			var pos := center + axis * axial + dir * r_cur
			var shade := clampf(dir.y * 0.20 + 0.86, 0.62, 1.04)
			var c := Color(clampf(st_col.r * shade, 0.0, 1.0), clampf(st_col.g * shade, 0.0, 1.0), clampf(st_col.b * shade, 0.0, 1.0), 1.0)
			row.append(sb.add_vertex(pos, Vector2(frac, v_coord), c))
		sb.mark_seam_weld(row[0], row[sides])
		rows.append(row)

	for s_i in range(rows.size() - 1):
		var r0: Array = rows[s_i]
		var r1: Array = rows[s_i + 1]
		for j in range(sides):
			sb.add_tri(r0[j], r1[j], r0[j + 1])
			sb.add_tri(r0[j + 1], r1[j], r1[j + 1])

	var bore_col := Color(0.32, 0.28, 0.23, 1.0)
	var rim_col := scale_rgb(COLOR_FLOAT_TAN, 0.78)
	var bore_l := sb.add_vertex(center - axis * (length * 0.45), Vector2(0.5, 0.0), bore_col)
	var bore_r := sb.add_vertex(center + axis * (length * 0.45), Vector2(0.5, 1.0), bore_col)
	var cap_l: Array[int] = []
	var cap_r: Array[int] = []
	for j in range(sides):
		cap_l.append(sb.add_vertex(sb.verts[rows[0][j]], Vector2(float(j) / float(sides), 0.0), rim_col))
		cap_r.append(sb.add_vertex(sb.verts[rows[3][j]], Vector2(float(j) / float(sides), 1.0), rim_col))
	for j in range(sides):
		var jn := (j + 1) % sides
		sb.add_tri_oriented(bore_l, cap_l[j], cap_l[jn], -axis)
		sb.add_tri_oriented(bore_r, cap_r[j], cap_r[jn], axis)

	return m


# ---------------------------------------------------------------------------
# Material Loading, ImporterMesh Packing, Validation, and Manifest Output
# ---------------------------------------------------------------------------

func _material_deps_ready(res_path: String) -> bool:
	if not FileAccess.file_exists(res_path):
		return false
	var text := FileAccess.get_file_as_string(res_path)
	var rx := RegEx.new()
	rx.compile('path="(res://[^"]+)"')
	var import_rx := RegEx.new()
	import_rx.compile('path(?:\\.[a-z0-9_]+)?="(res://\\.godot/imported/[^"]+)"')
	for m in rx.search_all(text):
		var dep := m.get_string(1)
		if not FileAccess.file_exists(dep):
			return false
		if dep.ends_with(".png") or dep.ends_with(".jpg") or dep.ends_with(".webp"):
			var imp_path := dep + ".import"
			if not FileAccess.file_exists(imp_path):
				return false
			var imp_text := FileAccess.get_file_as_string(imp_path)
			var imp_m := import_rx.search(imp_text)
			if imp_m == null or not FileAccess.file_exists(imp_m.get_string(1)):
				return false
	return true


func _load_or_make_materials() -> Dictionary:
	var result := {}
	var fallbacks := {
		MAT_DRIFTWOOD: [Color(0.68, 0.65, 0.59, 1.0), 0.90, BaseMaterial3D.CULL_BACK],
		MAT_TORN_NET: [Color(0.45, 0.49, 0.43, 1.0), 0.92, BaseMaterial3D.CULL_DISABLED],
		MAT_ROPE_TIMBER: [Color(0.58, 0.51, 0.41, 1.0), 0.88, BaseMaterial3D.CULL_BACK],
		MAT_DEBRIS: [Color(1.0, 1.0, 1.0, 1.0), 0.85, BaseMaterial3D.CULL_BACK],
	}
	for mat_key: String in MATERIAL_PATHS:
		var res_path: String = MATERIAL_PATHS[mat_key]
		var loaded: Material = null
		if _material_deps_ready(res_path):
			loaded = load(res_path) as Material
		if loaded != null:
			print("  [MAT] %-12s -> %s" % [mat_key, res_path])
			result[mat_key] = loaded
			continue
		var spec: Array = fallbacks[mat_key]
		var std := StandardMaterial3D.new()
		std.resource_name = mat_key
		std.albedo_color = spec[0]
		std.roughness = float(spec[1])
		std.metallic = 0.0
		std.cull_mode = int(spec[2])
		std.vertex_color_use_as_albedo = true
		print("  [MAT] %-12s -> fallback StandardMaterial3D (missing deps for %s)" % [mat_key, res_path])
		result[mat_key] = std
	return result


var _validation_errors: Array[String] = []


func _fail_check(cond: bool, message: String) -> void:
	if not cond:
		push_error("VALIDATION FAILED: " + message)
		_validation_errors.append(message)


func _validate_surface_arrays(mesh_id: String, mat_key: String, arrays: Array) -> Dictionary:
	var verts: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var normals: PackedVector3Array = arrays[Mesh.ARRAY_NORMAL]
	var tangents: PackedFloat32Array = arrays[Mesh.ARRAY_TANGENT]
	var uvs: PackedVector2Array = arrays[Mesh.ARRAY_TEX_UV]
	var uv2s: PackedVector2Array = arrays[Mesh.ARRAY_TEX_UV2]
	var colors: PackedColorArray = arrays[Mesh.ARRAY_COLOR]
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]

	_fail_check(verts.size() >= 3, "%s/%s has fewer than 3 vertices" % [mesh_id, mat_key])
	_fail_check(indices.size() >= 3 and indices.size() % 3 == 0, "%s/%s invalid index count" % [mesh_id, mat_key])
	_fail_check(normals.size() == verts.size(), "%s/%s normal mismatch" % [mesh_id, mat_key])
	_fail_check(tangents.size() == verts.size() * 4, "%s/%s tangent mismatch" % [mesh_id, mat_key])
	_fail_check(uvs.size() == verts.size(), "%s/%s uv mismatch" % [mesh_id, mat_key])
	_fail_check(uv2s.size() == verts.size(), "%s/%s uv2 mismatch" % [mesh_id, mat_key])
	_fail_check(colors.size() == verts.size(), "%s/%s color mismatch" % [mesh_id, mat_key])

	var min_w := 999.0
	var max_w := -999.0
	for i in range(verts.size()):
		_fail_check(verts[i].is_finite(), "%s/%s non-finite vertex" % [mesh_id, mat_key])
		_fail_check(normals[i].is_finite() and absf(normals[i].length() - 1.0) < 0.02, "%s/%s non-unit normal" % [mesh_id, mat_key])
		_fail_check(uvs[i].is_finite() and uv2s[i].is_finite(), "%s/%s non-finite UV" % [mesh_id, mat_key])
		_fail_check(colors[i].a >= 0.99, "%s/%s unexpected vertex alpha %f" % [mesh_id, mat_key, colors[i].a])
		min_w = minf(min_w, uv2s[i].x)
		max_w = maxf(max_w, uv2s[i].x)

	var agreed := 0
	var signed_vol := 0.0
	var tri_count := indices.size() / 3
	for t in range(tri_count):
		var i0 := indices[t * 3]
		var i1 := indices[t * 3 + 1]
		var i2 := indices[t * 3 + 2]
		var v0 := verts[i0]
		var v1 := verts[i1]
		var v2 := verts[i2]
		var fn := (v2 - v0).cross(v1 - v0)
		_fail_check(fn.length_squared() >= 1e-12, "%s/%s degenerate triangle %d" % [mesh_id, mat_key, t])
		signed_vol += v0.dot(v2.cross(v1)) / 6.0
		var avg_n := (normals[i0] + normals[i1] + normals[i2])
		if fn.dot(avg_n) > 0.0:
			agreed += 1

	_fail_check(agreed == tri_count, "%s/%s winding mismatch: %d/%d triangles aligned with vertex normals" % [mesh_id, mat_key, agreed, tri_count])
	if mat_key != MAT_TORN_NET:
		_fail_check(signed_vol > 0.0, "%s/%s inverted solid volume: %.6f" % [mesh_id, mat_key, signed_vol])
	if mat_key == MAT_TORN_NET:
		_fail_check(min_w >= -0.001 and max_w <= 1.001, "%s torn_net UV2.x out of [0,1]: %f..%f" % [mesh_id, min_w, max_w])
	return {"tris": tri_count, "uv2_min": min_w, "uv2_max": max_w, "vol": signed_vol}


func _check_triangle_budget(assembly: MeshAssembly, tri_count: int) -> void:
	var lo := 0
	var hi := 999999
	match assembly.category:
		"driftwood":
			lo = 300
			hi = 1400
		"nets":
			lo = 200
			hi = 900
		"micro":
			lo = 24
			hi = 72
	_fail_check(tri_count >= lo and tri_count <= hi, "%s (%s) tri count %d outside target [%d, %d]" % [assembly.id, assembly.category, tri_count, lo, hi])


func _pack_assembly(assembly: MeshAssembly, materials: Dictionary) -> Dictionary:
	var importer := ImporterMesh.new()
	var total_tris := 0
	var surface_names: Array = []
	var net_wind_range := ""

	for mat_key: String in assembly.surface_order:
		var sb: SurfaceBuilder = assembly.surfaces[mat_key]
		if sb.is_empty():
			continue
		var arrays := sb.build_arrays()
		var stats := _validate_surface_arrays(assembly.id, mat_key, arrays)
		total_tris += int(stats["tris"])
		if mat_key == MAT_TORN_NET:
			net_wind_range = " wind=[%.2f..%.2f]" % [float(stats["uv2_min"]), float(stats["uv2_max"])]
		surface_names.append(mat_key)
		importer.add_surface(Mesh.PRIMITIVE_TRIANGLES, arrays, [], {}, materials[mat_key], mat_key)

	importer.generate_lods(LOD_NORMAL_MERGE_DEGREES, 0.0, [])
	var max_lods := 0
	for s in range(importer.get_surface_count()):
		max_lods = maxi(max_lods, importer.get_surface_lod_count(s))

	var mesh := importer.get_mesh()
	assert(mesh != null, "Failed to build ArrayMesh for " + assembly.id)
	mesh.resource_name = assembly.id

	var verified_tris := 0
	for s in range(mesh.get_surface_count()):
		var s_name := mesh.surface_get_name(s)
		assert(s_name == surface_names[s], "Surface name mismatch on %s: got %s expected %s" % [assembly.id, s_name, surface_names[s]])
		var s_arrays := mesh.surface_get_arrays(s)
		var s_idx: PackedInt32Array = s_arrays[Mesh.ARRAY_INDEX]
		verified_tris += s_idx.size() / 3
	_check_triangle_budget(assembly, verified_tris)

	var out_dir := BASE_MESH_DIR + assembly.category + "/"
	var res_path := out_dir + assembly.id + ".res"
	var save_err := ResourceSaver.save(mesh, res_path, ResourceSaver.FLAG_COMPRESS)
	assert(save_err == OK, "Failed to save %s (error %d)" % [res_path, save_err])

	var aabb := mesh.get_aabb()
	var entry := {
		"id": assembly.id,
		"category": assembly.category,
		"path": res_path,
		"surfaces": surface_names,
		"aabb": {
			"min": [snappedf(aabb.position.x, 0.0001), snappedf(aabb.position.y, 0.0001), snappedf(aabb.position.z, 0.0001)],
			"max": [snappedf(aabb.end.x, 0.0001), snappedf(aabb.end.y, 0.0001), snappedf(aabb.end.z, 0.0001)],
		},
		"triangles_lod0": verified_tris,
		"lod_count": max_lods,
		"burial_offset_y": assembly.burial_offset_y,
		"collision": assembly.collision,
		"wave_barrier": assembly.wave_barrier,
		"perches": assembly.perches,
	}
	print("  [OK] %-24s tris=%-4d lods=%d size=(%.2f, %.2f, %.2f) minY=%.2f%s" % [
		assembly.id, verified_tris, max_lods, aabb.size.x, aabb.size.y, aabb.size.z, aabb.position.y, net_wind_range
	])
	return entry


func _ensure_output_dirs() -> void:
	for dir_path in [DRIFTWOOD_DIR, NETS_DIR, MICRO_DIR]:
		var abs_dir := ProjectSettings.globalize_path(dir_path)
		var err := DirAccess.make_dir_recursive_absolute(abs_dir)
		assert(err == OK, "Cannot create directory: " + abs_dir)


func _all_assemblies() -> Array:
	return [
		# A. Driftwood (10)
		build_drift_rootball_a(),
		build_drift_rootball_b(),
		build_drift_trunk_bent_a(),
		build_drift_trunk_bent_b(),
		build_drift_fork_branch_a(),
		build_drift_fork_branch_b(),
		build_drift_plank_pile_a(),
		build_drift_plank_pile_b(),
		build_drift_boat_ribs(),
		build_drift_piling_cluster(),
		# B. Nets & Rope (8)
		build_net_drape_arch(),
		build_net_drape_wide(),
		build_net_drape_sloped(),
		build_net_mound_a(),
		build_net_mound_b(),
		build_net_ground_snag(),
		build_net_flag_shred(),
		build_rope_coil_anchor(),
		# C. Micro-Debris (6)
		build_micro_twig_a(),
		build_micro_twig_b(),
		build_micro_shell_cluster(),
		build_micro_pebble_cluster(),
		build_micro_kelp_wrack(),
		build_micro_net_float(),
	]


func _initialize() -> void:
	print("Baking crescent shoal driftwood, torn nets, and micro-debris kit...")
	_ensure_output_dirs()
	var materials := _load_or_make_materials()
	var assemblies := _all_assemblies()
	var manifest_entries: Array = []

	for item in assemblies:
		var assembly: MeshAssembly = item
		manifest_entries.append(_pack_assembly(assembly, materials))

	if not _validation_errors.is_empty():
		printerr("Bake aborted with %d validation error(s)." % _validation_errors.size())
		quit(1)
		return

	var manifest := {
		"version": 1,
		"generator": SCRIPT_PATH,
		"materials": MATERIAL_PATHS,
		"meshes": manifest_entries,
	}
	var json_text := JSON.stringify(manifest, "  ") + "\n"
	var abs_manifest := ProjectSettings.globalize_path(MANIFEST_PATH)
	var fh := FileAccess.open(abs_manifest, FileAccess.WRITE)
	assert(fh != null, "Cannot open manifest for writing: " + abs_manifest)
	fh.store_string(json_text)
	fh.close()
	print("Wrote %d meshes + manifest: %s" % [manifest_entries.size(), MANIFEST_PATH])
	quit(0)
