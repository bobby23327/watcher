@tool
extends SubViewport

const MINIMUM_REFLECTION := 0.02
const REFLECTION_SCALE := 0.5

@onready var _mirror: Camera3D = $MirrorCamera


func update_from(observer: Camera3D, surface: ShaderMaterial, amount: float) -> void:
	var active := is_instance_valid(observer) and amount > MINIMUM_REFLECTION
	if not active or observer.global_position.y < 0.05:
		render_target_update_mode = SubViewport.UPDATE_DISABLED
		surface.set_shader_parameter("mirror_visibility", 0.0)
		return
	var target := get_parent().get_viewport() as Viewport
	size = Vector2i((target.get_visible_rect().size * REFLECTION_SCALE).ceil()).max(Vector2i(2,2))
	if world_3d != target.find_world_3d():
		world_3d = target.find_world_3d()
	_update_camera(observer)
	render_target_update_mode = SubViewport.UPDATE_ALWAYS
	var clip_from_world := _mirror.get_camera_projection() * Projection(_mirror.global_transform.affine_inverse())
	surface.set_shader_parameter("mirror_view", get_texture())
	surface.set_shader_parameter("mirror_projection", clip_from_world)
	surface.set_shader_parameter("mirror_visibility", amount)


func _update_camera(observer: Camera3D) -> void:
	var origin := observer.global_position
	origin.y = -origin.y
	var forward := -observer.global_basis.z
	var up := observer.global_basis.y
	forward.y = -forward.y
	up.y = -up.y
	_mirror.fov = observer.fov
	_mirror.near = observer.near
	_mirror.far = observer.far
	_mirror.keep_aspect = observer.keep_aspect
	_mirror.look_at_from_position(origin, origin+forward, up)
