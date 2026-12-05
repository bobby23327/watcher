using Godot;
using System;
using System.Threading.Tasks;

public partial class VoyageObstacleWaterTest : AsyncSceneTest
{
    private const float ProbeClock = 31.371f;
    private const float ProbeTide = 0.375f;
    private const float ReefCrest = -0.283f;
    private const float PositionToleranceMeters = 0.0015f;
    private const float MinimumVisibleReflectionMeters = 0.04f;
    private static readonly VoyageObstacle TwoColumns = new("test_columns", VoyageObstacleKind.Fortress, 0, new(3072f, -2048f), 0f, 7);
    private static readonly VoyageObstacle FourColumns = new("test_four", VoyageObstacleKind.Fortress, 1, new(5200f, 4900f), 0.64f, 14);
    private static readonly VoyageObstacle Reef = new("test_reef", VoyageObstacleKind.BreathingReef, 0, new(3370f, -2200f), 0f, 8);
    private static readonly VoyageObstacle[] Layout = [TwoColumns, FourColumns, Reef];
    private static readonly Vector2 Lee = TwoColumns.ToChart(new(-23f, 46f));
    private static readonly Vector2 Windward = TwoColumns.ToChart(new(-23f, -29f));
    private static readonly OffshoreSwellState DownSwell = Swell(Vector2.Down, 4f, 0f);
    private Ocean _sea;
    private Camera3D _observer;

    protected override async Task RunTest()
    {
        CheckActualStructureResponses();
        CheckIslandWaterlines();
        await CheckStreamedField();
        CheckWaterField();
        InitializeOcean();
        CheckOceanWaterline();
        if (RenderingServer.GetRenderingDevice() != null) await CheckShaderWaterline();
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "boat-roll") >= 0) await CheckBoatRoll();
        CheckRebase();
        if (RenderingServer.GetRenderingDevice() != null)
        {
            await CheckStructureFoamShader();
            await CheckIslandFoamShader();
        }
        _sea.Free();
        _observer.Free();
        Quit();
    }

    private static OffshoreSwellState Swell(Vector2 heading, float primaryHeight, float secondaryHeight) => new(
        new SwellSource(heading, 7.5f, primaryHeight, 32f), new SwellSource(-heading, 6.75f, secondaryHeight, 24f));

    private static float Bed(VoyageObstacle reef, Vector2 local) => reef.Kind == VoyageObstacleKind.BreathingReef &&
        local.LengthSquared() < 22f * 22f ? ReefCrest : float.NegativeInfinity;

    private static void CheckWaterField()
    {
        using var field = new VoyageObstacleWaterField(Layout, Bed);
        var forcing = VoyageObstacleWaterForcing.From(DownSwell, ProbeTide);
        field.Update(Lee, forcing);
        Vector4 lee = field.Sample(Lee), front = field.Sample(Windward);
        Check(lee.X > 0.48f && front.X < 0.01f, $"Expected a pillar lee and open windward water, saw {lee} and {front}.");
        Check(front.W > 0.75f && lee.W < 0.01f, $"Reflection must be on the incidence side, saw {front.W} and {lee.W}.");
        CheckColumnEdges(field);
        CheckTwoSwellSources(field, lee.X);
        CheckAtlasRoll(field, forcing);
        CheckFourColumns(field);
    }

    private static void CheckColumnEdges(VoyageObstacleWaterField field)
    {
        float gap = field.Sample(TwoColumns.ToChart(new(0f, 46f))).X;
        float wing = field.Sample(TwoColumns.ToChart(new(-38f, 46f))).X;
        float farLee = field.Sample(TwoColumns.ToChart(new(-23f, 170f))).X;
        float open = field.Sample(TwoColumns.ToChart(new(-23f, 217f))).X;
        Check(gap < 0.02f && wing > 0.04f && wing < 0.31f && farLee < wing && open == 0f,
            $"Pillar gap, wing, distant lee, open sample: {gap:F3}, {wing:F3}, {farLee:F3}, {open:F3}.");
        float pillar = field.Sample(TwoColumns.ToChart(new(-23f, 0f))).Y, reef = field.Sample(Reef.Center).Z;
        Check(pillar > 0.8f, $"Pillar shadow coverage: {pillar:F3}.");
        Check(Mathf.Abs(VoyageObstacleWaterGeometry.ReefElevation(reef) - ReefCrest) < 0.003f,
            $"Fixed reef elevation changed during atlas packing: {reef:F6}.");
    }

    private static void CheckTwoSwellSources(VoyageObstacleWaterField field, float leeLoss)
    {
        field.Update(Lee, VoyageObstacleWaterForcing.From(Swell(Vector2.Up, 4f, 0f), ProbeTide));
        Check(field.Sample(Lee).X < 0.01f && field.Sample(Windward).X > 0.5f, "Reversing propagation did not exchange the fortress faces.");
        field.Update(Lee, VoyageObstacleWaterForcing.From(Swell(Vector2.Down, 4f, 4f), ProbeTide));
        float expected = 1f - Mathf.Sqrt(0.5f * (1f + (1f - leeLoss) * (1f - leeLoss)));
        Check(Mathf.Abs(field.Sample(Lee).X - expected) < 0.001f, "Crossing swell did not preserve the unblocked incident energy.");
        field.Update(Lee, VoyageObstacleWaterForcing.From(DownSwell, -1f));
        float lowTide = field.Sample(Lee).X;
        field.Update(Lee, VoyageObstacleWaterForcing.From(DownSwell, 1.25f));
        Check(field.Sample(Lee).X - lowTide > 0.18f, "Tide did not change the effective wave blockage at fixed pillars.");
        GD.Print($"Fortress attenuation: downstream {leeLoss:F3}, opposing equal-energy swell {expected:F3}, low tide {lowTide:F3}.");
    }

    private static void CheckAtlasRoll(VoyageObstacleWaterField field, VoyageObstacleWaterForcing forcing)
    {
        field.Update(Lee, forcing);
        var texture = field.Texture;
        Vector4 initial = field.Sample(Lee);
        field.Update(Lee + Vector2.Right * 151f, forcing);
        Check(field.Sample(Lee) == initial, "Rolling the grid moved an overlapping sample.");
        field.Update(Lee + Vector2.Right * 1100f, forcing);
        Check(!field.HasCoverage && field.Sample(Lee) == Vector4.Zero, "An out-of-window stamp was still sampled.");
        field.Update(Lee, forcing);
        Check(ReferenceEquals(field.Texture, texture) && field.Sample(Lee) == initial, "Returning did not reuse the atlas and recover the sample.");
    }

    private static void CheckFourColumns(VoyageObstacleWaterField field)
    {
        Vector2 lee = FourColumns.ToChart(new(-26f, 57f));
        Vector2 gap = FourColumns.ToChart(new(0f, 57f));
        Vector2 heading = FourColumns.DirectionToChart(Vector2.Down);
        field.Update(lee, VoyageObstacleWaterForcing.From(Swell(heading, 4f, 0f), ProbeTide));
        Check(field.Sample(lee).X > 0.48f && field.Sample(gap).X < 0.02f, "The rotated four-pillar layout lost its clear gap.");
    }

    private void InitializeOcean()
    {
        _sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        Root.AddChild(_sea);
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        _sea.SetTideLevel(ProbeTide);
        _sea.SetAirVelocity(Vector2.Zero);
        _sea.SetOffshoreSwell(DownSwell);
        _observer = new Camera3D { Position = new Vector3(Lee.X, 8f, Lee.Y), Current = true };
        Root.AddChild(_observer);
        _sea.UpdateSurfaceObserver(_observer);
        _sea.RestoreVoyageWaveTime(ProbeClock);
        _sea.SetHillStrengthPreview(1f);
    }

    private void CheckOceanWaterline()
    {
        float open = DynamicRms();
        float windwardOpen = _sea.SampleHeight(Windward);
        _ = _sea.SamplePlayerSurfaceHeight(Lee);
        _sea.ConfigureVoyageObstacleWater(Layout, Bed);
        float sheltered = DynamicRms();
        float reflected = Mathf.Abs(_sea.SampleHeight(Windward) - windwardOpen);
        Check(open > 0.08f && sheltered < open * 0.57f, $"Dynamic surface relief open/sheltered: {open:F4}/{sheltered:F4} m.");
        Check(reflected > MinimumVisibleReflectionMeters && reflected < 0.48f, $"Expected a bounded windward reflection, measured {reflected:F4} m.");
        var vertex = _sea.TileVertex(new(CenterVertex, 0));
        var point = new Vector2(vertex.X, vertex.Z);
        Check(Mathf.Abs(_sea.SampleRenderedHeight(point) - vertex.Y) < PositionToleranceMeters, "Rendered query disagrees with the sheltered grid vertex.");
        Check(Mathf.Abs(_sea.SamplePlayerSurfaceHeight(Lee) - _sea.SampleRenderedHeight(Lee)) < PositionToleranceMeters,
            "Publishing the atlas did not expire the cached waterline triangle.");
        var wading = _sea.SampleWadingColumn(Reef.Center);
        Check(Mathf.Abs(wading.Bed - ReefCrest) < 0.003f && Mathf.Abs(wading.Surface - _sea.SampleHeight(Reef.Center)) < PositionToleranceMeters,
            $"Reef wading column did not share the bed and continuous surface: {wading}.");
        GD.Print($"Ocean dynamic relief above {ProbeTide:F3} m tide: {open:F4} m open, {sheltered:F4} m sheltered, {reflected:F4} m reflected.");
    }

    private static Vector2I CenterVertex => (Vector2I)(Lee / OceanTileLayout.BasePitch).Round();

    private float DynamicRms()
    {
        const int Radius = 6;
        float square = 0f;
        for (int z = -Radius; z <= Radius; z++)
        for (int x = -Radius; x <= Radius; x++)
        {
            float height = _sea.TileVertex(new(CenterVertex + new Vector2I(x, z), 0)).Y - ProbeTide;
            square += height * height;
        }
        return Mathf.Sqrt(square) / (2 * Radius + 1);
    }

    private void CheckRebase()
    {
        var before = _sea.SampleVoyageDrift(Lee);
        float surface = _sea.SampleRenderedHeight(Lee);
        float reflected = _sea.SampleHeight(Windward);
        Vector3 shift = new(3072f, 0f, -2048f);
        Vector2 origin = new(shift.X, shift.Z);
        Vector2 local = Lee - origin;
        _sea.Position -= shift;
        _observer.Position -= shift;
        _sea.SetVoyageOrigin(origin);
        _sea.UpdateSurfaceObserver(_observer);
        var after = _sea.SampleVoyageDrift(local);
        Check(Mathf.Abs(before.Height - after.Height) < PositionToleranceMeters && before.Velocity.DistanceTo(after.Velocity) < PositionToleranceMeters
            && Mathf.Abs(_sea.SampleRenderedHeight(local) - surface) < PositionToleranceMeters, "Voyage origin moved the sheltered height, rendered height or drift.");
        Check(Mathf.Abs(_sea.SampleHeight(Windward - origin) - reflected) < PositionToleranceMeters, "Voyage origin moved the reflected wave.");
        _sea.ConfigureVoyageObstacleWater([], null);
        Check(Mathf.Abs(_sea.SampleRenderedHeight(local) - surface) > 0.02f, "An empty layout retained the shelter.");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
