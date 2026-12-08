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
        Ocean.FarSurfaceShaderPath,
        Ocean.OpenNearShaderPath,
        Ocean.OpenNearReflectionsShaderPath,
        Ocean.CoastalAirShaderPath,
        VoyageStructureReflection.CaptureShaderPath,
        VoyagePipelineMaterials.Runoff,
        VoyagePipelineMaterials.Searchlight,
        VoyageLeviathanVisuals.SkinShader,
        VoyageLeviathanVisuals.SplashShader,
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
        using var programs = new ShaderProgramBake("VoyageShaderPrograms");
        foreach (string path in PaintedSurfaces)
            programs.AddPaint(Path.GetFileNameWithoutExtension(path), ShaderProgramBake.Require<Shader>(path).Code, path,
                skinUv: false, required: true);
        foreach (string path in RenderEffects)
        {
            var shader = ShaderProgramBake.Require<Shader>(path);
            programs.AddShader(Path.GetFileNameWithoutExtension(path), shader);
            programs.AddPaint($"{path}/ModelPaint", shader.Code, path, skinUv: false);
        }
        VoyagePipelineSources.ReadPrograms(VoyagePipelineSources.Route.Sailing, programs.Observe);
        programs.Save(Destination);
        Quit();
        return Task.CompletedTask;
    }
}
#endif
