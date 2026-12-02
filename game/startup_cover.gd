extends CanvasLayer

const SECONDS_PER_MINUTE := 60

@onready var elapsed: Label = %Elapsed
@onready var status: Label = %Status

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
