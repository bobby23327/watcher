extends SceneTree

const TEST_LAYER := 1 << 17
const STORM := Vector2(1, 0)
const DEAD_CALM := Vector2(0, 1)
const EAST_WIND_MPS := Vector2(18, 0)
const SEA_WARMUP_FRAMES := 300
const SAMPLE_INTERVAL := 6
const SAMPLE_COUNT := 15
const MIN_PIXELS := 4

# Each mask encloses the class's projected particle bounds. Additive blending marks overlap yellow.
const CLASS_SHADER := """
shader_type spatial;
render_mode unshaded, cull_disabled, blend_add, depth_test_disabled, depth_draw_never;
varying flat vec3 tint;
void vertex() {
    bool mist = INSTANCE_CUSTOM.w < 0.0;
    tint = mist ? vec3(0, 1, 0) : vec3(1, 0, 0);
    vec3 center = MODELVIEW_MATRIX[3].xyz;
    POSITION = PROJECTION_MATRIX * vec4(center + vec3(VERTEX.xy * (mist ? 3.8 : 0.48), 0), 1);
}
void fragment() { ALBEDO = tint; ALPHA = 1.0; }
"""

var sea := preload("res://world/weather/ocean.tscn").instantiate()
var spray: GPUParticles3D
var classifier := ShaderMaterial.new()

func _initialize() -> void:
    run.call_deferred()

func run() -> void:
    if RenderingServer.get_rendering_device() == null:
        fail("Spindrift needs a GPU viewport.")
        return
    setup_observer()
    setup_storm()
    for frame in SEA_WARMUP_FRAMES:
        await RenderingServer.frame_post_draw
    var drawn := await sample_storm()
    sea.SetSeaState(DEAD_CALM)
    await RenderingServer.frame_post_draw
    await RenderingServer.frame_post_draw
    var calm := pixels().count(0) == root.size.x * root.size.y * 3
    if drawn.x < MIN_PIXELS or drawn.y < MIN_PIXELS:
        fail("Missing production spray pixels. Beads/mist/total %s." % drawn)
        return
    if spray.emitting or spray.visible or not calm:
        fail("Dead calm kept emitting or drawing spray.")
        return
    if not await verify_mist_depth():
        fail("A solid wall must cut through the production mist from either direction.")
        return
    print("Spindrift passed. Exclusive bead/mist pixels %d/%d, total %d, calm 0." %
            [drawn.x, drawn.y, drawn.z])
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
    classifier.shader = Shader.new()
    classifier.shader.code = CLASS_SHADER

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

func sample_storm() -> Vector3i:
    var peak := Vector3i.ZERO
    for sample in SAMPLE_COUNT:
        for frame in SAMPLE_INTERVAL:
            await RenderingServer.frame_post_draw
        spray.speed_scale = 0.0
        await RenderingServer.frame_post_draw
        var actual := pixels()
        spray.material_override = classifier
        await RenderingServer.frame_post_draw
        await RenderingServer.frame_post_draw
        peak = peak.max(classify(actual, pixels()))
        spray.material_override = null
        spray.speed_scale = 1.0
    return peak

func pixels() -> PackedByteArray:
    var image := root.get_texture().get_image()
    image.convert(Image.FORMAT_RGB8)
    return image.get_data()

func classify(actual: PackedByteArray, mask: PackedByteArray) -> Vector3i:
    var counts := Vector3i.ZERO
    for i in range(0, actual.size(), 3):
        if maxi(actual[i], maxi(actual[i + 1], actual[i + 2])) <= 2:
            continue
        counts.z += 1
        if mask[i] > 32 and mask[i + 1] < 5:
            counts.x += 1
        if mask[i + 1] > 32 and mask[i] < 5:
            counts.y += 1
    return counts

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
