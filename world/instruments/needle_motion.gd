extends Node3D

enum Weather { TWILIGHT, STORM, ANOMALY }

@export_group("Calibration train")
@export_range(0.0, 1.5, 0.01, "radians_as_degrees") var outer_rate: float = 0.19
@export_range(0.0, 1.5, 0.01, "radians_as_degrees") var middle_rate: float = 0.29
@export_range(0.0, 1.5, 0.01, "radians_as_degrees") var inner_rate: float = 0.43
@export_range(0.0, 8.0, 0.1, "suffix:s") var fault_pause: float = 2.8
@export_range(0.05, 1.0, 0.01) var reverse_ratio: float = 0.42
@export_group("Wind cups and warning beacon")
@export_range(0.0, 20.0, 0.1) var breeze_rate: float = 3.6
@export_range(0.0, 40.0, 0.1) var gale_rate: float = 13.0
@export_range(0.1, 8.0, 0.1, "suffix:s") var beacon_period: float = 2.0

@onready var calibration_head: Node3D = $CalibrationHead
@onready var outer_axle: Node3D = %OuterAxle
@onready var middle_axle: Node3D = %MiddleAxle
@onready var inner_axle: Node3D = %InnerAxle
@onready var cups: Node3D = %WindCups
@onready var beacon: Node3D = %BeaconFilament
@onready var corona: Node3D = %CoronaDischarge

const SEIZED_GEAR_VIBRATION := 31.0
const SEIZED_GEAR_PLAY := 0.023
const CORONA_INTERVAL := 3.71
const CORONA_FIRST_FLASH := 0.075
const CORONA_SECOND_FLASH := Vector2(0.133, 0.195)
const BEACON_DUTY_CYCLE := 0.28

var weather: Weather = Weather.TWILIGHT
var fault_time := 0.0
var beacon_phase := 0.0


func set_weather(mode: int) -> Error:
	if not Weather.values().has(mode):
		return ERR_INVALID_PARAMETER
	if weather != mode:
		weather = mode as Weather
		fault_time = 0.0
	return OK


func _process(delta: float) -> void:
	advance_calibration(delta)
	advance_cups(delta)
	advance_lights(delta)


func advance_calibration(delta: float) -> void:
	var gear_ratio := 1.0
	if weather == Weather.ANOMALY:
		fault_time += delta
		gear_ratio = -reverse_ratio if fault_time > fault_pause else 0.0
	var locked := weather == Weather.ANOMALY and fault_time < fault_pause
	calibration_head.rotation.z = sin(fault_time * SEIZED_GEAR_VIBRATION) * SEIZED_GEAR_PLAY if locked else 0.0
	outer_axle.rotate_x(outer_rate * gear_ratio * delta)
	middle_axle.rotate_y(-middle_rate * gear_ratio * delta)
	inner_axle.rotate_z(inner_rate * gear_ratio * delta)


func advance_cups(delta: float) -> void:
	match weather:
		Weather.TWILIGHT: cups.rotate_y(breeze_rate * delta)
		Weather.STORM: cups.rotate_y(gale_rate * delta)
		Weather.ANOMALY: pass


func advance_lights(delta: float) -> void:
	beacon_phase = fmod(beacon_phase + delta, beacon_period)
	beacon.visible = beacon_phase < beacon_period * BEACON_DUTY_CYCLE
	var arc_phase := fmod(fault_time, CORONA_INTERVAL)
	var restriking := arc_phase >= CORONA_SECOND_FLASH.x and arc_phase < CORONA_SECOND_FLASH.y
	corona.visible = weather == Weather.ANOMALY and (arc_phase < CORONA_FIRST_FLASH or restriking)
