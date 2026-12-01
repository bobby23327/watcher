using Godot;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class VoyageObstacleWaterTest
{
    private const int SectionProbes = 5;
    private const float SectionNearestFoamMeters = 0.22f;
    private const float SectionOpenWaterMeters = 8f;
    private const float FoamMinimum = 0.10f;
    private const float SectionSampleToleranceMeters = 0.035f;
    private static readonly StringName[] SectionBindings =
        ["voyage_structure_sections", "voyage_structure_section_domain", "voyage_structure_section_pose", "voyage_obstacle_chart_axes", "voyage_obstacle_chart_offset"];
    private const string ContactProbeCode = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        uniform float wave_clock = 7.4;
        uniform float anomaly = 0.0;
        uniform float squall = 0.0;
        uniform sampler2D breakup : hint_default_white;
        uniform vec3 contact_probes[5];
        #include "res://world/voyage/obstacles/surface/voyage_obstacle_water.gdshaderinc"
        #include "res://world/voyage/obstacles/surface/voyage_structure_contact.gdshaderinc"
        void fragment() {
            vec3 point = contact_probes[int(FRAGCOORD.x)];
            float distance = voyage_structure_distance(voyage_obstacle_chart(point.xz), point.y);
            float foam = voyage_structure_foam(point, 24.0, 0.08, vec2(0.0));
            COLOR = vec4(0.5 + distance / (2.0 * STRUCTURE_SECTION_DISTANCE_M), foam, 0.0, 1.0);
        }
        """;

    private async Task CheckStructureFoamShader()
    {
        using var shader = new Shader { Code = ContactProbeCode };
        var field = FoamTransport.CreateField(new(SectionProbes, 2), shader, out var material);
        Root.AddChild(field);
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        foreach (var obstacle in VoyageChart.Load().Obstacles)
            if (obstacle.IsMegastructure) await CheckStructureSectionPixels(field, material, obstacle);
        field.Free();
    }

    private async Task CheckStructureSectionPixels(SubViewport target, ShaderMaterial probe, VoyageObstacle obstacle)
    {
        _sea.ConfigureVoyageObstacleWater([obstacle], Bed);
        _sea.CenterVoyageGridAt(obstacle.Center - _sea.VoyageOriginOffset);
        _sea.SetVoyageStructureContact(obstacle);
        var surface = (ShaderMaterial)_sea.MaterialOverride;
        foreach (var name in SectionBindings) probe.SetShaderParameter(name, surface.GetShaderParameter(name));
        var section = _sea.VoyageStructureSection(obstacle);
        Vector2[] points = ContactProbes(section);
        var samples = System.Array.ConvertAll(points, point =>
        {
            var chart = obstacle.ToChart(point);
            return new Vector3(chart.X, ProbeTide, chart.Y);
        });
        probe.SetShaderParameter("contact_probes", samples);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var pixels = target.GetTexture().GetImage();
        CheckContactPixels(obstacle.Id, section, points, pixels);
    }

    private static Vector2[] ContactProbes(VoyageStructureWaterline section)
    {
        var points = new List<VoyageStructureContactPoint>();
        section.CollectContacts(ProbeTide, points);
        var contact = points[points.Count / 2];
        return [contact.Position, contact.Position + contact.Outward * SectionNearestFoamMeters,
            contact.Position + contact.Outward * SectionOpenWaterMeters, section.Bounds.Position, section.Bounds.End - Vector2.One];
    }

    private static void CheckContactPixels(string id, VoyageStructureWaterline section, Vector2[] points, Image pixels)
    {
        float peakError = 0f;
        for (int index = 0; index < SectionProbes; index++)
        {
            Color value = pixels.GetPixel(index, 0);
            float gpu = (value.R * 2f - 1f) * VoyageStructureWaterline.DistanceRange;
            float cpu = section.DistanceAt(points[index], ProbeTide);
            peakError = Mathf.Max(peakError, Mathf.Abs(cpu - gpu));
        }
        float visibleFoam = pixels.GetPixel(1, 0).G;
        float outsideFoam = Mathf.Max(pixels.GetPixel(3, 0).G, pixels.GetPixel(4, 0).G);
        Check(peakError < SectionSampleToleranceMeters && visibleFoam > FoamMinimum && outsideFoam == 0f,
            $"{id} GPU section error {peakError:F4} m, foam at its edge/open water {visibleFoam:F3}/{outsideFoam:F3}.");
        GD.Print($"{id} GPU section error {peakError:F4} m, foam at its edge/open water {visibleFoam:F3}/{outsideFoam:F3}.");
    }
}
