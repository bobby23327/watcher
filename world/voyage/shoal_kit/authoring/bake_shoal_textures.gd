extends SceneTree

enum MaterialKind { DRIFTWOOD, BUOY_WRECK, TORN_NET, ROPE_TIMBER }
enum WrapMode { FULL_XY, HORIZONTAL_SPLIT_HALF }
enum MapRole { ALBEDO_RGB, ALBEDO_RGBA, NORMAL, ORM }

const TEX_SIZE := 1024
const HALF_SIZE := 512
const RAW_DIR := "res://world/voyage/shoal_kit/textures/raw"
const OUT_DIR := "res://world/voyage/shoal_kit/textures"
const DILATION_PASSES := 8
const RAW_EXTENSIONS := [".png", ".jpg"]


func _initialize() -> void:
	var err := _ensure_output_dir()
	if err != OK:
		push_error("Failed to create output directory %s (error %d)." % [OUT_DIR, err])
		quit(1)
		return
	for spec in _material_specs():
		err = _bake_material(spec)
		if err != OK:
			push_error("Failed baking shoal texture set '%s' (error %d)." % [spec.stem, err])
			quit(1)
			return
	print("Shoal texture bake complete: 4 sets (12 maps + .import templates) written to ", OUT_DIR)
	quit(0)


func _material_specs() -> Array[Dictionary]:
	return [
		{
			"kind": MaterialKind.DRIFTWOOD,
			"stem": "driftwood",
			"wrap": WrapMode.FULL_XY,
			"band_x": Vector2i(40, 112),
			"band_y": Vector2i(40, 112),
			"normal_strength": 2.4,
			"alpha_cutout": false,
		},
		{
			"kind": MaterialKind.BUOY_WRECK,
			"stem": "buoy_wreck",
			"wrap": WrapMode.FULL_XY,
			"band_x": Vector2i(32, 96),
			"band_y": Vector2i(32, 96),
			"normal_strength": 2.2,
			"alpha_cutout": false,
		},
		{
			"kind": MaterialKind.TORN_NET,
			"stem": "torn_net",
			"wrap": WrapMode.FULL_XY,
			# Raw net has ~102 px diamond period; constrain search so knots overlap in phase.
			"band_x": Vector2i(88, 116),
			"band_y": Vector2i(88, 116),
			"normal_strength": 3.0,
			"alpha_cutout": true,
		},
		{
			"kind": MaterialKind.ROPE_TIMBER,
			"stem": "rope_timber",
			"wrap": WrapMode.HORIZONTAL_SPLIT_HALF,
			"band_x": Vector2i(40, 112),
			"band_y": Vector2i(48, 144),
			"normal_strength": 2.6,
			"alpha_cutout": false,
		},
	]


func _ensure_output_dir() -> Error:
	var global_out := ProjectSettings.globalize_path(OUT_DIR)
	return DirAccess.make_dir_recursive_absolute(global_out)


func _bake_material(spec: Dictionary) -> Error:
	var kind: MaterialKind = spec.kind
	var stem: String = spec.stem
	var img := _load_or_generate_albedo(kind, stem)
	if img == null:
		return ERR_CANT_OPEN
	if spec.wrap == WrapMode.FULL_XY:
		img = _make_seamless_xy(img, spec.band_x, spec.band_y)
	else:
		img = _make_seamless_split_half(img, spec.band_x, spec.band_y)
	var rgba := img.get_data()
	if spec.alpha_cutout:
		_extract_torn_net_alpha(rgba, TEX_SIZE, TEX_SIZE)
	var split_half: bool = spec.wrap == WrapMode.HORIZONTAL_SPLIT_HALF
	var height := _build_heightfield(kind, rgba, TEX_SIZE, TEX_SIZE)
	var normal_img := _bake_normal_map(height, TEX_SIZE, TEX_SIZE, spec.normal_strength, split_half)
	var orm_img := _bake_orm_map(kind, rgba, height, TEX_SIZE, TEX_SIZE, split_half)
	var albedo_img := _finalize_albedo_image(rgba, TEX_SIZE, TEX_SIZE, spec.alpha_cutout)
	var albedo_role := MapRole.ALBEDO_RGBA if spec.alpha_cutout else MapRole.ALBEDO_RGB
	var outputs := [
		["%s/%s_albedo.png" % [OUT_DIR, stem], albedo_img, albedo_role],
		["%s/%s_normal.png" % [OUT_DIR, stem], normal_img, MapRole.NORMAL],
		["%s/%s_orm.png" % [OUT_DIR, stem], orm_img, MapRole.ORM],
	]
	for entry in outputs:
		var save_err := _save_png_and_import(entry[0], entry[1], entry[2])
		if save_err != OK:
			return save_err
	return OK


func _load_or_generate_albedo(kind: MaterialKind, stem: String) -> Image:
	for ext in RAW_EXTENSIONS:
		var res_path := "%s/%s_raw%s" % [RAW_DIR, stem, ext]
		var abs_path := ProjectSettings.globalize_path(res_path)
		if not FileAccess.file_exists(abs_path):
			continue
		var loaded := Image.load_from_file(abs_path)
		if loaded == null or loaded.is_empty():
			push_error("Raw texture exists but failed to decode: %s" % abs_path)
			return null
		loaded.convert(Image.FORMAT_RGBA8)
		if loaded.get_width() != TEX_SIZE or loaded.get_height() != TEX_SIZE:
			loaded.resize(TEX_SIZE, TEX_SIZE, Image.INTERPOLATE_LANCZOS)
		print("Loaded raw source for ", stem, " from ", res_path)
		return loaded
	print("Raw source missing for ", stem, "; generating procedural fallback.")
	return _generate_procedural(kind)


func _finalize_albedo_image(rgba: PackedByteArray, w: int, h: int, keep_alpha: bool) -> Image:
	var img := Image.create_from_data(w, h, false, Image.FORMAT_RGBA8, rgba)
	if not keep_alpha:
		img.convert(Image.FORMAT_RGB8)
	return img


func _save_png_and_import(res_path: String, img: Image, role: MapRole) -> Error:
	var abs_path := ProjectSettings.globalize_path(res_path)
	var err := img.save_png(abs_path)
	if err != OK:
		push_error("Failed saving PNG %s (error %d)." % [abs_path, err])
		return err
	return _write_import_template(res_path, role)


func _write_import_template(res_path: String, role: MapRole) -> Error:
	var import_path := ProjectSettings.globalize_path(res_path + ".import")
	var cfg := ConfigFile.new()
	if FileAccess.file_exists(import_path):
		var load_err := cfg.load(import_path)
		if load_err != OK:
			return load_err
	else:
		cfg.set_value("remap", "importer", "texture")
		cfg.set_value("remap", "type", "CompressedTexture2D")
		cfg.set_value("deps", "source_file", res_path)
	_apply_import_params(cfg, role)
	return cfg.save(import_path)


func _apply_import_params(cfg: ConfigFile, role: MapRole) -> void:
	cfg.set_value("params", "compress/mode", 2)
	cfg.set_value("params", "compress/high_quality", role == MapRole.ALBEDO_RGBA)
	cfg.set_value("params", "compress/lossy_quality", 0.7)
	cfg.set_value("params", "compress/uastc_level", 0)
	cfg.set_value("params", "compress/rdo_quality_loss", 0.0)
	cfg.set_value("params", "compress/hdr_compression", 1)
	cfg.set_value("params", "compress/normal_map", 1 if role == MapRole.NORMAL else 0)
	cfg.set_value("params", "compress/channel_pack", 0)
	cfg.set_value("params", "mipmaps/generate", true)
	cfg.set_value("params", "mipmaps/limit", -1)
	cfg.set_value("params", "roughness/mode", 0)
	cfg.set_value("params", "roughness/src_normal", "")
	cfg.set_value("params", "process/channel_remap/red", 0)
	cfg.set_value("params", "process/channel_remap/green", 1)
	cfg.set_value("params", "process/channel_remap/blue", 2)
	cfg.set_value("params", "process/channel_remap/alpha", 3)
	cfg.set_value("params", "process/fix_alpha_border", role == MapRole.ALBEDO_RGBA)
	cfg.set_value("params", "process/premult_alpha", false)
	cfg.set_value("params", "process/normal_map_invert_y", false)
	cfg.set_value("params", "process/hdr_as_srgb", false)
	cfg.set_value("params", "process/hdr_clamp_exposure", false)
	cfg.set_value("params", "process/size_limit", TEX_SIZE)
	cfg.set_value("params", "detect_3d/compress_to", 0)


# --- Seamless Phase-Aligned Overlap Cross-Fade ---

func _make_seamless_xy(img: Image, band_x: Vector2i, band_y: Vector2i) -> Image:
	var bx := _find_best_horizontal_overlap(img.get_data(), TEX_SIZE, TEX_SIZE, band_x.x, band_x.y)
	var step_x := _apply_horizontal_overlap(img, bx)
	var by := _find_best_vertical_overlap(step_x.get_data(), TEX_SIZE, TEX_SIZE, band_y.x, band_y.y)
	return _apply_vertical_overlap(step_x, by)


func _make_seamless_split_half(img: Image, top_band_x: Vector2i, bot_band_x: Vector2i) -> Image:
	# Top half V=[0,0.5) tarred timber and bottom half V=[0.5,1.0] braided rope tile horizontally only.
	var top := img.get_region(Rect2i(0, 0, TEX_SIZE, HALF_SIZE))
	var bot := img.get_region(Rect2i(0, HALF_SIZE, TEX_SIZE, HALF_SIZE))
	var top_b := _find_best_horizontal_overlap(top.get_data(), TEX_SIZE, HALF_SIZE, top_band_x.x, top_band_x.y)
	var bot_b := _find_best_horizontal_overlap(bot.get_data(), TEX_SIZE, HALF_SIZE, bot_band_x.x, bot_band_x.y)
	top = _apply_horizontal_overlap(top, top_b)
	bot = _apply_horizontal_overlap(bot, bot_b)
	var out := Image.create(TEX_SIZE, TEX_SIZE, false, Image.FORMAT_RGBA8)
	out.blit_rect(top, Rect2i(0, 0, TEX_SIZE, HALF_SIZE), Vector2i(0, 0))
	out.blit_rect(bot, Rect2i(0, 0, TEX_SIZE, HALF_SIZE), Vector2i(0, HALF_SIZE))
	return out


func _find_best_horizontal_overlap(data: PackedByteArray, w: int, h: int, min_b: int, max_b: int) -> int:
	var best_b := min_b
	var best_err := 1e20
	for b in range(min_b, max_b + 1, 2):
		var err := 0.0
		var count := 0
		for y in range(0, h, 8):
			var row := y * w
			for x in range(0, b, 4):
				var i0 := (row + x) * 4
				var i1 := (row + (w - b + x)) * 4
				err += absf(float(data[i0]) - float(data[i1]))
				err += absf(float(data[i0 + 1]) - float(data[i1 + 1]))
				err += absf(float(data[i0 + 2]) - float(data[i1 + 2]))
				count += 1
		var mean := err / float(maxi(count, 1))
		if mean < best_err:
			best_err = mean
			best_b = b
	return best_b


func _find_best_vertical_overlap(data: PackedByteArray, w: int, h: int, min_b: int, max_b: int) -> int:
	var best_b := min_b
	var best_err := 1e20
	for b in range(min_b, max_b + 1, 2):
		var err := 0.0
		var count := 0
		for y in range(0, b, 4):
			var r0 := y * w
			var r1 := (h - b + y) * w
			for x in range(0, w, 8):
				var i0 := (r0 + x) * 4
				var i1 := (r1 + x) * 4
				err += absf(float(data[i0]) - float(data[i1]))
				err += absf(float(data[i0 + 1]) - float(data[i1 + 1]))
				err += absf(float(data[i0 + 2]) - float(data[i1 + 2]))
				count += 1
		var mean := err / float(maxi(count, 1))
		if mean < best_err:
			best_err = mean
			best_b = b
	return best_b


func _apply_horizontal_overlap(src_img: Image, band: int) -> Image:
	var w := src_img.get_width()
	var h := src_img.get_height()
	var new_w := w - band
	var src := src_img.get_data()
	var dst := PackedByteArray()
	dst.resize(new_w * h * 4)
	var weights := _smoothstep_table(band)
	for y in range(h):
		var s_row := y * w * 4
		var d_row := y * new_w * 4
		for x in range(band):
			var t := weights[x]
			var inv := 1.0 - t
			var ia := s_row + (w - band + x) * 4
			var ib := s_row + x * 4
			var id := d_row + x * 4
			dst[id] = int(roundf(src[ia] * inv + src[ib] * t))
			dst[id + 1] = int(roundf(src[ia + 1] * inv + src[ib + 1] * t))
			dst[id + 2] = int(roundf(src[ia + 2] * inv + src[ib + 2] * t))
			dst[id + 3] = int(roundf(src[ia + 3] * inv + src[ib + 3] * t))
		for x in range(band, new_w):
			var ib := s_row + x * 4
			var id := d_row + x * 4
			dst[id] = src[ib]
			dst[id + 1] = src[ib + 1]
			dst[id + 2] = src[ib + 2]
			dst[id + 3] = src[ib + 3]
	var out := Image.create_from_data(new_w, h, false, Image.FORMAT_RGBA8, dst)
	out.resize(w, h, Image.INTERPOLATE_CUBIC)
	return out


func _apply_vertical_overlap(src_img: Image, band: int) -> Image:
	var w := src_img.get_width()
	var h := src_img.get_height()
	var new_h := h - band
	var src := src_img.get_data()
	var dst := PackedByteArray()
	dst.resize(w * new_h * 4)
	var weights := _smoothstep_table(band)
	var row_bytes := w * 4
	for y in range(band):
		var t := weights[y]
		var inv := 1.0 - t
		var ra := (h - band + y) * row_bytes
		var rb := y * row_bytes
		var rd := y * row_bytes
		for k in range(row_bytes):
			dst[rd + k] = int(roundf(src[ra + k] * inv + src[rb + k] * t))
	for y in range(band, new_h):
		var rb := y * row_bytes
		var rd := y * row_bytes
		for k in range(row_bytes):
			dst[rd + k] = src[rb + k]
	var out := Image.create_from_data(w, new_h, false, Image.FORMAT_RGBA8, dst)
	out.resize(w, h, Image.INTERPOLATE_CUBIC)
	return out


func _smoothstep_table(length: int) -> PackedFloat32Array:
	var table := PackedFloat32Array()
	table.resize(length)
	var denom := float(maxi(length, 1))
	for i in range(length):
		var s := float(i) / denom
		table[i] = s * s * (3.0 - 2.0 * s)
	return table


# --- Torn Net Alpha Extraction & Fringe Decontamination ---

func _extract_torn_net_alpha(rgba: PackedByteArray, w: int, h: int) -> void:
	var total := w * h
	var filled := PackedByteArray()
	filled.resize(total)
	var sum_r := 0.0
	var sum_g := 0.0
	var sum_b := 0.0
	var solid_count := 0
	for p in range(total):
		var i := p * 4
		var r := float(rgba[i]) / 255.0
		var g := float(rgba[i + 1]) / 255.0
		var b := float(rgba[i + 2]) / 255.0
		var luma := 0.2126 * r + 0.7152 * g + 0.0722 * b
		var strength := maxf(r, maxf(g, b)) * 0.72 + luma * 0.28
		var a := _smoothstep(0.055, 0.195, strength)
		rgba[i + 3] = int(roundf(a * 255.0))
		if a >= 0.35:
			filled[p] = 1
			# Gently lift anti-aliased black-matted border strands to avoid dark cutout rims.
			var lift := 1.0 / clampf(a, 0.38, 1.0)
			rgba[i] = mini(255, int(roundf(r * lift * 255.0)))
			rgba[i + 1] = mini(255, int(roundf(g * lift * 255.0)))
			rgba[i + 2] = mini(255, int(roundf(b * lift * 255.0)))
			if a >= 0.65:
				sum_r += float(rgba[i])
				sum_g += float(rgba[i + 1])
				sum_b += float(rgba[i + 2])
				solid_count += 1
	var mean_rgb := Vector3(132.0, 122.0, 88.0)
	if solid_count > 0:
		mean_rgb = Vector3(sum_r, sum_g, sum_b) / float(solid_count)
	_dilate_rgb_into_transparent(rgba, filled, w, h, mean_rgb)


func _dilate_rgb_into_transparent(rgba: PackedByteArray, filled: PackedByteArray, w: int, h: int, fallback: Vector3) -> void:
	var frontier := _collect_initial_frontier(filled, w, h)
	var seen := filled.duplicate()
	for p in frontier:
		seen[p] = 1
	for _pass in range(DILATION_PASSES):
		if frontier.is_empty():
			break
		frontier = _dilate_frontier_step(rgba, filled, seen, frontier, w, h)
	var fb_r := int(roundf(fallback.x))
	var fb_g := int(roundf(fallback.y))
	var fb_b := int(roundf(fallback.z))
	for p in range(w * h):
		if filled[p] == 0:
			var i := p * 4
			rgba[i] = fb_r
			rgba[i + 1] = fb_g
			rgba[i + 2] = fb_b


func _collect_initial_frontier(filled: PackedByteArray, w: int, h: int) -> PackedInt32Array:
	var frontier := PackedInt32Array()
	for y in range(h):
		var row := y * w
		var row_up := ((y - 1 + h) % h) * w
		var row_dn := ((y + 1) % h) * w
		for x in range(w):
			var p := row + x
			if filled[p] != 0:
				continue
			var xm := (x - 1 + w) % w
			var xp := (x + 1) % w
			if filled[row + xm] != 0 or filled[row + xp] != 0 or filled[row_up + x] != 0 or filled[row_dn + x] != 0:
				frontier.append(p)
	return frontier


func _dilate_frontier_step(rgba: PackedByteArray, filled: PackedByteArray, seen: PackedByteArray, frontier: PackedInt32Array, w: int, h: int) -> PackedInt32Array:
	var count := frontier.size()
	var rgb := PackedByteArray()
	rgb.resize(count * 3)
	var next := PackedInt32Array()
	for k in range(count):
		var p := frontier[k]
		var x := p % w
		var y := p / w
		var n0 := y * w + ((x - 1 + w) % w)
		var n1 := y * w + ((x + 1) % w)
		var n2 := ((y - 1 + h) % h) * w + x
		var n3 := ((y + 1) % h) * w + x
		var acc := _average_four_filled(rgba, filled, n0, n1, n2, n3)
		rgb[k * 3] = int(roundf(acc.x))
		rgb[k * 3 + 1] = int(roundf(acc.y))
		rgb[k * 3 + 2] = int(roundf(acc.z))
		for nb in [n0, n1, n2, n3]:
			if seen[nb] == 0:
				seen[nb] = 1
				next.append(nb)
	for k in range(count):
		var p := frontier[k]
		filled[p] = 1
		var i := p * 4
		rgba[i] = rgb[k * 3]
		rgba[i + 1] = rgb[k * 3 + 1]
		rgba[i + 2] = rgb[k * 3 + 2]
	return next


func _average_four_filled(rgba: PackedByteArray, filled: PackedByteArray, n0: int, n1: int, n2: int, n3: int) -> Vector3:
	var sr := 0.0
	var sg := 0.0
	var sb := 0.0
	var cnt := 0.0
	if filled[n0] != 0:
		var i := n0 * 4
		sr += float(rgba[i]); sg += float(rgba[i + 1]); sb += float(rgba[i + 2]); cnt += 1.0
	if filled[n1] != 0:
		var i := n1 * 4
		sr += float(rgba[i]); sg += float(rgba[i + 1]); sb += float(rgba[i + 2]); cnt += 1.0
	if filled[n2] != 0:
		var i := n2 * 4
		sr += float(rgba[i]); sg += float(rgba[i + 1]); sb += float(rgba[i + 2]); cnt += 1.0
	if filled[n3] != 0:
		var i := n3 * 4
		sr += float(rgba[i]); sg += float(rgba[i + 1]); sb += float(rgba[i + 2]); cnt += 1.0
	var inv := 1.0 / maxf(cnt, 1.0)
	return Vector3(sr * inv, sg * inv, sb * inv)


# --- Heightfield, Multi-Scale Sobel Normals & ORM Baking ---

func _build_heightfield(kind: MaterialKind, rgba: PackedByteArray, w: int, h: int) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	out.resize(w * h)
	for p in range(w * h):
		var i := p * 4
		var r := float(rgba[i]) / 255.0
		var g := float(rgba[i + 1]) / 255.0
		var b := float(rgba[i + 2]) / 255.0
		var a := float(rgba[i + 3]) / 255.0
		var luma := 0.2126 * r + 0.7152 * g + 0.0722 * b
		match kind:
			MaterialKind.DRIFTWOOD:
				out[p] = pow(clampf(luma, 0.0, 1.0), 1.15)
			MaterialKind.BUOY_WRECK:
				# Dampen white salt streaks so thin salt crust stays flush while rust pockets and seams recess.
				var warm := maxf(r - b, 0.0) + maxf(r - g, 0.0) * 0.5
				var salt := _smoothstep(0.62, 0.86, luma) * (1.0 - _smoothstep(0.05, 0.14, warm))
				var rust := _smoothstep(0.07, 0.22, warm) * (1.0 - _smoothstep(0.45, 0.72, luma))
				var plate_h := lerpf(luma, 0.56, salt * 0.78)
				out[p] = clampf(plate_h - rust * 0.28, 0.0, 1.0)
			MaterialKind.TORN_NET:
				out[p] = a * (0.32 + 0.68 * luma)
			MaterialKind.ROPE_TIMBER:
				out[p] = pow(clampf(luma, 0.0, 1.0), 1.20)
	return out


func _bake_normal_map(height: PackedFloat32Array, w: int, h: int, strength: float, split_half: bool) -> Image:
	var out := PackedByteArray()
	out.resize(w * h * 3)
	for y in range(h):
		var y_min := 0
		var y_max := h - 1
		if split_half:
			y_min = 0 if y < HALF_SIZE else HALF_SIZE
			y_max = (HALF_SIZE - 1) if y < HALF_SIZE else (h - 1)
		for x in range(w):
			var g1 := _sobel_at(height, w, h, x, y, 1, y_min, y_max, not split_half)
			var g3 := _sobel_at(height, w, h, x, y, 3, y_min, y_max, not split_half)
			var dx := g1.x * 0.62 + g3.x * 0.38
			var dy := g1.y * 0.62 + g3.y * 0.38
			# Godot OpenGL tangent convention: +X right, +Y up (toward smaller image row y).
			var n := Vector3(-dx * strength, dy * strength, 1.0).normalized()
			var idx := (y * w + x) * 3
			out[idx] = clampi(int(roundf((n.x * 0.5 + 0.5) * 255.0)), 0, 255)
			out[idx + 1] = clampi(int(roundf((n.y * 0.5 + 0.5) * 255.0)), 0, 255)
			out[idx + 2] = clampi(int(roundf((n.z * 0.5 + 0.5) * 255.0)), 0, 255)
	return Image.create_from_data(w, h, false, Image.FORMAT_RGB8, out)


func _sobel_at(height: PackedFloat32Array, w: int, h: int, x: int, y: int, step: int, y_min: int, y_max: int, wrap_y: bool) -> Vector2:
	var xm := (x - step + w) % w
	var xp := (x + step) % w
	var ym := (y - step + h) % h if wrap_y else clampi(y - step, y_min, y_max)
	var yp := (y + step) % h if wrap_y else clampi(y + step, y_min, y_max)
	var tl := height[ym * w + xm]
	var tc := height[ym * w + x]
	var tr := height[ym * w + xp]
	var ml := height[y * w + xm]
	var mr := height[y * w + xp]
	var bl := height[yp * w + xm]
	var bc := height[yp * w + x]
	var br := height[yp * w + xp]
	var gx := (-tl - 2.0 * ml - bl + tr + 2.0 * mr + br) * 0.25
	var gy := (-tl - 2.0 * tc - tr + bl + 2.0 * bc + br) * 0.25
	return Vector2(gx, gy)


func _bake_orm_map(kind: MaterialKind, rgba: PackedByteArray, height: PackedFloat32Array, w: int, h: int, split_half: bool) -> Image:
	var out := PackedByteArray()
	out.resize(w * h * 3)
	for y in range(h):
		var y_min := 0
		var y_max := h - 1
		if split_half:
			y_min = 0 if y < HALF_SIZE else HALF_SIZE
			y_max = (HALF_SIZE - 1) if y < HALF_SIZE else (h - 1)
		for x in range(w):
			var p := y * w + x
			var i := p * 4
			var r := float(rgba[i]) / 255.0
			var g := float(rgba[i + 1]) / 255.0
			var b := float(rgba[i + 2]) / 255.0
			var luma := 0.2126 * r + 0.7152 * g + 0.0722 * b
			var avg_h := _local_average_height(height, w, h, x, y, y_min, y_max, not split_half)
			var cavity := clampf((avg_h - height[p]) * 2.2, 0.0, 1.0)
			var orm := _compute_orm_sample(kind, r, g, b, luma, height[p], cavity, y)
			var o := p * 3
			out[o] = clampi(int(roundf(orm.x * 255.0)), 0, 255)
			out[o + 1] = clampi(int(roundf(orm.y * 255.0)), 0, 255)
			out[o + 2] = clampi(int(roundf(orm.z * 255.0)), 0, 255)
	return Image.create_from_data(w, h, false, Image.FORMAT_RGB8, out)


func _local_average_height(height: PackedFloat32Array, w: int, h: int, x: int, y: int, y_min: int, y_max: int, wrap_y: bool) -> float:
	var s1 := 4
	var s2 := 9
	var y_m1 := (y - s1 + h) % h if wrap_y else clampi(y - s1, y_min, y_max)
	var y_p1 := (y + s1) % h if wrap_y else clampi(y + s1, y_min, y_max)
	var y_m2 := (y - s2 + h) % h if wrap_y else clampi(y - s2, y_min, y_max)
	var y_p2 := (y + s2) % h if wrap_y else clampi(y + s2, y_min, y_max)
	var acc := height[y * w + ((x - s1 + w) % w)] + height[y * w + ((x + s1) % w)]
	acc += height[y_m1 * w + x] + height[y_p1 * w + x]
	acc += height[y * w + ((x - s2 + w) % w)] + height[y * w + ((x + s2) % w)]
	acc += height[y_m2 * w + x] + height[y_p2 * w + x]
	return acc * 0.125


func _compute_orm_sample(kind: MaterialKind, r: float, g: float, b: float, luma: float, h_val: float, cavity: float, y: int) -> Vector3:
	match kind:
		MaterialKind.DRIFTWOOD:
			var ao := clampf(1.0 - cavity * 0.55 - (1.0 - luma) * 0.25, 0.45, 1.0)
			var rough := clampf(0.72 + (1.0 - luma) * 0.14 + cavity * 0.12, 0.72, 0.94)
			return Vector3(ao, rough, 0.0)
		MaterialKind.BUOY_WRECK:
			var warm := maxf(r - b, 0.0) + maxf(r - g, 0.0) * 0.5
			var rust := _smoothstep(0.065, 0.22, warm) * (1.0 - _smoothstep(0.45, 0.74, luma))
			var salt := _smoothstep(0.62, 0.86, luma) * (1.0 - _smoothstep(0.05, 0.14, warm))
			var bare_steel := _smoothstep(0.54, 0.78, h_val) * (1.0 - rust) * (1.0 - salt)
			var ao := clampf(1.0 - cavity * 0.62 - rust * 0.22, 0.38, 1.0)
			var rough := clampf(0.58 - bare_steel * 0.14 + rust * 0.30 + salt * 0.24 + cavity * 0.12, 0.42, 0.90)
			var metal := clampf(0.28 + bare_steel * 0.34 - rust * 0.24 - salt * 0.22, 0.05, 0.65)
			return Vector3(ao, rough, metal)
		MaterialKind.TORN_NET:
			var ao := clampf(1.0 - cavity * 0.52 - (1.0 - luma) * 0.22, 0.42, 1.0)
			var rough := clampf(0.80 + (1.0 - luma) * 0.10 + cavity * 0.08, 0.80, 0.95)
			return Vector3(ao, rough, 0.0)
		MaterialKind.ROPE_TIMBER:
			if y < HALF_SIZE:
				var ao_t := clampf(1.0 - cavity * 0.55 - (1.0 - luma) * 0.24, 0.38, 1.0)
				var rough_t := clampf(0.75 + (1.0 - luma) * 0.12 + cavity * 0.10, 0.75, 0.91)
				return Vector3(ao_t, rough_t, 0.0)
			var ao_r := clampf(1.0 - cavity * 0.62 - (1.0 - luma) * 0.26, 0.35, 1.0)
			var rough_r := clampf(0.82 + (1.0 - luma) * 0.09 + cavity * 0.08, 0.82, 0.94)
			return Vector3(ao_r, rough_r, 0.0)
	return Vector3(1.0, 0.85, 0.0)


# --- Procedural Fallbacks (used cleanly if raw textures are absent) ---

func _generate_procedural(kind: MaterialKind) -> Image:
	var data := PackedByteArray()
	data.resize(TEX_SIZE * TEX_SIZE * 4)
	for y in range(TEX_SIZE):
		var v := float(y) / float(TEX_SIZE)
		for x in range(TEX_SIZE):
			var u := float(x) / float(TEX_SIZE)
			var c := _procedural_pixel(kind, u, v)
			var i := (y * TEX_SIZE + x) * 4
			data[i] = clampi(int(roundf(c.x * 255.0)), 0, 255)
			data[i + 1] = clampi(int(roundf(c.y * 255.0)), 0, 255)
			data[i + 2] = clampi(int(roundf(c.z * 255.0)), 0, 255)
			data[i + 3] = 255
	return Image.create_from_data(TEX_SIZE, TEX_SIZE, false, Image.FORMAT_RGBA8, data)


func _procedural_pixel(kind: MaterialKind, u: float, v: float) -> Vector3:
	match kind:
		MaterialKind.DRIFTWOOD:
			return _proc_driftwood(u, v)
		MaterialKind.BUOY_WRECK:
			return _proc_buoy_wreck(u, v)
		MaterialKind.TORN_NET:
			return _proc_torn_net(u, v)
		MaterialKind.ROPE_TIMBER:
			return _proc_rope_timber(u, v)
	return Vector3(0.5, 0.5, 0.5)


func _proc_driftwood(u: float, v: float) -> Vector3:
	var warp := 0.025 * sin(v * TAU * 2.0 + u * TAU)
	var grain := 0.5 + 0.5 * sin((u + warp) * TAU * 42.0 + _tile_fbm(u * 8.0, v * 4.0) * 5.0)
	var split := _smoothstep(0.90, 0.99, sin((u + warp * 0.5) * TAU * 9.0 + _tile_fbm(u * 4.0, v * 2.0) * 3.0))
	var base := Vector3(0.68, 0.66, 0.62) * (0.82 + 0.22 * grain)
	return base * (1.0 - 0.62 * split)


func _proc_buoy_wreck(u: float, v: float) -> Vector3:
	var n := _tile_fbm(u * 10.0, v * 10.0)
	var seam := minf(absf(fmod(v * 2.0 + 0.02, 1.0) - 0.02), absf(fmod(u * 2.0 + 0.02, 1.0) - 0.02))
	var seam_dark := 1.0 - _smoothstep(0.004, 0.014, seam)
	var rust := _smoothstep(0.60, 0.78, n + 0.14 * seam_dark)
	var plate := Vector3(0.58, 0.59, 0.58) * (0.90 + 0.16 * _tile_fbm(u * 20.0, v * 20.0))
	var oxide := Vector3(0.32, 0.17, 0.09) * (0.75 + 0.45 * n)
	return plate.lerp(oxide, rust) * (1.0 - 0.32 * seam_dark)


func _proc_torn_net(u: float, v: float) -> Vector3:
	var cells := 10.0
	var a := absf(fmod((u + v) * cells + 10.0, 1.0) - 0.5)
	var b := absf(fmod((u - v) * cells + 10.0, 1.0) - 0.5)
	var hole := _smoothstep(0.66, 0.76, _tile_fbm(u * 3.0, v * 3.0))
	var strand := maxf(1.0 - _smoothstep(0.045, 0.085, a), 1.0 - _smoothstep(0.045, 0.085, b))
	var mask := strand * (1.0 - hole)
	var twist := 0.78 + 0.22 * sin((u - v) * TAU * 60.0)
	return Vector3(0.54, 0.49, 0.34) * (mask * twist)


func _proc_rope_timber(u: float, v: float) -> Vector3:
	if v < 0.5:
		var grain := 0.5 + 0.5 * sin(u * TAU * 36.0 + _tile_fbm(u * 8.0, v * 6.0) * 4.0)
		return Vector3(0.24, 0.21, 0.17) * (0.72 + 0.40 * grain)
	var strand_v := fmod((v - 0.5) * 16.0, 1.0)
	var crown := sin(strand_v * PI)
	var twist := 0.5 + 0.5 * sin((u * 14.0 + strand_v * 1.4) * TAU)
	return Vector3(0.52, 0.47, 0.37) * (0.42 + 0.58 * crown * (0.65 + 0.35 * twist))


func _tile_fbm(x: float, y: float) -> float:
	var a := 0.5 + 0.5 * sin(x * TAU + sin(y * TAU))
	var b := 0.5 + 0.5 * sin((x * 2.0 - y * 1.0) * TAU + 1.3)
	var c := 0.5 + 0.5 * cos((x * 3.0 + y * 4.0) * TAU - 0.7)
	return a * 0.50 + b * 0.32 + c * 0.18


func _smoothstep(edge0: float, edge1: float, x: float) -> float:
	var t := clampf((x - edge0) / maxf(edge1 - edge0, 1e-6), 0.0, 1.0)
	return t * t * (3.0 - 2.0 * t)
