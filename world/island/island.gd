extends Node3D

enum Weather { DUSK, STORM, ANOMALY }

const DUSK_BREEZE := 0.16
const WIND_FRACTION := {
	Weather.DUSK: DUSK_BREEZE,
	Weather.STORM: 1.0,
	Weather.ANOMALY: 0.0
}

@export_range(0.0, 0.65, 0.01, "suffix:m") var storm_cable_sway := 0.24
@export_range(0.0, 0.65, 0.01, "suffix:m") var storm_grass_bend := 0.19

func _ready() -> void:
	set_weather(Weather.DUSK)

func set_weather(mode: int) -> void:
	assert(mode in Weather.values(), "Unknown island weather state.")
	var wind: float = WIND_FRACTION[mode]
	$ColumnarBasalt.set_instance_shader_parameter(&"anomaly", 1.0 if mode == Weather.ANOMALY else 0.0)
	$FescueLichenAndSalt.set_instance_shader_parameter(&"wind_travel", wind * storm_grass_bend)
	for route in $ServiceRoutes.get_children():
		var cables: MeshInstance3D = route.get_node(^"PowerCables")
		cables.set_instance_shader_parameter(&"wind_travel", wind * storm_cable_sway)
