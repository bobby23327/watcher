using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class OceanSurfaceGridTest : AsyncSceneTest
{
    private const float VoyageHalfIntervals = 127.5f;
    private const float RippleLength = 1.4f;
    private const float ChopLength = 4f;

    protected override async Task RunTest()
    {
        foreach (var profile in GridProfiles()) CheckCurve(profile);
        CheckHillRings();
        var grid = new OceanSurfaceGrid(VoyageHalfIntervals, OceanSurfaceGrid.MinimumCellMeters);
        Require(WaveGain(grid.SpanAtRadius(5f), RippleLength) == 1f, "The four-layer grid filtered out the near ripple.");
        Require(WaveGain(grid.SpanAtRadius(20f), ChopLength) > 0.85f, "The short chop cannot occupy the boat's approach.");
        Require(WaveGain(grid.SpanAtRadius(120f), ChopLength) == 0f, "The far grid aliases the short chop.");
        await CheckProjection();
        CheckSharedWaterline();
        GD.Print("Shore and voyage waterline queries follow the current observer at deck and aerial heights.");
        if (RenderingServer.GetRenderingDevice() != null)
        {
            await CheckGpuGrid();
            await CheckFrustumEdges();
        }
        GD.Print($"Voyage geometry at 5 / 20 / 88 m: {grid.SpanAtRadius(5):F3} / {grid.SpanAtRadius(20):F3} / {grid.SpanAtRadius(88):F3} m per edge.");
        Quit();
    }

    private static IEnumerable<OceanSurfaceGrid> GridProfiles()
    {
        float hillIntervals = 0.5f * (OceanSurfaceGrid.HillSubdivisions + 1);
        foreach (var (mesh, near, hills) in new[] { (VoyageHalfIntervals, VoyageHalfIntervals, false),
            (Ocean.GridHalfIntervals, Ocean.GridHalfIntervals, false), (hillIntervals, VoyageHalfIntervals, true) })
        {
            yield return new(mesh, OceanSurfaceGrid.MinimumCellMeters, hills);
            yield return new(mesh, OceanSurfaceGrid.MaximumInnerScale / near, hills);
        }
    }

    private static void CheckHillRings()
    {
        foreach (var hills in GridProfiles())
        {
            if (!hills.HillRings) continue;
            var shelf = new OceanSurfaceGrid(VoyageHalfIntervals, hills.CellMeters);
            for (float ring = 0.5f; ring <= 82.5f; ring++)
            {
                float source = shelf.Radius(ring / shelf.HalfIntervals);
                float expanded = hills.Radius(ring / hills.HalfIntervals);
                Require(Mathf.Abs(expanded - source) < 0.00005f, "Hill rings moved an existing near-water vertex.");
            }
            foreach (int distance in new[] { 250, 500, 1000, 1500 })
            {
                float oldWidth = LatticeEdgeAt(shelf, distance), newWidth = LatticeEdgeAt(hills, distance);
                Require(newWidth < 22.01f, $"The hill grid undersamples a ridge at {distance} m.");
                GD.Print($"Hill grid at {distance} m, near cell {hills.CellMeters:F2} m: {oldWidth:F3} -> {newWidth:F3} m.");
            }
        }
    }

    private static float LatticeEdgeAt(OceanSurfaceGrid grid, float radius)
    {
        float lower = Mathf.Floor(grid.Parameter(radius) * grid.HalfIntervals - 0.5f) + 0.5f;
        return grid.Radius((lower + 1f) / grid.HalfIntervals) - grid.Radius(lower / grid.HalfIntervals);
    }

    private static void CheckCurve(OceanSurfaceGrid grid)
    {
        float prior = -1;
        for (int i = 0; i <= 2048; i++)
        {
            float u = i / 2048f, r = grid.Radius(u);
            Require(r > prior && Mathf.Abs(grid.Parameter(r) - u) < 0.000002f, "The grid lost monotonicity or its inverse.");
            prior = r;
            if (i == 0 || i == 2048) continue;
            const float step = 0.0001f;
            float finite = (grid.Radius(u + step) - grid.Radius(u - step)) / (2f * step * grid.HalfIntervals);
            float analytic = grid.SpanAtRadius(r);
            Require(Mathf.Abs(finite - analytic) < 0.003f * analytic, $"Grid slope mismatch at {u}: {finite} vs {analytic}.");
        }
        Require(grid.Radius(1f) == OceanSurfaceGrid.ExtentMeters, "The sea horizon changed with the camera footprint.");
    }

    private async Task CheckProjection()
    {
        var view = new SubViewport { Size = new(960, 540), OwnWorld3D = true };
        Root.AddChild(view);
        var eye = new Camera3D { Fov = 58f };
        view.AddChild(eye);
        eye.MakeCurrent();
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        float low = OceanSurfaceGrid.ProjectedCellMeters(eye, 3f, VoyageHalfIntervals);
        float high = OceanSurfaceGrid.ProjectedCellMeters(eye, 35f, VoyageHalfIntervals);
        view.Size = new(1920, 1080);
        float highRes = OceanSurfaceGrid.ProjectedCellMeters(eye, 35f, VoyageHalfIntervals);
        eye.Projection = Camera3D.ProjectionType.Orthogonal;
        eye.Size = 45f;
        float ortho = OceanSurfaceGrid.ProjectedCellMeters(eye, 12f, VoyageHalfIntervals);
        Require(low == OceanSurfaceGrid.MinimumCellMeters && high > highRes && highRes > low, "The projected geometric LOD ignored height or resolution.");
        Require(ortho == OceanSurfaceGrid.ProjectedCellMeters(eye, 140f, VoyageHalfIntervals), "An orthographic view changed LOD with eye altitude.");
        GD.Print($"Grid near edge at 3 m / 35 m (540p) / 35 m (1080p): {low:F4} / {high:F4} / {highRes:F4} m.");
        view.Free();
    }

    private void CheckSharedWaterline()
    {
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        var eye = new Camera3D();
        Root.AddChild(sea);
        Root.AddChild(eye);
        eye.MakeCurrent();
        sea.SetProcess(false);
        CheckCameraCenter(sea, eye, new Vector2(134, -72), 4f);
        sea.EnableVoyage();
        CheckCameraCenter(sea, eye, new Vector2(920, 1120), 4f);
        CheckCameraCenter(sea, eye, new Vector2(920, 1120), 90f);
        eye.Free();
        sea.Free();
    }

    private static void CheckCameraCenter(Ocean sea, Camera3D eye, Vector2 chart, float height)
    {
        eye.GlobalPosition = new(chart.X, height, chart.Y);
        sea.UpdateSurfaceObserver(eye);
        var material = (ShaderMaterial)sea.MaterialOverride;
        var center = material.GetShaderParameter("voyage_grid_center").AsVector2();
        float spacing = material.GetShaderParameter("swell_grid_cell_m").AsSingle();
        Require(spacing >= OceanSurfaceGrid.MinimumCellMeters && center.DistanceTo(chart) <= Mathf.Sqrt2 * spacing,
            "The sea mesh did not follow the shoreline or voyage observer.");
        float reference = sea.SampleRenderedHeight(chart);
        Span<Vector3> points = stackalloc Vector3[] { new(chart.X, height, chart.Y) };
        Span<float> depths = stackalloc float[1];
        sea.SampleRenderedDepths(points, depths);
        Require(Mathf.Abs(sea.SamplePlayerSurfaceHeight(chart) - reference) < 0.0005f &&
            Mathf.Abs(depths[0] - (reference - height)) < 0.0005f, "The cached waterline moved off the camera's triangle.");
    }

    private async Task CheckGpuGrid()
    {
        const int width = 256;
        var field = new SubViewport { Size = new(width, 2), Disable3D = true, UseHdr2D = true, TransparentBg = true };
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        using var shader = new Shader { Code = GridProbeShader };
        using var pass = new ShaderMaterial { Shader = shader };
        field.AddChild(new ColorRect { Size = field.Size, Material = pass });
        Root.AddChild(field);
        foreach (var grid in GridProfiles())
        {
            pass.SetShaderParameter("swell_grid_half_intervals", grid.HalfIntervals);
            pass.SetShaderParameter("swell_grid_cell_m", grid.CellMeters);
            pass.SetShaderParameter("swell_grid_hill_rings", grid.HillRings);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = field.GetTexture().GetImage();
            CheckGpuSamples(image, grid);
        }
        field.Free();
    }

    private static void CheckGpuSamples(Image samples, OceanSurfaceGrid grid)
    {
        int width = samples.GetWidth();
        for (int x = 0; x < width; x++)
        {
            float u = (x + 0.5f) / width, r = grid.Radius(u), span = grid.SpanAtRadius(r);
            var pixel = samples.GetPixel(x, 0);
            Require(Mathf.Abs(pixel.R - r) <= 0.0012f * r && Mathf.Abs(pixel.G - span) <= 0.0012f * span
                && Mathf.Abs(pixel.B - span) <= 0.0012f * span, $"CPU/GPU grid differs at {u}.");
        }
    }

    private const string GridProbeShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/swell_dynamics.gdshaderinc"
        void fragment() {
            vec2 p = swell_grid_point(vec2(-UV.x, 0.0));
            COLOR = vec4(-p.x, swell_grid_span(UV.x), swell_grid_span_at(p + voyage_grid_center), 1.0);
        }
        """;

    private static float WaveGain(float span, float wavelength) =>
        1f - Mathf.SmoothStep(FftSea.ResolvedStep.X, FftSea.ResolvedStep.Y, span * Mathf.Tau / wavelength);

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
