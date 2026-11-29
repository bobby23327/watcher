using Godot;
using System;
using System.Threading.Tasks;

public partial class OceanHillCoastTest : AsyncSceneTest
{
    private const float FadeMeters = 180f;

    protected override async Task RunTest()
    {
        var chart = GD.Load<VoyageChartDefinition>(VoyageChart.ManifestPath);
        var home = GD.Load<CoastSurveyDefinition>("res://world/weather/island_survey.tres");
        using var field = new OceanHillCoast(chart, home);
        int soundings = 0;
        float maxError = 0f;
        foreach (var coast in chart.Coasts)
        {
            foreach (var vertex in coast.Shoreline) RequireDryEdge(field, coast.Center + vertex);
            foreach (var vertex in coast.SecondaryShoreline) RequireDryEdge(field, coast.Center + vertex);
            RequireDryEdge(field, new(coast.Landing.X, coast.Landing.Z));
            RequireDryEdge(field, new(coast.Mooring.X, coast.Mooring.Z));
            soundings += CheckSoundings(field, coast, coast.Id == chart.HomeId ? home : null);
            maxError = Mathf.Max(maxError, CheckTransition(field, coast.Center));
        }
        Require(field.Sample(new(12f, 820f), FadeMeters) == Vector3.Right, "the open voyage route is attenuated");
        CheckOverlappingShelves();
        CheckStandalone(home.Grid.Bounds);
        CheckShoreSlopeLimit(field);
        CheckDistanceJunction();
        GD.Print($"Macro coast mask: {chart.Coasts.Length} coasts, {soundings} protected soundings, maximum gradient error {maxError:F7}/m.");
        if (RenderingServer.GetRenderingDevice() != null)
        {
            await CheckRenderedMask(field, chart.Coasts);
            await CheckRenderedSlopes(field, chart.Coasts);
        }
        Quit();
    }

    private async Task CheckRenderedMask(OceanHillCoast field, VoyageCoastDefinition[] coasts)
    {
        const string probe = """
            shader_type canvas_item;
            render_mode unshaded, blend_disabled;
            #include "res://world/weather/hills/ocean_hill_coast.gdshaderinc"
            uniform vec4 chart_patch;
            void fragment() {
                COLOR = vec4(ocean_hill_coast_mask(chart_patch.xy + (UV - 0.5) * chart_patch.z, chart_patch.w), 1.0);
            }
            """;
        using var shader = new Shader { Code = probe };
        var view = FoamTransport.CreateField(new(96, 96), shader, out var material);
        Root.AddChild(view);
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        field.Bind(material);
        var errors = Vector2.Zero;
        foreach (var coast in coasts)
        {
            const float width = 1000f;
            material.SetShaderParameter("chart_patch", new Vector4(coast.Center.X, coast.Center.Y, width, FadeMeters));
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = view.GetTexture().GetImage();
            errors = errors.Max(RenderError(image, field, coast.Center, width));
        }
        view.Free();
        Require(errors.X < 0.00055f && errors.Y < 0.000011f, $"rendered shore mask error {errors}");
        GD.Print($"Rendered coast weight/gradient: {96 * 96 * coasts.Length} texels, max {errors.X:F7} and {errors.Y:F7}/m.");
    }

    private static Vector2 RenderError(Image image, OceanHillCoast field, Vector2 center, float width)
    {
        var errors = Vector2.Zero;
        Vector2 size = image.GetSize();
        for (int z = 0; z < image.GetHeight(); z++)
        for (int x = 0; x < image.GetWidth(); x++)
        {
            var point = center + width * ((new Vector2(x, z) + 0.5f * Vector2.One) / size - 0.5f * Vector2.One);
            var expected = field.Sample(point, FadeMeters);
            var actual = image.GetPixel(x, z);
            var gradientError = new Vector2(expected.Y - actual.G, expected.Z - actual.B).Length();
            errors = errors.Max(new Vector2(Mathf.Abs(expected.X - actual.R), gradientError));
        }
        return errors;
    }

    private static int CheckSoundings(OceanHillCoast field, VoyageCoastDefinition coast, CoastSurveyDefinition home)
    {
        using var homeChart = new VoyageCoastDefinition();
        homeChart.Soundings = home?.Soundings;
        homeChart.SoundingsGrid = home?.Grid;
        homeChart.Center = coast.Center;
        var depth = new VoyageCoastDepth(home == null ? coast : homeChart);
        int protectedCount = 0;
        for (float z = depth.Bounds.Position.Y + 0.37f; z < depth.Bounds.End.Y; z += 2f)
        for (float x = depth.Bounds.Position.X + 0.23f; x < depth.Bounds.End.X; x += 2f)
        {
            Vector2 point = new(x, z);
            if (depth.Sample(point) > OceanHillCoast.ProtectedDepthMeters) continue;
            RequireDryEdge(field, point);
            protectedCount++;
        }
        Require(protectedCount > 0, $"no shallow water tested at {coast.Id}");
        return protectedCount;
    }

    private static float CheckTransition(OceanHillCoast field, Vector2 center)
    {
        float worst = 0f;
        int transitioning = 0;
        for (int bearing = 0; bearing < 12; bearing++)
        {
            var direction = Vector2.FromAngle(Mathf.Tau * bearing / 12f);
            for (int step = 1; step < 90; step++)
            {
                var point = center + direction * (step * 8f);
                var sample = field.Sample(point, FadeMeters);
                if (sample.X < 0.001f || sample.X > 0.999f) continue;
                Vector2 slope = new(sample.Y, sample.Z);
                worst = Mathf.Max(worst, slope.DistanceTo(Difference(field, point)));
                Require(slope.Length() <= 1.876f / FadeMeters, "a shore ramp exceeded its analytic derivative bound");
                transitioning++;
            }
        }
        Require(transitioning > 80 && worst < 0.00005f, $"ramp mismatch ({transitioning} samples, {worst}/m)");
        return worst;
    }

    private static Vector2 Difference(OceanHillCoast field, Vector2 point)
    {
        const float delta = 0.125f;
        float x = field.Sample(point + Vector2.Right * delta, FadeMeters).X - field.Sample(point - Vector2.Right * delta, FadeMeters).X;
        float z = field.Sample(point + Vector2.Down * delta, FadeMeters).X - field.Sample(point - Vector2.Down * delta, FadeMeters).X;
        return new Vector2(x, z) / (2f * delta);
    }

    private static void CheckOverlappingShelves()
    {
        using var west = MakeCoast(new(-65f, -8f));
        using var east = MakeCoast(new(50f, 30f));
        using var first = new VoyageChartDefinition { Coasts = [west] };
        using var second = new VoyageChartDefinition { Coasts = [east] };
        using var both = new VoyageChartDefinition { Coasts = [west, east] };
        using var one = new OceanHillCoast(first);
        using var two = new OceanHillCoast(second);
        using var combined = new OceanHillCoast(both);
        var point = new Vector2(-10f, 80f);
        var a = one.Sample(point, FadeMeters);
        var b = two.Sample(point, FadeMeters);
        var actual = combined.Sample(point, FadeMeters);
        var expected = new Vector3(a.X * b.X, a.Y * b.X + a.X * b.Y, a.Z * b.X + a.X * b.Z);
        Require(a.X > 0f && a.X < 1f && b.X > 0f && b.X < 1f && actual.IsEqualApprox(expected),
            "overlapping coast gradients lost a product-rule term");
    }

    private static VoyageCoastDefinition MakeCoast(Vector2 center) => new()
    {
        Center = center,
        CoastalBounds = new(center - new Vector2(6f, 5f), new(12f, 10f)),
        Landing = new(center.X, 1f, center.Y),
        Mooring = new(center.X, 0f, center.Y)
    };

    private static void CheckStandalone(Rect2 survey)
    {
        using var standalone = new OceanHillCoast(survey);
        RequireDryEdge(standalone, survey.Position);
        RequireDryEdge(standalone, survey.End);
        Require(standalone.Sample(survey.End + 500f * Vector2.One, FadeMeters) == Vector3.Right,
            "the isolated station has no open-water exit");
    }

    private static void RequireDryEdge(OceanHillCoast field, Vector2 point) =>
        Require(field.Sample(point, FadeMeters) == Vector3.Zero, $"water hills reached the protected coast at {point}");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
