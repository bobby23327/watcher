extends RefCounted

const Layout := preload("site_layout.gd")
const Builder := preload("mesh_builder.gd")
const ColumnDressing := preload("column_dressing.gd")
const COLUMN_RADIUS := 0.81
const SEABED := -4.0
const HEX_SIDES := 6
const GEOLOGY_SEED := 418304
const REEF_LIMIT := 1.20
const SQR_THREE := 1.7320508076
var rock := Builder.new()
var ground := Builder.new()
var dressing := ColumnDressing.new()
var random := RandomNumberGenerator.new()
var noise := FastNoiseLite.new()

func build() -> void:
	random.seed = GEOLOGY_SEED
	noise.seed = GEOLOGY_SEED
	noise.frequency = 1.0
	for row in range(-25, 26):
		for col in range(-41, 42):
			place_column(row, col)
	for pad: Array in Layout.STATION_PADS:
		seal_pad_joints(pad)

func seal_pad_joints(pad: Array) -> void:
	var middle: Vector2 = pad[0]
	var size: Vector2 = pad[1]
	var height := float(pad[2]) - Layout.PAD_CLEARANCE * 1.55
	var c := Vector3(middle.x, height, middle.y)
	var x := Vector3.RIGHT * size.x
	var z := Vector3.BACK * size.y
	ground.quad(c + x - z, c - x - z, c - x + z, c + x + z, Color.WHITE)

func place_column(row: int, col: int) -> void:
	var origin := Vector2(SQR_THREE * COLUMN_RADIUS * (col + row * 0.5), 1.5 * COLUMN_RADIUS * row)
	var site := warp(origin)
	var radius := Layout.footprint_radius(site)
	if radius > REEF_LIMIT or Layout.under_west_bridge(site):
		return
	var roughness := noise.get_noise_2dv(site * 0.13)
	var is_reef := radius > 1.0 + noise.get_noise_2dv(site * 0.36) * 0.045
	if site.y > 15.0 and Layout.closest_route_grade(site).x < 2.0:
		is_reef = false
	if is_reef and (radius > 1.03 and roughness + random.randf() * 0.48 < 0.32):
		return
	var top := summit_height(site, radius, roughness, is_reef)
	var base_ring := column_rim(origin)
	var upper := emit_column(base_ring, site, top)
	if top > 3 and not Layout.reserved_surface(site):
		dressing.scatter(site, upper, roughness, random)

func warp(point: Vector2) -> Vector2:
	var x := noise.get_noise_2dv(point * 0.105 + Vector2(0.3, 10)) * 1.95
	var z := noise.get_noise_2dv(point * 0.105 - Vector2(4, 18)) * 1.5
	return point + Vector2(x, z)

func summit_height(site: Vector2, radius: float, roughness: float, reef: bool) -> float:
	var field := noise.get_noise_2dv(site * 0.33 + Vector2(10, 6))
	var high := 13.6 + 7.3 * (1.0 - radius * radius) + 3.5 * roughness + field * 1.45
	var lip := smoothstep(0.82, 1.03, radius) * (5.2 + 3.9 * field)
	var terrace := snappedf(high - lip + random.randf_range(-0.58, 0.58), 0.41)
	if reef:
		return lerpf(2.3, -1.3, smoothstep(1.0, REEF_LIMIT, radius)) + 2.8 * field
	return Layout.local_surface(site, terrace)

func column_rim(origin: Vector2) -> PackedVector2Array:
	var rim := PackedVector2Array()
	for i in HEX_SIDES:
		var angle := PI * (float(i) / 3.0 - 0.5)
		rim.push_back(warp(origin + Vector2.from_angle(angle) * COLUMN_RADIUS))
	return rim

func emit_column(outline: PackedVector2Array, site: Vector2, summit: float) -> PackedVector3Array:
	var tone := random.randf_range(0.80, 1.17)
	var lean := Vector2(sin(site.y * 0.15) + 0.22, cos(site.x * 0.17)) * 0.45
	var splits := PackedFloat32Array([0.0, random.randf_range(0.28, 0.46), random.randf_range(0.66, 0.83), 1.0])
	var current := ring_at(outline, site, SEABED, 0.94, lean, 0.0)
	for i in range(1, splits.size()):
		var ratio := splits[i]
		var crown := i == splits.size() - 1
		var level := lerpf(SEABED, summit, ratio)
		var offset := lean * (1.0 - ratio)
		var lip := ring_at(outline, site, level - 0.07, 0.98, offset, ratio)
		var edge := ring_at(outline, site, level, 0.92, offset, ratio)
		connect_faces(current, lip, tone)
		connect_faces(lip, edge, tone * 1.14)
		current = edge
		if not crown:
			current = ring_at(outline, site, level + 0.065, 0.975, offset, ratio)
			connect_faces(edge, current, tone * 0.57)
	cap_column(site, current, summit, tone)
	return current

func ring_at(outline: PackedVector2Array, site: Vector2, height: float, scale: float, offset: Vector2, fraction: float) -> PackedVector3Array:
	var result := PackedVector3Array()
	for point in outline:
		var xz := site + (point - site) * scale + offset
		var slant := noise.get_noise_2dv(point * 0.65) * 0.12 * fraction
		result.push_back(Vector3(xz.x, height + slant, xz.y))
	return result

func connect_faces(lower: PackedVector3Array, upper: PackedVector3Array, tone: float) -> void:
	for i in HEX_SIDES:
		var j := (i + 1) % HEX_SIDES
		var face_tone := tone * (0.92 + 0.13 * absf(cos(i * 3.3)))
		rock.quad(lower[i], upper[i], upper[j], lower[j], Color(face_tone, face_tone, face_tone))

func cap_column(site: Vector2, rim: PackedVector3Array, summit: float, tone: float) -> void:
	var peak := Vector3(site.x, summit + 0.018, site.y)
	for i in HEX_SIDES:
		var j := (i + 1) % HEX_SIDES
		rock.triangle(peak, rim[j], rim[i], Color.WHITE * tone)
		ground.triangle(peak, rim[j], rim[i], Color.WHITE)
		var floor_a := Vector3(rim[i].x, SEABED, rim[i].z)
		var floor_b := Vector3(rim[j].x, SEABED, rim[j].z)
		ground.quad(floor_a, rim[i], rim[j], floor_b, Color.WHITE)
