extends SceneTree

const TEST_LAYER := 1 << 17
const STORM := Vector2(1, 0)
const FAIR := Vector2.ZERO
const DEAD_CALM := Vector2(0, 1)
const EAST_WIND_MPS := Vector2(18, 0)
const SEA_WARMUP_FRAMES := 300
const SPRAY_CLEAR_FRAMES := 90
const SAMPLE_INTERVAL := 6
const SAMPLE_COUNT := 15
const MIN_PIXELS := 4

enum SprayKind { BEAD, MIST, WIND_TRAIL, RETURN_SPLASH }

# Filtering the production shader avoids attributing overlapping spray pixels to the wrong parcel.
const FILTERED_FRAGMENT := """
uniform int fixture_spray_kind;
void fragment() {
    int kind = encoded_size < 0.0 ? %d : %d;
    if (is_wind_trail(encoded_size)) kind = %d;
    if (is_return_splash(encoded_size)) kind = %d;
    if (fixture_spray_kind != kind) discard;
"""
const FRAGMENT_ENTRY := "void fragment() {"
const FILTER_INPUT := &"fixture_spray_kind"
const BILLOWS_TEXTURE := &"spray_billows"

var sea := preload("res://world/weather/ocean.tscn").instantiate()
var spray: GPUParticles3D
var class_filter: ShaderMaterial

func _initialize() -> void:
    run.call_deferred()

func run() -> void:
    if RenderingServer.get_rendering_device() == null:
        fail("Spindrift needs a GPU viewport.")
        return
    setup_observer()
    setup_storm()
    if setup_filter() != OK:
        fail("Expected one fragment entry in the production spray shader.")
        return
    for frame in SEA_WARMUP_FRAMES:
        await RenderingServer.frame_post_draw
    var drawn := await sample_storm()
    if mini(mini(drawn.x, drawn.y), mini(drawn.z, drawn.w)) < MIN_PIXELS:
        fail("Missing production pixels for beads, mist, wind trails or return splashes. %s." % drawn)
        return
    if not await verify_fair_sea():
        fail("Fair sea kept producing storm wind trails or return splashes.")
        return
    sea.SetSeaState(DEAD_CALM)
    await RenderingServer.frame_post_draw
    await RenderingServer.frame_post_draw
    var calm := pixels().count(0) == root.size.x * root.size.y * 3
    if spray.emitting or spray.visible or not calm:
        fail("Dead calm kept emitting or drawing spray.")
        return
    if not await verify_mist_depth():
        fail("A solid wall must cut through the production mist from either direction.")
        return
    print("Spindrift passed. Bead/mist/wind trail/return splash pixels %d/%d/%d/%d, calm 0." %
            [drawn.x, drawn.y, drawn.z, drawn.w])
    quit()

func setup_storm() -> void:
    spray = sea.get_node("Spindrift")
    spray.use_fixed_seed = true
    spray.seed = 241124
    spray.layers = TEST_LAYER
    root.add_child(sea)
    sea.SetOffshoreRise(0.0)
    sea.SetAirVelocity(EAST_WIND_MPS)
    sea.SetSeaState(STORM)

func setup_filter() -> Error:
    var production := (spray.draw_pass_1 as PrimitiveMesh).material as ShaderMaterial
    var code := production.shader.code
    if code.count(FRAGMENT_ENTRY) != 1:
        return ERR_INVALID_DATA
    class_filter = ShaderMaterial.new()
    class_filter.shader = Shader.new()
    class_filter.shader.code = code.replace(FRAGMENT_ENTRY, FILTERED_FRAGMENT %
            [SprayKind.MIST, SprayKind.BEAD, SprayKind.WIND_TRAIL, SprayKind.RETURN_SPLASH])
    class_filter.set_shader_parameter(BILLOWS_TEXTURE, production.get_shader_parameter(BILLOWS_TEXTURE))
    return OK

func setup_observer() -> void:
    root.hdr_output_requested = false
    root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
    root.size = Vector2i(960, 600)
    var camera := Camera3D.new()
    camera.environment = Environment.new()
    camera.environment.background_mode = Environment.BG_COLOR
    camera.environment.background_color = Color.BLACK
    camera.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
    camera.environment.ambient_light_color = Color.WHITE
    camera.cull_mask = TEST_LAYER
    root.add_child(camera)
    camera.set_orthogonal(42.0, 0.1, 180.0)
    camera.look_at_from_position(Vector3(-72, 45, 12), Vector3(-90, 0, 12))
    camera.make_current()

func sample_storm() -> Vector4i:
    var peak := Vector4i.ZERO
    for sample in SAMPLE_COUNT:
        for frame in SAMPLE_INTERVAL:
            await RenderingServer.frame_post_draw
        spray.speed_scale = 0.0
        await RenderingServer.frame_post_draw
        for kind: SprayKind in SprayKind.values():
            peak[kind] = maxi(peak[kind], await count_kind_pixels(kind))
        spray.material_override = null
        spray.speed_scale = 1.0
    return peak

func verify_fair_sea() -> bool:
    sea.SetSeaState(FAIR)
    for frame in SPRAY_CLEAR_FRAMES:
        await RenderingServer.frame_post_draw
    spray.speed_scale = 0.0
    await RenderingServer.frame_post_draw
    var trails := await count_kind_pixels(SprayKind.WIND_TRAIL)
    var splashes := await count_kind_pixels(SprayKind.RETURN_SPLASH)
    spray.material_override = null
    spray.speed_scale = 1.0
    return trails == 0 and splashes == 0

func count_kind_pixels(kind: SprayKind) -> int:
    class_filter.set_shader_parameter(FILTER_INPUT, kind)
    spray.material_override = class_filter
    await RenderingServer.frame_post_draw
    await RenderingServer.frame_post_draw
    var data := pixels()
    var count := 0
    for i in range(0, data.size(), 3):
        if maxi(data[i], maxi(data[i + 1], data[i + 2])) > 2:
            count += 1
    return count

func pixels() -> PackedByteArray:
    var image := root.get_texture().get_image()
    image.convert(Image.FORMAT_RGB8)
    return image.get_data()

func fail(reason: String) -> void:
    push_error(reason)
    quit(1)

func add_mist_parcel() -> MultiMeshInstance3D:
    var particles := MultiMesh.new()
    particles.transform_format = MultiMesh.TRANSFORM_3D
    particles.use_custom_data = true
    particles.use_colors = true
    particles.mesh = spray.draw_pass_1
    particles.instance_count = 1
    particles.set_instance_transform(0, Transform3D.IDENTITY)
    particles.set_instance_custom_data(0, Color(0, 0, 0.35, -0.81))
    particles.set_instance_color(0, Color(0.62, 1, 1, 1))
    var parcel := MultiMeshInstance3D.new()
    parcel.multimesh = particles
    parcel.layers = TEST_LAYER
    root.add_child(parcel)
    return parcel

func add_occluder() -> MeshInstance3D:
    var mesh := BoxMesh.new()
    mesh.size = Vector3(4, 4, 0.02)
    var black := StandardMaterial3D.new()
    black.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
    black.albedo_color = Color.BLACK
    var wall := MeshInstance3D.new()
    wall.mesh = mesh
    wall.material_override = black
    wall.layers = TEST_LAYER
    root.add_child(wall)
    return wall

func verify_mist_depth() -> bool:
    var parcel := add_mist_parcel()
    var wall := add_occluder()
    var eye := root.get_camera_3d()
    eye.set_orthogonal(2.6, 0.05, 12.0)
    var valid := true
    for axis: Vector3 in [Vector3.BACK, Vector3(0.81, 0.13, 0.56).normalized()]:
        eye.look_at_from_position(axis * 4.0, Vector3.ZERO)
        wall.global_basis = eye.global_basis
        var full := await visible_mist(wall, -axis)
        var half_depth := await visible_mist(wall, Vector3.ZERO)
        var covered := await visible_mist(wall, axis)
        print("Spindrift mist light behind/across/in front of wall: %f / %f / %f." %
                [covered, half_depth, full])
        valid = valid and full > 0.02 and half_depth > 0.10 * full and half_depth < 0.90 * full and covered < 0.01 * full
    parcel.queue_free()
    wall.queue_free()
    return valid

func visible_mist(wall: MeshInstance3D, location: Vector3) -> float:
    wall.global_position = location
    for frame in 3:
        await RenderingServer.frame_post_draw
    var image := root.get_texture().get_image()
    image.resize(64, 40, Image.INTERPOLATE_BILINEAR)
    var total := 0.0
    for y in image.get_height():
        for x in image.get_width():
            total += image.get_pixel(x, y).get_luminance()
    return total
