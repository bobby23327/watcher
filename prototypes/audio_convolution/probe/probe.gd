extends Node

const SAMPLE_RATE := 48_000
const BLOCK_SIZE := 512
const PULSE_FRAMES := 4 * BLOCK_SIZE
const FIRST_REFLECTION := BLOCK_SIZE + 288
const CALLBACK_BUDGET_US := 1500
const SILENT_THRESHOLD := 0.005
const TONE_PERIOD_FRAMES := 64
const BEFORE_STALL_SECONDS := 1.0
const STALL_MSEC := 50
const NATIVE_EFFECT := &"WatcherRoomConvolution"
const PROBE_BUS := &"ConvolutionProbe"
const TEST_SECONDS := 4.5
const MONITOR_LEVEL_DB := -30.0

var _output_dir := "user://audio-convolution"

func _ready() -> void:
	call_deferred("_run")

func _run() -> void:
	if AudioServer.get_mix_rate() != SAMPLE_RATE or not ClassDB.class_exists(NATIVE_EFFECT):
		_fail("The native effect and a 48 kHz mixer are required.")
		return
	AudioServer.set_bus_volume_db(0, MONITOR_LEVEL_DB)
	if not _prepare_output():
		return
	var impulse := await _capture(_native(), _test_signal(false), 0.8)
	if not _verify_impulse(impulse.pcm) or not _write_pcm("native_impulse.wav", impulse.pcm):
		return
	if not await _compare_footsteps():
		return
	var check_stall := AudioServer.get_driver_name() == "WASAPI"
	var stress := await _capture(_native(), _test_signal(true), TEST_SECONDS, check_stall)
	var verified := _verify_benchmark(stress) and (not check_stall or _verify_stall(stress))
	if not _write_stats(stress, check_stall, verified) or not verified:
		return
	print("Watcher audio convolution probe passed. ", JSON.stringify(stress.timings))
	# Give the mixer time to retire stopped WAV playbacks before unloading the extension.
	await get_tree().create_timer(0.16).timeout
	get_tree().quit()

func _native() -> AudioEffect:
	return ClassDB.instantiate(NATIVE_EFFECT) as AudioEffect

func _compare_footsteps() -> bool:
	var source := load("res://stone_left.wav") as AudioStreamWAV
	if source == null:
		return _fail("Missing the Watcher stone step source.")
	var native := await _capture(_native(), source, 1.0)
	var reference := AudioEffectReverb.new()
	reference.dry = 0.85
	reference.wet = 0.42
	reference.room_size = 0.36
	reference.damping = 0.70
	reference.predelay_msec = 16.7
	var parametric := await _capture(reference, source, 1.0)
	if _onset(native.pcm) < 0 or _onset(parametric.pcm) < 0:
		return _fail("The same stone step must be audible in both comparison takes.")
	return _write_pcm("native_stone.wav", native.pcm) and _write_pcm("parametric_stone.wav", parametric.pcm)

func _capture(effect: AudioEffect, source: AudioStreamWAV, duration: float, stall := false) -> Dictionary:
	var bus := _add_probe_bus(effect)
	var recorder := AudioEffectCapture.new()
	recorder.buffer_length = duration + 0.8
	AudioServer.add_bus_effect(bus, recorder)
	var player := AudioStreamPlayer.new()
	player.stream = source
	player.bus = PROBE_BUS
	add_child(player)
	var instance := AudioServer.get_bus_effect_instance(bus, 0)
	await get_tree().create_timer(0.05).timeout
	recorder.clear_buffer()
	var start_frame := recorder.get_pushed_frames()
	player.play()
	var stall_begin := 0
	var stall_end := 0
	if stall:
		await get_tree().create_timer(BEFORE_STALL_SECONDS).timeout
		stall_begin = recorder.get_pushed_frames() - start_frame
		OS.delay_msec(STALL_MSEC)
		stall_end = recorder.get_pushed_frames() - start_frame
	var elapsed := BEFORE_STALL_SECONDS + STALL_MSEC / 1000.0 if stall else 0.0
	await get_tree().create_timer(duration - elapsed).timeout
	var pcm := recorder.get_buffer(recorder.get_frames_available())
	var timings: Dictionary = instance.call("timing_snapshot") if instance.has_method("timing_snapshot") else {}
	player.stop()
	player.queue_free()
	AudioServer.remove_bus(bus)
	return {"pcm": pcm, "timings": timings, "stall_begin": stall_begin, "stall_end": stall_end,
		"dropped": recorder.get_discarded_frames()}

func _add_probe_bus(effect: AudioEffect) -> int:
	var bus := AudioServer.bus_count
	AudioServer.add_bus()
	AudioServer.set_bus_name(bus, PROBE_BUS)
	AudioServer.set_bus_send(bus, &"Master")
	AudioServer.add_bus_effect(bus, effect)
	return bus

func _test_signal(held: bool) -> AudioStreamWAV:
	var stream := AudioStreamWAV.new()
	var data := PackedByteArray()
	data.resize(PULSE_FRAMES * 2)
	if held:
		for frame in PULSE_FRAMES:
			var phase := TAU * float(frame % TONE_PERIOD_FRAMES) / TONE_PERIOD_FRAMES
			data.encode_s16(frame * 2, roundi(16_384 * sin(phase)))
		stream.loop_mode = AudioStreamWAV.LOOP_FORWARD
		stream.loop_end = PULSE_FRAMES
	else:
		data.encode_s16(0, 16_384)
	stream.format = AudioStreamWAV.FORMAT_16_BITS
	stream.mix_rate = SAMPLE_RATE
	stream.data = data
	return stream

func _onset(pcm: PackedVector2Array) -> int:
	for i in pcm.size():
		if absf(pcm[i].x) > SILENT_THRESHOLD:
			return i
	return -1

func _verify_impulse(pcm: PackedVector2Array) -> bool:
	var onset := _onset(pcm)
	if onset < 0 or onset + FIRST_REFLECTION >= pcm.size():
		return _fail("Missing the captured native dry impulse or first reflection.")
	var expected_ratio := 0.36 * 0.42 / 0.85
	var reflected := pcm[onset + FIRST_REFLECTION].x
	if absf(reflected / pcm[onset].x - expected_ratio) > 0.012:
		return _fail("The captured native reflection differs from the expected gain or sample position.")
	return true

func _verify_benchmark(take: Dictionary) -> bool:
	var timing: Dictionary = take.timings
	if take.dropped != 0 or timing.callbacks < 300 or timing.p99_us > CALLBACK_BUDGET_US:
		return _fail("Native callback budget or capture failed: " + JSON.stringify(timing))
	return true

func _verify_stall(take: Dictionary) -> bool:
	var pcm: PackedVector2Array = take.pcm
	var start: int = take.stall_begin
	var end: int = take.stall_end
	if take.dropped != 0 or start <= 0 or end - start < 3 * BLOCK_SIZE or end > pcm.size():
		return _fail("Incomplete 50 ms stall capture. Frames %d–%d of %d, discarded %d." %
			[start, end, pcm.size(), take.dropped])
	var minimum := SILENT_THRESHOLD * TONE_PERIOD_FRAMES
	for i in range(start, end - TONE_PERIOD_FRAMES + 1, TONE_PERIOD_FRAMES):
		var magnitude_sum := Vector2.ZERO
		for frame in range(i, i + TONE_PERIOD_FRAMES):
			magnitude_sum += pcm[frame].abs()
		if magnitude_sum.x < minimum or magnitude_sum.y < minimum:
			return _fail("Missing continuous probe signal during the main-thread stall.")
	return true

func _prepare_output() -> bool:
	var args := OS.get_cmdline_user_args()
	if args.size() == 2 and args[0] == "--evidence":
		_output_dir = args[1]
	elif not args.is_empty():
		return _fail("Usage: -- --evidence <directory>")
	if DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(_output_dir)) != OK:
		return _fail("Cannot create the evidence folder: " + _output_dir)
	return true

func _write_pcm(file: String, pcm: PackedVector2Array) -> bool:
	var stream := AudioStreamWAV.new()
	var bytes := PackedByteArray()
	bytes.resize(pcm.size() * 4)
	for i in pcm.size():
		bytes.encode_s16(i * 4, roundi(clampf(pcm[i].x, -1, 1) * 32_767))
		bytes.encode_s16(i * 4 + 2, roundi(clampf(pcm[i].y, -1, 1) * 32_767))
	stream.stereo = true
	stream.format = AudioStreamWAV.FORMAT_16_BITS
	stream.mix_rate = SAMPLE_RATE
	stream.data = bytes
	if stream.save_to_wav(_output_dir.path_join(file)) != OK:
		return _fail("Cannot save comparison PCM: " + file)
	return true

func _write_stats(take: Dictionary, stall_tested: bool, verified: bool) -> bool:
	var report := {
		"engine": Engine.get_version_info().string, "driver": AudioServer.get_driver_name(),
		"mix_rate": AudioServer.get_mix_rate(), "convolution_hop": BLOCK_SIZE,
		"stall_ms": STALL_MSEC if stall_tested else 0, "stall_frames": take.stall_end - take.stall_begin,
		"stall_tested": stall_tested, "verified": verified, "discarded_frames": take.dropped,
		"native_callback": take.timings,
	}
	var output := FileAccess.open(_output_dir.path_join("timings.json"), FileAccess.WRITE)
	if output == null:
		return _fail("Cannot save live callback timings.")
	output.store_string(JSON.stringify(report, "\t") + "\n")
	return true

func _fail(message: String) -> bool:
	push_error(message)
	get_tree().quit(1)
	return false
