extends Node3D

enum Weather { DUSK, STORM, ANOMALY }

func set_weather(mode: int) -> void:
	assert(mode in Weather.values(), "Unknown island weather state.")
	$ColumnarBasalt.set_instance_shader_parameter(&"anomaly", 1.0 if mode == Weather.ANOMALY else 0.0)
