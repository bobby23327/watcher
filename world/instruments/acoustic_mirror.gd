@tool
extends Node3D

@export_range(-25.0, 10.0, 0.25, "degrees") var depression_degrees: float = -7.0:
	set(value):
		depression_degrees = value
		if is_node_ready():
			cradle.rotation.x = deg_to_rad(value)

@onready var cradle: Node3D = $AzimuthAndDepression
@onready var salt_bloom: Node3D = $AzimuthAndDepression/SaltBloom


func _ready() -> void:
	cradle.rotation.x = deg_to_rad(depression_degrees)


func set_salt_bloom(active: bool) -> void:
	salt_bloom.visible = active
