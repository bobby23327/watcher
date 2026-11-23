@tool
extends Resource

@export var station: StringName
@export var waypoints: PackedVector3Array
@export_enum("Left:-1", "Right:1") var railing_side: int = 1
@export_range(1, 8, 1) var cable_count: int = 3
@export var masonry_seed: int = 400

func validate() -> void:
	assert(not station.is_empty(), "A route needs a stable station identifier.")
	assert(waypoints.size() >= 2, "A route needs two or more surveyed waypoints.")
	assert(absi(railing_side) == 1 and cable_count > 0)
	for i in waypoints.size() - 1:
		assert(waypoints[i].distance_squared_to(waypoints[i + 1]) > 0.0025, "Consecutive landings must be distinct.")
