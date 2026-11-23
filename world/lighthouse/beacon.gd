class_name LighthouseBeacon
extends Node3D

signal power_changed(enabled: bool)
signal filter_changed(optical_filter: OpticalFilter)

enum OpticalFilter { AMBER, ULTRAVIOLET, INFRARED }
enum MarineState { BLUE_HOUR, SQUALL, DEAD_CALM }

const FILTER_COLORS: Array[Color] = [
    Color("#ffd38b"), Color("#8780ff"), Color("#f24837")
]
const UNLIT_GLASS := Color("#7eaaa7")
const UNLIT_WICK := Color("#5d5345")
const CRYSTAL_MATERIAL := "Prismatic flint glass"
const WICK_MATERIAL := "Beacon filament"

@export_range(0.0, 12.0, 0.1, "suffix:rpm") var rotations_per_minute := 2.2
@export_range(0.1, 40.0, 0.1, "suffix:s") var weather_transition_seconds := 5.5
@export var powered := true:
    set(value):
        if powered == value:
            return
        powered = value
        if is_node_ready():
            _apply_optics()
        power_changed.emit(value)
@export var optical_filter: OpticalFilter = OpticalFilter.AMBER:
    set(value):
        assert(OpticalFilter.values().has(value), "Unknown lighthouse optical filter.")
        if optical_filter == value:
            return
        optical_filter = value
        if is_node_ready():
            _apply_optics()
        filter_changed.emit(value)

@onready var _beam: MeshInstance3D = %Beam
@onready var _projector: SpotLight3D = %Projector
@onready var _chamber_light: OmniLight3D = %ChamberLight
var _crystal: StandardMaterial3D
var _wick: StandardMaterial3D
var _atmosphere := Vector2.ZERO
var _weather := MarineState.BLUE_HOUR
var _weather_transition: Tween


func _ready() -> void:
    var surfaces := %PrismAssembly.find_children("*", "MeshInstance3D", true, false)
    if surfaces.size() != 1:
        _reject_optic("The Fresnel rotor must supply one authored optical mesh.")
        return
    var prism_mesh := surfaces[0] as MeshInstance3D
    for index in prism_mesh.mesh.get_surface_count():
        _bind_material(prism_mesh, index)
    if not _crystal or not _wick:
        _reject_optic("The rotor requires both cut glass and an arc-lamp filament.")
        return
    _apply_optics()
    _scatter_light(_target_atmosphere())


func set_weather(mode: int) -> Error:
    if not MarineState.values().has(mode):
        push_error("Unknown marine state for lighthouse scattering: %d" % mode)
        return ERR_INVALID_PARAMETER
    if mode == _weather:
        return OK
    _weather = mode as MarineState
    if is_node_ready():
        _transition_atmosphere()
    return OK


func _target_atmosphere() -> Vector2:
    return Vector2(float(_weather == MarineState.SQUALL), float(_weather == MarineState.DEAD_CALM))


func _transition_atmosphere() -> void:
    if _weather_transition:
        _weather_transition.kill()
    _weather_transition = create_tween().set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
    _weather_transition.tween_method(_scatter_light, _atmosphere, _target_atmosphere(), weather_transition_seconds)


func _scatter_light(blend: Vector2) -> void:
    _atmosphere = blend
    var material := _beam.material_override as ShaderMaterial
    material.set_shader_parameter("marine_air", blend)


func _process(delta: float) -> void:
    if powered:
        rotate_y(TAU * rotations_per_minute * delta / 60.0)


func _bind_material(prisms: MeshInstance3D, index: int) -> void:
    var original := prisms.get_active_material(index) as StandardMaterial3D
    if not original or original.resource_name not in [CRYSTAL_MATERIAL, WICK_MATERIAL]:
        return
    var local := original.duplicate() as StandardMaterial3D
    prisms.set_surface_override_material(index, local)
    if original.resource_name == CRYSTAL_MATERIAL:
        _crystal = local
    else:
        _wick = local


func _reject_optic(reason: String) -> void:
    set_process(false)
    push_error(reason)
    get_tree().quit(ERR_INVALID_DATA)


func _apply_optics() -> void:
    var color := FILTER_COLORS[optical_filter]
    _beam.visible = powered
    _projector.visible = powered
    _chamber_light.visible = powered
    _projector.light_color = color
    _chamber_light.light_color = color
    var atmospheric_beam := _beam.material_override as ShaderMaterial
    atmospheric_beam.set_shader_parameter("beam_color", color)
    _tint_glass(_crystal, color.lerp(UNLIT_GLASS, 0.36), 0.75, UNLIT_GLASS)
    _tint_glass(_wick, color, 3.8, UNLIT_WICK)


func _tint_glass(material: StandardMaterial3D, tint: Color, energy: float, dormant: Color) -> void:
    material.emission_enabled = powered
    material.emission = tint
    material.emission_energy_multiplier = energy
    material.albedo_color = Color(tint if powered else dormant, material.albedo_color.a)
