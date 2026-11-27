using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class BoatSprayRender : AsyncSceneTest
{
    private const float StepSeconds = 1f / 60f;
    private const float VisibleColorChange = 0.025f;
    private static readonly Vector3 Offshore = new(500f, 0f, 800f);
    private static readonly Vector2I FrameSize = new(640, 360);
    private static readonly Rect2 Port = new(0.07f, 0.12f, 0.37f, 0.76f);
    private static readonly Rect2 Starboard = new(0.56f, 0.12f, 0.37f, 0.76f);

    private readonly Camera3D _eye = new();
    private SurveyBoat _boat;
    private Ocean _sea;
    private float _sideSlope;
    private float _perimeterLift;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Boat spray regression requires Forward+ graphics.");
        PrepareScene();
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--bow-orbit") >= 0)
        {
            await CaptureBowOrbit();
            Quit();
            return;
        }
        await CheckBreakingSpray();
        await CheckBowImpact();
        await CheckPerimeterOvertop();
        GD.Print("Boat spray passed for ordinary sides, bow impact, lighting and directional rim overtopping.");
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
        RequireEmptySpray("A spray batch was still active after stopping");
        // Compare at the same instant so lights on the boat cannot register as lingering spray.
        var sprayRoot = _boat.GetNode<BoatBreakingSpray>("BreakingSpray");
        sprayRoot.Hide();
        using var noSpray = await Frame();
        sprayRoot.Show();
        RequireDry(noSpray, settled, "Spray persisted after the boat stopped");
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
        EmitBowPair();
        using var impact = await Frame("bow-slap");
        AdvanceBoat(96, 0f);
        RequireEmptySpray("Bow impact spray persisted after the pulse had expired.");
    }

    private MultiMesh EmitBowPair()
    {
        var spray = _boat.GetNode<BoatBreakingSpray>("BreakingSpray");
        var sheets = spray.GetNode<MultiMeshInstance3D>("Sheets").Multimesh;
        spray.EmitBowImpact(Offshore + new Vector3(0f, 0.13f, -3.1f), 0.8f);
        AdvanceBoat(12, 0f);
        if (sheets.VisibleInstanceCount != 2) throw new InvalidOperationException("Expected two bow sheets.");
        return sheets;
    }

    private async Task CaptureBowOrbit()
    {
        const int Views = 72;
        var sheets = EmitBowPair();
        var spray = _boat.GetNode<BoatBreakingSpray>("BreakingSpray");
        spray._Process(0);
        spray.SetProcess(false);
        var frozen = new[] { sheets.GetInstanceCustomData(0), sheets.GetInstanceCustomData(1) };
        var target = Offshore + new Vector3(0f, 0.95f, -2.9f);
        _eye.Projection = Camera3D.ProjectionType.Perspective;
        _eye.Fov = 35f;
        for (int i = 0; i < Views; i++)
        {
            float angle = Mathf.Tau * i / Views;
            var offset = new Vector3(7.6f * Mathf.Sin(angle), 3.5f, -7.6f * Mathf.Cos(angle));
            _eye.LookAtFromPosition(target + offset, target);
            _eye.ResetPhysicsInterpolation();
            SetBowShape(sheets, frozen, BoatBreakingSpray.Tile.OverwashCurl);
            using var before = await Frame();
            SetBowShape(sheets, frozen, BoatBreakingSpray.Tile.BowImpactCurl);
            using var after = await Frame();
            SaveOrbitFrame(before, i, "before");
            SaveOrbitFrame(after, i, "after");
            if (i == 0 && Compare(before, after, new Rect2(0, 0, 1, 1)).Changed < 80)
                throw new InvalidOperationException("Bow-on silhouettes should differ at the same impact age.");
        }
        GD.Print($"Captured {Views} paired bow views from a single frozen impact.");
    }

    private static void SetBowShape(MultiMesh sheets, Color[] frozen, BoatBreakingSpray.Tile tile)
    {
        for (int i = 0; i < frozen.Length; i++)
        {
            var data = frozen[i];
            if (Mathf.FloorToInt(data.B) != (int)BoatBreakingSpray.Tile.BowImpactCurl)
                throw new InvalidOperationException("Expected the dedicated bow impact shape.");
            data.B = (int)tile + (data.B - Mathf.Floor(data.B));
            sheets.SetInstanceCustomData(i, data);
        }
    }

    private static void SaveOrbitFrame(Image image, int index, string variant)
    {
        if (image.SavePng($"res://.godot/bow-orbit-{index:D2}-{variant}.png") != Error.Ok)
            throw new IOException("Cannot write bow orbit frame.");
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
        const float BelowRimLift = 0.56f;
        _sideSlope = 0f;
        _perimeterLift = BelowRimLift;
        _eye.Size = 11.5f;
        _eye.LookAtFromPosition(Offshore + Vector3.Up * 14f, Offshore, Vector3.Forward);
        _eye.ResetPhysicsInterpolation();
        _sea.BindVoyageHull(_boat);
        _sea.SetTideLevel(1.4f);
        _sea._Process(0);
        _boat.Tie(Offshore, 0f);
        AdvanceBoat(24, 0f);
        RequireEmptySpray("Water below the rim generated overtopping spray");
        using var before = await Frame("perimeter-clear");
        _perimeterLift = 1.54f;
        AdvanceBoat(16, 0f);
        using var crest = await Frame("perimeter-crest");
        RequirePerimeterSpray(before, crest);
        RequireClearDeck(before, crest);
        _perimeterLift = BelowRimLift;
        AdvanceBoat(120, 0f);
        RequireEmptySpray("Perimeter spray persisted after the overtopping ended");
        _perimeterLift = 2.75f;
        AdvanceBoat(24, 0f);
        RequireEmptySpray("A deeply submerged rim emitted whitewater high above the boat");
        await CheckOneSidedOverwash(before);
        _perimeterLift = 0f;
        _sea.SetTideLevel(0f);
    }

    private async Task CheckOneSidedOverwash(Image before)
    {
        _perimeterLift = 0.64f;
        _sideSlope = 0.66f;
        AdvanceBoat(20, 0f);
        using var spray = await Frame("perimeter-starboard-approach");
        int wet = Compare(before, spray, Starboard).Changed;
        int dry = Compare(before, spray, Port).Changed;
        GD.Print($"Directional overwash: wet side {wet}px, sheltered side {dry}px.");
        if (wet < 140 || dry * 4 >= wet)
            throw new InvalidOperationException("The low side must stay clear when only the opposite rim overtops.");
        _sideSlope = _perimeterLift = 0f;
        AdvanceBoat(120, 0f);
    }

    private void RequirePerimeterSpray(Image before, Image crest)
    {
        var positions = new Vector3[] { new(0f, 1.65f, -4.1f), new(-0.64f, 1.65f, -3.3f),
            new(0.64f, 1.65f, -3.3f), new(0f, 1.65f, 3.5f) };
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
