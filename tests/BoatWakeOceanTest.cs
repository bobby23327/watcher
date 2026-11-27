using Godot;
using System;
using System.Threading.Tasks;

public partial class BoatWakeOceanTest : AsyncSceneTest
{
    private const float TickSeconds = 1f / 30f;
    private const float SpeedMetersPerSecond = 5.4f;
    private const int StepsPerLeg = 50;
    private const int SettleFrames = 4;
    private const int PatchRadiusPixels = 3;
    private const float MinimumTailSignal = 0.017f;
    private const float MaximumCornerFill = 0.015f;
    private const float MaximumCornerToTrailRatio = 0.18f;
    private const float MaximumRebaseColorDelta = 0.023f;
    private static readonly Vector2 Start = new(1031.25f, 1019.25f);
    private static readonly Vector2 Shift = new(1024f, 1024f);
    private static readonly Vector2 Elbow = Start + Vector2.Up * (StepsPerLeg * TickSeconds * SpeedMetersPerSecond);
    private static readonly Vector2 End = Elbow + Vector2.Right * (StepsPerLeg * TickSeconds * SpeedMetersPerSecond);
    private readonly Node3D _station = new();
    private readonly Camera3D _eye = new();
    private Ocean _sea;

    protected override async Task RunTest()
    {
        PrepareSea();
        using var wake = new BoatWake(_sea);
        await SailLShape(wake);
        using var bent = await Capture("bent");
        _sea.PresentVoyageWake(null, Vector4.Zero, Vector2.Zero);
        using var baseline = await Capture("baseline");
        Quieten(wake, Vector2.Zero);
        CheckBentTrail(baseline, bent);
        Rebase(wake);
        using var rebased = await Capture("rebased");
        CheckRebase(bent, rebased);
        GD.Print("Boat wake ocean A/B passed for two chart-space trail legs and a clean inner turn after rebasing.");
        Quit();
    }

    private void PrepareSea()
    {
        const string OceanScene = "res://world/weather/ocean.tscn";
        var scene = GD.Load<PackedScene>(OceanScene) ?? throw new InvalidOperationException($"Cannot load {OceanScene}.");
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(640, 400);
        _sea = scene.Instantiate<Ocean>();
        _station.AddChild(_sea);
        Root.AddChild(_station);
        Root.AddChild(_eye);
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.17f, 0.23f, 0.30f) };
        _eye.Projection = Camera3D.ProjectionType.Orthogonal;
        _eye.Size = 21f;
        Vector2 focus = Start.Lerp(End, 0.5f);
        _eye.GlobalPosition = World(focus, 25f);
        _eye.LookAt(World(focus), Vector3.Forward);
        _eye.MakeCurrent();
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        _sea.SetTideLevel(0f);
        _sea.SetSeaState(Vector2.Zero);
        _sea.RestoreVoyageWaveTime(19.25f);
        var sun = new DirectionalLight3D { RotationDegrees = new(-32f, -48f, 0f) };
        Root.AddChild(sun);
        _sea.UpdateScattering(sun, _eye.Environment);
        _sea._Process(0);
    }

    private async Task SailLShape(BoatWake wake)
    {
        _sea.Hide();
        await SailLeg(wake, Start, Vector2.Up);
        await SailLeg(wake, Elbow, Vector2.Right);
        Quieten(wake, Vector2.Zero);
        _sea.Show();
    }

    private async Task SailLeg(BoatWake wake, Vector2 start, Vector2 direction)
    {
        var ahead = World(direction);
        var heading = Basis.LookingAt(ahead, Vector3.Up);
        for (int index = 0; index < StepsPerLeg; index++)
        {
            Vector2 shaft = start + direction * (index * TickSeconds * SpeedMetersPerSecond);
            var pose = new Transform3D(heading, World(shaft + direction * 4f));
            wake.Advance(TickSeconds, pose, World(shaft), Vector2.Zero, Vector2.Zero, 1f, 1f,
                direction * SpeedMetersPerSecond, nearby: true);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
    }

    private void Quieten(BoatWake wake, Vector2 origin)
    {
        var at = World(End - origin);
        wake.Advance(0f, new(Basis.Identity, at), at, origin, Vector2.Zero, 0f, 0f, Vector2.Zero, nearby: true);
    }

    private void Rebase(BoatWake wake)
    {
        _station.GlobalPosition -= World(Shift);
        _eye.GlobalPosition -= World(Shift);
        _sea.SetVoyageOrigin(Shift);
        _sea._Process(0);
        Quieten(wake, Shift);
    }

    private void CheckBentTrail(Image baseline, Image bent)
    {
        var (old, fresh) = TrailSamples(Vector2.Zero);
        Vector2 empty = Start.Lerp(End, 0.53f);
        float previousLeg = LegSignal(baseline, bent, old, Vector2.Right);
        float currentLeg = PatchSignal(baseline, bent, Project(fresh));
        float innerCorner = PatchSignal(baseline, bent, Project(empty));
        GD.Print($"Boat wake tone delta, previous {previousLeg:F4}, current {currentLeg:F4}, inner corner {innerCorner:F4}.");
        float cornerLimit = Mathf.Min(MaximumCornerFill, Mathf.Min(previousLeg, currentLeg) * MaximumCornerToTrailRatio);
        Require(previousLeg > MinimumTailSignal && currentLeg > MinimumTailSignal && innerCorner < cornerLimit,
            "The actual ocean material did not show both wake legs with a clean inner turn.");
    }

    private float LegSignal(Image baseline, Image bent, Vector2 point, Vector2 across)
    {
        const float ShoulderMeters = 0.45f;
        float midline = PatchSignal(baseline, bent, Project(point));
        float inward = PatchSignal(baseline, bent, Project(point - across * ShoulderMeters));
        float outward = PatchSignal(baseline, bent, Project(point + across * ShoulderMeters));
        return (midline + inward + outward) / 3f;
    }

    private void CheckRebase(Image bent, Image rebased)
    {
        var (old, fresh) = TrailSamples(Shift);
        float previous = PatchSignal(bent, rebased, Project(old));
        float current = PatchSignal(bent, rebased, Project(fresh));
        GD.Print($"Boat wake rebase color delta, previous {previous:F4}, current {current:F4}.");
        Require(previous < MaximumRebaseColorDelta && current < MaximumRebaseColorDelta,
            "The visible wake jumped during a physical origin shift.");
    }

    private (Vector2 Old, Vector2 Fresh) TrailSamples(Vector2 origin)
    {
        const float OldFraction = 0.4f, FreshFraction = 0.64f;
        Vector2 old = Start.Lerp(Elbow, OldFraction) - origin;
        Vector2 fresh = Elbow.Lerp(End, FreshFraction) - origin;
        float legSeconds = StepsPerLeg * TickSeconds;
        return (old + _sea.SampleVoyageWakeCurrent(old) * ((2f - OldFraction) * legSeconds),
            fresh + _sea.SampleVoyageWakeCurrent(fresh) * ((1f - FreshFraction) * legSeconds));
    }

    private Vector2I Project(Vector2 xz) => (Vector2I)_eye.UnprojectPosition(World(xz, _sea.SampleRenderedHeight(xz)));

    private static float PatchSignal(Image a, Image b, Vector2I center)
    {
        float total = 0f;
        const int Diameter = PatchRadiusPixels * 2 + 1;
        for (int z = -PatchRadiusPixels; z <= PatchRadiusPixels; z++)
        for (int x = -PatchRadiusPixels; x <= PatchRadiusPixels; x++)
        {
            var first = a.GetPixel(center.X + x, center.Y + z);
            var second = b.GetPixel(center.X + x, center.Y + z);
            total += Mathf.Abs(first.R - second.R) + Mathf.Abs(first.G - second.G) + Mathf.Abs(first.B - second.B);
        }
        return total / (Diameter * Diameter * 3);
    }

    private async Task<Image> Capture(string label)
    {
        for (int index = 0; index < SettleFrames; index++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = Root.GetTexture().GetImage() ?? throw new InvalidOperationException("Cannot read wake image.");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "capture-wake") >= 0)
        {
            string path = ProjectSettings.GlobalizePath($"res://.godot/boat-wake-{label}.png");
            if (image.SavePng(path) != Error.Ok) throw new System.IO.IOException($"Cannot save {path}.");
        }
        return image;
    }

    private static Vector3 World(Vector2 chart, float y = 0f) => new(chart.X, y, chart.Y);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
