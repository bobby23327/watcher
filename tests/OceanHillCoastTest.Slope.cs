using Godot;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public partial class OceanHillCoastTest
{
    private const float NarrowFade = 60f, Reach = 240f;
    private static readonly float StormSlope = Mathf.Tan(Mathf.DegToRad(24f));
    private static readonly Vector2 Strong = new(StormSlope, StormSlope);
    private static readonly Vector2 Fair = new(0.10f, Mathf.Tan(Mathf.DegToRad(18f)));

    private static void CheckShoreSlopeLimit(OceanHillCoast field)
    {
        int count = 0;
        float worstDerivative = 0f;
        foreach (var seas in new[] { Fair, Strong })
        foreach (float height in new[] { -29f, -4f, -0.000006f, 0f, 0.000009f, 8f, 26f })
        for (int z = 74; z < 290; z += 11)
        for (int x = -234; x < 14; x += 13)
        {
            var p = new Vector2(x + 0.33f, z + 0.21f);
            var edge = field.Boundary(p, Reach);
            if (edge.X < 0.01f || edge.X >= Reach) continue;
            var g = new Vector2(edge.Y, edge.Z) * float.CopySign(seas.X, height);
            var v = OceanHillCoast.Compose(new(height, g.X, g.Y, 0.7f), edge, NarrowFade, seas);
            Require(new Vector2(v.Y, v.Z).Length() <= seas.Y + 0.000002f, "coastal modulation exceeded the active slope limit");
            var difference = GradientOfHeight(field, p, height, g, seas);
            worstDerivative = Mathf.Max(worstDerivative, difference.DistanceTo(new(v.Y, v.Z)));
            if (Mathf.Abs(height) <= (seas.Y - seas.X) * NarrowFade / 1.875f)
                Require(Mathf.Abs(v.X - height * field.Sample(p, NarrowFade).X) < 0.00008f, "safe low-energy shore height changed");
            count++;
        }
        Require(count > 1000 && worstDerivative < 0.0005f, $"coastal analytic/physical gradient error {worstDerivative}/m");
        GD.Print($"Physical shore limit: {count} crest/valley slopes, max derivative error {worstDerivative:F7}.");
    }

    private static Vector2 GradientOfHeight(OceanHillCoast field, Vector2 point, float height, Vector2 g, Vector2 seas)
    {
        const float delta = 0.03125f;
        float Sample(Vector2 step)
        {
            var edge = field.Boundary(point + step, Reach);
            return OceanHillCoast.ShoreResponse(edge.X, height + g.Dot(step), NarrowFade, seas).X;
        }
        return new Vector2(Sample(Vector2.Right * delta) - Sample(Vector2.Left * delta),
            Sample(Vector2.Down * delta) - Sample(Vector2.Up * delta)) / (2f * delta);
    }

    private static void CheckDistanceJunction()
    {
        using var west = MakeCoast(new(-80f, 0f));
        using var east = MakeCoast(new(80f, 0f));
        using var chart = new VoyageChartDefinition { Coasts = [west, east] };
        using var field = new OceanHillCoast(chart);
        var p = new Vector2(0f, 62f);
        var middle = field.Boundary(p, Reach);
        var a = field.Boundary(p + Vector2.Left * 0.0625f, Reach);
        var b = field.Boundary(p + Vector2.Right * 0.0625f, Reach);
        float derivative = (b.X - a.X) / 0.125f;
        Require(middle.X > 0 && Mathf.Abs(derivative - middle.Y) < 0.0002f &&
            Mathf.Abs(a.Y - b.Y) < 0.02f && new Vector2(middle.Y, middle.Z).Length() <= 1.00001f,
            "two adjoining coast envelopes produced a hard ridge or an unbounded gradient");
    }

    private async Task CheckRenderedSlopes(OceanHillCoast field, VoyageCoastDefinition[] coasts)
    {
        const string probe = """
            shader_type canvas_item;
            render_mode unshaded, blend_disabled;
            #include "res://world/weather/hills/ocean_hill_coast.gdshaderinc"
            uniform vec2 center;
            uniform float slope_limit;
            uniform sampler2D reference_field : filter_nearest, repeat_disable;
            void fragment() {
                vec2 p = center + (UV - 0.5) * 1000.0;
                vec3 edge = ocean_hill_coast_boundary(p, 240.0);
                vec4 raw = vec4(21.0 * sin(0.012 * p.x) - 7.0, 0.252 * cos(0.012 * p.x), 0.0, 0.7);
                vec4 value = ocean_hill_compose(raw, edge, 60.0, vec2(slope_limit));
                vec4 expected = texelFetch(reference_field, ivec2(FRAGCOORD.xy), 0);
                COLOR = vec4(abs(value.xyz - expected.xyz), 1.0);
            }
            """;
        using var shader = new Shader { Code = probe };
        var view = FoamTransport.CreateField(new(96, 96), shader, out var material);
        Root.AddChild(view);
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        field.Bind(material);
        material.SetShaderParameter("slope_limit", StormSlope);
        var worst = Vector2.Zero;
        foreach (var coast in coasts)
        {
            using var reference = CoastReference(field, coast.Center, view.Size);
            material.SetShaderParameter("center", coast.Center);
            material.SetShaderParameter("reference_field", reference);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = view.GetTexture().GetImage();
            worst = worst.Max(RenderSlopeError(image));
        }
        view.Free();
        Require(worst.X < 0.0005f && worst.Y < 0.00009f, $"rendered coastal height/slope residual {worst}");
        GD.Print($"Rendered bounded coastal relief: maximum on-GPU height residual {worst.X:F7} m, slope {worst.Y:F8}.");
    }

    private static ImageTexture CoastReference(OceanHillCoast field, Vector2 center, Vector2I side)
    {
        var values = new Vector4[side.X * side.Y];
        for (int z = 0; z < side.Y; z++)
        for (int x = 0; x < side.X; x++)
        {
            var p = center + 1000f * ((new Vector2(x, z) + 0.5f * Vector2.One) / (Vector2)side - 0.5f * Vector2.One);
            var raw = new Vector4(21f * Mathf.Sin(0.012f * p.X) - 7f, 0.252f * Mathf.Cos(0.012f * p.X), 0f, 0.7f);
            var physical = OceanHillCoast.Compose(raw, field.Boundary(p, Reach), NarrowFade, Strong);
            Require(new Vector2(physical.Y, physical.Z).Length() <= StormSlope + 0.000005f, "unbounded reference coast slope");
            values[x + z * side.X] = physical;
        }
        using var image = Image.CreateFromData(side.X, side.Y, false, Image.Format.Rgbaf, MemoryMarshal.AsBytes(values.AsSpan()).ToArray());
        return ImageTexture.CreateFromImage(image);
    }

    private static Vector2 RenderSlopeError(Image image)
    {
        var errors = Vector2.Zero;
        for (int z = 0; z < image.GetHeight(); z++)
        for (int x = 0; x < image.GetWidth(); x++)
        {
            var actual = image.GetPixel(x, z);
            Require(actual.A == 1f && float.IsFinite(actual.R + actual.G + actual.B), "missing GPU slope residual");
            errors = errors.Max(new Vector2(actual.R, new Vector2(actual.G, actual.B).Length()));
        }
        return errors;
    }
}
