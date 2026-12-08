extends "res://tests/CoastalDaylightReferences.gd"

const MATERIAL_CAPTURES := "res://.godot/painted-form/"
const SLIDE_METRES := 7.0
const BOAT_STATION := Vector2(24.0, 211.0)
const HELM_PITCH := -0.53
enum HandSource { CARRY, RELAXED, SWIM, SHIELD, BRACE, SUPPORT, DEVICE, TRANSFER }

func run() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 2 or args[0] not in ["before", "after"] or args[1] not in ["coast", "boat"]:
		fail("Pass -- before|after coast|boat.")
		return
	if RenderingServer.get_rendering_device() == null:
		fail("Object material references require Forward+.")
		return
	directory = MATERIAL_CAPTURES.path_join(args[0])
	if DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(directory)) != OK:
		fail("Cannot create " + directory)
		return
	if args[1] == "boat":
		if not await capture_boat(args[0] == "after"): return
	else:
		var patrol := prepare_patrol()
		if not await capture_coast(patrol): return
		patrol.queue_free()
		await patrol.tree_exited
	quit()

func capture_coast(patrol: Node) -> bool:
	if not await stage(Preset.BREEZE): return false
	if not await shoot("arch-morning", 8.5, HARBOUR_EYE, HARBOUR_TARGET): return false
	if not await shoot("arch-noon", 12.0, HARBOUR_EYE, HARBOUR_TARGET): return false
	patrol.Paint.enabled = false
	if not await shoot("arch-noon-material", 12.0, HARBOUR_EYE, HARBOUR_TARGET): return false
	var right := lens.global_basis.x * SLIDE_METRES
	if not await shoot("arch-slide-material", 12.0, HARBOUR_EYE + right, HARBOUR_TARGET + right): return false
	patrol.Paint.enabled = true
	if not await shoot("island-noon", 12.0, SEA_EYE, SEA_TARGET): return false
	if not await shoot("arch-evening", 16.65, HARBOUR_EYE, HARBOUR_TARGET): return false
	if not await shoot("island-sunset", 16.65, EAST_EYE, EAST_TARGET): return false
	if not await stage(Preset.SQUALL): return false
	return await shoot("arch-squall", 12.0, HARBOUR_EYE, HARBOUR_TARGET)

func capture_boat(verify_bindings: bool) -> bool:
	var save_path := directory.path_join("capture-voyage-%d.json" % OS.get_process_id())
	var patrol := create_patrol(ProjectSettings.globalize_path(save_path))
	var voyage: Node = patrol.Voyage
	voyage.set_physics_process(false)
	var boat: RigidBody3D = voyage.Boat
	boat.freeze = true
	if not await stage(Preset.BREEZE): return false
	if clock_node.SetHour(12.0) != OK: return fail("Cannot set the helm light.")
	if not await board_launch(patrol.Player, boat, voyage): return false
	if not await capture_lens("helm-noon"): return false
	if not valid_helm_view(patrol.Player, boat): return false
	if verify_bindings and not check_receivers(boat, patrol.Player): return false
	patrol.Paint.enabled = false
	if not await capture_lens("helm-noon-material"): return false
	var berth := boat.global_position
	boat.Tie(berth + 11.0 * Vector3.RIGHT, boat.global_rotation.y)
	station.get_node("Submersion").CameraRelocated(lens)
	if not await capture_lens("helm-slide-material"): return false
	boat.Tie(berth, boat.global_rotation.y)
	patrol.Paint.enabled = true
	if not await capture_hull(boat, patrol): return false
	patrol.queue_free()
	await patrol.tree_exited
	if FileAccess.file_exists(save_path) and DirAccess.remove_absolute(save_path) != OK:
		return fail("Cannot release the reference voyage.")
	return true

func board_launch(player: Node3D, boat: RigidBody3D, voyage: Node) -> bool:
	var surface_y: float = station.Ocean.Sea.SampleRenderedHeight(BOAT_STATION)
	boat.Tie(Vector3(BOAT_STATION.x, surface_y, BOAT_STATION.y), 0.0)
	player.TakeHelm(boat.Seat, boat.global_rotation.y, HELM_PITCH)
	# A real voyage tick refreshes the chart bearing and the player interaction context.
	voyage.set_physics_process(true)
	await physics_frame
	await physics_frame
	voyage.set_physics_process(false)
	player.SetControlled(true, false)
	player.set_process_unhandled_input(false)
	lens = player.Lens
	lens.make_current()
	station.get_node("Submersion").CameraRelocated(lens)
	if player.get_parent() != boat.Seat: return fail("The patrol player must be seated at the helm.")
	var keeper := player.get_node("Keeper")
	for frame in 180:
		await RenderingServer.frame_post_draw
		if keeper.SourceOf(0) == HandSource.DEVICE and keeper.SourceOf(1) == HandSource.DEVICE: return true
	return fail("Hands failed to take the helm. Control: %s, hand states: %s / %s." % [
			player.HasControlInput, keeper.SourceOf(0), keeper.SourceOf(1)])

func valid_helm_view(player: Node, boat: Node) -> bool:
	var callsign: Label3D = boat.BearingReceiver.get_node("Callsign")
	var bearing: Label3D = boat.BearingReceiver.get_node("RelativeDegrees")
	if callsign.text.is_empty() or bearing.text.is_empty():
		return fail("The cockpit reference requires a working callsign and relative bearing.")
	var skeleton: Skeleton3D = player.get_node("Keeper/Model/Skeleton3D")
	var bounds := Rect2(Vector2.ZERO, Vector2(FRAME_SIZE)).grow(-16.0)
	for hand: String in ["HandL", "HandR"]:
		var index := skeleton.find_bone(hand)
		if index < 0: return fail("Missing keeper wrist joint " + hand)
		var grasp := skeleton.get_node(hand + "Attachment/Grip") as Node3D
		var wrist := grasp.get_global_transform_interpolated().origin
		var pixel := lens.unproject_position(wrist)
		if lens.is_position_behind(wrist) or not bounds.has_point(pixel):
			return fail("The actual %s must be inside the cockpit frame, at %s." % [hand, pixel])
		print("Helm ", hand, " at ", pixel)
	print("Displayed bearing ", callsign.text, " ", bearing.text)
	return true

func check_receivers(boat: Node, player: Node) -> bool:
	var deck := boat.get_node("Deck")
	var finishes := {
		"limestone": find_finish(station, "limestone.gdshader"),
		"dashboard": find_finish(deck, "cabin_enamel.gdshader"),
		"hull": find_finish(deck, "boat_plating.gdshader"),
		"glove": find_finish(player.get_node("Keeper/Model"), "keeper_finish.gdshader", true)
	}
	var expected: Vector3 = clock_node.SunDirection()
	var cascade: Texture2D
	for label: String in finishes:
		var finish: ShaderMaterial = finishes[label]
		if not finish: return fail("Could not find the active surface for " + label)
		var direction: Variant = finish.get_shader_parameter("solar_direction")
		if not direction is Vector3 or not expected.is_equal_approx(direction):
			return fail("Missing live solar direction on %s: %s, expected %s." % [label, direction, expected])
		var shadow := finish.get_shader_parameter("sea_cloud_later") as Texture2D
		if not shadow or finish.get_shader_parameter("sea_cloud_active") != 1.0:
			return fail("The daytime cloud projection is unbound on " + label)
		if cascade and shadow != cascade:
			return fail("Surface samples a different sky on " + label)
		cascade = shadow
	print("Active limestone, dashboard, hull and glove share the clock sun and cloud projection.")
	return true

func find_finish(owner_node: Node, shader_name: String, leather := false) -> ShaderMaterial:
	for instance: MeshInstance3D in owner_node.find_children("*", "MeshInstance3D", true, false):
		if not instance.mesh: continue
		for slot in instance.mesh.get_surface_count():
			var material := instance.get_active_material(slot) as ShaderMaterial
			if not material or not material.shader or material.shader.resource_path.get_file() != shader_name:
				continue
			if not leather or material.get_shader_parameter("spatial_leather") == true:
				return material
	return null

func capture_hull(boat: RigidBody3D, patrol: Node) -> bool:
	lens = Camera3D.new()
	lens.fov = 54.0
	lens.compositor = patrol.BaseCompositor
	patrol.add_child(lens)
	lens.make_current()
	return await shoot("hull-quarter", 12.0, boat.to_global(Vector3(8, 4.5, 7)),
			boat.to_global(Vector3(0, 1, 0)))
