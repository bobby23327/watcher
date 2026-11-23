extends RefCounted

const ISLAND_RADII := Vector2(31.0, 21.5)
const PATH_HALF_WIDTH := 1.04
const ROCK_UNDER_TREAD := 0.29
const PAD_CLEARANCE := 0.105
const ROUTES := [
	preload("../routes/north.tres"), preload("../routes/west.tres"), preload("../routes/east.tres"),
	preload("../routes/south.tres"), preload("../routes/dock.tres")
]

# A pad describes its x/z centre, half extents and finished walking elevation.
const STATION_PADS := [
	[Vector2(0, 0), Vector2(4.8, 5.1), 22.0],
	[Vector2(-2.2, -14.7), Vector2(8.25, 3.7), 18.0],
	[Vector2(-24.5, 2), Vector2(0.9, 1.6), 15.0],
	[Vector2(23, -2), Vector2(3.6, 3.75), 19.0],
	[Vector2(8, 13), Vector2(4.6, 3.25), 13.0],
	[Vector2(2, 21.1), Vector2(1.5, 1.05), 2.0]
]

static func horizontal(point: Vector3) -> Vector2:
	return Vector2(point.x, point.z)

static func footprint_radius(point: Vector2) -> float:
	var scaled := point / ISLAND_RADII
	var theta := scaled.angle()
	var outline := 1.0 + 0.035 * sin(theta * 5 + 1.2) + 0.055 * sin(theta * 3 - 0.45)
	outline += 0.028 * cos(theta * 8 + 0.2) + 0.018 * sin(theta * 13)
	return scaled.length() / outline

static func under_west_bridge(point: Vector2) -> bool:
	return point.x < -25.0 and absf(point.y - 2.0) < 3.2

static func pad_edge(point: Vector2, pad: Array) -> float:
	var delta: Vector2 = (point - Vector2(pad[0])).abs() - Vector2(pad[1])
	return maxf(delta.x, delta.y)

static func local_surface(point: Vector2, elevation: float) -> float:
	for pad: Array in STATION_PADS:
		var distance := pad_edge(point, pad)
		var influence := 1.0 - smoothstep(0.1, 2.2, distance)
		elevation = lerpf(elevation, float(pad[2]) - PAD_CLEARANCE, influence)
	return carve_routes(point, elevation)

static func closest_route_grade(point: Vector2) -> Vector2:
	var solution := Vector2(INF, 0.0)
	for profile in ROUTES:
		var route: PackedVector3Array = profile.waypoints
		for i in route.size() - 1:
			var a := horizontal(route[i])
			var b := horizontal(route[i + 1])
			var fraction := clampf((point - a).dot(b - a) / (b - a).length_squared(), 0, 1)
			var offset := point.distance_to(a.lerp(b, fraction))
			if offset < solution.x:
				solution = Vector2(offset, lerpf(route[i].y, route[i + 1].y, fraction))
	return solution

static func carve_routes(point: Vector2, elevation: float) -> float:
	var grade := closest_route_grade(point)
	var blend := smoothstep(PATH_HALF_WIDTH + 0.42, PATH_HALF_WIDTH + 2.15, grade.x)
	return lerpf(grade.y - ROCK_UNDER_TREAD, elevation, blend)

static func reserved_surface(point: Vector2) -> bool:
	for pad: Array in STATION_PADS:
		if pad_edge(point, pad) < 0.75:
			return true
	for profile in ROUTES:
		var route: PackedVector3Array = profile.waypoints
		for i in route.size() - 1:
			var closest := Geometry2D.get_closest_point_to_segment(point, horizontal(route[i]), horizontal(route[i + 1]))
			if point.distance_to(closest) < PATH_HALF_WIDTH + 0.65:
				return true
	return false
