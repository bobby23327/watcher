extends Node

const FOAM_SHADER = "res://world/weather/foam_transport.gdshader"
const SKY_SHADER = "res://world/weather/sea_sky_cache.gdshader"
const FOAM_SIDE = 192
const SKY_SIDE = 96

func _ready():
    call_deferred("_draw_captures")

func _draw_captures():
    var foam_shader := load(FOAM_SHADER) as Shader
    var sky_shader := load(SKY_SHADER) as Shader
    if foam_shader == null or sky_shader == null:
        push_error("The A package is missing either capture shader.")
        get_tree().quit(2)
        return
    var foam := _owner("FoamTransport")
    _capture(foam, "UnusedFoam", FOAM_SIDE, foam_shader, true)
    var foam_view := _capture(foam, "FirstFoam", FOAM_SIDE, foam_shader, true)
    var sky := _owner("SeaSkyReflection")
    var sky_view := _capture(sky, "SkyMap1", SKY_SIDE, sky_shader, false)
    foam_view.render_target_update_mode = SubViewport.UPDATE_ONCE
    sky_view.render_target_update_mode = SubViewport.UPDATE_ONCE
    await RenderingServer.frame_post_draw
    print("WATCHER_CANVAS_PROBE_DONE")
    get_tree().quit()

func _owner(owner_name: String) -> Node:
    var owner := Node.new()
    owner.name = owner_name
    get_tree().root.add_child(owner)
    return owner

func _capture(owner: Node, target_name: String, side: int, effect: Shader, transparent: bool) -> SubViewport:
    var view := SubViewport.new()
    view.name = target_name
    view.size = Vector2i(side, side)
    view.disable_3d = true
    view.use_hdr_2d = true
    view.transparent_bg = transparent
    view.render_target_update_mode = SubViewport.UPDATE_DISABLED
    var paint := ShaderMaterial.new()
    paint.shader = effect
    var rect := ColorRect.new()
    rect.size = Vector2(side, side)
    rect.material = paint
    view.add_child(rect)
    owner.add_child(view)
    return view
