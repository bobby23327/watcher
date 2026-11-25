extends "res://tests/wading/wading_comparison.gd"

const SETTLE_FRAMES := 45
const OBSERVE_FRAMES := 12
const DRAIN_FRAMES := 300

func run() -> void:
    if "--manual" not in OS.get_cmdline_user_args():
        fail("The playback regression needs --manual to control the walker.")
        return
    root.size = Vector2i(320, 180)
    var lab := LAB.instantiate()
    root.add_child(lab)
    await frames(SETTLE_FRAMES)
    Input.action_press("survey_left")
    await frames(SETTLE_FRAMES)
    Input.action_release("survey_left")
    if lab.SolveCount <= 0:
        fail("Walking through the shallows did not wake the ripple field.")
        return
    if not await check_clock(lab): return
    await frames(DRAIN_FRAMES)
    var stopped: int = lab.SolveCount
    await frames(OBSERVE_FRAMES)
    var water: ShaderMaterial = lab.get_node("Station/Weather/Sea").material_override
    if lab.SolveCount != stopped or water.get_shader_parameter(SWE_WINDOW) != Vector4.ZERO:
        fail("The stationary player's field did not drain and sleep.")
        return
    print("Wading playback passed: moving contact, 0x freeze, 20x real-time propagation and idle sleep.")
    await release_lab(lab)
    quit()

func check_clock(lab: Node) -> bool:
    var clock: Node = lab.get_node("Station/Weather/Clock")
    if clock.SetRateMultiplier(0) != OK: return fail("Could not pause the station clock.")
    var frozen: int = lab.SolveCount
    await frames(OBSERVE_FRAMES)
    if lab.SolveCount != frozen: return fail("A paused field advanced.")
    if clock.SetRateMultiplier(20) != OK: return fail("Could not accelerate the station clock.")
    await frames(OBSERVE_FRAMES)
    if lab.SolveCount - frozen != OBSERVE_FRAMES: return fail("Environment rate changed the ripple speed.")
    return clock.SetRateMultiplier(1) == OK or fail("Could not restore the station clock.")

func frames(count: int) -> void:
    for frame in count: await RenderingServer.frame_post_draw
