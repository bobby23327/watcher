extends "res://tests/CoastalDaylightReferences.gd"

const MOTION_ROOT := "res://.godot/painted-form/light-sweep"
const FRAME_COUNT := 72

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("The painted light sweep needs Forward+.")
		return
	if DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(MOTION_ROOT)) != OK:
		fail("Cannot create " + MOTION_ROOT)
		return
	var patrol := prepare_patrol()
	if not await stage(Preset.BREEZE): return
	patrol.Paint.enabled = false
	lens.look_at_from_position(HARBOUR_EYE, HARBOUR_TARGET)
	lens.reset_physics_interpolation()
	station.get_node("Submersion").CameraRelocated(lens)
	for tick in FRAME_COUNT:
		var hour := lerpf(8.5, 16.65, float(tick) / (FRAME_COUNT - 1))
		if clock_node.SetHour(hour) != OK:
			fail("Cannot advance the island clock.")
			return
		# Allow the temporal cloud phases and material bindings to present the new sun.
		for frame in (30 if tick == 0 else 6): await RenderingServer.frame_post_draw
		if sdr.WritePng(root, MOTION_ROOT.path_join("%03d.png" % tick)) != OK:
			fail("Cannot write light sweep frame %d." % tick)
			return
	patrol.queue_free()
	await patrol.tree_exited
	quit()
