using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class BoatSprayRender : AsyncSceneTest
{
    private const float StepSeconds = 1f / 60f;
    private const float VisibleColorChange = 0.025f;
    private const float HelmEyeHeight = 1.10f;
    private static readonly Vector3 Offshore = new(500f, 0f, 800f);
    private static readonly Vector2I FrameSize = new(640, 360);
    private static readonly Rect2 Port = new(0.07f, 0.12f, 0.37f, 0.76f);
    private static readonly Rect2 Starboard = new(0.56f, 0.12f, 0.37f, 0.76f);
    private static readonly Rect2 UpperGlass = new(0.05f, 0.06f, 0.90f, 0.34f);
    private static readonly Rect2 LowerGlass = new(0.05f, 0.56f, 0.90f, 0.37f);
    private static readonly Rect2 Glass = new(0.03f, 0.08f, 0.94f, 0.84f);

    private readonly Camera3D _eye = new();
    private SurveyBoat _boat;
    private Ocean _sea;
    private BoatCrestSplash _crest;
    private float _sideSlope;
    private float _eyeDepth;
    private float _crestSlope;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Boat spray regression requires Forward+ graphics.");
        PrepareScene();
        await CheckBreakingSpray();
        await CheckCrestSplash();
        GD.Print("Boat spray passed for both sides, airborne and surface layers, motion, calm, and directional helm overtopping.");
        Quit();
    }

    private void PrepareScene()
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.HdrOutputRequested = false;
        Root.Size = FrameSize;
        _eye.Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new(0.24f, 0.36f, 0.44f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new(0.68f, 0.80f, 0.91f),
            AmbientLightEnergy = 0.72f
        };
        Root.AddChild(_eye);
        _eye.MakeCurrent();
        _eye.Projection = Camera3D.ProjectionType.Orthogonal;
        _eye.Size = 9.5f;
        _eye.LookAtFromPosition(Offshore + new Vector3(0f, 11f, 9f), Offshore);
        PrepareSea();
        _boat = GD.Load<PackedScene>("res://game/voyage/boat/survey_boat.tscn").Instantiate<SurveyBoat>();
        _boat.Freeze = true;
        Root.AddChild(_boat);
        _boat.Configure(at => new BoatWater(SampleSideHeight(at), 30f, Vector2.Zero, Vector2.Zero),
            surfaceHeight: SampleSideHeight);
        _boat.Place(Offshore, 0f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        _crest = new BoatCrestSplash();
        _crest.Configure(SampleCrestHeight);
        Root.AddChild(_crest);
    }

    private void PrepareSea()
    {
        _sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        Root.AddChild(_sea);
        var sun = new DirectionalLight3D { RotationDegrees = new(-37f, -36f, 0f), LightEnergy = 0.6f };
        Root.AddChild(sun);
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        _sea.SetSeaState(Vector2.Zero);
        _sea.SetTideLevel(0f);
        _sea.UpdateScattering(sun, _eye.Environment);
        _sea._Process(0);
    }

    private float SampleSideHeight(Vector2 at) => 0.13f + _sideSlope * Mathf.Clamp(at.X - Offshore.X, -1f, 1f);

    private float SampleCrestHeight(Vector2 at) =>
        _eye.GlobalPosition.Y + _eyeDepth + _crestSlope * (at.X - _eye.GlobalPosition.X);

    private void AdvanceBoat(int ticks, float speed)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            _boat.LinearVelocity = Vector3.Forward * speed;
            _boat.Step(StepSeconds, Vector2.Zero, nearby: true);
        }
    }

    private async Task CheckBreakingSpray()
    {
        using var dry = await Frame("sides-still");
        AdvanceBoat(36, 0f);
        using var stopped = await Frame();
        RequireDry(dry, stopped, "A stationary hull generated breaking spray");
        AdvanceBoat(39, BoatDrive.CruiseMetersPerSecond);
        using var spray = await Frame("sides-breaking");
        int port = Compare(dry, spray, Port).Changed, starboard = Compare(dry, spray, Starboard).Changed;
        GD.Print($"Hull spray coverage: port {port}px, starboard {starboard}px.");
        if (port < 120 || starboard < 120)
            throw new InvalidOperationException("Breaking spray must be visible outside both gunwales.");
        await CheckBreakingLayers(dry, spray);
        AdvanceBoat(9, BoatDrive.CruiseMetersPerSecond);
        using var moved = await Frame("sides-moving");
        if (Compare(spray, moved, Port).Changed < 55 || Compare(spray, moved, Starboard).Changed < 55)
            throw new InvalidOperationException("Breaking spray must move between frames at a steady sailing speed.");
        AdvanceBoat(96, 0f);
        using var settled = await Frame("sides-cleared");
        RequireDry(dry, settled, "Spray persisted after the boat stopped");
        await CheckOffsetWave(dry);
    }

    private async Task CheckBreakingLayers(Image dry, Image composed)
    {
        var air = _boat.GetNode<MultiMeshInstance3D>("BreakingSpray/Air");
        air.Hide();
        using var foam = await Frame("sides-surface-foam");
        air.Show();
        int foamPixels = Compare(dry, foam, Port).Changed + Compare(dry, foam, Starboard).Changed;
        int airPixels = Compare(foam, composed, Port).Changed + Compare(foam, composed, Starboard).Changed;
        GD.Print($"Hull spray layers: surface {foamPixels}px, airborne {airPixels}px.");
        if (foamPixels < 60 || airPixels < 100)
            throw new InvalidOperationException("Surface foam and airborne spray must both contribute visibly.");
    }

    private async Task CheckOffsetWave(Image dry)
    {
        _sideSlope = 0.52f;
        AdvanceBoat(36, BoatDrive.CruiseMetersPerSecond);
        using var sideWave = await Frame("sides-offset-wave");
        int port = Compare(dry, sideWave, Port).Changed, starboard = Compare(dry, sideWave, Starboard).Changed;
        GD.Print($"One-sided wave spray coverage: port {port}px, starboard {starboard}px.");
        if (starboard < port * 1.2f || starboard < 120)
            throw new InvalidOperationException("The higher wave at the starboard side must break more strongly.");
        AdvanceBoat(96, 0f);
    }

    private async Task CheckCrestSplash()
    {
        _eye.Projection = Camera3D.ProjectionType.Perspective;
        _eye.Fov = 72f;
        _eye.GlobalPosition = _boat.Seat.GlobalPosition + Vector3.Up * HelmEyeHeight;
        _eye.RotationDegrees = new(-5f, 0f, 0f);
        _eye.ResetPhysicsInterpolation();
        _sea._Process(0);
        using var dry = await Frame("helm-clear");
        float fromRight = await CheckCrestPass(dry, 0.58f, "helm-crest-starboard");
        float fromLeft = await CheckCrestPass(dry, -0.58f, "helm-crest-port");
        if (Mathf.Abs(fromRight - fromLeft) < 0.06f)
            throw new InvalidOperationException("Opposite wave directions should move the splash across the windscreen.");
        await CheckCameraCut(dry);
    }

    private async Task CheckCameraCut(Image dry)
    {
        TriggerCrest(0.58f);
        if (_crest.Opacity <= 0f) throw new InvalidOperationException("The crest effect did not rearm.");
        var alternate = new Camera3D { Transform = _eye.Transform };
        Root.AddChild(alternate);
        _crest.Observe(alternate, StepSeconds);
        alternate.QueueFree();
        using var cut = await Frame();
        RequireClearCrest(dry, cut, "A different waterline camera retained the helm's prior spray");
        TriggerCrest(0.58f);
        if (_crest.Opacity <= 0f) throw new InvalidOperationException("The crest effect did not rearm.");
        _crest.Clear();
        using var disembarked = await Frame();
        RequireClearCrest(dry, disembarked, "Clearing the departing helm left water spray on screen");
    }

    private async Task<float> CheckCrestPass(Image dry, float slope, string label)
    {
        TriggerCrest(slope);
        using var splash = await Frame(label);
        var (coverage, centroid) = Compare(dry, splash, Glass);
        int upper = Compare(dry, splash, UpperGlass).Changed;
        int lower = Compare(dry, splash, LowerGlass).Changed;
        GD.Print($"{label}: {coverage}px, upper {upper}px, lower {lower}px, centroid x {centroid:F3}.");
        if (coverage < 1900 || upper < 90 || lower < 300)
            throw new InvalidOperationException("Overtopping water must cover several regions of the helm view.");
        AdvanceCrest(7);
        using var trailing = await Frame(label + "-trailing");
        if (Compare(splash, trailing, Glass).Changed < 600)
            throw new InvalidOperationException("The passing spray sheet and its droplets must visibly evolve.");
        AdvanceCrest(96);
        using var submerged = await Frame(label + "-cleared");
        RequireClearCrest(dry, submerged, "Sustained immersion retriggered the crest overlay");
        return centroid;
    }

    private void TriggerCrest(float slope)
    {
        _crestSlope = slope;
        _eyeDepth = -0.62f;
        AdvanceCrest(24);
        bool startedBeforeImpact = false;
        for (int tick = 0; tick < 16; tick++)
        {
            _eyeDepth += 0.066f;
            AdvanceCrest(1);
            startedBeforeImpact |= _eyeDepth < 0f && _crest.Opacity > 0f;
        }
        if (!startedBeforeImpact)
            throw new InvalidOperationException("A fast-rising approach must mask the view before the eye is submerged.");
        AdvanceCrest(3);
    }

    private void AdvanceCrest(int ticks)
    {
        for (int tick = 0; tick < ticks; tick++) _crest.Observe(_eye, StepSeconds);
    }

    private static (int Changed, float Centroid) Compare(Image before, Image after, Rect2 region)
    {
        int total = 0;
        float center = 0f;
        var dimensions = (Vector2)before.GetSize();
        var first = (Vector2I)(region.Position * dimensions);
        var end = (Vector2I)(region.End * dimensions);
        for (int y = first.Y; y < end.Y; y++)
        for (int x = first.X; x < end.X; x++)
        {
            var dry = before.GetPixel(x, y);
            var wet = after.GetPixel(x, y);
            var change = new Vector3(dry.R - wet.R, dry.G - wet.G, dry.B - wet.B);
            if (change.LengthSquared() < VisibleColorChange * VisibleColorChange) continue;
            total++;
            center += x / dimensions.X;
        }
        return (total, total > 0 ? center / total : 0.5f);
    }

    private static void RequireDry(Image dry, Image candidate, string failure)
    {
        var changed = Compare(dry, candidate, new Rect2(0f, 0f, 1f, 1f)).Changed;
        if (changed > 8) throw new InvalidOperationException($"{failure}: {changed}px remained visible.");
    }

    private void RequireClearCrest(Image dry, Image candidate, string failure)
    {
        int changed = Compare(dry, candidate, Glass).Changed;
        int maximumBackgroundDrift = FrameSize.X * FrameSize.Y / 1000;
        if (_crest.Visible || _crest.Opacity > 0f || changed > maximumBackgroundDrift)
            throw new InvalidOperationException($"{failure}: opacity {_crest.Opacity:F3}, changed {changed}px.");
    }

    private async Task<Image> Frame(string label = null)
    {
        for (int i = 0; i < 3; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = Root.GetTexture().GetImage();
        if (label != null && Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0
            && image.SavePng($"res://.godot/boat-spray-{label}.png") != Error.Ok)
            throw new IOException($"Cannot save the boat spray frame {label}.");
        return image;
    }
}
