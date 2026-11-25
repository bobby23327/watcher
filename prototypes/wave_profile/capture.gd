extends RefCounted

const OUTPUT := "res://.godot/wave-profile-comparison/"
const SETTLE_FRAMES := 8
const MIN_VISIBLE_PIXELS := 48
const CHANNEL_STEP := 8
const STAGES := {"rise": 0.32, "barrel": 0.58, "wash": 0.84}
const MIN_VISIBLE_SHARE := 0.0006

func visible_pair(bay: Node) -> bool:
	bay.strip.hide()
	var background := await snapshot(bay)
	bay.strip.show()
	bay.set_variant(bay.Variant.EXISTING, bay.FREEZE_PHASE)
	var original := await snapshot(bay)
	bay.set_variant(bay.Variant.PROFILE, bay.FREEZE_PHASE)
	var candidate := await snapshot(bay)
	var before := changed_pixels(original, background)
	var after := changed_pixels(candidate, background)
	var pixels := background.get_width() * background.get_height()
	print("Visible pixels without/with profile against hidden strip: ", before, " / ", after)
	return mini(before, after) >= maxi(MIN_VISIBLE_PIXELS, ceili(pixels * MIN_VISIBLE_SHARE))

func record(bay: Node) -> bool:
	if DirAccess.make_dir_recursive_absolute(OUTPUT) != OK:
		return reject("Cannot create the wave profile comparison directory.")
	var pose: Transform3D = bay.eye.global_transform
	bay.strip.hide()
	var background := await snapshot(bay)
	bay.strip.show()
	bay.set_variant(bay.Variant.EXISTING, bay.FREEZE_PHASE)
	var original := await snapshot(bay)
	if changed_pixels(original, background) < MIN_VISIBLE_PIXELS:
		return reject("The existing lip is not visibly contributing in the selected shot.")
	for stage in STAGES:
		bay.set_variant(bay.Variant.PROFILE, STAGES[stage])
		var replacement := await snapshot(bay)
		if changed_pixels(original, replacement) < MIN_VISIBLE_PIXELS:
			return reject("Indistinguishable profile at stage " + stage)
		if not save_pair(original, replacement, stage): return false
	bay.set_variant(bay.Variant.EXISTING, bay.FREEZE_PHASE)
	var repeat := await snapshot(bay)
	print("Frozen background control (A/A) changed pixels: ", changed_pixels(original, repeat))
	if pose != bay.eye.global_transform or bay.frozen_clock != bay.baseline.get_shader_parameter("wave_clock"):
		return reject("Camera or production wave time advanced during the comparison.")
	if changed_pixels(original, repeat) >= MIN_VISIBLE_PIXELS:
		return reject("Unstable background in frozen A/A control.")
	return true

func snapshot(bay: Node) -> Image:
	for i in SETTLE_FRAMES:
		await RenderingServer.frame_post_draw
	var image := bay.get_viewport().get_texture().get_image()
	image.convert(Image.FORMAT_RGB8)
	return image

func changed_pixels(a: Image, b: Image) -> int:
	var x := a.get_data()
	var y := b.get_data()
	var count := 0
	for i in range(0, x.size(), 3):
		var delta := maxi(absi(x[i] - y[i]), maxi(absi(x[i+1] - y[i+1]), absi(x[i+2] - y[i+2])))
		count += int(delta >= CHANNEL_STEP)
	return count

func save_pair(a: Image, b: Image, stage: String) -> bool:
	var pair := Image.create_empty(a.get_width() * 2, a.get_height(), false, Image.FORMAT_RGB8)
	var rect := Rect2i(Vector2i.ZERO, a.get_size())
	pair.blit_rect(a, rect, Vector2i.ZERO)
	pair.blit_rect(b, rect, Vector2i(a.get_width(), 0))
	if pair.save_png(OUTPUT + stage + ".png") != OK:
		return reject("Cannot write comparison for " + stage)
	print("Captured ", stage, " A/B changed pixels: ", changed_pixels(a, b), "/", a.get_width() * a.get_height())
	return true

func reject(message: String) -> bool:
	push_error(message)
	return false
