"""Blender Mantaflow FLIP shore-strike bakes. Run with blender -b -t 4 -P this_file -- CACHE [VARIANT]."""

import math
import sys
from pathlib import Path

import bpy

FPS = 24
LAST_FRAME = 55
RESOLUTION = 120
DIMENSIONS = (8.0, 7.0, 5.8)
CENTER = (0.0, 0.0, 2.5)
# Alongshore angle in degrees, bore speed in metres/second, transverse half-width, rock phase.
STRIKES = ((0, 7.8, 1.25, 0.4), (12, 8.2, 1.05, 2.1),
           (-26, 7.8, 1.25, 5.3), (32, 7.2, 1.46, 3.1))


def fluid(obj, kind):
    modifier = obj.modifiers.new(kind, "FLUID")
    modifier.fluid_type = kind
    bpy.context.view_layer.update()
    return {"DOMAIN": modifier.domain_settings, "FLOW": modifier.flow_settings,
            "EFFECTOR": modifier.effector_settings}[kind]


def add_rock(phase, pocket):
    vertices, faces = [], []
    areas = 32
    for station in range(areas + 1):
        x = -4.1 + 8.2 * station / areas
        toe = 0.05 + 0.28 * math.sin(2.6 * x + phase) + 0.10 * math.sin(5.1 * x)
        # A shallow pocket in the glancing variants turns alongshore runoff back into the strike.
        if pocket:
            toe -= 0.19 * x * x
        brow = (toe if pocket else 0.0) + 0.82 + 0.25 * math.cos(2.2 * x - phase)
        height = 2.9 + 0.5 * math.sin(2.0 * x + phase)
        vertices.extend(((x, toe, -0.55), (x, brow, height), (x, 3.6, height), (x, 3.6, -0.55)))
        if station:
            base = 4 * (station - 1)
            for side in range(4):
                same = base + side
                next_side = base + (side + 1) % 4
                faces.append((same, same + 4, next_side + 4, next_side))
    faces.extend(((0, 1, 2, 3), tuple(4 * areas + i for i in (3, 2, 1, 0))))
    mesh = bpy.data.meshes.new("Serrated rock face")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    rock = bpy.data.objects.new("Rock", mesh)
    bpy.context.collection.objects.link(rock)
    fluid(rock, "EFFECTOR").surface_distance = 0.5


def add_bore(angle, speed, width):
    heading = math.radians(angle)
    bpy.ops.mesh.primitive_uv_sphere_add(segments=48, ring_count=24, location=(-0.30 * math.sin(heading), -1.48, 0.29))
    bore = bpy.context.object
    for vertex in bore.data.vertices:
        x, y, z = vertex.co
        vertex.co = (x * width, 1.05 * y + 0.18 * x * x, 0.60 * z + 0.12 * math.cos(4.3 * x + heading))
    flow = fluid(bore, "FLOW")
    flow.flow_type = "LIQUID"
    flow.flow_behavior = "GEOMETRY"
    flow.use_initial_velocity = True
    flow.velocity_coord = (speed * math.sin(heading), speed * math.cos(heading), 0.55)


def add_domain(cache):
    bpy.ops.mesh.primitive_cube_add(size=1, location=CENTER)
    obj = bpy.context.object
    obj.dimensions = DIMENSIONS
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    setting = fluid(obj, "DOMAIN")
    setting.domain_type = "LIQUID"
    setting.simulation_method = "FLIP"
    setting.flip_ratio = 0.95
    setting.resolution_max = RESOLUTION
    setting.use_flip_particles = True
    setting.timesteps_max = 10
    setting.cache_type = "MODULAR"
    setting.cache_data_format = "UNI"
    setting.cache_particle_format = "UNI"
    setting.cache_directory = str(cache)
    setting.cache_frame_start = 1
    setting.cache_frame_end = LAST_FRAME
    setting.cache_resumable = True
    return setting


def bake(cache_root, index):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.fps = FPS
    scene.frame_end = LAST_FRAME
    angle, speed, width, phase = STRIKES[index]
    add_rock(phase, abs(angle) > 20)
    add_bore(angle, speed, width)
    cache = cache_root / str(index)
    cache.mkdir(parents=True, exist_ok=False)
    domain = add_domain(cache)
    bpy.ops.wm.save_as_mainfile(filepath=str(cache / "setup.blend"))
    if bpy.ops.fluid.bake_data() != {"FINISHED"} or not domain.has_cache_baked_data:
        raise RuntimeError(f"Mantaflow bake did not finish for strike {index}")
    print(f"Completed strike {index} at incidence {angle} degrees.", flush=True)


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:]
    target = Path(args[0]).resolve()
    for variant in ([int(args[1])] if len(args) > 1 else range(len(STRIKES))):
        bake(target, variant)
