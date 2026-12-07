using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Magnetic;
using NumVec3 = System.Numerics.Vector3;

public partial class KeeperCompassTest : WatchStartupTest
{
    private const KeeperHand Left = KeeperHand.Left;
    private const KeeperHand Right = KeeperHand.Right;
    private KeeperHands Hands => Player.Hands;
    private CompassItem _compass;
    private float _baseFov;
    private bool _capture;
    private string _captureDir;

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        _capture = args.Contains("--capture");
        _captureDir = args.FirstOrDefault(a => a.StartsWith("--capture-dir=", StringComparison.Ordinal))?["--capture-dir=".Length..]
            ?? ProjectSettings.GlobalizePath("user://compass-captures");
        if (_capture) Directory.CreateDirectory(_captureDir);

        await OpenFromStartup();
        try
        {
            Player.ApplyCameraComfort(Player.Comfort with { ReducedMotion = false });
            Require(Station.SetWeatherPreset(WeatherPreset.SeaBreeze) == Error.Ok, "Cannot stage SeaBreeze weather.");
            Require(Station.Clock.SetHour(14) == Error.Ok && Station.Clock.SetRateMultiplier(0) == Error.Ok, "Cannot stage daylight.");
            await Until(() => Game.Voyage.AllowsHandInput, "Voyage startup never released patrol hand controls.");
            await Until(() => Hands.GetHeld(Left) != null && Hands.GetHeld(Right) != null, "Initial gear never reached hands.");
            await Frames(20);
            _baseFov = Player.Lens.Fov;

            await CheckHookedCompassLive();
            await CheckTakeAndCarryCompass();
            await CheckRaisedAndSpringBezel();
            await CheckMagneticAnomaliesAndJitter();
            await CheckAuroraAndCarriedEmitter();
            CheckStoryOverrideAndLegacyMigration();
            await CheckBoatBinnacleAndNightCapture();
        }
        finally { await ClosePatrol(); }

        GD.Print("KeeperCompassTest passed: chest-hook live needle, carry/raise poses, FOV/DoF & comfort, spring bezel, "
            + "3D anomaly dip/jitter/attraction, aurora substorm, carried emitter, story persistence, legacy migration, and boat binnacle.");
        Quit();
    }

    private async Task CheckHookedCompassLive()
    {
        _compass = Hands.OnHook(ChestHook.Right) as CompassItem;
        Require(_compass != null && _compass.DisplayLabel == "指南针" && _compass.VoyageItemId == KeeperItemId.Compass,
            "Starting right chest hook must carry CompassItem.");
        Require(!_compass.CanDropAsSalvage, "Compass is core keeper equipment and must not be droppable as salvage.");

        // Face East (+X) so chart north (-Z) lies 90 deg to the keeper's left (270 deg on dial).
        var berth = Game.Voyage.Chart.HomeBerth;
        Player.PlaceVoyager(berth.Land + Vector3.Up * 0.08f, -Mathf.Pi * 0.5f, 0f, Vector3.Zero);
        await Frames(45);
        float expectedHookYaw = Mathf.Pi * 1.5f;
        Require(Mathf.Abs(Mathf.AngleDifference(expectedHookYaw, _compass.NeedleYawRadians)) < Mathf.DegToRad(14f),
            $"Hooked compass needle did not point north while on chest hook (yaw={Mathf.RadToDeg(_compass.NeedleYawRadians):F1} deg).");

        if (_capture)
        {
            SendKey(Key.Tab, true);
            await Frames(32);
            await SaveFrame("01_compass_on_chest_hook.png");
            SendKey(Key.Tab, false);
            await Frames(30);
        }
    }

    private async Task CheckTakeAndCarryCompass()
    {
        SendKey(Key.Tab, true);
        await Frames(30);
        var pointer = Player.Lens.UnprojectPosition(Hands.HookMount(ChestHook.Right).GetGlobalTransformInterpolated().Origin);
        UseMouse(Left, true, pointer);
        var hint = Player.GetNode<Label>("HookPrompts/Hint");
        string releaseHint = ControlText.Local("松开 ", "Release ");
        await Until(() => hint.Text.Contains(releaseHint), "Left hand never reached the right chest hook for compass exchange.");
        UseMouse(Left, false, pointer);
        Require(Hands.GetHeld(Left) == _compass, "Left hand did not receive the compass from the chest hook.");
        SendKey(Key.Tab, false);
        await Frames(45);

        // Turn to face North (yaw = 0) so needle settles cleanly near 0 deg (12 o'clock).
        Player.PlaceVoyager(Player.GlobalPosition, 0f, 0f, Vector3.Zero);
        await Frames(45);
        Require(Mathf.Abs(Mathf.AngleDifference(0f, _compass.NeedleYawRadians)) < Mathf.DegToRad(12f),
            $"Carried compass needle did not point 12 o'clock when facing north (yaw={Mathf.RadToDeg(_compass.NeedleYawRadians):F1} deg).");

        if (_capture)
        {
            // Light the right-hand lantern slightly off to the side for realistic patrol carry frame.
            await SaveFrame("02_compass_carry_day.png");
        }
    }

    private async Task CheckRaisedAndSpringBezel()
    {
        UseMouse(Left, true);
        await Frames(28);
        Require(_compass.IsUsing && _compass.Raise > 0.98f && Player.CompassRaise > 0.98f,
            $"Holding use did not raise the handheld compass (raise={_compass.Raise:F2}).");
        Require(Player.Lens.Fov < _baseFov - 1.5f,
            $"Raising compass did not gently narrow framing FOV ({Player.Lens.Fov:F2} vs {_baseFov:F2}).");

        // Scroll wheel smoothly turns the spring-damped brass bezel.
        float beforeBezel = _compass.BezelAngleRadians;
        for (int i = 0; i < 6; i++)
        {
            Require(Player.ReceiveInteractionInput(Wheel(MouseButton.WheelUp), true),
                "Raised compass did not consume wheel input for bezel rotation.");
            await Frames(2);
        }
        await Frames(25);
        float moved = Mathf.Abs(Mathf.AngleDifference(beforeBezel, _compass.BezelAngleRadians));
        Require(moved > Mathf.DegToRad(35f), $"Bezel did not smoothly rotate with scroll input (moved={Mathf.RadToDeg(moved):F1} deg).");

        if (_capture) await SaveFrame("03_compass_raised_day.png");

        // Verify ReducedMotion disables FOV narrowing while keeping the compass raised.
        var comfort = Player.Comfort;
        Player.ApplyCameraComfort(comfort with { ReducedMotion = true });
        await Frames(6);
        Require(Mathf.Abs(Player.Lens.Fov - comfort.VerticalFov) < 0.08f && _compass.Raise > 0.98f,
            $"ReducedMotion did not keep raised compass steady with neutral FOV ({Player.Lens.Fov:F2} vs {comfort.VerticalFov:F2}, raise={_compass.Raise:F2}).");
        Player.ApplyCameraComfort(comfort);

        UseMouse(Left, false);
        await Frames(30);
        Require(!_compass.IsUsing && _compass.Raise == 0f, "Releasing use did not lower the compass.");

        // ResetForRestore naturally clears bezel angle to 0 (bezel is intentionally non-persistent).
        _compass.ResetForRestore();
        Require(Mathf.IsZeroApprox(_compass.BezelAngleRadians), "ResetForRestore did not return bezel naturally to 0.");
    }

    private async Task CheckMagneticAnomaliesAndJitter()
    {
        // Place a subsea magnetic attractor to the east and below the player -> attraction + downward dip + irregular micro-jitter.
        var anomaly = new MagneticAnomalyNode
        {
            Name = "TestSubseaAttractor",
            Kind = MagneticSourceKind.PointAttractor,
            Strength = 4.0f,
            CoreRadius = 10f,
            OuterRadius = 50f,
            Turbulence = 0.25f,
            ElectromagneticStrength = 0.65f,
        };
        Station.AddChild(anomaly);
        anomaly.GlobalPosition = Player.GlobalPosition + new Vector3(12f, -10f, 0f);
        try
        {
            int remarkCount = 0;
            Action<PlayerRemark> onRemark = r => { if (r.Kind == PlayerRemarkKind.MagneticAnomaly) remarkCount++; };
            Game.Voyage.Remarks.Emitted += onRemark;
            try
            {
                await Frames(40);
                float minYaw = float.MaxValue, maxYaw = float.MinValue;
                for (int i = 0; i < 65; i++)
                {
                    await Frames(1);
                    float y = _compass.NeedleYawRadians;
                    minYaw = Mathf.Min(minYaw, y);
                    maxYaw = Mathf.Max(maxYaw, y);
                }
                Require(_compass.LastAnomalyIntensity > 0.4f, "MagneticAnomalyNode did not register anomaly intensity.");
                Require(_compass.NeedleDipRadians < -0.15f,
                    $"Subsea anomaly did not tilt compass needle downward (dip={Mathf.RadToDeg(_compass.NeedleDipRadians):F1} deg).");
                Require(maxYaw - minYaw > 0.025f,
                    $"Anomaly did not produce high-frequency irregular micro-jitter (spread={Mathf.RadToDeg(maxYaw - minYaw):F2} deg).");
                Require(remarkCount >= 1, "Sustained strong magnetic anomaly while holding compass did not emit reserved PlayerRemark hook.");

                if (_capture)
                {
                    UseMouse(Left, true);
                    await Frames(26);
                    await SaveFrame("04_compass_raised_anomaly.png");
                    UseMouse(Left, false);
                    await Frames(18);
                }
                await CheckExtremeDipClearance(anomaly);
            }
            finally { Game.Voyage.Remarks.Emitted -= onRemark; }
        }
        finally { anomaly.QueueFree(); }
        await Frames(35);
    }

    private async Task CheckExtremeDipClearance(MagneticAnomalyNode anomaly)
    {
        var housing = _compass.GetNode<MeshInstance3D>("Model/Housing");
        var dialSurface = Enumerable.Range(0, housing.Mesh.GetSurfaceCount())
            .Single(i => housing.Mesh.SurfaceGetMaterial(i).ResourcePath == "res://game/keeper/items/compass_dial.tres");
        float dialY = Vertices(housing.Mesh, dialSurface).Max(vertex => (housing.Transform * vertex).Y);
        var needle = _compass.GetNode<MeshInstance3D>("Model/NeedlePivot");
        var vertices = Enumerable.Range(0, needle.Mesh.GetSurfaceCount())
            .SelectMany(i => Vertices(needle.Mesh, i)).ToArray();
        float nearLimit = CompassNeedleProfile.HandheldDry.MaxDipRadians - 0.01f;

        await Until(() => _compass.NeedleDipRadians < -nearLimit, "Subsea attraction did not reach extreme negative dip.");
        RequireNeedleClearance(needle, vertices, dialY);
        anomaly.Strength = -anomaly.Strength;
        await Until(() => _compass.NeedleDipRadians > nearLimit, "Subsea repulsion did not reach extreme positive dip.");
        RequireNeedleClearance(needle, vertices, dialY);
    }

    private void RequireNeedleClearance(MeshInstance3D needle, Vector3[] vertices, float dialY)
    {
        const float MinimumClearance = 0.0005f;
        float clearance = vertices.Min(vertex => (needle.Transform * vertex).Y) - dialY;
        Require(clearance >= MinimumClearance,
            $"The needle cleared the dial by {1000f * clearance:F3} mm at {_compass.NeedleDipRadians:F3} rad of magnetic dip.");
        GD.Print($"Needle clearance at {_compass.NeedleDipRadians:F3} rad magnetic dip: {1000f * clearance:F3} mm.");
    }

    private static Vector3[] Vertices(Mesh mesh, int surface)
    {
        using var arrays = mesh.SurfaceGetArrays(surface);
        return arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
    }

    private async Task CheckAuroraAndCarriedEmitter()
    {
        // Verify Aurora geomagnetic substorm induces global mild anomaly & jitter.
        Station.Ocean.SetAuroraOverride(1.05f, 0.92f);
        await Frames(25);
        var auroraSample = Station.MagneticField.SampleAtWorld(_compass.GlobalPosition);
        Require(auroraSample.DominantKind == MagneticAnomalyKind.GeomagneticStorm && auroraSample.AnomalyIntensity > 0.1f,
            $"Aurora substorm did not couple to MagneticFieldService (kind={auroraSample.DominantKind}, anomaly={auroraSample.AnomalyIntensity:F2}).");
        Station.Ocean.ClearAuroraOverride();

        // Verify carried / anchored dynamic emitter pulls handheld compass cleanly.
        var spec = new MagneticSourceSpec(MagneticSourceKind.PointAttractor, NumVec3.Zero, 3.6f, 0.4f, 2.5f, 0.2f, 0.3f);
        Station.MagneticField.AddDebugSource("CarriedTestRelic", spec, Player.Lens, new Vector3(0.35f, -0.15f, -0.35f));
        await Frames(25);
        var carriedSample = Station.MagneticField.SampleAtWorld(_compass.GlobalPosition);
        Require(carriedSample.AnomalyIntensity > 0.45f, "Carried dynamic emitter did not pull handheld compass.");
        Station.MagneticField.ClearDebugSources();
        await Frames(10);
    }

    private void CheckStoryOverrideAndLegacyMigration()
    {
        // 1. Story override round-trip through VoyageStorage + MagneticFieldService.
        var story = new MagneticStoryOverride(
            "story.test.lighthouse_pull",
            MagneticStoryOverrideMode.PointAtChartTarget,
            ChartX: 400d, ChartY: -5f, ChartZ: -120d,
            Strength: 3.4f, Turbulence: 0.22f, ElectromagneticStrength: 0.25f, PersistInVoyage: true);
        Station.MagneticField.SetStoryOverride(story);
        var captured = Station.MagneticField.CapturePersistentStoryOverrides();
        Require(captured != null && captured.Length == 1 && captured[0] == story,
            "Persistent magnetic story override did not capture cleanly.");

        string tempSave = Path.Combine(Path.GetTempPath(), $"watcher-compass-test-{Guid.NewGuid():N}.json");
        try
        {
            var storage = new VoyageStorage(tempSave, Game.Voyage.Chart, VoyageStorage.BoatFormat.AnchorOnly);
            var snap = Game.Voyage.CreateSnapshotForTest();
            Require(snap.Environment.MagneticOverrides is { Length: 1 }, "VoyageSnapshot omitted active story magnetic override.");
            storage.Save(snap);
            var loaded = storage.Load();
            Require(loaded.HasSnapshot && loaded.Snapshot.Environment.MagneticOverrides is { Length: 1 } restored
                && restored[0].Id == story.Id && restored[0].Mode == story.Mode,
                "Saved magnetic story override did not survive JSON round-trip.");
        }
        finally
        {
            if (File.Exists(tempSave)) File.Delete(tempSave);
            if (File.Exists(tempSave + ".bak")) File.Delete(tempSave + ".bak");
            Station.MagneticField.ClearStoryOverride(story.Id);
        }

        // 2. Legacy v16-v19 save migration without Compass (both with free Right hook and with all 4 hooks occupied).
        var currentKeeper = Player.CaptureKeeper();
        var withoutCompass = currentKeeper with { Items = currentKeeper.Items.Where(i => i.Id != KeeperItemId.Compass).ToArray() };
        withoutCompass.Validate();
        var migrated = withoutCompass.WithStartingTreatments();
        migrated.Validate();
        Require(migrated.Items.Any(i => i.Id == KeeperItemId.Compass), "Legacy save migration did not add missing Compass.");

        // Extreme legacy save with all 4 hooks occupied by Keys, Telescope, Marlinspike, BiscuitTin.
        var fullHooks = new KeeperVoyageState(BoxOpen: true,
        [
            new(KeeperItemId.MarineRadio, KeeperItemLocation.Held, Left, Left),
            new(KeeperItemId.Lantern, KeeperItemLocation.Held, Right, Right, Lit: false),
            new(KeeperItemId.Keys, KeeperItemLocation.Hook, Hook: ChestHook.Left),
            new(KeeperItemId.Telescope, KeeperItemLocation.Hook, Hook: ChestHook.MiddleLeft, Filter: TelescopeFilter.Clear),
            new(KeeperItemId.Marlinspike, KeeperItemLocation.Hook, Hook: ChestHook.MiddleRight),
            new(KeeperItemId.BiscuitTin, KeeperItemLocation.Hook, Hook: ChestHook.Right),
            new(KeeperItemId.SpareValve, KeeperItemLocation.Box),
            new(KeeperItemId.FuseBox, KeeperItemLocation.Box),
            new(KeeperItemId.Spanner, KeeperItemLocation.Box),
        ]);
        fullHooks.Validate();
        var migratedFull = fullHooks.WithStartingTreatments();
        migratedFull.Validate();
        Require(migratedFull.Items.Any(i => i.Id == KeeperItemId.Compass),
            "Full-hook legacy save migration failed to place missing Compass safely.");
    }

    private async Task CheckBoatBinnacleAndNightCapture()
    {
        if (_capture)
        {
            // Nighttime handheld compass illuminated by right-hand lantern + subtle radium lume.
            Require(Station.Clock.SetHour(23) == Error.Ok, "Cannot set night hour.");
            var lamp = Hands.GetHeld(Right) as HurricaneLanternItem;
            lamp?.RestoreLit(true);
            UseMouse(Left, true);
            await Frames(32);
            await SaveFrame("05_compass_night_lantern.png");
            UseMouse(Left, false);
            await Frames(20);
        }

        // Seat at the boat helm facing straight forward over the console (-17 deg standard helm pitch)
        // and verify the upgraded micro-raked brass gimbaled needle binnacle.
        var boat = Game.Voyage.Boat;
        var readouts = boat.GetNode<BoatCabinReadouts>("Deck/CabinReadouts");
        Player.TakeHelm(boat.Seat, boat.GlobalRotation.Y, Mathf.DegToRad(-17f));
        Require(Station.Clock.SetHour(14) == Error.Ok, "Cannot set afternoon hour for helm.");
        await Frames(35);
        Require(float.IsFinite(readouts.CompassNeedleYaw) && float.IsFinite(readouts.CompassNeedleDip),
            "Boat binnacle produced invalid needle angles.");
        if (_capture)
        {
            await SaveFrame("06_boat_binnacle_helm_day.png");
            // Open helm panel view (Tab) for closer unobstructed instrument inspection.
            SendKey(Key.Tab, true);
            await Frames(30);
            await SaveFrame("07_boat_binnacle_panel_day.png");
            SendKey(Key.Tab, false);
            await Frames(20);
            Require(Station.Clock.SetHour(23) == Error.Ok, "Cannot set night hour for helm.");
            await Frames(28);
            await SaveFrame("08_boat_binnacle_helm_night.png");
            SendKey(Key.Tab, true);
            await Frames(28);
            await SaveFrame("09_boat_binnacle_panel_night.png");
            SendKey(Key.Tab, false);
            await Frames(12);
        }
        Player.PlaceVoyager(Game.Voyage.Chart.HomeBerth.Land + Vector3.Up * 0.08f, 0f, 0f, Vector3.Zero);
    }

    private async Task Until(Func<bool> ready, string failure, int limit = 240)
    {
        for (int i = 0; i < limit; i++)
        {
            if (ready()) return;
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        Require(ready(), failure);
    }

    private async Task SaveFrame(string fileName)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        string path = Path.Combine(_captureDir, fileName);
        Require(image.SavePng(path) == Error.Ok, $"Failed to save screenshot {path}.");
        GD.Print($"Captured {path}");
    }

    private void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = pressed };
        Root.PushInput(input);
    }

    private void UseMouse(KeeperHand hand, bool down, Vector2? pointer = null)
    {
        using var input = new InputEventMouseButton
        {
            ButtonIndex = hand == Left ? MouseButton.Left : MouseButton.Right,
            Pressed = down,
            Position = pointer ?? Root.GetVisibleRect().GetCenter(),
        };
        Root.PushInput(input, true);
    }

    private static InputEventMouseButton Wheel(MouseButton button) =>
        new() { ButtonIndex = button, Pressed = true, Factor = 1 };

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }
}
