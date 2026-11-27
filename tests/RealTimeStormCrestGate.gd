extends "res://tests/PatrolFrameAudit.gd"

const MASK_CAPTURE = preload("res://tests/CrestMaskCapture.gd")
const LEGACY_RESET_GAP := 0.65
var mask_probe := MASK_CAPTURE.new()
var evidence: Array[Dictionary] = []
var boundary_clock := 0.0
var boundary_physics := 0

func choose_case() -> bool:
	if not super.choose_case(): return false
	if scenario != LoadCase.FAST: return fail("The real-time storm gate requires --case=fast.")
	if counters.UsesFixedFrameClock():
		return fail("The storm crest gate requires the real-time game clock.")
	return true

func drive_case(i: int) -> bool:
	boundary_clock = water.get_shader_parameter("wave_clock")
	boundary_physics = Engine.get_physics_frames()
	return super.drive_case(i)

func record_frame(i: int, wall: float, drawn_usec: int) -> void:
	super.record_frame(i, wall, drawn_usec)
	if wall == 0: return
	var clock: float = water.get_shader_parameter("wave_clock")
	var domain: Vector4 = water.get_shader_parameter("crest_front_domain")
	var delta := clock - boundary_clock
	var row := {"frame":i, "wave_delta":delta, "physics_ticks":Engine.get_physics_frames() - boundary_physics,
		"reset":reset_reason(delta, domain.w), "coverage":domain.w,
		"tip_pixels":MASK_CAPTURE.tip_pixels(crests.multimesh, domain)}
	if crests.has_method("GetSurveyWork"):
		var work: Vector3i = crests.GetSurveyWork()
		row.spatial_probes = work.x
		row.births = work.y
		row.observed_ridges = work.z
	evidence.append(row)
	mask_probe.request(i, water.get_shader_parameter("crest_front_field"))

func reset_reason(delta: float, reach: float) -> String:
	if crests.has_method("GetResetReason"): return crests.GetResetReason()
	# The before build exposes its warmup through the production domain even on the first measured frame.
	if reach > 0.0: return "None"
	return "LegacyGap" if delta > LEGACY_RESET_GAP else "LegacyOther"

func write_capture(end_totals: Dictionary) -> bool:
	if not super.write_capture(end_totals): return false
	finish_gate.call_deferred()
	return false

func finish_gate() -> void:
	await mask_probe.wait_for_frames(records.size())
	if not mask_probe.error_message.is_empty():
		fail(mask_probe.error_message)
		return
	var status := write_evidence()
	await release_patrol()
	if status != OK:
		fail("Every measured storm frame requires a visible crest and R8 signal at a rolling tip.")
		return
	quit()

func write_evidence() -> Error:
	var masks := FileAccess.open(output.path_join("crest-masks.r8"), FileAccess.WRITE)
	var json := FileAccess.open(output.path_join("crest-evidence.json"), FileAccess.WRITE)
	if masks == null or json == null: return ERR_CANT_CREATE
	var no_crests := 0
	var no_mask := 0
	var column := header.find("crest_instances")
	for i in records.size():
		var row := evidence[i]
		row.tip_peak_r8 = mask_probe.tip_peak(i, row.tip_pixels)
		row.instances = int(records[i][column])
		if row.instances == 0: no_crests += 1
		if row.tip_peak_r8 == 0: no_mask += 1
		if not masks.store_buffer(mask_probe.images[i]): return ERR_FILE_CANT_WRITE
	if not json.store_string(JSON.stringify(evidence)): return ERR_FILE_CANT_WRITE
	print("REALTIME_STORM_CREST_GATE frames=", records.size(), " zero_visible_frames=", no_crests, " zero_tip_mask_frames=", no_mask)
	return OK if no_crests == 0 and no_mask == 0 else FAILED
