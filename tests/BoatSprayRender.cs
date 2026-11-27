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
    private float _perimeterLift;
    private float _eyeDepth;
    private float _crestSlope;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Boat spray regression requires Forward+ graphics.");
        PrepareScene();
        await CheckBreakingSpray();
        await CheckBowImpact();
        await CheckPerimeterOvertop();
        await CheckCrestSplash();
        await CheckSubsurfaceCover();
        GD.Print("Boat spray passed for ordinary sides, perimeter overtopping, directional helm spray, and subsurface cover.");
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

    private float SampleSideHeight(Vector2 at) =>
        0.13f + _perimeterLift + _sideSlope * Mathf.Clamp(at.X - Offshore.X, -1f, 1f);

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
        await CheckSheetLighting();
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
        var sheets = _boat.GetNode<MultiMeshInstance3D>("BreakingSpray/Sheets");
        air.Hide();
        sheets.Hide();
        using var foam = await Frame("sides-surface-foam");
        air.Show();
        sheets.Show();
        int foamPixels = Compare(dry, foam, Port).Changed + Compare(dry, foam, Starboard).Changed;
        int airPixels = Compare(foam, composed, Port).Changed + Compare(foam, composed, Starboard).Changed;
        GD.Print($"Hull spray layers: surface {foamPixels}px, airborne {airPixels}px.");
        if (foamPixels < 60 || airPixels < 100)
            throw new InvalidOperationException("Surface foam and airborne spray must both contribute visibly.");
    }

    private async Task CheckSheetLighting()
    {
        const int MinimumRelitPixels = 90;
        var air = _boat.GetNode<MultiMeshInstance3D>("BreakingSpray/Air");
        var sheets = _boat.GetNode<MultiMeshInstance3D>("BreakingSpray/Sheets");
        air.Hide();
        using var ambient = await Frame();
        var lamp = new OmniLight3D
        {
            Position = Offshore + new Vector3(2.5f, 1.7f, -1.2f),
            LightColor = new Color(1f, 0.48f, 0.22f),
            LightEnergy = 3.5f,
            LightCullMask = sheets.Layers,
            OmniRange = 8f,
        };
        Root.AddChild(lamp);
        using var lit = await Frame("sides-lamp");
        lamp.QueueFree();
        air.Show();
        int relit = Compare(ambient, lit, Starboard).Changed;
        GD.Print($"Airborne water sheets relit by a masked local lamp: {relit}px.");
        if (relit < MinimumRelitPixels)
            throw new InvalidOperationException("A local lamp must visibly relight the starboard water sheet.");
    }

    private async Task CheckBowImpact()
    {
        const float ImpactStrength = 0.8f;
        const int ExpectedBilateralSheets = 2;
        var spray = _boat.GetNode<BoatBreakingSpray>("BreakingSpray");
        var sheets = spray.GetNode<MultiMeshInstance3D>("Sheets");
        spray.EmitBowImpact(Offshore + new Vector3(0f, 0.13f, -3.1f), ImpactStrength);
        AdvanceBoat(12, 0f);
        if (sheets.Multimesh.VisibleInstanceCount != ExpectedBilateralSheets)
            throw new InvalidOperationException("A single bow impact must emit one water sheet on each side.");
        using var impact = await Frame("bow-slap");
        AdvanceBoat(96, 0f);
        RequireEmptySpray("Bow impact spray persisted after the pulse had expired.");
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

    private async Task CheckPerimeterOvertop()
    {
        _sideSlope = 0f;
        _perimeterLift = 1.4f;
        _eye.Size = 11.5f;
        _eye.LookAtFromPosition(Offshore + Vector3.Up * 14f, Offshore, Vector3.Forward);
        _eye.ResetPhysicsInterpolation();
        _sea.BindVoyageHull(_boat);
        _sea.SetTideLevel(1.4f);
        _sea._Process(0);
        _boat.Tie(Offshore, 0f);
        AdvanceBoat(24, 0f);
        RequireEmptySpray("High water alone generated perimeter spray before an overtopping");
        using var before = await Frame("perimeter-clear");
        var rim = new BoatOverwash(new Transform3D(Basis.Identity, Offshore + Vector3.Forward * 0.3f),
            new(1.72f, 4.21f, 0.22f), 1.38f, 1f);
        _boat.SetOverwash(rim);
        AdvanceBoat(16, 0f);
        using var crest = await Frame("perimeter-crest");
        RequirePerimeterSpray(before, crest);
        RequireClearDeck(before, crest);
        _boat.SetOverwash(default);
        AdvanceBoat(120, 0f);
        RequireEmptySpray("Perimeter spray persisted after the overtopping ended");
        await CheckOneSidedOverwash(before, rim);
        _perimeterLift = 0f;
        _sea.SetTideLevel(0f);
    }

    private async Task CheckOneSidedOverwash(Image before, BoatOverwash rim)
    {
        _perimeterLift = 0.92f;
        _sideSlope = 0.60f;
        _boat.SetOverwash(rim);
        AdvanceBoat(20, 0f);
        using var spray = await Frame("perimeter-starboard-approach");
        int wet = Compare(before, spray, Starboard).Changed;
        int dry = Compare(before, spray, Port).Changed;
        GD.Print($"Directional overwash: wet side {wet}px, sheltered side {dry}px.");
        if (wet < 140 || dry * 4 >= wet)
            throw new InvalidOperationException("The low side must stay clear when only the opposite wave reaches the view.");
        _boat.SetOverwash(default);
        AdvanceBoat(120, 0f);
    }

    private void RequirePerimeterSpray(Image before, Image crest)
    {
        var positions = new Vector3[] { new(0f, 1.4f, -4.60f), new(-1.84f, 1.4f, -4.20f),
            new(1.84f, 1.4f, -4.20f), new(0f, 1.4f, 4.03f) };
        var counts = new int[positions.Length];
        var size = new Vector2(0.13f, 0.17f);
        for (int index = 0; index < positions.Length; index++)
        {
            var center = _eye.UnprojectPosition(Offshore + positions[index]) / (Vector2)FrameSize;
            counts[index] = Compare(before, crest, new Rect2(center - size * 0.5f, size)).Changed;
        }
        GD.Print($"Perimeter crest pixels at stem, forward port, forward starboard and stern: {string.Join(", ", counts)}.");
        if (Array.Exists(counts, count => count < 120))
            throw new InvalidOperationException("Overtopping must cover the stem, both forward sides, and the stern.");
    }

    private void RequireEmptySpray(string failure)
    {
        var foam = _boat.GetNode<MultiMeshInstance3D>("BreakingSpray/Foam");
        var air = _boat.GetNode<MultiMeshInstance3D>("BreakingSpray/Air");
        var sheets = _boat.GetNode<MultiMeshInstance3D>("BreakingSpray/Sheets");
        if (foam.Multimesh.VisibleInstanceCount != 0 || air.Multimesh.VisibleInstanceCount != 0 ||
            sheets.Multimesh.VisibleInstanceCount != 0)
            throw new InvalidOperationException(failure);
    }

    private void RequireClearDeck(Image before, Image crest)
    {
        var center = _eye.UnprojectPosition(Offshore + new Vector3(0f, 0.8f, 1.78f)) / (Vector2)FrameSize;
        var size = new Vector2(0.055f, 0.14f);
        int deckPixels = Compare(before, crest, new Rect2(center - size * 0.5f, size)).Changed;
        if (deckPixels > 12)
            throw new InvalidOperationException($"Spray penetrated the open aft deck in {deckPixels}px.");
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

    private async Task CheckSubsurfaceCover()
    {
        int filmInjections = 0;
        float occlusion = 0f;
        _crest.Configure(SampleCrestHeight, injectFilm: (_, strength) => { if (strength > 0) filmInjections++; },
            updateAudio: coverage => occlusion = coverage);
        await PrepareWaterlineProbe();
        uint previousCrossing = _crest.ConfirmedPulseSerial;
        RiseToContact();
        if (_crest.ConfirmedPulseSerial != previousCrossing)
            throw new InvalidOperationException("An approaching wave which stayed below the eye confirmed an overtopping.");
        using var covered = await Frame("helm-waterline-cover");
        using var uncovered = await WithoutContactBand();
        RequireSubsurfaceBand(uncovered, covered);
        if (!(occlusion is > 0f and < 1f) || filmInjections != 1)
            throw new InvalidOperationException("Partial water contact must occlude the helm and inject one film pulse.");

        uint firstPulse = _crest.PulseSerial;
        ConfirmCrossing(firstPulse);
        AdvanceCrest(42);
        if (occlusion != 0f || filmInjections != 1)
            throw new InvalidOperationException("An ended crest must release audio and retain a single film event.");
        CheckSecondCrest(firstPulse);
        _crest.Clear();
        if (occlusion != 0f) throw new InvalidOperationException("Leaving the helm held the audio occlusion.");
    }

    private async Task PrepareWaterlineProbe()
    {
        _crest.Clear();
        _eye.Near = 0.14f;
        _eye.RotationDegrees = new(-12f, 0f, 9f);
        _eye.ResetPhysicsInterpolation();
        using (await Frame()) { }
        _crestSlope = 0.28f;
        _eyeDepth = -0.55f;
        AdvanceCrest(24);
    }

    private void ConfirmCrossing(uint firstPulse)
    {
        _eyeDepth = 0.025f;
        AdvanceCrest(4);
        if (_crest.ConfirmedPulseSerial != firstPulse)
            throw new InvalidOperationException("The confirmed crest did not report an actual eye crossing.");
    }

    private void CheckSecondCrest(uint firstPulse)
    {
        _eyeDepth = -0.20f;
        AdvanceCrest(5);
        RiseToContact();
        if (_crest.PulseSerial != firstPulse + 1)
            throw new InvalidOperationException("A second rise from a shallow trough did not trigger a fresh overtopping.");
    }

    private void RiseToContact()
    {
        const float ContactEyeDepth = -0.015f;
        const int RiseTicks = 12;
        float start = _eyeDepth;
        for (int tick = 1; tick <= RiseTicks; tick++)
        {
            _eyeDepth = Mathf.Lerp(start, ContactEyeDepth, (float)tick / RiseTicks);
            AdvanceCrest(1);
        }
        AdvanceCrest(6);
    }

    private async Task<Image> WithoutContactBand()
    {
        var material = (ShaderMaterial)_crest.GetNode<ColorRect>("Sheet").Material;
        using var active = material.GetShaderParameter("near_plane_active");
        material.SetShaderParameter("near_plane_active", false);
        var image = await Frame("helm-waterline-without-cover");
        material.SetShaderParameter("near_plane_active", active);
        return image;
    }

    private void RequireSubsurfaceBand(Image before, Image covered)
    {
        int core = 0, tail = 0, outside = 0, coreChanged = 0, tailChanged = 0, outsideChanged = 0;
        var size = (Vector2)FrameSize;
        float topLeft = ProjectedDepth(Vector2.Zero), topRight = ProjectedDepth(new(size.X, 0f));
        float bottomLeft = ProjectedDepth(new(0f, size.Y)), bottomRight = ProjectedDepth(size);
        for (int x = 0; x < FrameSize.X; x += 4)
        {
            float u = (x + 0.5f) / size.X;
            float top = Mathf.Lerp(topLeft, topRight, u), bottom = Mathf.Lerp(bottomLeft, bottomRight, u);
            for (int y = 0; y < FrameSize.Y; y += 4)
            {
                float v = (y + 0.5f) / size.Y;
                float across = Mathf.Lerp(topRight - topLeft, bottomRight - bottomLeft, v) * size.Y / size.X;
                float span = new Vector2(across, bottom - top).Length();
                float depth = Mathf.Lerp(top, bottom, v) / span;
                bool changed = ColorChanged(before.GetPixel(x, y), covered.GetPixel(x, y));
                if (depth is > 0.05f and < 0.17f) { core++; if (changed) coreChanged++; }
                if (depth is > 0.22f and < 0.29f) { tail++; if (changed) tailChanged++; }
                if (depth > 0.41f) { outside++; if (changed) outsideChanged++; }
            }
        }
        GD.Print($"Subsurface contact changed {coreChanged}/{core} near, {tailChanged}/{tail} deep and {outsideChanged}/{outside} beyond the foam.");
        if (core < 80 || tail < 80 || outside < 80 || coreChanged < core / 20 || tailChanged < tail / 12 || outsideChanged > outside / 20)
            throw new InvalidOperationException("The foam must cover the tilted waterline and taper below it.");
    }

    private float ProjectedDepth(Vector2 at)
    {
        var point = _eye.ProjectPosition(at, _eye.Near);
        return SampleCrestHeight(new(point.X, point.Z)) - point.Y;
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
            if (!ColorChanged(dry, wet)) continue;
            total++;
            center += x / dimensions.X;
        }
        return (total, total > 0 ? center / total : 0.5f);
    }

    private static bool ColorChanged(Color dry, Color wet) =>
        new Vector3(dry.R - wet.R, dry.G - wet.G, dry.B - wet.B).LengthSquared() >= VisibleColorChange * VisibleColorChange;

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
