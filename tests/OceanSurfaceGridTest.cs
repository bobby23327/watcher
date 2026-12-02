using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Watcher.Domain.Weather;

public partial class OceanSurfaceGridTest : AsyncSceneTest
{
    private const float VoyageHalfIntervals = OceanSurfaceGrid.VoyageReferenceHalfIntervals;
    private const int SurfaceTriangleBudget = 65_000;
    private const float RippleLength = 1.4f;
    private const float ChopLength = 4f;

    protected override async Task RunTest()
    {
        foreach (var profile in GridProfiles()) CheckCurve(profile);
        CheckNearRings();
        CheckAnchorCrossing();
        float voyageIntervals = (OceanSurfaceGrid.VoyageSubdivisions + 1) * 0.5f;
        var grid = new OceanSurfaceGrid(voyageIntervals, OceanSurfaceGrid.MinimumCellMeters,
            removedIntervals: VoyageHalfIntervals - voyageIntervals);
        Require(WaveGain(grid.SpanAtRadius(5f), RippleLength) == 1f, "The four-layer grid filtered out the near ripple.");
        Require(WaveGain(grid.SpanAtRadius(20f), ChopLength) > 0.85f, "The short chop cannot occupy the boat's approach.");
        Require(WaveGain(grid.SpanAtRadius(120f), ChopLength) == 0f, "The far grid aliases the short chop.");
        CheckSharedWaterline();
        CheckStormCoastCrossing();
        await CheckFlightContinuity();
        GD.Print("Shore and voyage waterline queries follow the current observer at deck and aerial heights.");
        if (RenderingServer.GetRenderingDevice() != null)
        {
            await CheckGpuGrid();
            await CheckFrustumEdges();
        }
        GD.Print($"Chart clipmap: {OceanTileLayout.LevelCount} levels, {OceanTileLayout.TileCount} tiles, "
            + $"{OceanTileLayout.TriangleCount} triangles at {OceanTileLayout.BasePitch:F2} m minimum pitch.");
        Quit();
    }

    private static IEnumerable<OceanSurfaceGrid> GridProfiles()
    {
        float voyageIntervals = 0.5f * (OceanSurfaceGrid.VoyageSubdivisions + 1);
        float hillIntervals = 0.5f * (OceanSurfaceGrid.HillSubdivisions + 1);
        foreach (var (mesh, reference, hills) in new[] {
            (Ocean.GridHalfIntervals, OceanSurfaceGrid.CoastReferenceHalfIntervals, false),
            (voyageIntervals, VoyageHalfIntervals, false),
            (hillIntervals, OceanSurfaceGrid.HillReferenceHalfIntervals, true) })
        {
            float near = hills ? VoyageHalfIntervals : reference;
            yield return new(mesh, OceanSurfaceGrid.MinimumCellMeters, hills, reference - mesh);
            yield return new(mesh, OceanSurfaceGrid.MaximumInnerScale / near, hills, reference - mesh);
        }
    }

    private static void CheckNearRings()
    {
        foreach (var grid in GridProfiles())
        {
            var reference = new OceanSurfaceGrid(grid.HalfIntervals + grid.RemovedIntervals, grid.CellMeters, grid.HillRings);
            for (float ring = 0.5f; ring <= OceanSurfaceGrid.PreservedRings; ring++)
            {
                float source = reference.Radius(ring / reference.HalfIntervals);
                float compacted = grid.Radius(ring / grid.HalfIntervals);
                Require(Mathf.Abs(compacted - source) < 0.00005f, "Compaction moved an existing near-water vertex.");
            }
            Require(grid.SpanAtRadius(250f) > reference.SpanAtRadius(250f), "The distant grid did not thin.");
        }
    }

    private static void CheckAnchorCrossing()
    {
        const float CrossingStepCells = 0.002f;
        foreach (var grid in GridProfiles())
        {
            float halfStep = 0.5f * CrossingStepCells * grid.CellMeters;
            float boundary = 0.5f * grid.CellMeters;
            var before = new Vector2(boundary - halfStep, 0f);
            var after = new Vector2(boundary + halfStep, 0f);
            float outer = grid.CoreRadius + 34f * grid.CellMeters;
            for (float ring = 0.5f; ring < grid.HalfIntervals; ring++)
            {
                float radius = grid.Radius(ring / grid.HalfIntervals);
                if (radius < outer) continue;
                if (radius > outer + 8f * grid.CellMeters) break;
                var rings = new Vector2(0.5f, ring);
                var shift = grid.SourcePoint(rings, after) - grid.SourcePoint(rings, before);
                Require(shift.DistanceTo(after - before) < 0.0002f,
                    $"Crossing the observer grid shifted the outer vertex {rings} by {shift} m.");
            }
        }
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

    private void CheckSharedWaterline()
    {
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        var eye = new Camera3D();
        Root.AddChild(sea);
        Root.AddChild(eye);
        eye.MakeCurrent();
        sea.SetProcess(false);
        CheckPrimitiveCount(sea);
        CheckCameraCenter(sea, eye, new Vector2(134, -72), 4f);
        sea.EnableVoyage();
        CheckPrimitiveCount(sea);
        CheckCameraCenter(sea, eye, new Vector2(920, 1120), 4f);
        CheckCameraCenter(sea, eye, new Vector2(920, 1120), 90f);
        eye.Free();
        sea.Free();
    }

    private static void CheckPrimitiveCount(Ocean sea)
    {
        var arrays = sea.Multimesh.Mesh.SurfaceGetArrays(0);
        int triangles = sea.Multimesh.InstanceCount * arrays[(int)Mesh.ArrayType.Index].AsInt32Array().Length / 3;
        Require(triangles > 0 && triangles <= SurfaceTriangleBudget, $"The sea mesh submits {triangles:N0} triangles.");
    }

    private static void CheckCameraCenter(Ocean sea, Camera3D eye, Vector2 chart, float height)
    {
        eye.GlobalPosition = new(chart.X, height, chart.Y);
        sea.UpdateSurfaceObserver(eye);
        var material = (ShaderMaterial)sea.MaterialOverride;
        var center = material.GetShaderParameter("voyage_grid_center").AsVector2();
        float spacing = material.GetShaderParameter("swell_grid_cell_m").AsSingle();
        Require(spacing == OceanSurfaceGrid.MinimumCellMeters && center == chart,
            "The sea did not update LOD selection for the shoreline or voyage observer.");
        Require(sea.SurfaceTiles.TryGetCell(chart, out var cell) && cell.Level == 0,
            "The closest water is missing its finest chart tile.");
        float reference = sea.SampleRenderedHeight(chart);
        Span<Vector3> points = stackalloc Vector3[] { new(chart.X, height, chart.Y) };
        Span<float> depths = stackalloc float[1];
        sea.SampleRenderedDepths(points, depths);
        Require(Mathf.Abs(sea.SamplePlayerSurfaceHeight(chart) - reference) < 0.0005f &&
            Mathf.Abs(depths[0] - (reference - height)) < 0.0005f, "The cached waterline moved off the camera's triangle.");
    }

    private void CheckStormCoastCrossing()
    {
        const float PeakBearingDegrees = 230f, SettleSeconds = 120f;
        const float EyeHeight = 3.919519f, SouthShoreZ = 22.3f;
        var eye = new Camera3D { Position = new(0.05f, EyeHeight, SouthShoreZ) };
        var sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        Root.AddChild(eye);
        eye.MakeCurrent();
        Root.AddChild(sea);
        sea.SetProcess(false);
        sea.EnableVoyage();
        sea.SetSeaState(Vector2.Right);
        sea.SetAirVelocity(new HorizontalWind(PeakBearingDegrees, WindReading.MaximumSpeed).Velocity);
        sea._Process(SettleSeconds);
        foreach (float phase in new[] { 27.125f, 29.75f, 32.375f, 34.75f })
        {
            sea.RestoreVoyageWaveTime(phase);
            sea._Process(0);
            RequireStormCrestContinuity(sea, eye);
            CheckTileSeams(sea);
        }
        eye.Free();
        sea.Free();
    }

    private static void RequireStormCrestContinuity(Ocean sea, Camera3D eye)
    {
        Vector2[] sites = [new(4.799271f, 30.40358f), new(-7.313215f, 49.02123f),
            new(-8.951237f, 53.92062f), new(-9.749655f, 57.84012f)];
        var origin = eye.Position;
        for (int level = 0; level < 4; level++)
            CheckStormTileCrossing(sea, eye, origin, OceanTileLayout.Pitch(level) * OceanTileLayout.TileCells, sites);
    }

    private static void CheckStormTileCrossing(Ocean sea, Camera3D eye, Vector3 origin, float boundary, Vector2[] sites)
    {
        const float HalfCrossingMeters = 0.0002f, MaximumHeightStepMeters = 0.002f;
        eye.Position = new(boundary - HalfCrossingMeters, origin.Y, origin.Z);
        sea.UpdateSurfaceObserver(eye);
        var heights = Array.ConvertAll(sites, sea.SampleRenderedHeight);
        eye.Position = new(boundary + HalfCrossingMeters, origin.Y, origin.Z);
        sea.UpdateSurfaceObserver(eye);
        for (int i = 0; i < sites.Length; i++)
        {
            float step = Mathf.Abs(heights[i] - sea.SampleRenderedHeight(sites[i]));
            Require(step < MaximumHeightStepMeters, $"The frozen storm crest at {sites[i]} jumped {step:F6} m crossing {boundary:F2} m.");
        }
    }

    private static void CheckTileSeams(Ocean sea)
    {
        for (int level = 0; level < OceanTileLayout.LevelCount - 1; level++)
        {
            var window = sea.SurfaceTiles.Window(level);
            int stride = 1 << level;
            for (int offset = 0; offset <= window.Size.X; offset += stride)
            {
                var near = window.Position + Vector2I.Right * offset;
                var far = near + Vector2I.Down * window.Size.Y;
                CheckTileVertex(sea, new(near, level));
                CheckTileVertex(sea, new(far, level));
                CheckTileVertex(sea, new(window.Position + Vector2I.Down * offset, level));
                CheckTileVertex(sea, new(window.Position + new Vector2I(window.Size.X, offset), level));
            }
        }
    }

    private static void CheckTileVertex(Ocean sea, OceanTileLayout.Cell fine)
    {
        var (a, b) = OceanTileLayout.ParentSamples(fine);
        var parent = (sea.TileVertex(new(a, fine.Level + 1)) + sea.TileVertex(new(b, fine.Level + 1))) * 0.5f;
        float gap = (sea.TileVertex(fine) - parent).Length();
        Require(gap <= 0.0002f, $"Water seam at {fine} has a {gap:F6} m gap.");
    }

    private async Task CheckFlightContinuity()
    {
        const float MaximumHeightStepM = 0.05f, FrozenWaveSeconds = 27.125f, WindMps = 8f;
        var view = new SubViewport { Size = new(1440, 810), OwnWorld3D = true };
        Root.AddChild(view);
        var position = new Vector3(-440.22f, 35f, 430.22f);
        var eye = new Camera3D { Position = position, Fov = 58f, RotationDegrees = new(-25f, 0f, 0f) };
        view.AddChild(eye);
        eye.MakeCurrent();
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        view.AddChild(sea);
        sea.SetProcess(false);
        sea.EnableVoyage();
        sea.SetAirVelocity(new Vector2(0.81f, -0.59f).Normalized() * WindMps);
        sea._Process(120);
        sea.RestoreVoyageWaveTime(FrozenWaveSeconds);
        sea._Process(0);
        CheckFrozenObserver(sea, eye, position);
        var probes = new List<Vector2>();
        for (int range = 58; range <= 106; range++)
        foreach (float lateral in new[] { -5.15f, -2.36f, -0.44f, 1.81f, 4.37f })
            probes.Add(new(position.X + lateral, position.Z - range - 0.27f));
        float level = MaximumFlightHeightStep(sea, eye, position, Vector3.Forward, probes);
        float pitched = MaximumFlightHeightStep(sea, eye, position, -eye.Basis.Z, probes);
        if (RenderingServer.GetRenderingDevice() != null)
            await CheckFlightCrestLighting(view, sea, eye, position);
        view.Free();
        Require(Mathf.Max(level, pitched) < MaximumHeightStepM,
            $"The frozen wave mesh jumped {level:F4} m in level flight and {pitched:F4} m in pitched flight.");
        GD.Print($"Frozen wave mesh maximum height step, level / pitched: {level:F4} / {pitched:F4} m.");
    }

    private static void CheckFrozenObserver(Ocean sea, Camera3D eye, Vector3 start)
    {
        const float RenderToleranceM = 0.0005f;
        const float MotionStepM = 0.15f;
        const int TravelFrames = 24;
        var origin = new Vector2(start.X, start.Z);
        var near = origin + new Vector2(-2.17f, -4.79f);
        Vector2[] sites = [near, origin + new Vector2(8.10f, -20.89f), origin + new Vector2(-30.83f, -92.74f)];
        float rendered = sea.SampleRenderedHeight(near);
        DriftWater[] physical = Array.ConvertAll(sites, sea.SampleVoyageDrift);
        float largestHeightChange = 0f;
        for (int frame = 1; frame <= TravelFrames; frame++)
        {
            eye.Position = start + new Vector3(0.6f, 1f, -0.8f) * (frame * MotionStepM);
            eye.Fov = 58f - frame;
            sea.UpdateSurfaceObserver(eye);
            largestHeightChange = Mathf.Max(largestHeightChange, Mathf.Abs(rendered - sea.SampleRenderedHeight(near)));
            for (int index = 0; index < sites.Length; index++)
                Require(sea.SampleVoyageDrift(sites[index]) == physical[index], "Moving the observer changed a frozen physical wave.");
        }
        Require(largestHeightChange < RenderToleranceM, $"The anchored frozen sea changed by {largestHeightChange:F6} m.");
        GD.Print($"Frozen near sea changed by {largestHeightChange:F6} m. Physical height and drift stayed identical.");
        eye.Position = start;
        eye.Fov = 58f;
        sea.UpdateSurfaceObserver(eye);
    }

    private static float MaximumFlightHeightStep(Ocean sea, Camera3D eye, Vector3 start, Vector3 heading, List<Vector2> probes)
    {
        const float StepMeters = 0.15f; // Free flight at 9 m/s, sampled at 60 Hz.
        const int LegFrames = 40;
        var previous = new float[probes.Count];
        float maximum = 0f;
        for (int frame = 0; frame <= 2 * LegFrames; frame++)
        {
            eye.Position = start + heading * (StepMeters * Math.Min(frame, 2 * LegFrames - frame));
            sea.UpdateSurfaceObserver(eye);
            for (int i = 0; i < probes.Count; i++)
            {
                float height = sea.SampleRenderedHeight(probes[i]);
                if (frame > 0) maximum = Mathf.Max(maximum, Mathf.Abs(height - previous[i]));
                previous[i] = height;
            }
        }
        return maximum;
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
            pass.SetShaderParameter("swell_grid_removed_intervals", grid.RemovedIntervals);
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
