extends CanvasLayer

const SECONDS_PER_MINUTE := 60

@onready var elapsed: Label = %Elapsed
@onready var status: Label = %Status
@onready var shader_status: Label = %ShaderStatus

var started_at := Time.get_ticks_msec()
var shown_seconds := 0

func _process(_delta: float) -> void:
	@warning_ignore("integer_division")
	var seconds := (Time.get_ticks_msec() - started_at) / 1000
	if seconds == shown_seconds:
		return
	shown_seconds = seconds
	@warning_ignore("integer_division")
	elapsed.text = "%02d:%02d" % [seconds / SECONDS_PER_MINUTE, seconds % SECONDS_PER_MINUTE]

func show_phase(label: StringName) -> void:
	status.text = label

func show_surface_progress(completed: int, total: int) -> void:
	status.text = tr(&"UI_STARTUP_PIPELINES") % [completed, total]
	show_project_warmup(completed < total)

func show_native_status(active: bool) -> void:
	elapsed.visible = not active
	set_process(not active)

func show_project_warmup(pending: bool) -> void:
	var label := "UI_STARTUP_SHADER_WARMUP" if pending else "UI_STARTUP_SHADER_WARMUP_READY"
	if shader_status.text == label:
		return
	shader_status.text = label
	shader_status.show()
