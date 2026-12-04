extends SceneTree

const TEX_SIZE := 512
const OUT_PATH := "res://world/ecology/north_sea_sand_normal.png"
const NORMAL_STRENGTH := 4.8
const SEED_BASE := 20260412
const RIPPLE_WEIGHT := 0.56
const UNDULATION_WEIGHT := 0.28
const SHINGLE_WEIGHT := 0.135


func _initialize() -> void:
	var height := _build_heightfield(TEX_SIZE)
	var normal_img := _bake_normal_map(height, TEX_SIZE)
	var save_err := _save_png(OUT_PATH, normal_img)
	if save_err != OK:
		push_error("Failed saving %s (%s)." % [OUT_PATH, error_string(save_err)])
		quit(1)
		return
	var import_err := _write_import_file(OUT_PATH)
	if import_err != OK:
		push_error("Failed writing .import for %s (%s)." % [OUT_PATH, error_string(import_err)])
		quit(1)
		return
	print("Baked seamless %dx%d North Sea sand normal map to %s" % [TEX_SIZE, TEX_SIZE, OUT_PATH])
	quit(0)


func _build_heightfield(size: int) -> PackedFloat32Array:
	var height := PackedFloat32Array()
	height.resize(size * size)
	var inv_size := 1.0 / float(size)
	for y in range(size):
		var v := float(y) * inv_size
		var row := y * size
		for x in range(size):
			var u := float(x) * inv_size
			height[row + x] = _sample_sand_height(u, v)
	return height


func _sample_sand_height(u: float, v: float) -> float:
	var ripple := _sample_aeolian_ripple(u, v)
	var undulation := _sample_undulation(u, v)
	# Coarse shell-shingle fragments collect subtly inside wind-ripple troughs.
	var trough_bias := 0.55 + 0.45 * clampf(-ripple, 0.0, 1.0)
	var shingle := _sample_shingle_lumps(u, v) * trough_bias
	return ripple * RIPPLE_WEIGHT + undulation * UNDULATION_WEIGHT + shingle * SHINGLE_WEIGHT


func _sample_aeolian_ripple(u: float, v: float) -> float:
	# Three integer-periodic wave modes interfere in complex phasor space to form natural Y-bifurcations without seams.
	var warp_a := _periodic_fbm2(u, v, 2, 2, 11) * 3.35 + _periodic_noise(u, v, 4, 3, 23) * 0.95
	var warp_b := _periodic_fbm2(u, v, 2, 3, 37) * 3.10 + _periodic_noise(u, v, 3, 4, 41) * 0.85
	var warp_c := _periodic_fbm2(u, v, 3, 2, 53) * 2.95 + _periodic_noise(u, v, 4, 2, 59) * 0.70
	var phi1 := TAU * (7.0 * v) + warp_a
	var phi2 := TAU * (6.0 * v + 1.0 * u) + warp_b
	var phi3 := TAU * (8.0 * v - 1.0 * u) + warp_c
	var w1 := 0.54 + 0.22 * _periodic_noise(u, v, 2, 2, 61)
	var w2 := 0.64 * _smoothstep(0.22, 0.76, _periodic_noise(u, v, 2, 2, 73))
	var w3 := 0.58 * _smoothstep(0.24, 0.78, _periodic_noise(u, v, 3, 2, 89))
	var zx := w1 * cos(phi1) + w2 * cos(phi2) + w3 * cos(phi3)
	var zy := w1 * sin(phi1) + w2 * sin(phi2) + w3 * sin(phi3)
	var amp := sqrt(zx * zx + zy * zy)
	var theta := atan2(zy, zx)
	# Skewed phase produces ~12 deg windward ramp and ~32 deg leeward slip-face.
	var skewed := theta + 0.52 * cos(theta)
	var profile := cos(skewed) + 0.16 * cos(2.0 * skewed)
	var envelope := _smoothstep(0.05, 0.48, amp) * (0.62 + 0.38 * minf(amp, 1.25))
	return profile * envelope


func _sample_undulation(u: float, v: float) -> float:
	var broad := _periodic_noise(u, v, 2, 2, 107) - 0.5
	var mid := _periodic_noise(u, v, 3, 3, 127) - 0.5
	var drift := _periodic_noise(u, v, 5, 4, 149) - 0.5
	return broad * 0.52 + mid * 0.30 + drift * 0.18


func _sample_shingle_lumps(u: float, v: float) -> float:
	# Broad wind-sorted shell/shingle undulations stay painterly under Kuwahara oil-paint filtering without 1px grit.
	var coarse := _periodic_noise(u, v, 8, 10, 173) - 0.5
	var medium := _periodic_noise(u, v, 14, 16, 197) - 0.5
	var stroke := _periodic_noise(u, v, 6, 12, 223) - 0.5
	return coarse * 0.45 + medium * 0.35 + stroke * 0.20


func _bake_normal_map(height: PackedFloat32Array, size: int) -> Image:
	var out := PackedByteArray()
	out.resize(size * size * 3)
	for y in range(size):
		for x in range(size):
			var g1 := _sobel_wrap(height, size, x, y, 1)
			var g2 := _sobel_wrap(height, size, x, y, 2) * 0.5
			var g4 := _sobel_wrap(height, size, x, y, 4) * 0.25
			var gx := g1.x * 0.36 + g2.x * 0.38 + g4.x * 0.26
			var gy := g1.y * 0.36 + g2.y * 0.38 + g4.y * 0.26
			# Standard Godot OpenGL normal map convention: +X right, +Y up (toward smaller image row y).
			var n := Vector3(-gx * NORMAL_STRENGTH, gy * NORMAL_STRENGTH, 1.0).normalized()
			var idx := (y * size + x) * 3
			out[idx] = clampi(int(roundf((n.x * 0.5 + 0.5) * 255.0)), 0, 255)
			out[idx + 1] = clampi(int(roundf((n.y * 0.5 + 0.5) * 255.0)), 0, 255)
			out[idx + 2] = clampi(int(roundf((n.z * 0.5 + 0.5) * 255.0)), 0, 255)
	return Image.create_from_data(size, size, false, Image.FORMAT_RGB8, out)


func _sobel_wrap(height: PackedFloat32Array, size: int, x: int, y: int, step: int) -> Vector2:
	var xm := (x - step + size) % size
	var xp := (x + step) % size
	var ym := (y - step + size) % size
	var yp := (y + step) % size
	var tl := height[ym * size + xm]
	var tc := height[ym * size + x]
	var tr := height[ym * size + xp]
	var ml := height[y * size + xm]
	var mr := height[y * size + xp]
	var bl := height[yp * size + xm]
	var bc := height[yp * size + x]
	var br := height[yp * size + xp]
	var gx := (-tl - 2.0 * ml - bl + tr + 2.0 * mr + br) * 0.25
	var gy := (-tl - 2.0 * tc - tr + bl + 2.0 * bc + br) * 0.25
	return Vector2(gx, gy)


func _periodic_fbm2(u: float, v: float, px: int, py: int, salt: int) -> float:
	var a := _periodic_noise(u, v, px, py, salt) - 0.5
	var b := _periodic_noise(u, v, px * 2, py * 2, salt + 7) - 0.5
	return a * 0.72 + b * 0.28


func _periodic_noise(u: float, v: float, px: int, py: int, salt: int) -> float:
	var fx := u * float(px)
	var fy := v * float(py)
	var x0 := int(floor(fx))
	var y0 := int(floor(fy))
	var tx := fx - float(x0)
	var ty := fy - float(y0)
	var sx := tx * tx * tx * (tx * (tx * 6.0 - 15.0) + 10.0)
	var sy := ty * ty * ty * (ty * (ty * 6.0 - 15.0) + 10.0)
	var ix0 := posmod(x0, px)
	var ix1 := posmod(x0 + 1, px)
	var iy0 := posmod(y0, py)
	var iy1 := posmod(y0 + 1, py)
	var lo := lerpf(_cell_hash(ix0, iy0, salt), _cell_hash(ix1, iy0, salt), sx)
	var hi := lerpf(_cell_hash(ix0, iy1, salt), _cell_hash(ix1, iy1, salt), sx)
	return lerpf(lo, hi, sy)


func _cell_hash(ix: int, iy: int, salt: int) -> float:
	var n := (ix * 374761393 + iy * 668265263 + salt * 1442695041 + SEED_BASE) & 0x7fffffff
	n = ((n >> 13) ^ n) & 0x7fffffff
	var m := (n * (n * n * 15731 + 789221) + 1376312589) & 0x7fffffff
	return float(m) / 2147483647.0


func _smoothstep(edge0: float, edge1: float, x: float) -> float:
	var t := clampf((x - edge0) / maxf(edge1 - edge0, 1e-6), 0.0, 1.0)
	return t * t * (3.0 - 2.0 * t)


func _save_png(res_path: String, img: Image) -> Error:
	var abs_path := ProjectSettings.globalize_path(res_path)
	var dir_err := DirAccess.make_dir_recursive_absolute(abs_path.get_base_dir())
	if dir_err != OK:
		return dir_err
	return img.save_png(abs_path)


func _write_import_file(res_path: String) -> Error:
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
	_apply_bc5_normal_params(cfg)
	return cfg.save(import_path)


func _apply_bc5_normal_params(cfg: ConfigFile) -> void:
	cfg.set_value("params", "compress/mode", 2)
	cfg.set_value("params", "compress/high_quality", false)
	cfg.set_value("params", "compress/lossy_quality", 0.7)
	cfg.set_value("params", "compress/uastc_level", 0)
	cfg.set_value("params", "compress/rdo_quality_loss", 0.0)
	cfg.set_value("params", "compress/hdr_compression", 1)
	cfg.set_value("params", "compress/normal_map", 1)
	cfg.set_value("params", "compress/channel_pack", 0)
	cfg.set_value("params", "mipmaps/generate", true)
	cfg.set_value("params", "mipmaps/limit", -1)
	cfg.set_value("params", "roughness/mode", 0)
	cfg.set_value("params", "roughness/src_normal", "")
	cfg.set_value("params", "process/channel_remap/red", 0)
	cfg.set_value("params", "process/channel_remap/green", 1)
	cfg.set_value("params", "process/channel_remap/blue", 2)
	cfg.set_value("params", "process/channel_remap/alpha", 3)
	cfg.set_value("params", "process/fix_alpha_border", false)
	cfg.set_value("params", "process/premult_alpha", false)
	cfg.set_value("params", "process/normal_map_invert_y", false)
	cfg.set_value("params", "process/hdr_as_srgb", false)
	cfg.set_value("params", "process/hdr_clamp_exposure", false)
	cfg.set_value("params", "process/size_limit", TEX_SIZE)
	cfg.set_value("params", "detect_3d/compress_to", 0)
