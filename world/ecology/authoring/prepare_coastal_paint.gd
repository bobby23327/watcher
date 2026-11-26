extends SceneTree

const ROCK := ["basalt", "salt", "shell", "lichen"]
const MOSS := ["moss_cushion", "moss_seep", "moss_spray"]
const SAND := ["sand_fine", "sand_shingle", "sand_silt"]
const WEATHERING := ["rock_weeps", "sand_strand"]
const TILE_SIZE := 512
const EDGE_OVERLAP := 56
const PIGMENT_DIR := "res://world/ecology/pigment"

func _initialize() -> void:
	var args := OS.get_cmdline_user_args()
	var group := args[0] if not args.is_empty() and args[0].begins_with("--") else ""
	var names := pigment_group(group)
	if names.is_empty():
		push_error("Unknown pigment group: " + group)
		quit(1)
		return
	if not group.is_empty(): args = args.slice(1)
	if args.size() != names.size():
		push_error("Pass painted square PNGs in this order: " + ", ".join(names))
		quit(1)
		return
	if DirAccess.make_dir_recursive_absolute(PIGMENT_DIR) != OK:
		push_error("Cannot create coastal pigment directory.")
		quit(1)
		return
	for i in names.size():
		var result := prepare_tile(args[i], PIGMENT_DIR.path_join(names[i] + ".png"))
		if result != OK:
			push_error("Cannot prepare %s (%s)." % [args[i], error_string(result)])
			quit(1)
			return
	quit()

func pigment_group(group: String) -> Array:
	match group:
		"": return ROCK
		"--moss": return MOSS
		"--sand": return SAND
		"--weathering": return WEATHERING
		_: return []

func prepare_tile(source: String, destination: String) -> Error:
	var paint := Image.new()
	var result := paint.load(source)
	if result != OK:
		return result
	if paint.get_width() != paint.get_height() or paint.get_width() < TILE_SIZE:
		return ERR_INVALID_DATA
	var extent := TILE_SIZE + EDGE_OVERLAP
	paint.resize(extent, extent, Image.INTERPOLATE_LANCZOS)
	var out := Image.create_empty(TILE_SIZE, TILE_SIZE, false, Image.FORMAT_RGB8)
	for y in TILE_SIZE:
		var blend_y := 1.0 - smoothstep(0, EDGE_OVERLAP, y)
		for x in TILE_SIZE:
			var line := wrap_row(paint, x, y)
			if y < EDGE_OVERLAP:
				line = line.lerp(wrap_row(paint, x, y + TILE_SIZE), blend_y)
			out.set_pixel(x, y, line)
	return out.save_png(destination)

func wrap_row(paint: Image, x: int, y: int) -> Color:
	var color := paint.get_pixel(x, y)
	if x >= EDGE_OVERLAP:
		return color
	# Overlap opposing brush bands so tile borders retain both their value and their slope.
	return paint.get_pixel(x + TILE_SIZE, y).lerp(color, smoothstep(0, EDGE_OVERLAP, x))
