extends SceneTree

const PLAYER := preload("res://game/player.tscn")
const HEAD_MOUNT := "Keeper/Model/Skeleton3D/HeadMount/"
const MINIMUM_SHADOW_PIXELS := 40
const MINIMUM_SHADOW_DELTA := 0.12


func _initialize() -> void:
	verify.call_deferred()


func verify() -> void:
	var player := PLAYER.instantiate() as Node3D
	root.add_child(player)
	player.process_mode = Node.PROCESS_MODE_DISABLED
	var lens := player.get_node("Lens") as Camera3D
	var head := player.get_node(HEAD_MOUNT + "Head/keeper_head") as MeshInstance3D
	var hat := player.get_node(HEAD_MOUNT + "SouWester/keeper_hat") as MeshInstance3D
	var shadow := player.get_node(HEAD_MOUNT + "Head/HeadShadow") as MeshInstance3D
	if not verify_layers(lens, head, hat, shadow): return
	var indices: PackedInt32Array = shadow.mesh.surface_get_arrays(0)[Mesh.ARRAY_INDEX]
	var triangles := indices.size() / 3
	print("First-person head caster: %d triangles across %d surface." % [triangles, shadow.mesh.get_surface_count()])
	if DisplayServer.get_name() == "headless":
		quit()
		return
	await verify_shadow(lens, shadow, head.layers)


func verify_layers(lens: Camera3D, head: MeshInstance3D, hat: MeshInstance3D, shadow: MeshInstance3D) -> bool:
	if (lens.cull_mask & (head.layers | hat.layers)) != 0:
		return fail("The first-person camera includes the visible head or hat mesh.")
	if (lens.cull_mask & shadow.layers) == 0:
		return fail("The first-person camera excluded the head shadow caster.")
	if shadow.cast_shadow != GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY:
		return fail("The head shadow caster must only draw in shadow passes.")
	if shadow.mesh.get_surface_count() != 1:
		return fail("The head and hat shadow must use one surface.")
	return true


func verify_shadow(lens: Camera3D, shadow: MeshInstance3D, hidden_layer: int) -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("The shadow pixel check requires a Forward+ graphics device.")
		return
	stage(lens, shadow)
	var present := await capture()
	var draws_with_head := root.get_render_info(Viewport.RENDER_INFO_TYPE_SHADOW, Viewport.RENDER_INFO_DRAW_CALLS_IN_FRAME)
	shadow.layers = hidden_layer
	var absent := await capture()
	var draws_without_head := root.get_render_info(Viewport.RENDER_INFO_TYPE_SHADOW, Viewport.RENDER_INFO_DRAW_CALLS_IN_FRAME)
	var pixels := shadow_pixels(present, absent)
	if pixels < MINIMUM_SHADOW_PIXELS:
		fail("The head shadow darkened only %d pixels in the player camera." % pixels)
		return
	if draws_with_head != draws_without_head + 1:
		fail("Expected one added shadow draw, got %d → %d for %d darker pixels." % [draws_without_head, draws_with_head, pixels])
		return
	print("First-person head shadow: %d darker pixels, one shadow draw (before %d, after %d)." % [pixels, draws_without_head, draws_with_head])
	quit()


func stage(lens: Camera3D, shadow: MeshInstance3D) -> void:
	root.hdr_output_requested = false
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	for geometry: GeometryInstance3D in lens.get_parent().find_children("*", "GeometryInstance3D", true, false):
		if geometry != shadow: geometry.hide()
	for light: Light3D in lens.get_parent().find_children("*", "Light3D", true, false):
		light.hide()
	lens.position = Vector3(0, 1.58, -0.065)
	lens.rotation_degrees = Vector3(-28, 0, 0)
	lens.make_current()
	var floor_mesh := PlaneMesh.new()
	floor_mesh.size = Vector2(20, 20)
	var floor := MeshInstance3D.new()
	floor.mesh = floor_mesh
	floor.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	root.add_child(floor)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-42, 0, 0)
	sun.shadow_enabled = true
	sun.directional_shadow_mode = DirectionalLight3D.SHADOW_ORTHOGONAL
	sun.directional_shadow_max_distance = 12.0
	root.add_child(sun)


func capture() -> Image:
	for frame in 6:
		await RenderingServer.frame_post_draw
	return root.get_texture().get_image()


func shadow_pixels(present: Image, absent: Image) -> int:
	var pixels := 0
	for y in present.get_height():
		for x in present.get_width():
			if absent.get_pixel(x, y).get_luminance() - present.get_pixel(x, y).get_luminance() > MINIMUM_SHADOW_DELTA:
				pixels += 1
	return pixels


func fail(message: String) -> bool:
	push_error(message)
	quit(1)
	return false
