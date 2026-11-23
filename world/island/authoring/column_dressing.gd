extends RefCounted

const Builder := preload("mesh_builder.gd")
const FESCUE := Color(0.32, 0.225, 0.093)
const STRAW := Color(0.53, 0.405, 0.19)
const LICHEN := Color(0.13, 0.16, 0.057)
const SALT := Color(0.49, 0.51, 0.43)
const BLADE_KNEE_WEIGHT := 0.36
var flora := Builder.new(Builder.VertexData.WIND_WEIGHTED)

func scatter(site: Vector2, rim: PackedVector3Array, humidity: float, random: RandomNumberGenerator) -> void:
	var edge := random.randi_range(0, rim.size() - 1)
	var anchor := rim[edge].lerp(rim[(edge + 1) % rim.size()], random.randf_range(0.18, 0.82))
	var middle := Vector3(site.x, anchor.y + 0.055, site.y)
	if humidity > 0.05 and random.randf() < 0.54:
		lichen_patch(anchor.lerp(middle, 0.35), random)
	if humidity > -0.12 and random.randf() < 0.23:
		tussock(anchor.lerp(middle, 0.33), random)
	if random.randf() < 0.071:
		salt_spines(anchor.lerp(middle, 0.27), random)

func tussock(root: Vector3, random: RandomNumberGenerator) -> void:
	var scale := random.randf_range(0.58, 1.35)
	for blade in random.randi_range(16, 32):
		var angle := random.randf() * TAU
		var tip := Vector3(cos(angle), 0, sin(angle))
		var offset := tip * random.randf_range(0.0, 0.13) * scale
		var base := root + offset
		var wind := (Vector3(0.85, 0, -0.26) + tip * 0.85) * random.randf_range(0.12, 0.38)
		var bend := base + (wind * 0.25 + Vector3.UP * random.randf_range(0.23, 0.47)) * scale
		var end := bend + (wind + Vector3.DOWN * random.randf_range(-0.08, 0.16)) * scale
		var width := Vector3(-tip.z, 0, tip.x) * random.randf_range(0.009, 0.022) * scale
		var color := FESCUE.lerp(STRAW, random.randf() * 0.85)
		flora.quad(base - width, base + width, bend + width * 0.65, bend - width * 0.65, color.darkened(0.15),
			Vector4(0.0, 0.0, BLADE_KNEE_WEIGHT, BLADE_KNEE_WEIGHT))
		flora.triangle(bend - width * 0.65, bend + width * 0.65, end, color,
			Vector3(BLADE_KNEE_WEIGHT, BLADE_KNEE_WEIGHT, 1.0))

func lichen_patch(root: Vector3, random: RandomNumberGenerator) -> void:
	for clump in random.randi_range(4, 9):
		var heading := Vector2.from_angle(random.randf() * TAU)
		var offset := heading * random.randf_range(0.04, 0.28)
		var centre := root + Vector3(offset.x, 0.04, offset.y)
		var radius := random.randf_range(0.065, 0.21)
		var tint := LICHEN * random.randf_range(0.48, 1.18)
		for i in 6:
			var a := Vector2.from_angle(i * TAU / 6) * radius
			var b := Vector2.from_angle((i + 1) * TAU / 6) * radius
			flora.triangle(centre, centre + Vector3(b.x, -0.035, b.y), centre + Vector3(a.x, -0.035, a.y), tint)

func salt_spines(root: Vector3, random: RandomNumberGenerator) -> void:
	for shard in random.randi_range(3, 7):
		var offset := Vector3(random.randf_range(-0.13, 0.13), 0.025, random.randf_range(-0.14, 0.14))
		var height := random.randf_range(0.027, 0.081)
		flora.tube(root + offset, root + offset + Vector3.UP * height, height * 0.38, SALT, 4)
