extends RefCounted

const Builder := preload("mesh_builder.gd")
const DECK_LEVEL := 21.988
const FOUNDATION_RADIUS := 3.52
const APRON_RADIUS := 5.23
const PAVING := Color(0.183, 0.190, 0.183)
var paving := Builder.new()
var collision := Builder.new()

func build() -> void:
	ring(FOUNDATION_RADIUS, 4.21, 36, 0.0)
	ring(4.22, 4.94, 39, 0.42)
	ring(4.95, APRON_RADIUS, 48, 0.15)

func ring(inner: float, outer: float, count: int, phase: float) -> void:
	var gap := 0.0026
	for i in count:
		var start := TAU * (i + phase) / count
		var end := TAU * (i + 1 + phase) / count
		var a := radial(inner, start + gap)
		var b := radial(outer, start + gap)
		var c := radial(outer, end - gap)
		var d := radial(inner, end - gap)
		var tint := PAVING * (0.89 + 0.16 * sin(i * 16.1))
		paving.quad(a, d, c, b, tint)
		var points := PackedVector3Array([a,b,c,d])
		for j in points.size():
			var k := (j + 1) % points.size()
			var lower := Vector3.DOWN * 0.38
			paving.quad(points[j] + lower, points[j], points[k], points[k] + lower, tint.darkened(0.27))
		collision.quad(radial(inner, start), radial(inner, end), radial(outer, end), radial(outer, start), Color.WHITE)

func radial(radius: float, azimuth: float) -> Vector3:
	return Vector3(cos(azimuth) * radius, DECK_LEVEL, sin(azimuth) * radius)
