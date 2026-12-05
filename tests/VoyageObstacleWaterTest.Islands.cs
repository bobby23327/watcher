using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageObstacleWaterTest
{
    private const string IslandFoamProbe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        uniform vec2 probes[4];
        #include "res://world/voyage/obstacles/surface/voyage_obstacle_water.gdshaderinc"
        #include "res://world/weather/offshore_foam_advection.gdshaderinc"
        void fragment() {
            int index = int(FRAGCOORD.x);
            vec2 point = probes[index];
            vec4 water = voyage_obstacle_at(point);
            bool connected = offshore_history_connected(point, index == 1 ? probes[0] : point);
            COLOR = vec4(voyage_solid_cover(water), voyage_offshore_foam_keep(water), float(connected), 1.0);
        }
        """;

    private async Task CheckIslandFoamShader()
    {
        var coast = VoyageChart.Load().Coasts.Single(static item => item.Id == "legacy_watch");
        var waterline = new VoyageWaterline(coast);
        _sea.Position = Vector3.Zero;
        _sea.SetVoyageOrigin(Vector2.Zero);
        _sea.CenterVoyageGridAt(coast.Center);
        _sea.SetOffshoreSwell(Swell(Vector2.Right, 4f, 0f));
        _sea.ConfigureVoyageObstacleWater([], null, shores: [waterline]);
        using var shader = new Shader { Code = IslandFoamProbe };
        var field = FoamTransport.CreateField(new(4, 2), shader, out var material);
        Root.AddChild(field);
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        var surface = (ShaderMaterial)_sea.MaterialOverride;
        foreach (var parameter in ObstacleInputs) material.SetShaderParameter(parameter, surface.GetShaderParameter(parameter));
        var (head, lee) = IslandProbe(waterline);
        material.SetShaderParameter("probes", new[] { head, lee, coast.Center + new Vector2(-48f, 36f), coast.Center + new Vector2(-28f, 20.5f) });
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var pixels = field.GetTexture().GetImage();
        CheckIslandFoamPixels(pixels);
        field.Free();
    }

    private static void CheckIslandFoamPixels(Image pixels)
    {
        Color head = pixels.GetPixel(0, 0), lee = pixels.GetPixel(1, 0);
        Color rock = pixels.GetPixel(2, 0), channel = pixels.GetPixel(3, 0);
        Check(head.G > 0.97f && lee.G < 0.29f && head.B > 0.97f && lee.B < 0.05f,
            $"The Legacy lee retained windward foam or advected it through the island ({head}/{lee}).");
        Check(rock.R > 0.8f && rock.G < 0.05f && channel.R < 0.05f && channel.B > 0.97f,
            $"The GPU solid mask missed the cliffs or closed the water beneath the bridge ({rock}/{channel}).");
        GD.Print($"Legacy foam transmission front/lee {head.G:F3}/{lee.G:F3}, with dry cliffs and open bridge channel.");
    }

    private static void CheckIslandWaterlines()
    {
        var chart = VoyageChart.Load();
        int islands = 0;
        foreach (var coast in chart.Coasts)
        {
            if (coast.Id == chart.HomeBerth.Id) continue;
            var waterline = new VoyageWaterline(coast);
            CheckIslandContacts(coast.Id, waterline.Section);
            CheckIslandShadow(coast.Id, waterline);
            if (coast.Id == "legacy_watch") CheckLegacyRockWaterline(waterline);
            islands++;
        }
        Check(islands >= 5, "The installed North Reach island waterlines were not all exercised.");
    }

    private static void CheckLegacyRockWaterline(VoyageWaterline waterline)
    {
        var section = waterline.Section;
        // These sites are in the original basalt collision, not in the hand-drawn chart contour.
        Check(section.SignedAt(new(-64f, 30f), 1f) < 0f && section.SignedAt(new(-29.625f, 35.375f), 1f) < 0f,
            "The two protruding Legacy cliff faces lost their waterline.");
        Check(section.SignedAt(new(-36.375f, 40.625f), 0f) > 0f && section.SignedAt(new(-28f, 20.5f), 0f) > 0f,
            "Legacy filled a rock gap or the channel under the rope bridge.");
        using var field = new VoyageObstacleWaterField([], null, shores: [waterline]);
        field.Update(waterline.Center, VoyageObstacleWaterForcing.From(OffshoreSwellState.Calm, 0f));
        float rock = field.Sample(waterline.Center + new Vector2(-48f, 36f)).Z;
        float channel = field.Sample(waterline.Center + new Vector2(-28f, 20.5f)).Z;
        Check(rock < -0.8f && channel >= -0.05f, $"The foam footprint missed the rock or spanned the open channel ({rock:F3}/{channel:F3}).");
    }

    private static void CheckIslandContacts(string id, IWaterlineSection section)
    {
        var low = new List<WaterlineContact>();
        var high = new List<WaterlineContact>();
        section.CollectContacts(-0.75f, low);
        section.CollectContacts(0.75f, high);
        Check(low.Count > 20 && high.Count > 20, $"{id} is missing a tidal coast contour.");
        int exposed = 0, flooded = 0;
        foreach (var (position, outward, _) in low)
        {
            Vector2 seaward = position + outward * 0.7f, landward = position - outward * 0.7f;
            if (section.SignedAt(seaward, -0.75f) > 0f && section.SignedAt(landward, -0.75f) < 0f) exposed++;
            if (section.SignedAt(position, 0.75f) > 0f) flooded++;
        }
        Check(exposed >= low.Count * 0.80f && flooded >= low.Count * 0.90f,
            $"{id} lost outward normals or failed to flood the low contour ({exposed}/{flooded}/{low.Count}).");
    }

    private static void CheckIslandShadow(string id, VoyageWaterline wave)
    {
        var (head, lee) = IslandProbe(wave);
        var forcing = VoyageObstacleWaterForcing.From(Swell(Vector2.Right, 4f, 0f), 0f);
        using var field = new VoyageObstacleWaterField([], null, shores: [wave]);
        field.Update(lee, forcing);
        float leeLoss = field.SampleMotion(lee).X, frontLoss = field.SampleMotion(head).X;
        Check(leeLoss > 0.72f && frontLoss < 0.03f, $"{id} loss at front and lee: {frontLoss:F3}/{leeLoss:F3}.");
        CheckWindwardShoreTransmission(id, wave, field, Vector2.Right);
        field.Update(lee, VoyageObstacleWaterForcing.From(Swell(Vector2.Left, 4f, 0f), 0f));
        Check(field.SampleMotion(head).X > 0.72f && field.SampleMotion(lee).X < 0.03f, $"{id} did not reverse its lee.");
        field.Update(lee, VoyageObstacleWaterForcing.From(Swell(Vector2.Right, 0f, 0f), 0f));
        Check(!field.HasWaveCoverage && field.SampleMotion(lee) == Vector2.Zero, $"{id} retained a shadow with no incident swell.");
        GD.Print($"{id} waterline: front loss {frontLoss:F3}, lee loss {leeLoss:F3}, tide and reversal passed.");
    }

    private static void CheckWindwardShoreTransmission(string id, VoyageWaterline wave, VoyageObstacleWaterField field, Vector2 swellHeading)
    {
        var contacts = new List<WaterlineContact>();
        wave.Section.CollectContacts(0f, contacts);
        var losses = new List<float>();
        foreach (var contact in contacts)
        {
            if (-contact.Outward.Dot(swellHeading) < 0.65f) continue;
            Vector2 probe = wave.Center + contact.Position + contact.Outward * 0.35f;
            losses.Add(field.SampleMotion(probe).X);
        }
        Check(losses.Count > 0, $"{id} had no windward shoreline contacts.");
        losses.Sort();
        float median = losses[losses.Count / 2];
        Check(median < 0.15f, $"{id} windward waterline self-sheltered waves (median loss {median:F3}).");
    }

    private static (Vector2 Head, Vector2 Lee) IslandProbe(VoyageWaterline waterline)
    {
        const float ProbeStep = 2f, Offset = 22f;
        var section = waterline.Section;
        Rect2 bounds = section.Bounds;
        float width = 0f;
        Vector2 first = default, last = default;
        for (float z = bounds.Position.Y; z < bounds.End.Y; z += ProbeStep)
        {
            float start = float.PositiveInfinity, end = float.NegativeInfinity;
            for (float x = bounds.Position.X; x < bounds.End.X; x += ProbeStep)
            {
                if (section.SignedAt(new(x, z), 0f) > 0f) continue;
                start = Mathf.Min(start, x);
                end = x;
            }
            if (end - start <= width) continue;
            width = end - start;
            first = new(start, z);
            last = new(end, z);
        }
        Check(width > Offset, "The installed island did not have an exposed land transect.");
        return (waterline.Center + first - Vector2.Right * Offset, waterline.Center + last + Vector2.Right * Offset);
    }
}
