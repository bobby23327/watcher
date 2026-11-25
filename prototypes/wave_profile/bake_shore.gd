extends RefCounted

const BED: Image = preload("res://world/weather/coastal_bed.res")
const FIRST_CELL := Vector2i(-40, 8)
const SIDE := 64
const PATH := "res://prototypes/wave_profile/shore_guide.res"
const MAX_SUITABLE_GRADE := Vector2(0.42, 0.90)

static func bake() -> Error:
	var crossings := waterline_crossings()
	if crossings.is_empty(): return ERR_INVALID_DATA
	var image := Image.create_empty(SIDE, SIDE, false, Image.FORMAT_RGBAH)
	for z in SIDE:
		for x in SIDE:
			var cell := Vector2(FIRST_CELL + Vector2i(x, z)) + Vector2(0.5, 0.5)
			image.set_pixel(x, z, shore_sample(cell, crossings))
	return ResourceSaver.save(ImageTexture.create_from_image(image), PATH, ResourceSaver.FLAG_COMPRESS)

static func sounding(center: Vector2) -> Color:
	return BED.get_pixelv(Vector2i(center + Vector2(BED.get_size()) * 0.5))

static func waterline_crossings() -> PackedVector2Array:
	var crossings := PackedVector2Array()
	# One survey-cell halo preserves contour samples at the crop boundary.
	for z in range(-1, SIDE + 1):
		for x in range(-1, SIDE + 1):
			var p := Vector2(FIRST_CELL + Vector2i(x, z)) + Vector2(0.5, 0.5)
			var h := sounding(p).a
			for delta: Vector2 in [Vector2.RIGHT, Vector2.DOWN]:
				var h1 := sounding(p + delta).a
				if (h > 0.0) != (h1 > 0.0): crossings.append(p + delta * h / (h - h1))
	return crossings

static func shore_sample(p: Vector2, crossings: PackedVector2Array) -> Color:
	var best := INF
	var nearest := Vector2.ZERO
	for crossing in crossings:
		var d2 := p.distance_squared_to(crossing)
		if d2 < best:
			best = d2
			nearest = crossing
	var bed := sounding(p)
	var wet_sign := 1.0 if bed.a <= 0.0 else -1.0
	var outward := (p - nearest).normalized() * wet_sign
	var gradient := 0.5 * Vector2(sounding(p + Vector2.RIGHT).a - sounding(p - Vector2.RIGHT).a,
		sounding(p + Vector2.DOWN).a - sounding(p - Vector2.DOWN).a)
	var sand := (1.0 - bed.g) * (1.0 - smoothstep(MAX_SUITABLE_GRADE.x, MAX_SUITABLE_GRADE.y, gradient.length()))
	return Color(wet_sign * sqrt(best), outward.x, outward.y, sand)
