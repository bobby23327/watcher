extends Node3D

enum Weather { DUSK, STORM, ANOMALY }

@onready var _buoy := $WarningBuoy as Node3D
@onready var _bridge := $HydrophoneCantilever as Node3D
@onready var _station := $DieselStation as Node3D


func configure_ocean(surface: Node3D) -> void:
	if not is_instance_valid(surface) or not surface.has_method(&"sample_height"):
		push_error("The harbour requires an ocean surface with sample_height(world_xz).")
		return
	_buoy.bind_height_sampler(Callable(surface, &"sample_height"))


func set_weather(mode: int) -> void:
	if not Weather.values().has(mode):
		push_error("Unsupported harbour weather mode %s" % mode)
		return
	_bridge.set_storm(mode == Weather.STORM)
	_bridge.show_salt(mode == Weather.ANOMALY)
	_station.set_storm(mode == Weather.STORM)
	_station.set_dead_calm(mode == Weather.ANOMALY)
