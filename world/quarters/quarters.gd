extends Node3D

enum Weather { BLUE_HOUR, SQUALL, DEAD_CALM }

@export var coffee_surface: MeshInstance3D


func _ready() -> void:
	assert(is_instance_valid(coffee_surface), "The quarters require their coffee surface.")
	assert(coffee_surface.material_override is ShaderMaterial, "The coffee requires its liquid shader.")


func set_weather(state: int) -> void:
	assert(state in Weather.values(), "Unknown weather for the tower quarters.")
	var liquid := coffee_surface.material_override as ShaderMaterial
	liquid.set_shader_parameter(&"resonating", state == Weather.DEAD_CALM)
