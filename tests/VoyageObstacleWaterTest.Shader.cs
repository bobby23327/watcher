using Godot;
using System.Threading.Tasks;

public partial class VoyageObstacleWaterTest
{
    private const int ProbeSide = 16;
    private const float ProbeWidth = 17f;
    private static readonly StringName[] ObstacleInputs = ["voyage_obstacle_atlas", "voyage_obstacle_window", "voyage_obstacle_coverage", "voyage_obstacle_wave_active",
        "voyage_obstacle_chart_axes", "voyage_obstacle_chart_offset", "voyage_obstacle_return_primary", "voyage_obstacle_return_secondary"];

    private async Task CheckShaderWaterline()
    {
        var field = FoamTransport.CreateField(new(ProbeSide, ProbeSide), OceanWaterline.Probe, out var material);
        Root.AddChild(field);
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        var surface = (ShaderMaterial)_sea.MaterialOverride;
        foreach (StringName parameter in OceanWaterline.MaterialInputs) material.SetShaderParameter(parameter, surface.GetShaderParameter(parameter));
        foreach (var parameter in ObstacleInputs) material.SetShaderParameter(parameter, surface.GetShaderParameter(parameter));
        material.SetShaderParameter("domain_meters", ProbeWidth);
        float leeError = await ShaderWaterlineError(field, material, Lee);
        float reflectedError = await ShaderWaterlineError(field, material, Windward);
        GD.Print($"Obstacle CPU/GPU waterline error: lee {leeError:F6} m, reflection {reflectedError:F6} m.");
        Check(Mathf.Max(leeError, reflectedError) < OceanWaterline.ToleranceMeters, "Obstacle GPU waterline drifted from the CPU surface.");
        field.Free();
    }

    private async Task<float> ShaderWaterlineError(SubViewport field, ShaderMaterial material, Vector2 center)
    {
        material.SetShaderParameter("probe_origin", center);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = field.GetTexture().GetImage();
        float error = 0f;
        for (int z = 0; z < ProbeSide; z++)
        for (int x = 0; x < ProbeSide; x++)
        {
            Vector2 parcel = center + (new Vector2(x + 0.5f, z + 0.5f) / ProbeSide - Vector2.One * 0.5f) * ProbeWidth;
            Color result = image.GetPixel(x, z);
            float sampled = _sea.SampleHeight(parcel + new Vector2(result.R, result.B));
            Check(float.IsFinite(sampled - result.G), $"Nonfinite obstacle surface at {parcel}.");
            error = Mathf.Max(error, Mathf.Abs(sampled - result.G));
        }
        return error;
    }
}
