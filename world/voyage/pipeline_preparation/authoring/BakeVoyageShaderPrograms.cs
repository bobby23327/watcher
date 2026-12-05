#if TOOLS
using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class BakeVoyageShaderPrograms : AsyncSceneTest
{
    private const string Destination = "res://world/voyage/pipeline_preparation/voyage_shader_programs.scn";
    private static readonly string[] PaintedSurfaces =
    [
        VoyagePipelineMaterials.Reef,
        "res://world/ecology/reef.gdshader",
        "res://world/voyage/island/jetty_pile.gdshader",
        "res://world/voyage/island/jetty_timber.gdshader",
        "res://world/voyage/legacy_watch/materials/basalt.gdshader",
        "res://world/voyage/obstacles/structures/structure_weathering.gdshader",
    ];
    private static readonly string[] RenderEffects =
    [
        "res://world/voyage/obstacles/surface/voyage_structure_reflection_capture.gdshader",
        "res://world/voyage/obstacles/surface/voyage_structure_impact.gdshader",
        "res://game/voyage/whirlpools/whirlpool_mist.gdshader",
        "res://game/voyage/whirlpools/whirlpool_splash.gdshader",
        "res://game/voyage/whirlpools/whirlpool_debris.gdshader",
        "res://game/voyage/whirlpools/whirlpool_debug_ring.gdshader",
        "res://game/voyage/rogue_waves/rogue_wave_spray.gdshader",
        "res://world/voyage/legacy_watch/materials/sediment.gdshader",
        "res://world/island/woodland/foliage.gdshader",
        "res://world/island/woodland/pine.gdshader",
        "res://world/voyage/shoal_kit/materials/shoal_sand.gdshader",
        "res://world/voyage/shoal_kit/materials/shoal_driftwood.gdshader",
        "res://world/voyage/shoal_kit/materials/shoal_buoy_wreck.gdshader",
        "res://world/voyage/shoal_kit/materials/shoal_torn_net.gdshader",
        "res://world/voyage/shoal_kit/materials/shoal_rope_timber.gdshader",
        "res://world/voyage/shoal_kit/materials/shoal_debris.gdshader",
    ];

    protected override Task RunTest()
    {
        var programs = new ResourcePreloader { Name = "VoyageShaderPrograms" };
        try
        {
            foreach (string path in PaintedSurfaces) Add(programs, path, paint: true);
            foreach (string path in RenderEffects) Add(programs, path, paint: false);
            Save(programs);
        }
        finally { programs.Free(); }
        Quit();
        return Task.CompletedTask;
    }

    private static void Add(ResourcePreloader programs, string path, bool paint)
    {
        var source = GD.Load<Shader>(path) ?? throw new FileNotFoundException($"Missing voyage shader {path}.", path);
        var shader = source;
        if (paint)
        {
            if (!ModelPaintShaderSource.TryCompose(source.Code, path, useUv: false, out string painted))
                throw new InvalidDataException($"The rigid voyage surface no longer uses ModelPaint: {path}.");
            shader = new Shader { Code = painted };
        }
        programs.AddResource(Path.GetFileNameWithoutExtension(path), new ShaderMaterial { Shader = shader });
    }

    private static void Save(ResourcePreloader programs)
    {
        // Shader Baker visits the stored materials during export. Gameplay paints the original resources.
        using var packed = new PackedScene();
        if (packed.Pack(programs) != Error.Ok) throw new InvalidDataException("Cannot pack voyage shader programs.");
        var error = ResourceSaver.Save(packed, Destination, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new IOException($"Cannot save {Destination}: {error}.");
        GD.Print($"Saved {programs.GetResourceList().Length} voyage shader programs to {Destination}.");
    }
}
#endif
